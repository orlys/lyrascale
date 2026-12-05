namespace Lyrascale.IntegrationTests;

using System.Diagnostics;
using System.Globalization;
using System.Reflection.PortableExecutable;

/// <summary>Tests that run inside an executable built with the default settings</summary>
/// <remarks>testhost has its own manifest, so it cannot exercise the behavior of an ordinary executable</remarks>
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
        // Logs are not uploaded by default, so there should not even be an attempt
        Assert.DoesNotContain(proxy.RequestLines, static line =>
        {
            return line.Contains("log.tailscale.com", StringComparison.Ordinal);
        });
    }

    // .NET turns on CET (hardware stack protection) for `.exe` files by default, and Go does not support it:
    // with CET on, each start has about a 3% chance of crashing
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

    // Linux: the Go runtime changes .NET's signal handling. Handlers registered before the native library loads
    // must not keep the SA_ONSTACK that Go adds; the process must not crash when a signal arrives while a thread
    // runs Go code; and Go's own threads, as well as calls that enter Go before Go's init functions finish, must
    // block those signals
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
        // Deliberately does not set TS_NO_LOGS_NO_SUPPORT: the library does not upload logs by default, and
        // CreateHttpHandler_WithProxyEnvironment_ProxiesOnlyControl verifies that
        startInfo.Environment["HTTP_PROXY"] = proxy;
        startInfo.Environment["HTTPS_PROXY"] = proxy;
        using var process = Process.Start(startInfo) ??
            throw new InvalidOperationException("Cannot start the host process");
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
            // A process that has not exited by the timeout locks files in the output directory; Kill has no
            // effect once it has exited
            process.Kill();
        }
    }
}