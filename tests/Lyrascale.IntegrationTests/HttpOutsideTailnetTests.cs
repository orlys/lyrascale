namespace Lyrascale.IntegrationTests;

using System.Net;
using System.Net.Sockets;

/// <summary>
/// What handlers from <see cref="TailscaleServer.CreateHttpHandler"/> do with destinations outside the tailnet
/// </summary>
[Collection(TailnetCollection.Name)]
public sealed class HttpOutsideTailnetTests
{
    private const string INTERNET_TESTS_VARIABLE = "LYRASCALE_INTERNET_TESTS";

    private readonly TailnetFixture _fixture;

    public HttpOutsideTailnetTests(TailnetFixture fixture)
    {
        _fixture = fixture;
    }

    // The test control server sets no DNS configuration, so tsnet resolves localhost with the host's resolver
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("localhost")]
    public async Task CreateHttpHandler_WhenDestinationIsLoopback_ConnectsThroughHostNetwork(string host)
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var port = ((IPEndPoint)server.LocalEndpoint).Port;
        var serving = RespondOnLoopbackAsync(server, "from loopback", timeout.Token);
        using var http = new HttpClient(_fixture.Second.CreateHttpHandler());

        // Act
        var body = await http.GetStringAsync(new Uri($"http://{host}:{port}/"), timeout.Token);
        var client = await serving;

        // Assert
        Assert.Equal("from loopback", body);
        // The connection came from the host's network stack: a tailnet connection would come from a tailnet address
        Assert.True(IPAddress.IsLoopback(client.Address), $"The request came from {client}");
    }

    [Fact]
    public async Task CreateHttpHandler_WhenNameDoesNotResolve_ThrowsHttpRequestException()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var http = new HttpClient(_fixture.Second.CreateHttpHandler());
        // The .invalid top-level domain never resolves (RFC 6761)
        var uri = new Uri("http://lyrascale-test.invalid/");

        // Act
        var exception = await Record.ExceptionAsync(() => http.GetAsync(uri, timeout.Token));

        // Assert
        var request = Assert.IsType<HttpRequestException>(exception);
        var inner = Assert.IsType<TailscaleException>(request.InnerException);
        Assert.Equal(TailscaleErrorCode.Failed, inner.ErrorCode);
    }

    [EnvironmentFact(INTERNET_TESTS_VARIABLE)]
    public async Task CreateHttpHandler_WhenDestinationIsOnInternet_ConnectsDirectly()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var http = new HttpClient(_fixture.Second.CreateHttpHandler());

        // Act
        using var response = await http.GetAsync(new Uri("https://www.google.com/"), timeout.Token);

        // Assert
        Assert.True(response.IsSuccessStatusCode, $"Status {(int)response.StatusCode}");
    }

    /// <summary>Answers one HTTP request on the loopback listener and returns the client's address</summary>
    private static async Task<IPEndPoint> RespondOnLoopbackAsync(
        TcpListener server,
        string body,
        CancellationToken cancellationToken)
    {
        using var client = await server.AcceptTcpClientAsync(cancellationToken);
        var remote = (IPEndPoint)client.Client.RemoteEndPoint!;
        await using var stream = client.GetStream();
        await HttpResponder.RespondAsync(stream, body, cancellationToken);
        return remote;
    }
}