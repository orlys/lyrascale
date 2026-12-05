namespace Lyrascale.IntegrationTests;

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

/// <summary>A local HTTP proxy that forwards only to the control server</summary>
/// <remarks>Requests for any other target are disconnected</remarks>
internal sealed class ControlProxy : IDisposable
{
    // A reserved domain that never resolves: control is reachable only through this proxy
    private const string CONTROL_HOST = "control.invalid";

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly ConcurrentQueue<string> _requestLines = new();
    private readonly CancellationTokenSource _stopping = new();
    private readonly Uri _control;

    public ControlProxy(Uri control)
    {
        _control = control;
        _listener.Start();
        _ = RunAsync(_stopping.Token);
    }

    public string Address
    {
        get
        {
            return $"http://{_listener.LocalEndpoint}";
        }
    }

    public Uri ControlUrl
    {
        get
        {
            return new UriBuilder(Uri.UriSchemeHttp, CONTROL_HOST, _control.Port).Uri;
        }
    }

    /// <summary>The first line of every connection so far</summary>
    public IReadOnlyCollection<string> RequestLines
    {
        get
        {
            return [.. _requestLines];
        }
    }

    public void Dispose()
    {
        _stopping.Cancel();
        _listener.Dispose();
        _stopping.Dispose();
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            var client = default(TcpClient);
            try
            {
                client = await _listener.AcceptTcpClientAsync(cancellationToken);
            }
            catch (Exception) when (cancellationToken.IsCancellationRequested)
            {
                // The proxy has been closed, and the listener was closed with it
                return;
            }
            _ = ForwardAsync(client, cancellationToken);
        }
    }

    private async Task ForwardAsync(TcpClient client, CancellationToken cancellationToken)
    {
        try
        {
            using var _ = client;
            // Read the request line and headers, and record the first line
            var downstream = client.GetStream();
            var header = await ReadHeaderAsync(downstream, cancellationToken);
            var requestLine = header.Split("\r\n", StringSplitOptions.None)[0];
            _requestLines.Enqueue(requestLine);
            if (!requestLine.Contains(CONTROL_HOST, StringComparison.Ordinal))
            {
                // The target is not control: disconnect, so a request that should not go through the proxy
                // fails on the client
                return;
            }
            // Connect to the real control server
            using var upstreamClient = new TcpClient();
            await upstreamClient.ConnectAsync(_control.Host, _control.Port, cancellationToken);
            var upstream = upstreamClient.GetStream();
            // The proxy answers CONNECT itself; other requests are forwarded to control along with their headers
            var handshake = requestLine.StartsWith("CONNECT ", StringComparison.Ordinal)
                ? downstream.WriteAsync("HTTP/1.1 200 OK\r\n\r\n"u8.ToArray(), cancellationToken)
                : upstream.WriteAsync(Encoding.Latin1.GetBytes(header), cancellationToken);
            await handshake;
            // Forward in both directions, and close both ends when either direction ends
            await Task.WhenAny(
                downstream.CopyToAsync(upstream, cancellationToken),
                upstream.CopyToAsync(downstream, cancellationToken));
        }
        catch (Exception exception) when (exception is IOException or SocketException)
        {
            // A disconnect at either end ends this connection
        }
        catch (OperationCanceledException)
        {
            // The proxy has been closed
        }
    }

    private static async Task<string> ReadHeaderAsync(
        NetworkStream stream,
        CancellationToken cancellationToken)
    {
        var header = new StringBuilder();
        var buffer = new byte[1];
        while (!header.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            await stream.ReadExactlyAsync(buffer, cancellationToken);
            header.Append((char)buffer[0]);
        }
        return header.ToString();
    }
}