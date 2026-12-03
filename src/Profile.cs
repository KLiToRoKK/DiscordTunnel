using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using JsonObject = System.Collections.Generic.Dictionary<string, object>;

namespace DiscordTunnel
{
    internal static class Json
    {
        public static JsonObject Obj(params object[] pairs)
        {
            var result = new JsonObject();
            for (int i = 0; i < pairs.Length; i += 2)
                result.Add((string)pairs[i], pairs[i + 1]);
            return result;
        }
    }

    internal sealed class Profile
    {
        readonly Dictionary<string, string> query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly Uri uri;
        readonly string auth;
        readonly JsonObject outbound;

        Profile(string link)
        {
            link = link.Trim();
            Require(link.Length <= 16384 && !link.Any(Char.IsControl), "Проверьте формат ссылки.");
            if (link.StartsWith(@"vless\://", StringComparison.OrdinalIgnoreCase))
                link = "vless://" + link.Substring(9);
            if (link.StartsWith("vless://[", StringComparison.OrdinalIgnoreCase))
            {
                // Some editors convert UUID@host to a Markdown email link.
                var mail = Regex.Match(link, @"^vless://\[([a-f0-9-]{36}@[a-z0-9.-]+)\]\(mailto:([a-f0-9-]{36}@[a-z0-9.-]+)\)(?=:)",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                Require(mail.Success && String.Equals(mail.Groups[1].Value, mail.Groups[2].Value,
                    StringComparison.OrdinalIgnoreCase), "Проверьте адрес в Markdown-ссылке VLESS.");
                link = "vless://" + mail.Groups[1].Value + link.Substring(mail.Length);
            }
            Require(Uri.TryCreate(link, UriKind.Absolute, out uri)
                && !String.IsNullOrEmpty(uri.Host), "Проверьте адрес сервера и порт в ссылке.");
            Require(uri.AbsolutePath == "" || uri.AbsolutePath == "/", "Путь транспорта должен быть в параметрах ссылки.");
            auth = Uri.UnescapeDataString(uri.UserInfo);
            foreach (string item in uri.Query.TrimStart('?').Split(new[] {'&'}, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] parts = item.Split(new[] {'='}, 2);
                string key = Uri.UnescapeDataString(parts[0]);
                Require(!query.ContainsKey(key), "В ссылке повторяется параметр.");
                query.Add(key, parts.Length == 2 ? Uri.UnescapeDataString(parts[1]) : "");
            }
            int port = uri.Port;
            if (port == -1 && (uri.Scheme == "hysteria2" || uri.Scheme == "hy2")) port = 443;
            Require(port > 0, "Укажите порт сервера в ссылке.");
            outbound = Json.Obj("tag", "proxy", "server", uri.IdnHost.Trim('[', ']'), "server_port", port);
        }

        public static JsonObject Parse(string link)
        {
            var p = new Profile(link);
            switch (p.uri.Scheme)
            {
                case "vless": p.Vless(); break;
                case "hysteria2": case "hy2": p.Hysteria2(); break;
                case "hysteria": p.Hysteria1(); break;
                default: throw new FormatException("Вставьте ссылку VLESS, Hysteria или Hysteria 2.");
            }
            if (p.query.Count > 0)
            {
                string key = p.query.Keys.First();
                throw new FormatException(Regex.IsMatch(key, @"^[A-Za-z][A-Za-z0-9_-]{0,30}$")
                    ? "Приложение пока не поддерживает параметр «" + key + "»." : "В ссылке есть неизвестный параметр.");
            }
            return p.outbound;
        }

        static void Require(bool ok, string reason)
        {
            if (!ok) throw new FormatException(reason);
        }

        string Take(string key, string fallback = "")
        {
            string value;
            if (!query.TryGetValue(key, out value)) return fallback;
            query.Remove(key);
            return value;
        }

        static void Optional(JsonObject obj, string name, string value)
        {
            if (value.Length != 0) obj[name] = value;
        }

        JsonObject Tls(string sniKey, string insecureKey, string alias = null)
        {
            var tls = Json.Obj("enabled", true);
            Optional(tls, "server_name", Regex.Replace(Take(sniKey), @"\\+\.", "."));
            string insecure = Take(insecureKey, null);
            string alternative = alias == null ? null : Take(alias, null);
            if (alternative != null && insecure != null)
                Require(ParseTlsFlag(insecure) == ParseTlsFlag(alternative), "В ссылке противоречивые настройки проверки TLS.");
            insecure = insecure ?? alternative ?? "0";
            if (ParseTlsFlag(insecure)) tls["insecure"] = true;
            var alpn = Take("alpn");
            if (alpn != "") tls["alpn"] = alpn.Split(',');
            outbound["tls"] = tls;
            return tls;
        }

        static bool ParseTlsFlag(string value)
        {
            switch (value.ToLowerInvariant())
            {
                case "1": case "true": return true;
                case "0": case "false": return false;
                default: throw new FormatException("Некорректное значение параметра проверки TLS.");
            }
        }

        void Vless()
        {
            Guid uuid;
            Require(Guid.TryParseExact(auth, "D", out uuid), "Проверьте UUID в ссылке VLESS.");
            outbound["type"] = "vless";
            outbound["uuid"] = uuid.ToString();
            string encoding = Take("packetEncoding", "xudp").Trim().ToLowerInvariant();
            switch (encoding)
            {
                case "auto": case "xudp": outbound["packet_encoding"] = "xudp"; break;
                case "packet": case "packetaddr": outbound["packet_encoding"] = "packetaddr"; break;
                // An explicitly empty value disables encoding in sing-box. Omitting the field enables XUDP.
                case "": case "none": outbound["packet_encoding"] = ""; break;
                default: throw new FormatException("Для packetEncoding поддерживаются xudp, auto, packet, packetaddr и none.");
            }
            Require(Take("encryption", "none") == "none", "Для этого шифрования VLESS нужна другая сборка ядра.");
            string flow = Take("flow");
            Require(flow == "" || flow == "xtls-rprx-vision", "Неподдерживаемый режим flow в ссылке VLESS.");
            Optional(outbound, "flow", flow);
            string security = Take("security", "none");
            if (security != "none")
            {
                Require(security == "tls" || security == "reality", "Неподдерживаемый режим TLS в ссылке VLESS.");
                var tls = Tls("sni", "allowInsecure", "insecure");
                string fp = Take("fp", security == "reality" ? "chrome" : "");
                if (fp != "") tls["utls"] = Json.Obj("enabled", true, "fingerprint", fp);
                if (security == "reality")
                {
                    string key = Take("pbk");
                    Require(key.Length > 0 && tls.ContainsKey("server_name"), "Для REALITY нужны параметры pbk и sni.");
                    tls["reality"] = Json.Obj("enabled", true, "public_key", key, "short_id", Take("sid"));
                    Take("spx"); // Xray crawler path, unused by sing-box.
                }
            }
            string transport = Take("type", "tcp");
            switch (transport)
            {
                case "raw": case "tcp":
                    Require(Take("headerType", "none") == "none", "Поддерживается TCP без дополнительного заголовка.");
                    break;
                case "ws":
                    var ws = Json.Obj("type", "ws", "path", Take("path", "/"));
                    string host = Take("host");
                    if (host != "") ws["headers"] = Json.Obj("Host", host);
                    outbound["transport"] = ws;
                    break;
                case "grpc":
                    Require(Take("mode", "gun") == "gun", "Поддерживается режим gRPC gun.");
                    outbound["transport"] = Json.Obj("type", "grpc", "service_name", Take("serviceName"));
                    break;
                default: throw new FormatException("Для VLESS поддерживаются транспорты TCP, WebSocket и gRPC.");
            }
        }

        void Hysteria2()
        {
            outbound["type"] = "hysteria2";
            Optional(outbound, "password", auth);
            Require(String.Equals(Take("security", "tls"), "tls", StringComparison.OrdinalIgnoreCase),
                "Для Hysteria 2 требуется security=tls.");
            Tls("sni", "insecure", "allowInsecure");
            string password = Take("obfs-password");
            string obfs = Take("obfs", password.Length == 0 ? "" : "salamander");
            Require(obfs != "" || password == "", "При наличии пароля obfs не может быть пустым.");
            if (obfs == "") return;
            Require(obfs == "salamander", "Поддерживается обфускация Hysteria 2 salamander.");
            Require(password != "", "В ссылке отсутствует пароль обфускации.");
            outbound["obfs"] = Json.Obj("type", obfs, "password", password);
        }

        void Hysteria1()
        {
            outbound["type"] = "hysteria";
            Require(auth == "" && Take("protocol", "udp") == "udp", "Для Hysteria 1 нужен режим UDP и пароль в параметре auth.");
            Optional(outbound, "auth_str", Take("auth"));
            Tls("peer", "insecure");
            foreach (string direction in new[] {"up", "down"})
            {
                int speed;
                Require(Int32.TryParse(Take(direction + "mbps"), out speed) && speed > 0, "Для Hysteria 1 укажите upmbps и downmbps.");
                outbound[direction + "_mbps"] = speed;
            }
            string mode = Take("obfs");
            Require(mode == "" || mode == "xplus", "Для Hysteria 1 поддерживается обфускация xplus.");
            if (mode == "xplus")
            {
                string password = Take("obfsParam");
                Require(password != "", "Отсутствует пароль obfsParam.");
                outbound["obfs"] = password;
            }
        }
    }
}
