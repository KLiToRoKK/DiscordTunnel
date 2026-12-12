using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Principal;
using System.Threading;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Obj = System.Collections.Generic.Dictionary<string,object>;

namespace DiscordTunnel
{
    // Separate, opt-in administrator test. Only the test destination and FakeIP subnet use this adapter.
    // The VLESS receiver maps that address to a loopback echo server. Only it can return the bytes.
    internal class WindowsTun
    {
        const string Target = "198.18.252.17";
        static readonly byte[] Payload = Guid.NewGuid().ToByteArray();
        static readonly JavaScriptSerializer Serializer = new JavaScriptSerializer();
        const string VoiceName = "isolated-voice-test.discord.media";
        const string FreshVoice = "fresh-rtc-test.discord.media";

        static int HttpProbe(string arg)
        {
            if (new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) return 6;
            var proxy = new Uri(arg.Substring("--proxy-server=".Length));
            using (var client = new TcpClient("127.0.0.1",proxy.Port))
            using (var stream = client.GetStream())
            {
                stream.ReadTimeout = stream.WriteTimeout = 3000;
                byte[] req = System.Text.Encoding.ASCII.GetBytes("CONNECT "+FreshVoice+":443 HTTP/1.1\r\nHost: "+FreshVoice+":443\r\n\r\n");
                stream.Write(req,0,req.Length);
                var reply = new StringBuilder();
                while (reply.Length < 2048 && !reply.ToString().EndsWith("\r\n\r\n"))
                {
                    int next = stream.ReadByte();
                    if (next == -1) return 7;
                    reply.Append((char)next);
                }
                if (!reply.ToString().StartsWith("HTTP/1.1 200")) return 8;
                stream.Write(Payload,0,Payload.Length);
                var echo = new BinaryReader(stream).ReadBytes(Payload.Length);
                if (!echo.SequenceEqual(Payload)) return 9;
                stream.WriteByte(93);
                return 0;
            }
        }

        // Minimal TLS 1.2 ClientHello with the fixture's SNI. Its raw prefix is echoed by the
        // receiver only after the proxy receives VoiceName rather than the stale numeric target.
        static byte[] VoiceClientHello()
        {
            byte[] name = System.Text.Encoding.ASCII.GetBytes(VoiceName);
            var body = new List<byte>(new byte[] {3,3});
            body.AddRange(new byte[32]);
            body.AddRange(new byte[] {0, 0,2,0xc0,0x2f, 1,0,
                0,(byte)(name.Length+9), 0,0, 0,(byte)(name.Length+5), 0,(byte)(name.Length+3), 0,0,(byte)name.Length});
            body.AddRange(name);
            return new byte[] {22,3,1,0,(byte)(body.Count+4), 1,0,0,(byte)body.Count}.Concat(body).ToArray();
        }

        static IPAddress AskVoiceDns(bool customServer = false)
        {
            var q = new List<byte>(new byte[] {0x77,0x32,1,0,0,1,0,0,0,0,0,0});
            foreach (string label in VoiceName.Split('.'))
            {
                q.Add((byte)label.Length);
                q.AddRange(System.Text.Encoding.ASCII.GetBytes(label));
            }
            q.AddRange(new byte[] {0,0,1,0,1});
            using (var dns = new UdpClient())
            {
                dns.Client.ReceiveTimeout = 3000;
                dns.Connect(customServer ? Target : "172.30.249.2",53);
                dns.Send(q.ToArray(),q.Count);
                var peer = new IPEndPoint(IPAddress.Any,0);
                var reply = dns.Receive(ref peer);
                if (reply.Length <= q.Count || reply[0]!=0x77 || reply[1]!=0x32 || (reply[3]&15)!=0 || reply[7]!=1)
                    throw new IOException("No synthetic A answer");
                return new IPAddress(reply.Skip(reply.Length-4).ToArray());
            }
        }

        static int Probe(string transport)
        {
            bool udp = transport == "udp";
            using (var s = new Socket(AddressFamily.InterNetwork, udp ? SocketType.Dgram : SocketType.Stream,
                                      udp ? ProtocolType.Udp : ProtocolType.Tcp))
            {
                s.ReceiveTimeout = s.SendTimeout = 2300;
                bool cached = transport == "cached-voice";
                var address = transport == "voice" ? AskVoiceDns() : IPAddress.Parse(Target);
                if (transport == "voice" && !address.ToString().StartsWith("198.18.240.")) return 4;
                s.Connect(address, transport == "voice" || cached ? 443 : 19017);
                byte[] payload = cached ? VoiceClientHello() : Payload;
                if (udp) { payload = new byte[1200]; using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create()) rng.GetBytes(payload); }
                s.Send(payload);
                var response = new byte[udp ? payload.Length : Payload.Length];
                int received = s.Receive(response);
                return received == response.Length && response.SequenceEqual(payload.Take(response.Length)) ? 0 : 2;
            }
        }

