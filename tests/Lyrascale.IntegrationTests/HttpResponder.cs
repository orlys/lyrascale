namespace Lyrascale.IntegrationTests;

using System.Globalization;
using System.Text;

/// <summary>在 tailnet 上回應一個 HTTP 請求</summary>
internal static class HttpResponder
{
    /// <summary>回應固定內容，並回傳收到的 request line 與標頭</summary>
    public static async Task<string> RespondOnceAsync(
        TailscaleListener listener,
        string body,
        CancellationToken cancellationToken)
    {
        await using var connection = await listener.AcceptAsync(cancellationToken);
        return await RespondAsync(connection, body, cancellationToken);
    }

    /// <summary>在指定的資料流上回應固定內容，並回傳收到的 request line 與標頭</summary>
    public static async Task<string> RespondAsync(
        Stream connection,
        string body,
        CancellationToken cancellationToken)
    {
        var request = new StringBuilder();
        var buffer = new byte[1024];
        while (!request.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
        {
            var read = await connection.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                throw new EndOfStreamException("用戶端在送完 request header 前關閉連線");
            }
            request.Append(Encoding.ASCII.GetString(buffer, 0, read));
        }
        var response = Encoding.ASCII.GetBytes(string.Create(
            provider: CultureInfo.InvariantCulture,
            handler: $"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}"));
        await connection.WriteAsync(response, cancellationToken);
        return request.ToString();
    }
}