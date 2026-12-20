using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace DiscordTunnel
{
    // Observe only the one socket currently being tested. Keep no engine log or addresses.
    internal sealed class ProbeRoute
    {
        readonly object sync = new object();
        volatile string source;
        string connection, route;

        internal void Begin(IPEndPoint endpoint, bool udp)
        {
            lock (sync)
            {
                connection = route = null;
                source = "inbound/tun[discord-tun]: inbound " + (udp ? "packet " : "") + "connection from " + endpoint;
            }
        }

        internal void Observe(string line)
        {
            if (source == null) return;
            lock (sync)
            {
                if (source == null) return;
                if (line.EndsWith(source, StringComparison.Ordinal))
                {
                    var match = Regex.Match(line, @"\[(\d+)\s");
                    if (match.Success) connection = "[" + match.Groups[1].Value + " ";
                }
                else if (connection != null && line.Contains(connection) && line.Contains("outbound/"))
                {
                    if (line.Contains("[proxy]: outbound")) route = "прокси";
                    if (line.Contains("[direct]: outbound")) route = "напрямую";
                    if (route != null) Monitor.PulseAll(sync);
                }
            }
        }

        internal string Finish()
        {
            lock (sync)
            {
                if (route == null && source != null) Monitor.Wait(sync, 500);
                source = null;
                string result = route ?? "маршрут не подтверждён";
                connection = route = null;
                return result;
            }
        }
    }

    internal static class VoiceCheck
    {
        static byte[] RandomBytes(int count)
        {
            byte[] bytes = new byte[count];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
            return bytes;
        }

        // Discord's voice gateway supplies the media IP/port only after authenticating.
        // Read just the gateway hostname and port. Never reuse a logged query or voice token.
        internal static Uri LastGateway()
        {
            return Routing.RecentVoiceGateways().FirstOrDefault();
        }

        static string Test(ProbeRoute route, string host, int port, bool udp, IPAddress bind)
        {
            string stage = "DNS";
            string result;
            try
            {
                var ip = Dns.GetHostAddresses(host).FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetwork);
                if (ip == null) return "нет адреса IPv4";
                stage = "привязка к интерфейсу";
                using (var sock = new Socket(AddressFamily.InterNetwork, udp ? SocketType.Dgram : SocketType.Stream,
                    udp ? ProtocolType.Udp : ProtocolType.Tcp))
                {
                    sock.Bind(new IPEndPoint(bind, 0));
                    route.Begin((IPEndPoint)sock.LocalEndPoint, udp);
                    sock.ReceiveTimeout = sock.SendTimeout = 3500;
                    stage = udp ? "UDP" : "TCP";
                    var pending = sock.BeginConnect(ip, port, null, null);
                    using (var wait = pending.AsyncWaitHandle)
                    {
                        if (!wait.WaitOne(4500)) throw new TimeoutException();
                        sock.EndConnect(pending);
                    }
                    if (udp)
                    {
                        stage = "STUN";
                        CheckStun(sock);
                        // The first exchange can include proxy setup. Time the established UDP path.
                        var elapsed = Stopwatch.StartNew();
                        try
                        {
                            CheckStun(sock, 1);
                            result = "получен ответ STUN, повторный запрос " + elapsed.ElapsedMilliseconds + " мс";
                        }
                        catch (SocketException) { result = "получен ответ STUN, нет повторного ответа"; }
                    }
                    else
                    {
                        stage = "TLS";
                        using (var tls = new SslStream(new NetworkStream(sock, false)))
                        {
                            tls.ReadTimeout = tls.WriteTimeout = 4500;
                            tls.AuthenticateAsClient(host, null, System.Security.Authentication.SslProtocols.Tls12, false);
                            stage = "WebSocket";
                            using (var wire = new BufferedStream(tls))
                            {
                                var elapsed = Stopwatch.StartNew();
                                CheckUpgrade(wire, host, port);
                                long upgradeMs = elapsed.ElapsedMilliseconds;
                                stage = "приветствие Discord";
                                CheckVoiceHello(wire);
                                result = "получено приветствие Discord, HTTP 101 за " + upgradeMs + " мс";
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                var socketError = ex as SocketException;
                result = stage + " — " + (socketError != null ? socketError.SocketErrorCode.ToString() :
                    ex is TimeoutException ? "истекло время ожидания" : ex is InvalidDataException ? "неожиданный ответ" : "ошибка соединения");
            }
            return result + " (" + route.Finish() + ")";
        }

        static void CheckStun(Socket socket, int attempts = 2)
        {
            var request = new byte[20];
            request[1] = 1; // STUN Binding Request
            Buffer.BlockCopy(new byte[] {0x21, 0x12, 0xa4, 0x42}, 0, request, 4, 4);
            Buffer.BlockCopy(RandomBytes(12), 0, request, 8, 12);
            var buffer = new byte[2048];
            for (int i = 0; i < attempts; i++)
            {
                socket.Send(request);
                int n;
                try { n = socket.Receive(buffer); }
                catch (SocketException ex) { if (ex.SocketErrorCode == SocketError.TimedOut && i + 1 < attempts) continue; throw; }
                if (n >= 20 && buffer[0] == 1 && buffer[1] == 1 && n == 20 + buffer[2] * 256 + buffer[3]
                    && buffer.Skip(4).Take(16).SequenceEqual(request.Skip(4))) return;
                throw new InvalidDataException();
            }
        }

        static void CheckUpgrade(Stream stream, string host, int port)
        {
            var key = Convert.ToBase64String(RandomBytes(16));
            var request = Encoding.ASCII.GetBytes("GET /?v=8 HTTP/1.1\r\nHost: " + host + ":" + port +
                "\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Version: 13\r\nSec-WebSocket-Key: " + key + "\r\n\r\n");
            stream.Write(request, 0, request.Length);
            stream.Flush();
            var buffer = new byte[8192];
            int size = 0;
            while (size < buffer.Length)
            {
                int next = stream.ReadByte();
                if (next < 0) throw new EndOfStreamException();
                buffer[size++] = (byte)next;
                if (size >= 4 && buffer[size-4] == 13 && buffer[size-3] == 10 &&
                    buffer[size-2] == 13 && buffer[size-1] == 10) break;
            }
            string header = Encoding.ASCII.GetString(buffer, 0, size);
            using (var sha = SHA1.Create())
            {
                string accept = Convert.ToBase64String(sha.ComputeHash(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
                if (!header.EndsWith("\r\n\r\n", StringComparison.Ordinal) || !header.StartsWith("HTTP/1.1 101 ", StringComparison.Ordinal) ||
                    !Regex.IsMatch(header, @"(?im)^Sec-WebSocket-Accept:[ \t]*" + Regex.Escape(accept) + @"[ \t]*\r?$"))
                    throw new InvalidDataException();
            }
        }

        static void CheckVoiceHello(Stream wire)
        {
            byte[] data = new byte[8192];
            using (var deadline = new CancellationTokenSource(4500))
            using (var ws = WebSocket.CreateClientWebSocket(wire, null, 4096, 1024, Timeout.InfiniteTimeSpan,
                false, WebSocket.CreateClientBuffer(4096, 1024)))
            {
                int used = 0;
                WebSocketReceiveResult frame;
                do
                {
                    if (used == data.Length) throw new InvalidDataException();
                    frame = ws.ReceiveAsync(new ArraySegment<byte>(data, used, data.Length - used), deadline.Token).GetAwaiter().GetResult();
                    if (frame.MessageType != WebSocketMessageType.Text) throw new InvalidDataException();
                    used += frame.Count;
                } while (!frame.EndOfMessage);
                var message = new JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string, object>>(
                    Encoding.UTF8.GetString(data, 0, used));
                object opcode;
                if (message == null || !message.TryGetValue("op", out opcode) || !Object.Equals(opcode, 8))
                    throw new InvalidDataException();
            }
        }

        internal static string Run(ProbeRoute route, IPAddress bind)
        {
            var udp = Test(route, "stun.cloudflare.com", 3478, true, bind);
            string gateway = "нет адреса шлюза в журнале Discord";
            try
            {
                var uri = LastGateway();
                if (uri != null) gateway = Test(route, uri.Host, uri.Port, false, bind);
            }
            catch (IOException) { gateway = "журнал Discord недоступен"; }
            catch (UnauthorizedAccessException) { gateway = "нет доступа к журналу Discord"; }
            return "UDP: " + udp + Environment.NewLine + "Голосовой WebSocket: " + gateway;
        }
    }
}
