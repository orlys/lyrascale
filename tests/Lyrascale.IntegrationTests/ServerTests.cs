namespace Lyrascale.IntegrationTests;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

[Collection(TailnetCollection.Name)]
public sealed class ServerTests
{
    // 沒有服務的本機連接埠：節點會一直等 control server，用來測試等待中的 Up
    private static readonly Uri s_unreachableControl = new("http://127.0.0.1:9");

    private readonly TailnetFixture _fixture;

    public ServerTests(TailnetFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public void GetIPAddresses_AfterUp_ContainsTailscaleIPv4Address()
    {
        // Arrange
        var server = _fixture.First;

        // Act
        var addresses = server.GetIPAddresses();

        // Assert
        Assert.Contains(addresses, IsTailscaleIPv4);
    }

    [Fact]
    public void GetIPAddresses_BeforeUp_ReturnsEmpty()
    {
        // Arrange
        using var server = _fixture.CreateServer("idle");

        // Act
        var addresses = server.GetIPAddresses();

        // Assert
        Assert.Empty(addresses);
    }

    [Fact]
    public async Task GetStateAsync_AfterUp_ReturnsRunning()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        // Act
        var state = await _fixture.First.GetStateAsync(timeout.Token);

        // Assert
        Assert.Equal(TailscaleNodeState.Running, state);
    }

    [Fact]
    public async Task GetStateAsync_BeforeStart_ReturnsNoStateWithoutStarting()
    {
        // Arrange
        await using var server = _fixture.CreateServer("not-started", s_unreachableControl);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        // Act
        var first = await server.GetStateAsync(timeout.Token);
        var second = await server.GetStateAsync(timeout.Token);

        // Assert
        Assert.Equal(TailscaleNodeState.NoState, first);
        Assert.Equal(TailscaleNodeState.NoState, second);
        Assert.Empty(server.GetIPAddresses());
    }

    [Fact]
    public async Task DisposeAsync_EphemeralWithoutStateDirectory_RemovesTemporaryDirectory()
    {
        // Arrange
        await using var server = new TailscaleServer(new TailscaleServerOptions
        {
            Hostname = "temporary-state",
            ControlUrl = _fixture.ControlUrl,
            Ephemeral = true,
        });
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await server.UpAsync(timeout.Token);
        var directory = TestControl.ServerDirectory("temporary-state");
        var existedWhileRunning = Directory.Exists(directory);

        // Act
        await server.DisposeAsync();

        // Assert
        Assert.True(existedWhileRunning);
        Assert.StartsWith("lyrascale-", Path.GetFileName(directory), StringComparison.Ordinal);
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public async Task GetStateAsync_WhenCanceled_ThrowsOperationCanceledException()
    {
        // Arrange
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        // Act
        var exception = await Record.ExceptionAsync(async delegate
        {
            await _fixture.First.GetStateAsync(canceled.Token);
        });

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(exception);
    }

    // 套件版本是 tailscale 的版本加第四碼，第四碼由 PackageVersionTests 檢查
    [Fact]
    public void TailscaleVersion_OfNativeLibrary_MatchesAssemblyVersion()
    {
        // Arrange
        var assemblyVersion = typeof(TailscaleServer).Assembly.GetName().Version;
        Assert.NotNull(assemblyVersion);

        // Act
        var nativeVersion = TestControl.TailscaleVersion();

        // Assert
        var tailscaleVersion = nativeVersion.Split("-", StringSplitOptions.None)[0];
        Assert.Equal(tailscaleVersion, assemblyVersion.ToString(3));
    }

    [Fact]
    public async Task UpAsync_WhenCanceled_ThrowsOperationCanceledException()
    {
        // Arrange
        await using var server = _fixture.CreateServer("canceled", s_unreachableControl);
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

        // Act
        var exception = await Record.ExceptionAsync(async delegate
        {
            await server.UpAsync(cancel.Token);
        });

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(exception);
    }

    [Fact]
    public async Task Dispose_WhileUpPending_FailsUpWithObjectDisposedException()
    {
        // Arrange
        var server = _fixture.CreateServer("abandoned", s_unreachableControl);
        var up = server.UpAsync();
        await Task.Delay(TimeSpan.FromMilliseconds(500));
        var stopwatch = Stopwatch.StartNew();

        // Act
        server.Dispose();
        stopwatch.Stop();
        var exception = await Record.ExceptionAsync(async delegate
        {
            await up;
        });

        // Assert
        Assert.IsType<ObjectDisposedException>(exception);
        Assert.True(
            condition: stopwatch.Elapsed < TimeSpan.FromSeconds(15),
            userMessage: $"Dispose 花了 {stopwatch.Elapsed}");
    }

    [Fact]
    public async Task DisposeAsync_AfterUp_DoesNotBlockCaller()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var server = _fixture.CreateServer("async-disposed");
        await server.UpAsync(timeout.Token);

        // Act
        var disposing = server.DisposeAsync();
        // 關閉上線的節點要登出並停掉網路堆疊，不可能在 DisposeAsync 回傳前就完成
        var blocked = disposing.IsCompleted;
        await disposing.AsTask().WaitAsync(timeout.Token);

        // Assert
        Assert.False(blocked, "DisposeAsync 等到關閉完成才返回");
    }

    [Fact]
    public async Task DisposeAsync_WhileUpPending_FailsUpWithObjectDisposedException()
    {
        // Arrange
        var server = _fixture.CreateServer("async-abandoned", s_unreachableControl);
        var up = server.UpAsync();
        await Task.Delay(TimeSpan.FromMilliseconds(500));

        // Act
        await server.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(15));
        var exception = await Record.ExceptionAsync(async delegate
        {
            await up;
        });

