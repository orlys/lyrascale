namespace Lyrascale.IntegrationTests;

using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

[Collection(TailnetCollection.Name)]
public sealed class HttpTests
{
    private readonly TailnetFixture _fixture;

    public HttpTests(TailnetFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task CreateHttpHandler_GetString_ReturnsBodyFromTailnetPeer()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var listener = _fixture.First.Listen(9031);
        var serving = HttpResponder.RespondOnceAsync(listener, "hello over tailnet", timeout.Token);
        using var http = new HttpClient(_fixture.Second.CreateHttpHandler());
        var uri = new Uri($"http://{_fixture.FirstAddress}:9031/");

        // Act
        var body = await http.GetStringAsync(uri, timeout.Token);
        await serving;

        // Assert
        Assert.Equal("hello over tailnet", body);
    }

    [Fact]
    public async Task CreateHttpHandler_GetStringOverHttps_ReturnsBodyFromTailnetPeer()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var certificate = CreateCertificate();
        using var listener = _fixture.First.Listen(9034);
        var serving = RespondOverTlsAsync(listener, certificate, "hello over tls", timeout.Token);
        using var handler = _fixture.Second.CreateHttpHandler();
        // Chain validation of a self-signed certificate always fails: accept only the byte-for-byte identical
        // certificate (leaf pinning), and only in this handler. The test generates the certificate itself, so
        // accepting it does not affect other connections
        handler.SslOptions.RemoteCertificateValidationCallback = (_, remote, _, _) =>
        {
            return (remote is not null) &&
                remote.GetRawCertData().AsSpan().SequenceEqual(certificate.RawData);
        };
        using var http = new HttpClient(handler);
        var uri = new Uri($"https://{_fixture.FirstAddress}:9034/");

        // Act
        var body = await http.GetStringAsync(uri, timeout.Token);
        await serving;

        // Assert
        Assert.Equal("hello over tls", body);
    }

    [Fact]
    public async Task CreateHttpHandler_WhenDefaultProxySet_ConnectsDirectly()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var listener = _fixture.First.Listen(9032);
        var serving = HttpResponder.RespondOnceAsync(listener, "direct", timeout.Token);
        using var http = new HttpClient(_fixture.Second.CreateHttpHandler());
        var uri = new Uri($"http://{_fixture.FirstAddress}:9032/");
        var originalProxy = HttpClient.DefaultProxy;
        // A proxy configured by the system or environment variables is on the local network, not on the tailnet
        HttpClient.DefaultProxy = new WebProxy("http://127.0.0.1:9");

        // Act
        var body = default(string);
        try
        {
            body = await http.GetStringAsync(uri, timeout.Token);
            await serving;
        }
        finally
        {
            HttpClient.DefaultProxy = originalProxy;
        }

        // Assert
        Assert.Equal("direct", body);
    }

    [Fact]
    public async Task CreateHttpHandler_WithProxyOnTailnet_SendsRequestThroughProxy()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var proxyListener = _fixture.First.Listen(9033);
        var serving = HttpResponder.RespondOnceAsync(proxyListener, "from proxy", timeout.Token);
        using var handler = _fixture.Second.CreateHttpHandler();
        handler.Proxy = new WebProxy($"http://{_fixture.FirstAddress}:9033");
        handler.UseProxy = true;
        using var http = new HttpClient(handler);

        // Act
        var body = await http.GetStringAsync(new Uri("http://service.example/path"), timeout.Token);
        var request = await serving;

        // Assert
        Assert.Equal("from proxy", body);
        Assert.StartsWith("GET http://service.example/path ", request, StringComparison.Ordinal);
    }

    [Fact]
    public void CreateHttpHandler_AfterDispose_ThrowsObjectDisposedException()
    {
        // Arrange
        var server = _fixture.CreateServer("disposed-http");
        server.Dispose();

        // Act
        var exception = Record.Exception(delegate
        {
            using var handler = server.CreateHttpHandler();
        });

        // Assert
        Assert.IsType<ObjectDisposedException>(exception);
    }

    private static X509Certificate2 CreateCertificate()
    {
        // Deliberately uses the BCL's ECDsa and CertificateRequest: the certificate goes to SslStream, and the
        // operating system performs the TLS handshake anyway. If policy disables the algorithm, a certificate
        // generated with BouncyCastle fails the handshake just the same, with one more package
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=lyrascale", key, HashAlgorithmName.SHA256);
        // TLS checks the validity period against the real clock, so a fake time cannot be used
        var now = TimeProvider.System.GetUtcNow();
        using var certificate = request.CreateSelfSigned(now.AddMinutes(-5), now.AddHours(1));
        // TLS on Windows cannot use an in-memory private key directly, only after exporting and reloading it;
        // sessions such as services cannot write to the user key store, so use the machine key store, and the key
        // is deleted on Dispose
        return X509CertificateLoader.LoadPkcs12(
            data: certificate.Export(X509ContentType.Pkcs12),
            password: null,
            keyStorageFlags: X509KeyStorageFlags.MachineKeySet);
    }

    private static async Task RespondOverTlsAsync(
        TailscaleListener listener,
        X509Certificate2 certificate,
        string body,
        CancellationToken cancellationToken)
    {
        await using var connection = await listener.AcceptAsync(cancellationToken);
        await using var tls = new SslStream(connection);
        var options = new SslServerAuthenticationOptions { ServerCertificate = certificate };
        await tls.AuthenticateAsServerAsync(options, cancellationToken);
        await HttpResponder.RespondAsync(tls, body, cancellationToken);
    }
}