using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace DiscordTunnel
{
    internal static class ProxyCheck
    {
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
            // Both endpoints see only the proxy's outbound connection. Never follow a redirect.
            foreach (var host in Routing.CheckHosts)
            {
                cancel.ThrowIfCancellationRequested();
                bool trace = host == "www.cloudflare.com";
                var request = (HttpWebRequest)WebRequest.Create("https://" + host + (trace ? "/cdn-cgi/trace" : "/"));
                request.Proxy = new WebProxy("http://127.0.0.1:" + port, false);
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
                catch (WebException) { cancel.ThrowIfCancellationRequested(); }
                catch (IOException) { cancel.ThrowIfCancellationRequested(); }
                catch (ArgumentException) {} // Invalid response from the geolocation provider.
                catch (InvalidOperationException) { cancel.ThrowIfCancellationRequested(); }
            }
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