        // Assert
        Assert.IsType<ObjectDisposedException>(exception);
    }

    [Fact]
    public async Task DisposeAsync_WhenCalledAgain_ReturnsAndMembersThrowObjectDisposedException()
    {
        // Arrange
        var server = _fixture.CreateServer("async-disposed-twice");
        await server.DisposeAsync();

        // Act
        await server.DisposeAsync();
        server.Dispose();
        var exception = Record.Exception(delegate
        {
            server.GetIPAddresses();
        });

        // Assert
        Assert.IsType<ObjectDisposedException>(exception);
    }

    [Fact]
    public async Task GetStateAsync_WhenServerDisposed_CompletesOrThrowsObjectDisposedException()
    {
        // Arrange
        var server = _fixture.CreateServer("disposed-state", s_unreachableControl);
        // 節點啟動後，GetStateAsync 才會詢問本機的後端，而不是直接回傳 NoState
        var up = server.UpAsync();
        // 單一呼叫可能在 Dispose 前就完成；一次送出很多個，才會有還在進行中的
        var pending = Enumerable
            .Range(0, 200)
            .Select(delegate (int _)
            {
                return server.GetStateAsync();
            })
            .ToArray();

        // Act
        server.Dispose();
        var upException = await Record.ExceptionAsync(async delegate
        {
            await up.WaitAsync(TimeSpan.FromSeconds(15));
        });
        var exceptions = await Task.WhenAll(pending.Select(async status =>
        {
            return await Record.ExceptionAsync(async delegate
            {
                await status.WaitAsync(TimeSpan.FromSeconds(15));
            });
        }));

        // Assert
        Assert.IsType<ObjectDisposedException>(upException);
        Assert.All(exceptions, static exception =>
        {
            Assert.True(exception is null or ObjectDisposedException, $"{exception}");
        });
        Assert.Contains(exceptions, static exception => exception is ObjectDisposedException);
    }

    [Fact]
    public async Task Members_AfterDispose_ThrowObjectDisposedException()
    {
        // Arrange
        var server = _fixture.CreateServer("disposed");
        server.Dispose();

        // Act
        var ips = Record.Exception(delegate
        {
            server.GetIPAddresses();
        });
        var up = await Record.ExceptionAsync(async delegate
        {
            await server.UpAsync();
        });
        var state = await Record.ExceptionAsync(async delegate
        {
            await server.GetStateAsync();
        });
        var whoIs = await Record.ExceptionAsync(async delegate
        {
            await server.WhoIsAsync(IPAddress.Loopback);
        });

        // Assert
        Assert.IsType<ObjectDisposedException>(ips);
        Assert.IsType<ObjectDisposedException>(up);
        Assert.IsType<ObjectDisposedException>(state);
        Assert.IsType<ObjectDisposedException>(whoIs);
    }

    [Fact]
    public async Task Log_WhenSet_ReceivesNativeMessages()
    {
        // Arrange
        var messages = new ConcurrentQueue<string>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await using var server = _fixture.CreateServer("logged", log: messages.Enqueue);

        // Act
        await server.UpAsync(timeout.Token);
        // 日誌在背景工作上投遞，UpAsync 完成時不一定已經送達
        while (messages.IsEmpty)
        {
            await Task.Delay(10, timeout.Token);
        }

        // Assert
        Assert.NotEmpty(messages);
    }

    [Fact]
    public async Task Log_WhenDelegateThrows_ServerStillComesUp()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await using var server = _fixture.CreateServer("throwing-log", log: delegate
        {
            throw new InvalidOperationException("log delegate failure");
        });

        // Act
        await server.UpAsync(timeout.Token);

        // Assert
        Assert.NotEmpty(server.GetIPAddresses());
    }

    [Fact]
    public async Task Log_WhenDelegateCallsSameServer_UpCompletes()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var holder = new TailscaleServer?[1];
        await using var server = holder[0] = _fixture.CreateServer("reentrant-log", log: delegate
        {
            holder[0]?.GetIPAddresses();
        });

        // Act
        var up = Task.Run(async delegate
        {
            await server.UpAsync(timeout.Token);
        });
        var exception = await Record.ExceptionAsync(async delegate
        {
            await up.WaitAsync(TimeSpan.FromSeconds(30), timeout.Token);
        });

        // Assert
        Assert.Null(exception);
    }

    [Fact]
    public async Task Dispose_WhenLogDelegateBlocks_Returns()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var gate = new ManualResetEventSlim();
        var blocking = default(bool);
        var server = _fixture.CreateServer("blocking-log", log: delegate
        {
            if (Volatile.Read(ref blocking))
            {
                gate.Wait();
            }
        });
        await server.UpAsync(timeout.Token);
        Volatile.Write(ref blocking, true);

        // Act
        var disposing = Task.Run(server.Dispose);
        var exception = await Record.ExceptionAsync(async delegate
        {
            await disposing.WaitAsync(TimeSpan.FromSeconds(30), timeout.Token);
        });
        gate.Set();
        await disposing;

        // Assert
        Assert.Null(exception);
    }

    private static bool IsTailscaleIPv4(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return (address.AddressFamily == AddressFamily.InterNetwork) &&
            (bytes[0] == 100) &&
            ((bytes[1] & 0xC0) == 64);
    }
}