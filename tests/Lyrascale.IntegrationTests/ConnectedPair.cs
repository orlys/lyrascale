namespace Lyrascale.IntegrationTests;

/// <summary>A pair of connections in which First listens and Second connects</summary>
internal sealed class ConnectedPair : IAsyncDisposable
{
    private ConnectedPair(TailscaleListener listener, TailscaleConnection client, TailscaleConnection server)
    {
        Listener = listener;
        Client = client;
        Server = server;
    }

    public TailscaleListener Listener { get; }

    public TailscaleConnection Client { get; }

    public TailscaleConnection Server { get; }

    public static async Task<ConnectedPair> CreateAsync(
        TailnetFixture fixture,
        int port,
        CancellationToken cancellationToken)
    {
        var listener = fixture.First.Listen(port);
        try
        {
            var accepting = listener.AcceptAsync(cancellationToken);
            var client = await fixture.Second.ConnectAsync(
                host: fixture.FirstAddress.ToString(),
                port,
                cancellationToken);
            var server = await accepting;
            return new ConnectedPair(listener, client, server);
        }
        catch
        {
            listener.Dispose();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        await Server.DisposeAsync();
        Listener.Dispose();
    }
}