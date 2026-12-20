using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using JsonObject = System.Collections.Generic.Dictionary<string, object>;

namespace DiscordTunnel
{
    internal sealed class DiscordClients
    {
        internal static readonly string[] Names = {"Discord", "DiscordPTB", "DiscordCanary"};
        internal readonly SortedSet<string> Files = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> installRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        internal void Add(string path)
        {
            if (!File.Exists(path) || !Names.Contains(Path.GetFileNameWithoutExtension(path), StringComparer.OrdinalIgnoreCase)) return;
            Files.Add(Path.GetFullPath(path));
            var folder = new FileInfo(path).Directory;
            if (folder.Name.StartsWith("app-", StringComparison.OrdinalIgnoreCase) && folder.Parent != null)
                installRoots.Add(folder.Parent.FullName);
            else if (Names.Contains(folder.Name, StringComparer.OrdinalIgnoreCase))
                installRoots.Add(folder.FullName);
        }

        internal static DiscordClients Find(string manual)
        {
            var result = new DiscordClients();
            foreach (var name in Names)
            {
                string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), name);
                if (Directory.Exists(root))
                {
                    try
                    {
                        result.Add(Path.Combine(root, name + ".exe"));
                        foreach (var dir in Directory.GetDirectories(root, "app-*"))
                            result.Add(Path.Combine(dir, name + ".exe"));
                    }
                    catch (IOException) {}
                    catch (UnauthorizedAccessException) {}
                }
                foreach (var process in Process.GetProcessesByName(name))
                    using (process)
                        try { result.Add(process.MainModule.FileName); }
                        catch (System.ComponentModel.Win32Exception) {}
                        catch (InvalidOperationException) {}
            }
            if (manual != null) result.Add(manual);
            return result;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern uint GetShortPathName(string path, StringBuilder result, int length);

        internal static string DirectoryPattern(string path)
        {
            // Windows can report the image path with individual components in DOS 8.3 form.
            var shortPath = new StringBuilder(32768);
            uint length = GetShortPathName(path, shortPath, shortPath.Capacity);
            if (length == 0 || length >= shortPath.Capacity) return Regex.Escape(path);
            var names = path.Split('\\');
            var aliases = shortPath.ToString().Split('\\');
            if (names.Length != aliases.Length) return Regex.Escape(path);
            for (int i = 0; i < names.Length; i++)
                names[i] = String.Equals(names[i], aliases[i], StringComparison.OrdinalIgnoreCase)
                    ? Regex.Escape(names[i]) : "(?:" + Regex.Escape(names[i]) + "|" + Regex.Escape(aliases[i]) + ")";
            return String.Join(@"\\", names);
        }

