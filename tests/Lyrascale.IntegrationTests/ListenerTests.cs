namespace Lyrascale.IntegrationTests;

using System.Runtime.CompilerServices;

[Collection(TailnetCollection.Name)]
public sealed class ListenerTests
{
    private readonly TailnetFixture _fixture;

    public ListenerTests(TailnetFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task AcceptAsync_WhenCanceled_ThrowsOperationCanceledException()
    {
        // Arrange
        using var listener = _fixture.First.Listen(9021);
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));

        // Act
        var exception = await Record.ExceptionAsync(async delegate
        {
            await using var unexpected = await listener.AcceptAsync(cancel.Token);
        });

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(exception);
    }

    [Fact]
    public async Task AcceptAsync_AfterCanceledAccept_StillAcceptsNextConnection()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var listener = _fixture.First.Listen(9022);
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Record.ExceptionAsync(async delegate
        {
            await using var unexpected = await listener.AcceptAsync(cancel.Token);
        });

        // Act
        var accepting = listener.AcceptAsync(timeout.Token);
        await using var client = await _fixture.Second.ConnectAsync(
            host: _fixture.FirstAddress.ToString(),
            9022,
            timeout.Token);
        await using var accepted = await accepting;

        // Assert
        Assert.Equal(9022, accepted.LocalEndPoint?.Port);
    }

    [Fact]
    public async Task AcceptAsync_WhenListenerDisposed_ThrowsObjectDisposedException()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var listener = _fixture.First.Listen(9023);
        var accepting = listener.AcceptAsync(timeout.Token);

        // Act
        listener.Dispose();
        var exception = await Record.ExceptionAsync(async delegate
        {
            await using var unexpected = await accepting;
        });

        // Assert
        Assert.IsType<ObjectDisposedException>(exception);
    }

    [Fact]
    public void Listen_WhenServerNotReferenced_KeepsServerAlive()
    {
        // Arrange
        var (listener, server) = ListenOnUnreferencedServer();

        // Act
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var alive = server.TryGetTarget(out var target);
        listener.Dispose();
        target?.Dispose();

        // Assert
        Assert.True(alive, "The node was collected while the listener was still in use");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(65536)]
    public void Listen_WithInvalidPort_ThrowsArgumentOutOfRangeException(int port)
    {
        // Arrange
        var server = _fixture.First;

        // Act
        var exception = Record.Exception(delegate
        {
            using var unexpected = server.Listen(port);
        });

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(exception);
    }

    // A separate non-inlined method, so that no reference to the node stays on the test method's stack
    [MethodImpl(MethodImplOptions.NoInlining)]
    private (TailscaleListener Listener, WeakReference<TailscaleServer> Server) ListenOnUnreferencedServer()
    {
        var server = _fixture.CreateServer("unreferenced", new Uri("http://127.0.0.1:9"));
        return (server.Listen(9024), new WeakReference<TailscaleServer>(server));
    }
}