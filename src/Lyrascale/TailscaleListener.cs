namespace Lyrascale;

using Lyrascale.Interop;

/// <summary>Listens for TCP connections on the tailnet</summary>
public sealed class TailscaleListener : IDisposable
{
    private readonly ListenerHandle _handle;
    // Also keeps the node from being collected while the listener is in use; otherwise its finalizer
    // would shut the node down
    private readonly TailscaleServer _server;
    private volatile bool _disposed;

    internal TailscaleListener(ListenerHandle handle, int port, TailscaleServer server)
    {
        _handle = handle;
        _server = server;
        Port = port;
    }

    /// <summary>The TCP port being listened on</summary>
    public int Port { get; }

    /// <summary>Waits for the next incoming connection</summary>
    /// <remarks>
    /// Canceling the wait does not drop connections: a connection that has already arrived is kept for the next call
    /// </remarks>
    /// <param name="cancellationToken">Cancels the wait</param>
    /// <exception cref="OperationCanceledException">The operation was canceled</exception>
    /// <exception cref="ObjectDisposedException">The listener has been disposed</exception>
    /// <exception cref="TailscaleException">The node has shut down or listening failed</exception>
    public async Task<TailscaleConnection> AcceptAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var operation = new NativeOperation(
            objectName: nameof(TailscaleListener),
            isDisposed: IsDisposed,
            cancellationToken);
        var connection = await operation
            .RunAsync(
                (nint state, out long id, out nint error) =>
                    NativeMethods.AcceptAsync(_handle, state, out id, out error))
            .ConfigureAwait(false);
        return new TailscaleConnection(connection, _server);
    }

    /// <summary>Stops listening</summary>
    /// <remarks>
    /// A pending <see cref="AcceptAsync"/> ends with <see cref="ObjectDisposedException"/>
    /// </remarks>
    public void Dispose()
    {
        _disposed = true;
        _handle.Dispose();
    }

    private bool IsDisposed()
    {
        return _disposed;
    }
}