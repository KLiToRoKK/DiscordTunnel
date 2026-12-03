using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace DiscordTunnel
{
    internal static class Lifecycle
    {
        static void Main()
        {
            var portPicker = new TcpListener(IPAddress.Loopback, 0);
            portPicker.Start();
            int port = ((IPEndPoint)portPicker.LocalEndpoint).Port;
            portPicker.Stop();
            string config = "{\"inbounds\":[{\"type\":\"socks\",\"listen\":\"127.0.0.1\",\"listen_port\":" + port + "}]}";
            for (int i = 0; i < 2; i++)
            {
                using (var engine = new Engine())
                {
                    engine.Start(config);
                    if (!SpinWait.SpinUntil(() => engine.Ready || engine.Ended, 8000) || !engine.Ready)
                        throw new Exception("Engine did not become ready");
                    using (var client = new TcpClient()) client.Connect(IPAddress.Loopback, port);
                }
                portPicker = new TcpListener(IPAddress.Loopback, port);
                portPicker.Start();
                portPicker.Stop();
            }
            Console.WriteLine("Engine launch, readiness, stop, port release and reconnect OK");
        }
    }
}
