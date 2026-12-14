namespace Lyrascale;

using Microsoft.AspNetCore.Connections;

using System.Net;

internal sealed class TailnetConnectionListener : IConnectionListener
{
    private readonly TailscaleListener _listener;

    public TailnetConnectionListener(TailscaleListener listener, EndPoint endPoint)
    {
        _listener = listener;
        EndPoint = endPoint;
    }

    public EndPoint EndPoint { get; }

    public async ValueTask<ConnectionContext?> AcceptAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var connection = await _listener.AcceptAsync(cancellationToken).ConfigureAwait(false);
            return new TailnetConnectionContext(connection);
        }
        catch (ObjectDisposedException)
        {
            // UnbindAsync disposed the listener; null tells Kestrel that no more connections will arrive
            return null;
        }
    }

    public ValueTask UnbindAsync(CancellationToken cancellationToken = default)
    {
        _listener.Dispose();
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        _listener.Dispose();
        return ValueTask.CompletedTask;
    }
}