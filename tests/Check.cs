using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace DiscordTunnel
{
    internal static class Check
    {
        static void Main(string[] args)
        {
            var clients = DiscordClients.Find(null);
            if (args.Length == 2 && args[0] == "--app")
            {
                var selected = TunnelApp.Catalog.Single(a => a.Name == args[1]);
                Console.WriteLine(Routing.Build(Profile.Parse(Console.ReadLine()), clients,
                    extraApps: selected.Patterns(selected.Find()).ToArray(), browserDns: selected.IsBrowser));
                return;
            }
            if (args.Length == 1 && (args[0] == "--full" || args[0] == "--full4"))
            {
                Console.WriteLine(Routing.Build(Profile.Parse(Console.ReadLine()), clients, fullTun: true, httpPort: 0, ipv4Dns: args[0] == "--full4"));
                return;
            }
            if (args.Length == 2 && args[0] == "--http")
            {
                Console.WriteLine(Routing.Build(Profile.Parse(Console.ReadLine()), clients, false, new Uri[0], false, Int32.Parse(args[1])));
                return;
            }
            if (args.Length == 0 || args[0] == "--original-voice-port")
            {
                Console.WriteLine(Routing.Build(Profile.Parse(Console.ReadLine()), clients, args.Length == 0));
                return;
            }
            var session = new SessionReport(new string[0], false, true);
            session.Observe("INFO [11 0ms] inbound/tun[discord-tun]: inbound connection from 172.29.251.1:3344");
            session.Observe("INFO [11 1ms] outbound/vless[proxy]: outbound connection to unit.test:443");
            session.Observe("INFO [11 2ms] outbound/vless[proxy]: outbound connection to unit.test:443");
            session.Observe("INFO [12 1ms] inbound/tun[discord-tun]: inbound packet connection from 172.29.251.1:3345");
            session.Observe("INFO [12 2ms] outbound/direct[direct]: outbound packet connection to unit.test:443");
            session.Observe("INFO [13 1ms] outbound/vless[proxy]: outbound connection to dns.test:443");
            if (!session.Summary("test").Contains("TUN TCP, прокси / напрямую: 1 / 0") ||
                !session.Summary("test").Contains("TUN UDP, прокси / напрямую: 0 / 1"))
                throw new Exception("Full TUN flow counters");
            session.Observe(@"DEBUG [14 0ms] router: found process path: C:\Browser\chrome.exe");
            session.Observe("INFO [14 1ms] outbound/vless[proxy]: outbound connection to unit.test:443");
            session.Observe("DEBUG [15 0ms] router: match[0] port=53 => hijack-dns");
            session.Observe("DEBUG [15 0ms] dns: exchange private.test. IN A");
            var summary = session.Summary("test");
            if (!summary.Contains("Chrome TCP, прокси / напрямую: 1 / 0") ||
                !summary.Contains("запросов к ядру: 1 / 1") || summary.Contains("private.test"))
                throw new Exception("Browser or DNS report regression");
            string id = "22e9394c-f675-4be3-a61a-8656bc5ac33e";
            string vless = "vless://" + id + "@127.0.0.1:443?";
            string address = id + "@192.0.2.1";
            string markdown = @"vless\://[" + address + "](mailto:" + address + "):443";
            string realityQuery = @"?encryption=none&flow=xtls-rprx-vision&security=reality&sni=www\.microsoft.com&fp=chrome&pbk=dBjftJeZ4CVP-mB92K27uhbU4Iu8DjYKC8Kx0JrQT1g&sid=0102030405060708&type=tcp#VLESS-тест";
            var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
            var expected = Profile.Parse("vless://" + address + ":443" + realityQuery.Replace(@"\.", "."));
            if (serializer.Serialize(expected) != serializer.Serialize(Profile.Parse(markdown + realityQuery)))
                throw new Exception("Markdown formatting changed the REALITY outbound");
            var busy = new[] {"discordtunnel", "DiscordTunnel-2", "OtherVPN"};
            var available = Routing.ChooseAdapter(busy, null, null);
            if (available != "DiscordTunnel-3" ||
                Routing.ChooseAdapter(busy, available, "DiscordTunnel-4") != "DiscordTunnel-5" ||
                Routing.ChooseAdapter(new string[0], "DiscordTunnel", null) != "DiscordTunnel-2" ||
                Routing.ChooseAdapter(new[] {"DiscordTunnel-2"}, null, null) != "DiscordTunnel" ||
                Routing.ChooseAdapter(new string[0], "DiscordTunnel", "DiscordTunnel-2") != "DiscordTunnel-3")
                throw new Exception("TUN name selection regression");
            var rapid = Routing.Build(Profile.Parse(vless), clients, adapterName: available, browserDns: true);
            if (!rapid.Contains("\"interface_name\":\"DiscordTunnel-3\"") || !rapid.Contains("\"strict_route\":true"))
                throw new Exception("Discord + Chrome restart policy");
            string adapterError = SessionReport.ErrorKind("FATAL start inbound/tun: create adapter: access is denied (0x00000005)");
            if (!adapterError.Contains("недостаточно прав") || !adapterError.Contains("0x00000005"))
                throw new Exception("Lost TUN start error");
            if (!SessionReport.IsTunOpenConflict("FATAL start inbound/tun: open adapter: already exists") ||
                SessionReport.IsTunOpenConflict("FATAL inbound/tun: create address: already exists") ||
                SessionReport.IsTunOpenConflict("FATAL inbound/tun: create adapter: access denied") ||
                SessionReport.IsTunOpenConflict("FATAL initialize outbound: address already in use"))
                throw new Exception("Incorrect TUN retry classification");
            foreach (string slash in new[] {"", "/"})
            {
                var profile = Profile.Parse("hysteria2://test%2Fpw@192.0.2.1:24443" + slash +
                    "?obfs-password=demo&security=tls&sni=192.0.2.1#test");
                var tls = (System.Collections.Generic.Dictionary<string,object>)profile["tls"];
                var obfs = (System.Collections.Generic.Dictionary<string,object>)profile["obfs"];
                if (!Equals(profile["password"],"test/pw") || !Equals(obfs["type"],"salamander") ||
                    !Equals(obfs["password"],"demo") || tls.ContainsKey("insecure"))
                    throw new Exception("HY2 import regression");
            }
            foreach (string sni in new[] { @"www\.example\.com", "www%5C.example%5C.com", "www.example.com" })
            {
                var profile = Profile.Parse("vless://" + id + "@node.example:443?security=reality&pbk=test&sni=" + sni);
                var tls = (System.Collections.Generic.Dictionary<string, object>)profile["tls"];
                if (!Equals(tls["server_name"], "www.example.com") || !Equals(profile["server"], "node.example"))
                    throw new Exception("Incorrect REALITY SNI or server hostname");
            }
            var extra = TunnelApp.Catalog.SelectMany(app => app.Patterns(app.Find())).Distinct().ToArray();
            foreach (var app in TunnelApp.Catalog)
            {
                string[] files = app.Find();
                var appRules = app.Patterns(files).Select(pattern => new Regex(pattern)).ToArray();
                if (files.Any(path => !appRules.Any(rule => rule.IsMatch(path))))
                    throw new Exception("Missing desktop app route: " + app.Name);
                if (appRules.Any(rule => rule.IsMatch(@"C:\Other\language_server.exe") ||
                    rule.IsMatch(@"C:\Other\ChatGPT.exe") || rule.IsMatch(@"C:\Other\chrome.exe")))
                    throw new Exception("Foreign application matched");
            }
            foreach (var link in new[] {
                markdown + realityQuery,
                "hysteria2://test@192.0.2.1:24443?obfs=salamander&obfs-password=sample&sni=192.0.2.1&insecure=1#HY2-test",
                vless + "type=tcp&encryption=none",
                vless + "type=ws&security=tls&path=%2Fchat&host=test.example",
                vless + "type=grpc&serviceName=voice&security=tls&alpn=h2",
                vless + "security=reality&sni=test.example&pbk=dBjftJeZ4CVP-mB92K27uhbU4Iu8DjYKC8Kx0JrQT1g&sid=12&flow=xtls-rprx-vision&packetEncoding=xudp",
                "hy2://user%3Ap%40ss@[::1]/?sni=test.example",
                "hysteria2://pass@test.example:8443/?obfs=salamander&obfs-password=a%2Bb",
                "hysteria://127.0.0.1:443?protocol=udp&auth=pw&peer=test.example&upmbps=20&downmbps=50&obfs=xplus&obfsParam=pw"
            })
            {
                foreach (int mode in new[] {0, 1, 2})
                {
                    bool full = mode != 0;
                    string config = Routing.Build(Profile.Parse(link), clients, fullTun: full, httpPort: 0, extraApps: extra, ipv4Dns: mode == 2);
                    if (config.Contains("\"action\":\"predefined\"") != (mode == 2) ||
                        (full && !config.Contains("fd7a:73ef:42b1::1/126")))
                        throw new Exception("Incorrect IPv4 fallback or IPv6 interception");
                    if (full && (config.Contains("discord-http") || config.Contains("process_path") ||
                        !config.Contains("\"final\":\"proxy\"") || !config.Contains("\"strict_route\":true") ||
                        !config.Contains("\"final\":\"discord-dns\"")))
                        throw new Exception("Full TUN routing policy changed");
                    var info = new ProcessStartInfo(args[0], "check --disable-color -c stdin") {
                        UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                        RedirectStandardError = true, RedirectStandardOutput = true
                    };
                    using (var p = Process.Start(info))
                    {
                        byte[] bytes = Encoding.UTF8.GetBytes(config);
                        p.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                        p.StandardInput.BaseStream.Close();
                        string error = p.StandardError.ReadToEnd();
                        p.WaitForExit();
                        if (p.ExitCode != 0) throw new Exception(error);
                    }
                }
            }
            foreach (var link in new[] {markdown.Replace("mailto:" + address, "mailto:" + id + "@192.0.2.2") + realityQuery, vless + "type=xhttp", vless + "security=reality", vless + "type=tcp&type=ws",
                vless + "packetEncoding=unknown", "hy2://pass@host?security=none", "hy2://pass@host?insecure=0&allowInsecure=1", "hy2://pass@host?pinSHA256=bad", "hysteria://host:123?obfs=unknown&upmbps=1&downmbps=1"})
            {
                try { Profile.Parse(link); }
                catch (FormatException) { continue; }
                throw new Exception("Unsupported profile was accepted");
            }
            var rules = clients.ProcessPatterns().Select(p => new Regex(p)).ToArray();
            foreach (bool full in new[] {false, true})
                foreach (bool hasIPv6Route in new[] {false, true})
                {
                    string config = Routing.Build(Profile.Parse(vless + "type=tcp"), clients, false,
                        new Uri[0], full, null, hasIPv6Route);
                    if (config.Contains("fd7a:73ef:42b1::1/126") != (full || hasIPv6Route))
                        throw new Exception("Incorrect IPv6 capture for the current uplink");
                }
            foreach (string file in clients.Files)
                if (!rules.Any(r => r.IsMatch(file))) throw new Exception("Discord not matched");
            if (rules.Any(r => r.IsMatch(@"C:\Apps\Other\Update.exe"))) throw new Exception("Foreign updater matched");
            Console.WriteLine("27 valid configurations (selective, full, IPv4 DNS), 9 invalid profiles, process rules OK. Detected Discord executables: " + clients.Files.Count);
        }
    }
}
