namespace Lyrascale.IntegrationTests;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

using System.Globalization;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;

[Collection(TailnetCollection.Name)]
public sealed class AspNetCoreTests
{
    private readonly TailnetFixture _fixture;

    public AspNetCoreTests(TailnetFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task UseTailnet_Get_ServesPeerAndSeesItsIdentity()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var app = CreateApp(9051);
        app.MapGet("/", async (HttpContext context, TailscaleServer server) =>
        {
            var address = context.Connection.RemoteIpAddress!;
            var identity = await server.WhoIsAsync(address, context.RequestAborted);
            return identity?.NodeName;
        });
        await app.StartAsync(timeout.Token);
        using var http = new HttpClient(_fixture.Second.CreateHttpHandler());

        // Act
        var nodeName = await http.GetStringAsync(Url("http", 9051), timeout.Token);
        // The client keeps the connection open for reuse, so stopping has to close it
        await app.StopAsync(timeout.Token);

        // Assert
        Assert.Equal("second", nodeName.Split(".", StringSplitOptions.None)[0]);
    }

    [Fact]
    public async Task UseTailnet_PostLargeBody_EchoesBody()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var app = CreateApp(9052);
        app.MapPost("/", async (HttpRequest request) =>
        {
            using var body = new MemoryStream();
            await request.Body.CopyToAsync(body, request.HttpContext.RequestAborted);
            return Results.Bytes(body.ToArray());
        });
        await app.StartAsync(timeout.Token);
        using var http = new HttpClient(_fixture.Second.CreateHttpHandler());
        var sent = RandomNumberGenerator.GetBytes(1024 * 1024);

        // Act
        using var response = await http.PostAsync(Url("http", 9052), new ByteArrayContent(sent), timeout.Token);
        var received = await response.Content.ReadAsByteArrayAsync(timeout.Token);
        await app.StopAsync(timeout.Token);

        // Assert
        Assert.Equal(sent, received);
    }

    [Fact]
    public async Task UseTailnet_PeerDisconnects_AbortsRequest()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var aborted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var app = CreateApp(9053);
        app.MapGet("/", async (HttpContext context) =>
        {
            started.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, context.RequestAborted);
            }
            catch (OperationCanceledException)
            {
                aborted.TrySetResult();
            }
        });
        await app.StartAsync(timeout.Token);
        var connection = await _fixture.Second.ConnectAsync(
            _fixture.FirstAddress.ToString(),
            9053,
            timeout.Token);
        await connection.WriteAsync("GET / HTTP/1.1\r\nHost: first\r\n\r\n"u8.ToArray(), timeout.Token);
        await started.Task.WaitAsync(timeout.Token);

        // Act
        await connection.DisposeAsync();

        // Assert: the application is not reading, so only the transport's own reading notices
        await aborted.Task.WaitAsync(timeout.Token);
        await app.StopAsync(timeout.Token);
    }

    [Fact]
    public async Task UseTailnet_WebSocket_EchoesMessageAndCloses()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var app = CreateApp(9054);
        app.UseWebSockets();
        app.Map("/", async (HttpContext context) =>
        {
            using var socket = await context.WebSockets.AcceptWebSocketAsync();
            var buffer = new byte[1024];
            while (true)
            {
                var result = await socket.ReceiveAsync(buffer.AsMemory(), context.RequestAborted);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await socket.CloseOutputAsync(
                        WebSocketCloseStatus.NormalClosure,
                        statusDescription: null,
                        context.RequestAborted);
                    return;
                }
                await socket.SendAsync(
                    buffer.AsMemory(0, result.Count),
                    result.MessageType,
                    result.EndOfMessage,
                    context.RequestAborted);
            }
        });
        await app.StartAsync(timeout.Token);
        using var invoker = new HttpMessageInvoker(_fixture.Second.CreateHttpHandler());
        using var client = new ClientWebSocket();
        await client.ConnectAsync(Url("ws", 9054), invoker, timeout.Token);
        var received = new byte[1024];

        // Act
        await client.SendAsync(
            "hello over tailnet"u8.ToArray(),
            WebSocketMessageType.Text,
            endOfMessage: true,
            timeout.Token);
        var result = await client.ReceiveAsync(received.AsMemory(), timeout.Token);
        await client.CloseAsync(WebSocketCloseStatus.NormalClosure, statusDescription: null, timeout.Token);
        await app.StopAsync(timeout.Token);

        // Assert
        Assert.Equal("hello over tailnet", Encoding.UTF8.GetString(received, 0, result.Count));
        Assert.Equal(WebSocketState.Closed, client.State);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65536)]
    public void UseTailnet_PortOutOfRange_ThrowsArgumentOutOfRangeException(int port)
    {
        // Arrange
        var builder = WebApplication.CreateSlimBuilder();

        // Act
        var exception = Record.Exception(() => builder.WebHost.UseTailnet(_fixture.First, port));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(exception);
    }

    private WebApplication CreateApp(int port)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTailnet(_fixture.First, port);
        return builder.Build();
    }

    private Uri Url(string scheme, int port)
    {
        return new Uri(string.Create(CultureInfo.InvariantCulture, $"{scheme}://{_fixture.FirstAddress}:{port}/"));
    }
}