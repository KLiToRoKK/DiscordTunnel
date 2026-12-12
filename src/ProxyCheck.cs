using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.Web.Script.Serialization;

namespace DiscordTunnel
{
    internal static class ProxyCheck
    {
        internal enum Connectivity { Unknown, IPv4Only, IPv6 }

        static bool TestTarget(string host, int port)
        {
            try
            {
                using (var client = new TcpClient("127.0.0.1", port))
                using (var stream = client.GetStream())
                {
                    stream.ReadTimeout = stream.WriteTimeout = 3000;
                    var request = Encoding.ASCII.GetBytes("CONNECT " + host + ":443 HTTP/1.1\r\nHost: " + host + ":443\r\n\r\n");
                    stream.Write(request, 0, request.Length);
                    var header = new StringBuilder();
                    while (header.Length < 2048 && !header.ToString().EndsWith("\r\n\r\n"))
                    {
                        int next = stream.ReadByte();
                        if (next < 0) return false;
                        header.Append((char)next);
                    }
                    if (!header.ToString().StartsWith("HTTP/1.1 200 ")) return false;
                    using (var tls = new System.Net.Security.SslStream(stream))
                    {
                        tls.AuthenticateAsClient(host, null, System.Security.Authentication.SslProtocols.Tls12, false);
                        return true;
                    }
                }
            }
            catch (System.Security.Authentication.AuthenticationException) { return false; }
            catch (SocketException) { return false; }
            catch (IOException) { return false; }
        }

        internal static Connectivity DetectConnectivity(Dictionary<string,object> profile)
        {
            using (var probe = new Engine(false))
            {
                probe.Start(Routing.ProbeConfig(profile, true));
                if (!SpinWait.SpinUntil(() => probe.Ended || (probe.Ready && probe.HttpPort > 0), 4000)
                    || probe.Ended) return Connectivity.Unknown;
                var targets = Routing.FamilyTargets.ToArray();
                var tests = targets.Select(t => Task.Run(() => TestTarget(t.Key, probe.HttpPort))).ToArray();
                Task.WaitAll(tests, 3800);
                bool ipv4 = false;
                for (int i = 0; i < tests.Length; i++)
                    if (tests[i].Status == TaskStatus.RanToCompletion && tests[i].Result)
                    {
                        if (IPAddress.Parse(targets[i].Value).AddressFamily == AddressFamily.InterNetworkV6)
                            return Connectivity.IPv6;
                        ipv4 = true;
                    }
                return ipv4 ? Connectivity.IPv4Only : Connectivity.Unknown;
            }
        }

        internal static string BeforeConnect(Dictionary<string,object> profile, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            using (var probe = new Engine(false))
            {
                probe.Start(Routing.ProbeConfig(profile));
                var clock = Stopwatch.StartNew();
                while (!probe.Ready || probe.HttpPort == 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (probe.Ended || clock.Elapsed.TotalSeconds > 7) throw new IOException();
                    cancel.WaitHandle.WaitOne(50);
                }
                return ViaPort(probe.HttpPort, cancel);
            }
        }

        internal static string ViaPort(int port, CancellationToken cancel)
        {
            if (port <= 0) throw new IOException();
            return CheckExit(port, cancel);
        }

        internal sealed class RouteMismatch : IOException {}
        internal sealed class DnsFailure : IOException {}

        // UDP Connect asks Windows to choose a source without sending a packet.
        internal static bool UsesTun(IPEndPoint peer)
        {
            using (var s = new Socket(peer.AddressFamily, SocketType.Dgram, ProtocolType.Udp))
            {
                s.Connect(peer);
                var source = ((IPEndPoint)s.LocalEndPoint).Address;
                return source.Equals(IPAddress.Parse(peer.AddressFamily == AddressFamily.InterNetwork ?
                    Routing.TunIPv4 : Routing.TunIPv6));
            }
        }

