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
        // 自簽憑證的鏈驗證必然失敗：只接受位元組完全相同的那一張（葉憑證釘選），範圍只有這個
        // 處理常式。憑證是測試自己產生的，放行不會影響其他連線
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
        // 系統或環境變數設定的 proxy 在本機網路上，不在 tailnet 上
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
        // 刻意用 BCL 的 ECDsa 與 CertificateRequest：憑證要交給 SslStream，TLS 交握本來就由作業系統
        // 執行。演算法被政策停用時，改用 BouncyCastle 產生憑證一樣會交握失敗，只是多一個套件
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=lyrascale", key, HashAlgorithmName.SHA256);
        // TLS 用真實時鐘檢查有效期，不能換成假的時間
        var now = TimeProvider.System.GetUtcNow();
        using var certificate = request.CreateSelfSigned(now.AddMinutes(-5), now.AddHours(1));
        // Windows 的 TLS 不能直接用記憶體裡的私鑰，匯出再載入後才能用；
        // 在服務之類的工作階段裡寫不了使用者金鑰庫，所以用機器金鑰庫，Dispose 時會刪除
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