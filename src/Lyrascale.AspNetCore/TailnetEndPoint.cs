namespace Lyrascale;

using System.Globalization;
using System.Net;

/// <summary>A TCP port on a node's tailnet addresses</summary>
internal sealed class TailnetEndPoint : EndPoint
{
    public TailnetEndPoint(TailscaleServer server, int port)
    {
        Server = server;
        Port = port;
    }

    public TailscaleServer Server { get; }

    public int Port { get; }

    // Kestrel shows the endpoint as http://tailnet:<port>
    public override string ToString()
    {
        return string.Create(CultureInfo.InvariantCulture, $"tailnet:{Port}");
    }
}