        internal static string ViaTun(CancellationToken cancel)
        {
            // Allow Windows a short time to publish the adapter routes after engine startup.
            for (int attempt = 0; attempt < 5; attempt++)
            {
                cancel.ThrowIfCancellationRequested();
                try
                {
                    if (UsesTun(new IPEndPoint(IPAddress.Parse("1.1.1.1"),443)) &&
                        (!Socket.OSSupportsIPv6 || UsesTun(new IPEndPoint(IPAddress.Parse("2606:4700:4700::1111"),443))))
                        return CheckExit(0, cancel);
                }
                catch (SocketException) {}
                if (attempt < 4) cancel.WaitHandle.WaitOne(250);
            }
            throw new RouteMismatch();
        }

        // Also check the actual destination after DNS resolution. Returning null keeps
        // Windows source selection automatic. Only the direct service points use this guard.
        internal static IPEndPoint GuardRoute(ServicePoint point, IPEndPoint peer, int retry)
        {
            try { if (UsesTun(peer)) return null; }
            catch (SocketException) {}
            throw new RouteMismatch();
        }

        static string CheckExit(int port, CancellationToken cancel)
        {
            int dnsErrors = 0;
            foreach (var host in Routing.CheckHosts)
            {
                cancel.ThrowIfCancellationRequested();
                bool trace = host == "www.cloudflare.com";
                var request = (HttpWebRequest)WebRequest.Create("https://" + host + (trace ? "/cdn-cgi/trace" : "/"));
                request.Proxy = port == 0 ? null : new WebProxy("http://127.0.0.1:" + port, false);
                if (port == 0) request.ServicePoint.BindIPEndPointDelegate = GuardRoute;
                request.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
                request.AllowAutoRedirect = false;
                request.KeepAlive = false;
                request.UserAgent = "DiscordTunnel/1";
                request.Timeout = request.ReadWriteTimeout = 6500;
                try
                {
                    using (cancel.Register(request.Abort))
                    using (var res = (HttpWebResponse)request.GetResponse())
                    using (var stream = res.GetResponseStream())
                    {
                        if (res.StatusCode != HttpStatusCode.OK) continue;
                        var buf = new byte[8193];
                        int n = 0, count;
                        while (n < buf.Length && (count = stream.Read(buf,n,buf.Length-n)) > 0) n += count;
                        if (n == buf.Length) continue;
                        string ip, code;
                        string body = Encoding.UTF8.GetString(buf,0,n);
                        if (trace)
                        {
                            ip = Regex.Match(body,@"(?m)^ip=([^\r\n]+)").Groups[1].Value;
                            code = Regex.Match(body,@"(?m)^loc=([A-Z]{2})\r?$").Groups[1].Value;
                        }
                        else
                        {
                            var obj = new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(body);
                            object value;
                            ip = obj != null && obj.TryGetValue("ip", out value) ? value as string : null;
                            code = obj != null && obj.TryGetValue("country", out value) ? value as string : null;
                        }
                        IPAddress address;
                        if (!IPAddress.TryParse(ip,out address)) continue;
                        cancel.ThrowIfCancellationRequested();
                        return code != null && Regex.IsMatch(code,"^[A-Z]{2}$") && code != "XX" ? code : "";
                    }
                }
                catch (WebException ex)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (ex.Status == WebExceptionStatus.NameResolutionFailure) dnsErrors++;
                    if (ex.GetBaseException() is RouteMismatch) throw new RouteMismatch();
                }
                catch (RouteMismatch) { throw; }
                catch (IOException) { cancel.ThrowIfCancellationRequested(); }
                catch (ArgumentException) {} // Invalid response from the geolocation provider.
                catch (InvalidOperationException) { cancel.ThrowIfCancellationRequested(); }
            }
            if (port == 0 && dnsErrors == Routing.CheckHosts.Length) throw new DnsFailure();
            throw new IOException();
        }

        internal static string Country(string code, bool english)
        {
            if (String.IsNullOrEmpty(code)) return english ? "unknown country" : "страна неизвестна";
            try
            {
                var region = new RegionInfo(code);
                return (english ? region.EnglishName : region.DisplayName) + " (" + code + ")";
            }
            catch (ArgumentException) { return code; }
        }
    }
}