        static bool Call(string name, string mode)
        {
            using (var p = Process.Start(new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, name), mode)
                { UseShellExecute = false, CreateNoWindow = true }))
            {
                if (!p.WaitForExit(4500)) { p.Kill(); p.WaitForExit(); return false; }
                return p.ExitCode == 0;
            }
        }

        static void Start(Engine e, string config)
        {
            e.Start(config);
            if (!SpinWait.SpinUntil(() => e.Ready || e.Ended, 20000) || !e.Ready)
                throw new Exception("Engine startup failed: " + (e.Hint ?? "no error classification"));
        }

        static void Test(bool full)
        {
            if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
                throw new Exception("Administrator rights required");
            var tcp = new TcpListener(IPAddress.Loopback, 0);
            tcp.Start();
            int port = ((IPEndPoint)tcp.LocalEndpoint).Port;
            try
            {
                using (var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, port)))
                using (var receiver = new Engine())
                using (var client = new Engine())
                {
                    var pick = new TcpListener(IPAddress.Loopback, 0);
                    pick.Start();
                    int proxyPort = ((IPEndPoint)pick.LocalEndpoint).Port;
                    pick.Stop();
                    string id = Guid.NewGuid().ToString();
                    var server = Json.Obj("inbounds", new[] {Json.Obj("type","vless","listen","127.0.0.1","listen_port",proxyPort,
                        "users",new[] {Json.Obj("uuid",id)}), Json.Obj("type","direct","tag","custom-resolver","network","udp",
                            "listen","127.0.0.1","listen_port",proxyPort)}, "outbounds", new[] {Json.Obj("type","direct","tag","echo")},
                        "dns", Json.Obj("servers", new[] {Json.Obj("type","hosts","tag","fixture","predefined",Json.Obj(VoiceName,"192.0.2.123"))}),
                        "route", Json.Obj("rules", new[] {
                            Json.Obj("inbound","custom-resolver","action","hijack-dns"),
                            Json.Obj("ip_cidr",Target+"/32","port",19017,"action","route","outbound","echo","override_address","127.0.0.1","override_port",port),
                            Json.Obj("domain",new[]{VoiceName,FreshVoice},"port",443,"action","route","outbound","echo","override_address","127.0.0.1","override_port",port),
                            Json.Obj("action","reject")}));
                    Start(receiver, Serializer.Serialize(server));
                    var clients = DiscordClients.Find(null);
                    clients.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"app-1.2.3\Discord.exe"));
                    var browser = TunnelApp.Catalog.Single(app => app.Name == "Chrome");
                    var selectedPaths = browser.Patterns(new[] {Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"chrome.exe")}).ToArray();
                    var conf = Serializer.Deserialize<Obj>(Routing.Build(Profile.Parse("vless://"+id+"@127.0.0.1:"+proxyPort),
                        clients, false, new[] {new Uri("wss://"+VoiceName)}, full, 0, extraApps: selectedPaths));
                    var tun = (Obj)((IList)conf["inbounds"])[0];
                    tun["interface_name"] = "DiscordRouteTest";
                    if (full && Routing.TunAddressInUse(false))
                        throw new Exception("Close the existing Discord Tunnel before this test.");
                    tun["address"] = new[] {(full ? Routing.TunIPv4 : "172.30.249.1") + "/30"};
                    tun["route_address"] = new[] {Target+"/32", "198.18.240.0/24"};
                    if (!Equals(tun["strict_route"],full) || !Equals(tun["dns_mode"],full ? "hijack" : "native"))
                        throw new Exception("Incorrect Windows DNS policy");
                    tun["strict_route"] = false;
                    tun["dns_mode"] = "disabled";
                    var route = (Obj)conf["route"];
                    var rules = ((IList)route["rules"]).Cast<Obj>().ToList();
                    if (!full)
                    {
                        rules.Add(Json.Obj("ip_cidr",Target+"/32","port",53,"action","route","outbound","direct",
                            "override_address","127.0.0.1","override_port",proxyPort));
                        rules.Add(Json.Obj("ip_cidr",new[]{Target+"/32","198.18.240.0/24"},"action","reject"));
                    }
                    else if (!Equals(route["final"], "proxy")) throw new Exception("Full TUN default must proxy other processes");
                    route["rules"] = rules;
                    client.Session = new SessionReport(clients.ProcessPatterns(), false, full);
                    Start(client, Serializer.Serialize(conf));
                    if (full)
                    {
                        var peer = new IPEndPoint(IPAddress.Parse(Target), 19017);
                        if (client.HttpPort != 0 || !SpinWait.SpinUntil(() => ProxyCheck.UsesTun(peer), 2500))
                            throw new Exception("Full-mode check must use the Windows route without HTTP proxy");
                        ProxyCheck.GuardRoute(null, peer, 0);
                        try
                        {
                            ProxyCheck.GuardRoute(null, new IPEndPoint(IPAddress.Loopback, 443), 0);
                            throw new Exception("Direct route accepted");
                        }
                        catch (ProxyCheck.RouteMismatch) {}
                    }
                    var replies = new[] {
                        Task.Run(() => { for (int i=0;i<(full ? 2 : 5);i++) using (var c = tcp.AcceptTcpClient()) using (var s = c.GetStream()) {
                            var bytes = new BinaryReader(s).ReadBytes(16); s.Write(bytes,0,bytes.Length);
                            if (!full && i==4 && s.ReadByte()!=93) throw new Exception("Missing HTTP client receipt"); } }),
                        Task.Run(() => { for (int i=0;i<3;i++) {
                            var peer = new IPEndPoint(IPAddress.Any,0); var bytes=udp.Receive(ref peer); udp.Send(bytes,bytes.Length,peer); } })
                    };
                    foreach (var net in new[] {"tcp","udp"})
                    {
                        if (Call("Control.exe",net) != full) throw new Exception("Incorrect control route for "+net);
                        if (!full && !Call("chrome.exe",net)) throw new Exception("Extra browser route failed via "+net);
                        if (!Call("Discord.exe",net)) throw new Exception("Discord fixture failed via "+net);
                    }
                    if (!Call(@"app-1.2.3\Discord.exe","spawn-helper")) throw new Exception("Discord child UDP round trip failed");
                    if (!full)
                    {
                        if (!Call("Control.exe","custom-dns") || !Call("Discord.exe","discord-dns"))
                            throw new Exception("DNS to the same server was not isolated by application");
                        if (!Call("Discord.exe","voice")) throw new Exception("Voice DNS or forwarding the original hostname failed");
                        if (Call("Control.exe","cached-voice")) throw new Exception("Unrelated TLS flow was proxied");
                        if (!Call("Discord.exe","cached-voice")) throw new Exception("Cached foreign FakeIP on 443 was not recovered");
                        DiscordLaunch.StartViaExplorer(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"app-1.2.3\Discord.exe"),client.HttpPort);
                    }
                    if (!Task.WaitAll(replies,8000)) throw new Exception("Missing echo");
                    var report=client.Session.Summary("test");
                    if (!report.Contains("Discord TCP, прокси / напрямую: "+(full ? "1" : "4")+" / 0") || !report.Contains("Discord UDP, прокси / напрямую: 2 / 0") ||
                        (!full && (!report.Contains("прокси получил имя / IP: 1 / 0") || !report.Contains("HTTP CONNECT, запросов: 1"))))
                        throw new Exception("Session attribution failed. "+report);
                }
            }
            finally { tcp.Stop(); }
        }

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length == 1)
            {
                if (args[0] == "spawn-helper") return Call(@"modules\audio_effects_helper.exe","udp") ? 0 : 2;
                if (args[0].StartsWith("--proxy-server=")) return HttpProbe(args[0]);
                try
                {
                    if (args[0] == "custom-dns") return AskVoiceDns(true).ToString() == "192.0.2.123" ? 0 : 4;
                    if (args[0] == "discord-dns") return AskVoiceDns(true).ToString().StartsWith("198.18.240.") ? 0 : 4;
                    return Probe(args[0]);
                }
                catch (SocketException) { return 3; }
                catch (IOException) { return 4; }
            }
            string report = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "result.txt");
            try { Test(false); Test(true); File.WriteAllText(report,"PASS: real Windows TUN in selective and full modes, child process exchanged 1200-byte UDP datagrams, unrelated process used proxy only in full mode."); return 0; }
            catch (Exception ex) { File.WriteAllText(report, "FAIL: " + ex); return 1; }
        }
    }
}
