using System;
using System.Net;

namespace DiscordTunnel
{
    internal static class VoiceProbeCheck
    {
        static void Main()
        {
            var route = new ProbeRoute();
            var ep = new IPEndPoint(IPAddress.Parse(Routing.TunIPv4), 51004);
            route.Begin(ep, true);
            route.Observe("INFO[0010] [177 0ms] inbound/tun[discord-tun]: inbound packet connection from " + ep);
            route.Observe("INFO[0010] [99 1ms] outbound/direct[direct]: outbound packet connection to 192.0.2.1:3478");
            route.Observe("INFO[0010] [177 3ms] outbound/vless[proxy]: outbound packet connection to 192.0.2.1:3478");
            if (route.Finish() != "прокси") throw new Exception("Proxy flow not identified");
            route.Begin(ep, false);
            route.Observe("INFO[0011] [188 0ms] inbound/tun[discord-tun]: inbound connection from " + ep);
            route.Observe("INFO[0011] [188 1ms] outbound/direct[direct]: outbound connection to 192.0.2.1:8443");
            if (route.Finish() != "напрямую") throw new Exception("Direct flow not identified");
            if (route.Finish() != "маршрут не подтверждён") throw new Exception("Stale proxy confirmation");
            Console.WriteLine("Flow attribution OK");
            // Direct baseline with no TUN. Neither result may be attributed to a proxy.
            Console.WriteLine(VoiceCheck.Run(route, IPAddress.Any));
        }
    }
}
