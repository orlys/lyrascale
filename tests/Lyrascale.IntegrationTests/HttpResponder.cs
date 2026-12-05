namespace Lyrascale.IntegrationTests;

using System.Globalization;
using System.Text;

/// <summary>Responds to one HTTP request on the tailnet</summary>
internal static class HttpResponder
{
    /// <summary>Responds with fixed content and returns the received request line and headers</summary>
    public static async Task<string> RespondOnceAsync(
        TailscaleListener listener,
        string body,
        CancellationToken cancellationToken)
    {
        await using var connection = await listener.AcceptAsync(cancellationToken);
        return await RespondAsync(connection, body, cancellationToken);
    }

    /// <summary>
    /// Responds with fixed content on the specified stream and returns the received request line and headers
    /// </summary>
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
                throw new EndOfStreamException("The client closed the connection before sending the complete request headers");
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