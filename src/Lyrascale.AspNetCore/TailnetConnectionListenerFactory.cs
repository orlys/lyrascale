namespace Lyrascale;

using Microsoft.AspNetCore.Connections;

using System.Net;

/// <summary>The Kestrel transport for <see cref="TailnetEndPoint"/>; other endpoints keep their own</summary>
internal sealed class TailnetConnectionListenerFactory :
    IConnectionListenerFactory,
    IConnectionListenerFactorySelector
{
    public bool CanBind(EndPoint endpoint)
    {
        return endpoint is TailnetEndPoint;
    }

    public ValueTask<IConnectionListener> BindAsync(
        EndPoint endpoint,
        CancellationToken cancellationToken = default)
    {
        var tailnet = (TailnetEndPoint)endpoint;
        IConnectionListener listener = new TailnetConnectionListener(
            tailnet.Server.Listen(tailnet.Port),
            endpoint);
        return ValueTask.FromResult(listener);
    }
}