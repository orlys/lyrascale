namespace Lyrascale.IntegrationTests;

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

/// <summary>本機的 HTTP proxy，只轉送到 control server</summary>
/// <remarks>其他目標的要求一律斷線</remarks>
internal sealed class ControlProxy : IDisposable
{
    // 保留的網域，解析不到：只有經過這個 proxy 才連得上 control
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

    /// <summary>目前為止每條連線的第一行</summary>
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
                // proxy 已關閉，接聽程式跟著關閉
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
            // 讀完 request line 與標頭，記下第一行
            var downstream = client.GetStream();
            var header = await ReadHeaderAsync(downstream, cancellationToken);
            var requestLine = header.Split("\r\n", StringSplitOptions.None)[0];
            _requestLines.Enqueue(requestLine);
            if (!requestLine.Contains(CONTROL_HOST, StringComparison.Ordinal))
            {
                // 目標不是 control：直接斷線，不該經過 proxy 的要求會在用戶端失敗
                return;
            }
            // 連到真正的 control server
            using var upstreamClient = new TcpClient();
            await upstreamClient.ConnectAsync(_control.Host, _control.Port, cancellationToken);
            var upstream = upstreamClient.GetStream();
            // CONNECT 由 proxy 自己回應；一般的要求連同標頭轉給 control
            var handshake = requestLine.StartsWith("CONNECT ", StringComparison.Ordinal)
                ? downstream.WriteAsync("HTTP/1.1 200 OK\r\n\r\n"u8.ToArray(), cancellationToken)
                : upstream.WriteAsync(Encoding.Latin1.GetBytes(header), cancellationToken);
            await handshake;
            // 雙向轉送，任一方向結束就關閉兩端
            await Task.WhenAny(
                downstream.CopyToAsync(upstream, cancellationToken),
                upstream.CopyToAsync(downstream, cancellationToken));
        }
        catch (Exception exception) when (exception is IOException or SocketException)
        {
            // 任一端斷線就結束這條連線
        }
        catch (OperationCanceledException)
        {
            // proxy 已關閉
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