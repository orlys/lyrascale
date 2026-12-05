namespace Lyrascale.IntegrationTests;

using System.Diagnostics;
using System.Globalization;
using System.Reflection.PortableExecutable;

/// <summary>在預設設定的執行檔裡執行的測試</summary>
/// <remarks>testhost 自帶資訊清單，測不到一般執行檔的行為</remarks>
[Collection(TailnetCollection.Name)]
public sealed class HostProcessTests
{
    private static readonly string s_hostPath = Path.Combine(
        path1: AppContext.BaseDirectory,
        path2: "Lyrascale.IntegrationTests.Host" + (OperatingSystem.IsWindows() ? ".exe" : ""));

    private readonly TailnetFixture _fixture;

    public HostProcessTests(TailnetFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task CreateHttpHandler_InDefaultExecutable_ReturnsBodyFromTailnetPeer()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        using var listener = _fixture.First.Listen(9041);
        var serving = HttpResponder.RespondOnceAsync(listener, "hello host", timeout.Token);

        // Act
        var output = await RunHostAsync(
            name: "host",
            control: _fixture.ControlUrl,
            port: 9041,
            proxy: "",
            cancellationToken: timeout.Token);
        await serving;

        // Assert
        Assert.Equal("hello host", output);
    }

    [Fact]
    public async Task CreateHttpHandler_WithProxyEnvironment_ProxiesOnlyControl()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        using var listener = _fixture.First.Listen(9042);
        var serving = HttpResponder.RespondOnceAsync(listener, "hello proxied host", timeout.Token);
        using var proxy = new ControlProxy(_fixture.ControlUrl);

        // Act
        var output = await RunHostAsync(
            name: "proxied-host",
            control: proxy.ControlUrl,
            port: 9042,
            proxy: proxy.Address,
            cancellationToken: timeout.Token);
        await serving;

        // Assert
        Assert.Equal("hello proxied host", output);
        Assert.Contains(proxy.RequestLines, line =>
        {
            return line.Contains(proxy.ControlUrl.Host, StringComparison.Ordinal);
        });
        Assert.DoesNotContain(proxy.RequestLines, line =>
        {
            return line.Contains(_fixture.FirstAddress.ToString(), StringComparison.Ordinal);
        });
        // 預設不上傳日誌，連嘗試都不該有
        Assert.DoesNotContain(proxy.RequestLines, static line =>
        {
            return line.Contains("log.tailscale.com", StringComparison.Ordinal);
        });
    }

    // .NET 預設替 `.exe` 開啟 CET（硬體堆疊保護），Go 不支援：開著時每次啟動約有 3% 機率崩潰
    [PlatformFact("Windows")]
    public void Executable_WithPackageDefaults_HasCetDisabled()
    {
        // Arrange
        const DebugDirectoryEntryType EXTENDED_DLL_CHARACTERISTICS = (DebugDirectoryEntryType)20;
        const int CET_COMPAT = 1;
        var image = File.ReadAllBytes(s_hostPath);
        using var reader = new PEReader(new MemoryStream(image));

        // Act
        var characteristics = reader
            .ReadDebugDirectory()
            .Where(static entry => entry.Type == EXTENDED_DLL_CHARACTERISTICS)
            .Select(entry => BitConverter.ToInt32(image, entry.DataPointer));

        // Assert
        Assert.All(characteristics, static value =>
        {
            Assert.Equal(0, value & CET_COMPAT);
        });
    }

    // Linux：Go 執行階段改動過 .NET 的訊號處理。載入原生檔前註冊的處理常式不能留著 Go 加的
    // SA_ONSTACK；訊號在執行緒跑 Go 程式碼時到達，處理序不能崩潰；Go 自己的執行緒、以及在 Go 的
    // init 函式跑完前就進入 Go 的呼叫都要擋著它們
    [PlatformFact("Linux")]
    public async Task Signals_AroundNativeCalls_AreHandled()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));

        // Act
        var output = await RunHostAsync(
            arguments: [
                "signals",
                Path.Combine(_fixture.Root, "signals")
            ],
            proxy: "",
            cancellationToken: timeout.Token);

        // Assert
        Assert.All(output.Split(" ", StringSplitOptions.None), static count =>
        {
            Assert.True(int.Parse(count, CultureInfo.InvariantCulture) > 0);
        });
    }

    private Task<string> RunHostAsync(
        string name,
        Uri control,
        int port,
        string proxy,
        CancellationToken cancellationToken)
    {
        var url = string.Create(
            provider: CultureInfo.InvariantCulture,
            handler: $"http://{_fixture.FirstAddress}:{port}/");
        return RunHostAsync(
            arguments: [
                Path.Combine(_fixture.Root, name),
                control.ToString(),
                url
            ],
            proxy,
            cancellationToken);
    }

    private static async Task<string> RunHostAsync(
        string[] arguments,
        string proxy,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(s_hostPath, arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        // 刻意不設 TS_NO_LOGS_NO_SUPPORT：程式庫預設就不上傳日誌，
        // CreateHttpHandler_WithProxyEnvironment_ProxiesOnlyControl 驗證這一點
        startInfo.Environment["HTTP_PROXY"] = proxy;
        startInfo.Environment["HTTPS_PROXY"] = proxy;
        using var process = Process.Start(startInfo) ??
            throw new InvalidOperationException("無法啟動 host 處理序");
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var error = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            Assert.True(process.ExitCode == 0, $"exit code {process.ExitCode}\n{await error}");
            return await output;
        }
        finally
        {
            // 逾時沒結束的處理序會鎖住輸出目錄的檔案；已結束時 Kill 沒有作用
            process.Kill();
        }
    }
}