namespace Lyrascale.IntegrationTests;

using System.Net;
using System.Net.Sockets;

/// <summary>First and Second each bind a UDP socket</summary>
internal sealed class UdpPair : IDisposable
{
    private UdpPair(TailscaleUdpSocket first, TailscaleUdpSocket second)
    {
        First = first;
        Second = second;
    }

    public TailscaleUdpSocket First { get; }

    public TailscaleUdpSocket Second { get; }

    public static async Task<UdpPair> CreateAsync(
        TailnetFixture fixture,
        int port,
        AddressFamily family,
        CancellationToken cancellationToken)
    {
        // UDP does not retransmit; connect once over TCP first to make sure both sides know each other and the
        // path is established
        await using (await ConnectedPair.CreateAsync(fixture, port, cancellationToken))
        {
        }
        var first = fixture.First.BindUdp(AddressOf(fixture.First, family), port);
        try
        {
            return new UdpPair(first, fixture.Second.BindUdp(AddressOf(fixture.Second, family), 0));
        }
        catch
        {
            first.Dispose();
            throw;
        }
    }

    public static IPAddress AddressOf(TailscaleServer server, AddressFamily family)
    {
        return server.GetIPAddresses().First(address => address.AddressFamily == family);
    }

    public void Dispose()
    {
        First.Dispose();
        Second.Dispose();
    }
}