using System;
using System.Runtime.InteropServices;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace DiscordTunnel
{
    internal static class Lifecycle
    {
        [DllImport("kernel32")] static extern bool FreeConsole();

        static void Main()
        {
            // Match the Windows Forms host. A console test runner already attached
            // to a terminal cannot attach to sing-box to signal a graceful stop.
            FreeConsole();
            var portPicker = new TcpListener(IPAddress.Loopback, 0);
            portPicker.Start();
            int port = ((IPEndPoint)portPicker.LocalEndpoint).Port;
            portPicker.Stop();
            string config = "{\"inbounds\":[{\"type\":\"socks\",\"listen\":\"127.0.0.1\",\"listen_port\":" + port + "}]}";
            for (int i = 0; i < 4; i++)
            {
                var engine = new Engine();
                using (engine)
                {
                    var notified = new System.Threading.ManualResetEventSlim();
                    engine.Started = notified.Set;
                    engine.Start(config);
                    if (!notified.Wait(8000) || !engine.Ready)
                        throw new Exception("Missing engine readiness signal");
                    notified.Dispose();
                    using (var client = new TcpClient()) client.Connect(IPAddress.Loopback, port);
                }
                if (engine.ForcedStop)
                    throw new Exception("Forced stop on launch " + (i + 1));
                portPicker = new TcpListener(IPAddress.Loopback, port);
                portPicker.Start();
                portPicker.Stop();
            }
            Console.WriteLine("Engine launch, readiness, stop, port release and reconnect OK");
        }
    }
}