        internal string[] ProcessPatterns()
        {
            // Match helper processes only in verified Discord installations, including after an update.
            var paths = installRoots.Select(root => "(?i)^" + DirectoryPattern(root)
                + @"\\(?:Update\.exe|app-[^\\]+\\.+\.exe)$").ToList();
            foreach (string name in Names)
            {
                string roaming = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), name);
                paths.Add("(?i)^" + DirectoryPattern(roaming) + @"\\(?:[0-9]+(?:\.[0-9]+)+\\)?modules\\.+\.exe$");
            }
            foreach (string dir in Files.Select(Path.GetDirectoryName).Distinct(StringComparer.OrdinalIgnoreCase))
                paths.Add("(?i)^" + DirectoryPattern(dir) + @"\\(?:modules\\.+|updater_launcher|chrome_crashpad_handler)\.exe$");
            paths.Add(@"(?i)\\Discord(?:PTB|Canary)?\.exe$");
            return paths.ToArray();
        }
    }

    internal static class Routing
    {
        internal const string TunIPv4 = "172.29.251.1";
        internal const string TunIPv6 = "fd7a:73ef:42b1::1";

        const string Primary = "DiscordTunnel";

        internal static string ChooseAdapter(IEnumerable<string> existing, string recent, string failed)
        {
            var busy = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
            if (recent != null) busy.Add(recent);
            if (failed != null) busy.Add(failed);
            if (!busy.Contains(Primary)) return Primary;
            for (int n = 2; ; n++)
            {
                string candidate = Primary + "-" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (!busy.Contains(candidate)) return candidate;
            }
        }

        // Windows can keep a stopped device registered long after it disappears from
        // the active route table. Read names only, never remove another adapter.
        internal static string AvailableAdapter(string recent, string failed)
        {
            var names = new List<string>();
            try
            {
                foreach (var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                    names.Add(nic.Name);
                using (var devices = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Enum\SWD\Wintun"))
                {
                    if (devices != null)
                    {
                        foreach (string instance in devices.GetSubKeyNames())
                        {
                            Guid id;
                            if (!Guid.TryParse(instance, out id)) continue;
                            string path = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Network\{4d36e972-e325-11ce-bfc1-08002be10318}\"
                                + id.ToString("B") + @"\Connection";
                            string name = Microsoft.Win32.Registry.GetValue(path, "Name", null) as string;
                            if (name != null) names.Add(name);
                        }
                    }
                }
            }
            catch (IOException) {}
            catch (UnauthorizedAccessException) {}
            catch (System.Security.SecurityException) {}
            return ChooseAdapter(names, recent, failed);
        }

        internal static bool WaitForRelease(bool ipv6, int timeoutMs)
        {
            var elapsed = Stopwatch.StartNew();
            do
            {
                if (!TunAddressInUse(ipv6)) return true;
                System.Threading.Thread.Sleep(100);
            } while (elapsed.ElapsedMilliseconds < timeoutMs);
            return !TunAddressInUse(ipv6);
        }

        internal static bool TunAddressInUse(bool ipv6)
        {
            var ipv4Address = IPAddress.Parse(TunIPv4);
            var ipv6Address = IPAddress.Parse(TunIPv6);
            foreach (var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                foreach (var address in nic.GetIPProperties().UnicastAddresses)
                    if (address.Address.Equals(ipv4Address) || (ipv6 && address.Address.Equals(ipv6Address))) return true;
            }
            return false;
        }

        internal static bool HasIPv6Route()
        {
            if (!Socket.OSSupportsIPv6) return false;
            // UDP Connect asks Windows to select a source and route. No datagram is sent.
            try
            {
                using (var probe = new Socket(AddressFamily.InterNetworkV6, SocketType.Dgram, ProtocolType.Udp))
                {
                    probe.Connect(new IPEndPoint(IPAddress.Parse("2001:4860:4860::8888"), 53));
                    return true;
                }
            }
            catch (SocketException) { return false; }
        }
        internal static IEnumerable<Uri> RecentVoiceGateways()
        {
            var files = from name in DiscordClients.Names
                from log in new[] {"discord-webrtc_0", "discord-last-webrtc_0"}
                let file = new FileInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), name, "logs", log))
                where file.Exists
                orderby file.LastWriteTimeUtc descending
                select file;
            var recent = new List<Uri>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                try
                {
                    using (var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var reader = new StreamReader(stream))
                    {
                        stream.Seek(Math.Max(0L, stream.Length - 262144), SeekOrigin.Begin);
                        foreach (Match m in Regex.Matches(reader.ReadToEnd(),
                            @"wss://((?:[a-z0-9-]{1,63}\.)+discord\.media)(?::(\d{1,5}))?(?=[/\s?]|$)",
                            RegexOptions.IgnoreCase | RegexOptions.RightToLeft))
                        {
                            int port = m.Groups[2].Success ? Int32.Parse(m.Groups[2].Value) : 443;
                            if (port < 1 || port > 65535 || m.Groups[1].Length > 253) continue;
                            var uri = new UriBuilder("wss", m.Groups[1].Value, port).Uri;
                            if (seen.Add(uri.Authority)) recent.Add(uri);
                            if (recent.Count >= 64) return recent;
                        }
                    }
                }
                catch (IOException) {}
                catch (UnauthorizedAccessException) {}
                catch (UriFormatException) {}
            }
            return recent;
        }

        internal static readonly string[] CheckHosts = {"api.country.is", "www.cloudflare.com"};

        static JsonObject CheckRoute()
        {
            return Json.Obj("inbound","discord-http","network","tcp","port",443,"domain",CheckHosts,"action","route","outbound","proxy");
        }

        static JsonObject HttpListener(int port)
        {
            return Json.Obj("type","http","tag","discord-http","listen","127.0.0.1","listen_port",port);
        }

        // Use literal destinations on the remote side. The hostname remains the TLS identity.
        internal static readonly Dictionary<string,string> FamilyTargets = new Dictionary<string,string> {
            {"one.one.one.one","2606:4700:4700::1111"}, {"dns.google","2001:4860:4860::8888"},
            {"cloudflare-dns.com","1.1.1.1"}
        };

        internal static string ProbeConfig(JsonObject proxy, bool testFamilies = false)
        {
            var rules = new List<JsonObject>();
            if (testFamilies)
                foreach (var target in FamilyTargets)
                    rules.Add(Json.Obj("inbound","discord-http","network","tcp","port",443,
                        "domain",target.Key,"action","route","outbound","proxy","override_address",target.Value));
            else rules.Add(CheckRoute());
            rules.Add(Json.Obj("action","reject"));
            return new JavaScriptSerializer().Serialize(Json.Obj("inbounds", new[] {HttpListener(0)},
                "outbounds", new[] {proxy}, "dns", Json.Obj("servers", new[] {Json.Obj("type","local","tag","bootstrap","prefer_go",true)}),
                "route", Json.Obj("default_domain_resolver","bootstrap","rules",rules),
                "log", Json.Obj("level","info")));
        }

        internal static string Build(JsonObject proxy, DiscordClients clients, bool voiceOn443 = false,
            IEnumerable<Uri> recentGateways = null, bool fullTun = false, int? httpPort = null, bool? ipv6Route = null, string adapterName = Primary, string[] extraApps = null, bool ipv4Dns = false, bool browserDns = false)
        {
            bool strictDns = fullTun || browserDns;
            bool dualStack = fullTun || (ipv6Route ?? HasIPv6Route());
            var localDns = Json.Obj("type", "local", "tag", "regular-dns", "prefer_go", true);
            var remoteDns = Json.Obj("type", "https", "tag", "discord-dns", "server", "1.1.1.1", "detour", "proxy");
            var tun = Json.Obj("type", "tun", "tag", "discord-tun", "interface_name", adapterName,
                "address", dualStack ? new[] {TunIPv4 + "/30", TunIPv6 + "/126"} : new[] {TunIPv4 + "/30"},
                "auto_route", true, "strict_route", strictDns, "dns_mode", strictDns ? "hijack" : "native",
                "stack", fullTun ? "system" : "mixed", "mtu", fullTun ? 1500 : 1400);
            if (fullTun)
            {
                var globalRoute = Json.Obj("auto_detect_interface", true, "default_domain_resolver", "regular-dns",
                    "find_process", true, "rules", new[] {Json.Obj("port", 53, "action", "hijack-dns")}, "final", "proxy");
                var globalDns = Json.Obj("servers", new[] {localDns, remoteDns}, "final", "discord-dns");
                // Return NODATA for AAAA without changing adapter addresses or the final route.
                if (ipv4Dns) globalDns["rules"] = new[] {
                    Json.Obj("query_type","AAAA","action","predefined","rcode","NOERROR")
                };
                // In full mode the check uses the same Windows route as other applications.
                return Serialize(tun, proxy, globalRoute, globalDns);
            }
            var processes = clients.ProcessPatterns();
            var dnsProcesses = extraApps == null ? processes : processes.Concat(extraApps).ToArray();
            string appPath = System.Reflection.Assembly.GetEntryAssembly().Location;
            var discordDomains = new[] {"discord.com", "discord.gg", "discordapp.com", "discordapp.net",
                "discord.media", "discordcdn.com", "discord.gift", "discordstatus.com", "discordapp.io"};
            var dns = Json.Obj("servers", new[] {
                localDns,
                Json.Obj("type", "fakeip", "tag", "voice-names", "inet4_range", "198.18.240.0/24"),
                remoteDns
            }, "rules", new[] {
                Json.Obj("domain_suffix", "discord.media", "query_type", "A", "action", "route", "server", "voice-names"),
                Json.Obj("process_path_regex", dnsProcesses, "action", "route", "server", "discord-dns"),
                Json.Obj("domain_suffix", discordDomains, "action", "route", "server", "discord-dns")
            }, "final", browserDns ? "discord-dns" : "regular-dns");
            // The desktop client may receive a nonstandard HTTPS port in its voice endpoint.
            // Identify the gateway by TLS SNI even when the client connected to a cached IP.
            var voicePorts = new[] {443, 2053, 2083, 2087, 2096, 8443};
            var eligible = Json.Obj("type", "logical", "mode", "or", "rules", new[] {
                Json.Obj("process_path_regex", processes),
                Json.Obj("process_path", appPath),
                Json.Obj("process_path_regex", ".+", "invert", true)
            });
            var voiceSocket = Json.Obj("network", "tcp", "port", voicePorts);
            var sniffVoice = Json.Obj("type", "logical", "mode", "and", "rules", new[] {voiceSocket, eligible},
                "action", "sniff", "sniffer", new[] {"tls"}, "timeout", "750ms");
            var voiceRule = Json.Obj("type", "logical", "mode", "and", "rules", new[] {
                voiceSocket, eligible, Json.Obj("domain_suffix", "discord.media")
            }, "action", "route", "outbound", "proxy");
            if (voiceOn443) voiceRule["override_port"] = 443;
            var rules = new List<JsonObject>();
            if (httpPort.HasValue)
            {
                rules.Add(CheckRoute());
                if (voiceOn443) rules.Add(Json.Obj("inbound", "discord-http", "domain_suffix", "discord.media",
                    "port", voicePorts, "action", "route", "outbound", "proxy", "override_port", 443));
                rules.Add(Json.Obj("inbound", "discord-http", "process_path_regex", processes, "action", "route", "outbound", "proxy"));
                rules.Add(Json.Obj("inbound", "discord-http", "domain_suffix", discordDomains, "action", "route", "outbound", "proxy"));
                rules.Add(Json.Obj("inbound", "discord-http", "action", "reject"));
            }
            // Windows DNS Client may own the socket instead of the requesting browser.
            if (browserDns) rules.Add(Json.Obj("port", 53, "action", "hijack-dns"));
            else
            {
                rules.Add(Json.Obj("port", 53, "process_path_regex", dnsProcesses, "action", "hijack-dns"));
                rules.Add(Json.Obj("port", 53, "process_path", appPath, "action", "hijack-dns"));
            }
            // Additional apps use their own TCP/UDP route without the Discord voice port overrides.
            if (extraApps != null && extraApps.Length > 0)
                rules.Add(Json.Obj("process_path_regex", extraApps, "action", "route", "outbound", "proxy"));
            // With no port rewrite a known Discord TCP flow already has its final route.
            // Foreign FakeIP destinations still need the TLS hostname for recovery.
            if (!voiceOn443)
                rules.Add(Json.Obj("type", "logical", "mode", "and", "rules", new[] {
                    voiceSocket, Json.Obj("process_path_regex", processes),
                    Json.Obj("ip_cidr", "198.18.0.0/15", "invert", true)
                }, "action", "route", "outbound", "proxy"));
            rules.Add(sniffVoice);
            // Another DNS client can leave a synthetic IP cached in Electron. Send the validated
            // TLS name to the remote outbound instead of asking the server to dial that local IP.
            foreach (var host in (recentGateways ?? RecentVoiceGateways()).Select(uri => uri.IdnHost).Distinct())
            {
                var recover = Json.Obj("type", "logical", "mode", "and", "rules", new[] {
                    voiceSocket, eligible, Json.Obj("ip_cidr", "198.18.0.0/15"),
                    Json.Obj("protocol", "tls", "domain", host)
                }, "action", "route", "outbound", "proxy", "override_address", host);
                if (voiceOn443) recover["override_port"] = 443;
                rules.Add(recover);
            }
            rules.AddRange(new[] {voiceRule,
                    Json.Obj("type", "logical", "mode", "and", "rules", new[] {eligible, Json.Obj("network","tcp","domain_suffix","discord.media")},
                        "action", "route", "outbound", "proxy"),
                    Json.Obj("network", "udp", "domain_suffix", "discord.media", "action", "resolve", "server", "discord-dns", "strategy", "ipv4_only"),
                    Json.Obj("process_path_regex", processes, "action", "route", "outbound", "proxy"),
                    Json.Obj("process_path", appPath, "action", "route", "outbound", "proxy")
                });
            var route = Json.Obj("auto_detect_interface", true, "default_domain_resolver", "regular-dns",
                "rules", rules, "final", "direct");
            return Serialize(tun, proxy, route, dns, httpPort);
        }

        static string Serialize(JsonObject tun, JsonObject proxy, JsonObject route, JsonObject dns, int? httpPort = null)
        {
            var inbounds = new List<JsonObject> {tun};
            if (httpPort.HasValue)
                inbounds.Add(HttpListener(httpPort.Value));
            return new JavaScriptSerializer().Serialize(Json.Obj("inbounds", inbounds,
                "outbounds", new[] {proxy, Json.Obj("type", "direct", "tag", "direct")},
                "route", route, "dns", dns, "log", Json.Obj("level", "debug")));
        }
    }
}
