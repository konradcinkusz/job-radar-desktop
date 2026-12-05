using System.Net;
using System.Net.Sockets;

namespace Kariera.Shell.Logic;

/// <summary>Picks a free TCP port on 127.0.0.1 (bind to port 0, read the number, release).</summary>
public static class LoopbackPort
{
    public static int FindFree()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        try { return ((IPEndPoint)l.LocalEndpoint).Port; }
        finally { l.Stop(); }
    }
}
