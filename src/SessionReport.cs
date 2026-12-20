using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace DiscordTunnel
{
    internal sealed class SessionReport
    {
        sealed class Flow
        {
            internal bool Discord, Probe, Gateway, Udp, Counted, VoiceCounted, Failed;
            internal bool ForeignFake, RecoveryCounted, Http, HttpCounted;
            internal bool Chrome, ChromeCounted, Edge, EdgeCounted, EdgeFailed, Tun, TunCounted;
            internal int Route = -1;
        }

        readonly Regex[] clients;
        readonly object gate = new object();
        readonly Dictionary<string, Flow> flows = new Dictionary<string, Flow>();
        readonly Queue<string> order = new Queue<string>();
        readonly int[,] totals = new int[2,2];
        readonly int[] gateways = new int[2];
        readonly int[,] tunFlows = new int[2,2];
        readonly int[,] chromeFlows = new int[2,2];
        readonly int[,] edgeFlows = new int[2,2];
        string edgeError = "нет";
        readonly DateTime started = DateTime.UtcNow;
        readonly bool port443;
        readonly bool fullTun;
        readonly bool? ipv6;
        int proxyDnsErrors, dnsIntercepts, dnsRequests;
        int recovered, unresolved;
        int voiceConnectRequests;
        string lastError = "нет", fatal;
        static readonly Regex connection = new Regex(@"\[(\d+) [^\]]+\]", RegexOptions.Compiled);
        static readonly Regex gateway = new Regex(@"(?:^|[\s:])(?:[a-z0-9-]+\.)+discord\.media(?:[:\s,]|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        internal SessionReport(string[] patterns, bool voice443, bool full = false, bool? tunIPv6 = null)
        {
            clients = patterns.Select(p => new Regex(p)).ToArray();
            port443 = voice443;
            fullTun = full;
            ipv6 = tunIPv6;
        }

        internal static bool IsTunOpenConflict(string line)
        {
            if (!line.StartsWith("FATAL", StringComparison.Ordinal)) return false;
            string s = line.ToLowerInvariant();
            bool tun = s.Contains("wintun") || s.Contains("inbound/tun");
            bool opening = s.Contains("creat") || s.Contains("open") || s.Contains("setup interface");
            bool occupied = s.Contains("already exists") || s.Contains("уже существует") ||
                s.Contains("already in use") || s.Contains("0x000000b7");
            return tun && opening && occupied && !s.Contains("route") && !s.Contains("address") &&
                !s.Contains("маршрут") && !s.Contains("адрес");
        }

        internal static string ErrorKind(string line)
        {
            string s = line.ToLowerInvariant();
            if (s.StartsWith("fatal") && (s.Contains("wintun") || s.Contains("inbound/tun") || s.Contains("adapter")))
            {
                string stage = "запуск адаптера TUN";
                if (s.Contains("route") || s.Contains("маршрут")) stage = "настройка маршрута TUN";
                else if (s.Contains("address") || s.Contains("адрес")) stage = "назначение адреса TUN";
                else if (s.Contains("creat") || s.Contains("open") || s.Contains("setup interface")) stage = "открытие адаптера TUN";
                string reason = "";
                if (s.Contains("denied") || s.Contains("отказано") || s.Contains("privilege")) reason = "недостаточно прав";
                else if (s.Contains("already exists") || s.Contains("уже существует") || s.Contains("already in use") || s.Contains("0x000000b7")) reason = "ресурс уже занят";
                else if (s.Contains("not found") || s.Contains("не найден") || s.Contains("cannot find")) reason = "ресурс не найден";
                else if (s.Contains("timeout") || s.Contains("timed out") || s.Contains("истек") || s.Contains("истёк")) reason = "тайм-аут";
                var code = Regex.Match(s, @"\b(?:0x[0-9a-f]{1,8}\b|(?:errno|win32 error|error code|код ошибки)\s*[:=]?\s*\d{1,10}\b)");
                return stage + (reason.Length == 0 ? "" : " — " + reason) + (code.Success ? " (" + code.Value + ")" : "");
            }
            if (s.Contains("certificate") || s.Contains("x509")) return "сертификат TLS";
            if (s.Contains("timeout") || s.Contains("deadline exceeded") || s.Contains("timed out")) return "тайм-аут";
            if (s.Contains("refused")) return "соединение отклонено";
            if (s.Contains("reset") || s.Contains("forcibly closed")) return "соединение сброшено";
            if (s.Contains("unreachable") || s.Contains("no route")) return "нет маршрута";
            if (s.Contains("denied") || s.Contains("privilege")) return "недостаточно прав";
            if (s.Contains("lookup") || s.Contains("dns")) return "DNS";
            if (s.Contains("wintun") || s.Contains("inbound/tun") || s.Contains("adapter")) return "адаптер TUN";
            if (s.Contains("outbound") && s.Contains("initialize")) return "настройки прокси";
            if (s.Contains("eof")) return "соединение закрыто";
            return "ошибка ядра";
        }

        internal void Observe(string line)
        {
            bool tun = fullTun && (line.Contains("inbound/tun[discord-tun]: inbound connection from ") ||
                line.Contains("inbound/tun[discord-tun]: inbound packet connection from "));
            bool owner = line.Contains("router: found process path: ");
            bool outbound = line.Contains("]: outbound ") && line.Contains("outbound/");
            bool error = line.StartsWith("ERROR", StringComparison.Ordinal);
            bool voice = line.IndexOf("discord.media", StringComparison.OrdinalIgnoreCase) >= 0 && gateway.IsMatch(line);
            bool http = line.Contains("inbound/http[discord-http]: inbound connection to ");
            bool foreign = line.Contains("inbound/tun[discord-tun]: inbound connection to 198.19.") ||
                (line.Contains("inbound/tun[discord-tun]: inbound connection to 198.18.") && !line.Contains("connection to 198.18.240."));
            lock (gate)
            {
                if (line.StartsWith("FATAL", StringComparison.Ordinal)) fatal = ErrorKind(line);
                if (line.Contains("router: match") && line.Contains("=> hijack-dns")) dnsIntercepts++;
                if (line.Contains("dns: exchange ")) dnsRequests++;
                if (error && line.Contains("dns:") && voice) proxyDnsErrors++;
                if (!tun && !owner && !outbound && !error && !voice && !foreign && !http) return;
                var match = connection.Match(line);
                if (!match.Success) return;
                string id = match.Groups[1].Value;
                Flow f;
                if (!flows.TryGetValue(id, out f))
                {
                    if (!tun && !owner && !voice && !foreign && !http) return;
                    if (order.Count == 2048) flows.Remove(order.Dequeue());
                    flows[id] = f = new Flow();
                    order.Enqueue(id);
                }
                f.Tun |= tun;
                if (owner)
                {
                    string path = line.Substring(line.IndexOf("router: found process path: ", StringComparison.Ordinal) + "router: found process path: ".Length).Trim();
                    f.Discord = clients.Any(r => r.IsMatch(path));
                    f.Probe = path.EndsWith(@"\DiscordTunnel.exe", StringComparison.OrdinalIgnoreCase);
                    f.Chrome = path.EndsWith(@"\chrome.exe", StringComparison.OrdinalIgnoreCase);
                    f.Edge = path.EndsWith(@"\msedge.exe", StringComparison.OrdinalIgnoreCase);
                }
                f.Gateway |= voice;
                f.Http |= http;
                if (f.Gateway && f.Http && !f.HttpCounted)
                {
                    voiceConnectRequests++;
                    f.HttpCounted = true;
                }
                f.ForeignFake |= foreign;
                if (outbound)
                {
                    if (line.Contains("[proxy]: outbound")) f.Route = 0;
                    if (line.Contains("[direct]: outbound")) f.Route = 1;
                    f.Udp |= line.Contains("packet connection");
                    if (!f.RecoveryCounted && f.ForeignFake && f.Gateway && !f.Probe && f.Route == 0)
                    {
                        if (voice) recovered++; else unresolved++;
                        f.RecoveryCounted = true;
                    }
                }
                if (f.Route >= 0 && f.Tun && !f.TunCounted)
                {
                    tunFlows[f.Udp ? 1 : 0, f.Route]++;
                    f.TunCounted = true;
                }
                if (f.Route >= 0 && f.Discord && !f.Counted)
                {
                    totals[f.Udp ? 1 : 0, f.Route]++;
                    f.Counted = true;
                }
                if (f.Route >= 0 && f.Chrome && !f.ChromeCounted)
                {
                    chromeFlows[f.Udp ? 1 : 0, f.Route]++;
                    f.ChromeCounted = true;
                }
                if (f.Route >= 0 && f.Edge && !f.EdgeCounted)
                {
                    edgeFlows[f.Udp ? 1 : 0, f.Route]++;
                    f.EdgeCounted = true;
                }
                if (error && f.Edge && !f.EdgeFailed)
                {
                    edgeError = ErrorKind(line);
                    f.EdgeFailed = true;
                }
                if (f.Route >= 0 && f.Gateway && !f.Udp && !f.Probe && !f.VoiceCounted)
                {
                    gateways[f.Route]++;
                    f.VoiceCounted = true;
                }
                if (error && !f.Failed && !f.Probe && (f.Gateway || f.Discord))
                {
                    lastError = (f.Gateway ? "голосовой шлюз" : "Discord") + " — " + ErrorKind(line);
                    f.Failed = true;
                }
            }
        }

        internal string Summary(string state)
        {
            lock (gate)
            {
                return String.Join(Environment.NewLine, new[] {
                    "Discord Tunnel · диагностика сеанса (6)",
                    "Режим: " + (fullTun ? "полный TUN для всего ПК" : "выборочный TUN для Discord") +
                        (ipv6.HasValue ? (ipv6.Value ? " (IPv4 и IPv6)" : " (IPv4)") : ""),
                    "Голосовой шлюз через локальный HTTP CONNECT, запросов: " + voiceConnectRequests,
                    "Начало UTC " + started.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    "Состояние: " + state + (fullTun ?
                        Environment.NewLine + "TUN TCP, прокси / напрямую: " + tunFlows[0,0] + " / " + tunFlows[0,1] +
                        Environment.NewLine + "TUN UDP, прокси / напрямую: " + tunFlows[1,0] + " / " + tunFlows[1,1] : ""),
                    "Перенос WebSocket на 443: " + (port443 ? "включён" : "выключен"),
                    "Discord TCP, прокси / напрямую: " + totals[0,0] + " / " + totals[0,1],
                    "Discord UDP, прокси / напрямую: " + totals[1,0] + " / " + totals[1,1],
                    "DNS, срабатываний перехвата / запросов к ядру: " + dnsIntercepts + " / " + dnsRequests,
                    "Chrome TCP, прокси / напрямую: " + chromeFlows[0,0] + " / " + chromeFlows[0,1],
                    "Chrome UDP, прокси / напрямую: " + chromeFlows[1,0] + " / " + chromeFlows[1,1],
                    "Edge TCP, прокси / напрямую: " + edgeFlows[0,0] + " / " + edgeFlows[0,1],
                    "Edge UDP, прокси / напрямую: " + edgeFlows[1,0] + " / " + edgeFlows[1,1],
                    "Последняя ошибка Edge в ядре: " + edgeError,
                    "Распознано голосовых TCP-маршрутов, прокси / напрямую: " + gateways[0] + " / " + gateways[1],
                    "Внешний FakeIP голосового шлюза, прокси получил имя / IP: " + recovered + " / " + unresolved,
                    "Ошибок DNS голосового шлюза: " + proxyDnsErrors,
                    "Последняя ошибка соединения: " + lastError,
                    "Фатальная ошибка: " + (fatal ?? "нет")
                });
            }
        }
    }
}
