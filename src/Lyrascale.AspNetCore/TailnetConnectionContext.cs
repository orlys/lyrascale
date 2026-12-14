namespace Lyrascale;

using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Http.Features;

using System.Globalization;
using System.IO.Pipelines;

/// <summary>A tailnet connection as Kestrel sees it</summary>
/// <remarks>
/// Like Kestrel's sockets transport, it keeps reading while the application does not, so
/// <c>ConnectionClosed</c>, and <c>HttpContext.RequestAborted</c> with it, fires as soon as the
/// peer goes away
/// </remarks>
internal sealed class TailnetConnectionContext : ConnectionContext
{
    private readonly TailscaleConnection _connection;
    private readonly Pipe _input = new();
    private readonly Pipe _output = new();
    private readonly CancellationTokenSource _closed = new();
    private readonly Task _receiving;
    private readonly Task _sending;

    public TailnetConnectionContext(TailscaleConnection connection)
    {
        _connection = connection;
        Transport = new DuplexPipe(_input.Reader, _output.Writer);
        // Kestrel copies these into HttpContext.Connection: RemoteIpAddress is the peer's tailnet address
        LocalEndPoint = connection.LocalEndPoint;
        RemoteEndPoint = connection.RemoteEndPoint;
        ConnectionClosed = _closed.Token;
        _receiving = ReceiveAsync();
        _sending = SendAsync();
    }

    public override string ConnectionId { get; set; } =
        Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);

    public override IFeatureCollection Features { get; } = new FeatureCollection();

    public override IDictionary<object, object?> Items { get; set; } = new Dictionary<object, object?>();

    public override IDuplexPipe Transport { get; set; }

    public override void Abort(ConnectionAbortedException abortReason)
    {
        // Ends the pending read and write; ReceiveAsync then fires ConnectionClosed
        _connection.Dispose();
    }

    public override async ValueTask DisposeAsync()
    {
        // Send what Kestrel has written, then close the connection, which ends the pending read
        await _output.Writer.CompleteAsync().ConfigureAwait(false);
        await _sending.ConfigureAwait(false);
        await _input.Reader.CompleteAsync().ConfigureAwait(false);
        await _connection.DisposeAsync().ConfigureAwait(false);
        await _receiving.ConfigureAwait(false);
        _closed.Dispose();
    }

    private async Task ReceiveAsync()
    {
        Exception? error = null;
        try
        {
            await _connection.CopyToAsync(_input.Writer).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            // Abort or DisposeAsync closed the connection
            error = new ConnectionAbortedException();
        }
        catch (Exception exception)
        {
            // Kestrel gets the error from its next read
            error = exception;
        }
        await _input.Writer.CompleteAsync(error).ConfigureAwait(false);
        _closed.Cancel();
    }

    private async Task SendAsync()
    {
        try
        {
            await _output.Reader.CopyToAsync(_connection).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            // The peer or Abort closed the connection; completing the reader makes Kestrel's flushes
            // report completion instead of waiting
        }
        await _output.Reader.CompleteAsync().ConfigureAwait(false);
    }

    private sealed record DuplexPipe(PipeReader Input, PipeWriter Output) : IDuplexPipe;
}