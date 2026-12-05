namespace Lyrascale.IntegrationTests;

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

[Collection(TailnetCollection.Name)]
public sealed class ConnectionTests
{
    private readonly TailnetFixture _fixture;

    public ConnectionTests(TailnetFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task ConnectAsync_WithAsyncEcho_RoundTripsBytes()
    {
        // Arrange
        using var timeout = CreateTimeout();
        await using var pair = await ConnectedPair.CreateAsync(_fixture, 9001, timeout.Token);
        var message = Encoding.UTF8.GetBytes("hello tailnet");
        var received = new byte[message.Length];
        var echoed = new byte[message.Length];

        // Act
        await pair.Client.WriteAsync(message, timeout.Token);
        await pair.Server.ReadExactlyAsync(received, timeout.Token);
        await pair.Server.WriteAsync(received, timeout.Token);
        await pair.Client.ReadExactlyAsync(echoed, timeout.Token);

        // Assert
        Assert.Equal(message, echoed);
        Assert.Equal(_fixture.FirstAddress, pair.Client.RemoteEndPoint?.Address);
        Assert.Equal(9001, pair.Client.RemoteEndPoint?.Port);
    }

    [Fact]
    public async Task ConnectAsync_WithSyncEcho_RoundTripsBytes()
    {
        // Arrange
        using var timeout = CreateTimeout();
        await using var pair = await ConnectedPair.CreateAsync(_fixture, 9002, timeout.Token);
        var message = Encoding.UTF8.GetBytes("hello sync");
        var received = new byte[message.Length];
        var echoed = new byte[message.Length];

        // Act
        pair.Client.Write(message);
        pair.Server.ReadExactly(received);
        pair.Server.Write(received);
        pair.Client.ReadExactly(echoed);

        // Assert
        Assert.Equal(message, echoed);
    }

    [Fact]
    public async Task WriteAsync_With8MiBWhileReading_EchoesIntactData()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using var pair = await ConnectedPair.CreateAsync(_fixture, 9003, timeout.Token);
        var payload = new byte[8 * 1024 * 1024];
        new Random(1234).NextBytes(payload);
        var received = new byte[payload.Length];

        // Act
        var echoing = EchoAsync(pair.Server, payload.Length, timeout.Token);
        var writing = pair.Client.WriteAsync(payload, timeout.Token).AsTask();
        var reading = pair.Client.ReadExactlyAsync(received, timeout.Token).AsTask();
        await Task.WhenAll(echoing, writing, reading);

        // Assert
        Assert.True(payload.AsSpan().SequenceEqual(received), "The returned data differs from the data sent");
    }

    [Fact]
    public async Task ReadAsync_AfterPeerDisposes_ReturnsZero()
    {
        // Arrange
        using var timeout = CreateTimeout();
        await using var pair = await ConnectedPair.CreateAsync(_fixture, 9004, timeout.Token);
        await pair.Client.DisposeAsync();

        // Act
        var read = await pair.Server.ReadAsync(new byte[16], timeout.Token);

        // Assert
        Assert.Equal(0, read);
    }

    [Fact]
    public async Task ReadAsync_WhenCanceled_ThrowsAndConnectionStaysUsable()
    {
        // Arrange
        using var timeout = CreateTimeout();
        await using var pair = await ConnectedPair.CreateAsync(_fixture, 9005, timeout.Token);
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var buffer = new byte[16];

        // Act
        var canceled = await Record.ExceptionAsync(async delegate
        {
            var unexpected = await pair.Server.ReadAsync(buffer, cancel.Token);
            Assert.Fail($"Expected cancellation, but read {unexpected} bytes");
        });
        await pair.Client.WriteAsync("ok"u8.ToArray(), timeout.Token);
        var read = await pair.Server.ReadAsync(buffer, timeout.Token);

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(canceled);
        Assert.Equal("ok", Encoding.UTF8.GetString(buffer, 0, read));
    }

    [Fact]
    public async Task ReadAsync_WhenConnectionDisposed_ThrowsObjectDisposedException()
    {
        // Arrange
        using var timeout = CreateTimeout();
        await using var pair = await ConnectedPair.CreateAsync(_fixture, 9006, timeout.Token);
        var reading = pair.Server.ReadAsync(new byte[16], timeout.Token).AsTask();

        // Act
        await pair.Server.DisposeAsync();
        var exception = await Record.ExceptionAsync(async delegate
        {
            await reading;
        });

        // Assert
        Assert.IsType<ObjectDisposedException>(exception);
    }

    [Fact]
    public async Task Read_WhenDisposedFromAnotherThread_Unblocks()
    {
        // Arrange
        using var timeout = CreateTimeout();
        await using var pair = await ConnectedPair.CreateAsync(_fixture, 9007, timeout.Token);
        var reading = Task.Run(delegate
        {
            return pair.Server.Read(new byte[16]);
        });
        await Task.Delay(TimeSpan.FromMilliseconds(300), timeout.Token);

        // Act
        pair.Server.Dispose();
        var exception = await Record.ExceptionAsync(async delegate
        {
            await reading.WaitAsync(timeout.Token);
        });

        // Assert
        Assert.True(
            condition: exception is ObjectDisposedException or IOException,
            userMessage: $"Expected ObjectDisposedException or IOException, but got {exception}");
    }

    [Fact]
    public async Task ReadWrite_WithEmptyBuffers_ReturnImmediately()
    {
        // Arrange
        using var timeout = CreateTimeout();
        await using var pair = await ConnectedPair.CreateAsync(_fixture, 9008, timeout.Token);
        var emptyWrite = ReadOnlyMemory<byte>.Empty;
        var emptyRead = Memory<byte>.Empty;

        // Act
        await pair.Client.WriteAsync(emptyWrite, timeout.Token);
        pair.Client.Write([]);
        var asyncRead = await pair.Server.ReadAsync(emptyRead, timeout.Token);
        var syncRead = pair.Server.Read([]);

        // Assert
        Assert.Equal(0, asyncRead);
        Assert.Equal(0, syncRead);
    }

    [Fact]
    public async Task ConnectAsync_WhenServerNotReferenced_KeepsServerAlive()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var listener = _fixture.First.Listen(9014);
        var accepting = listener.AcceptAsync(timeout.Token);
        var (connection, server) = await ConnectFromUnreferencedServerAsync(9014, timeout.Token);
        await using var accepted = await accepting;

        // Act
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var alive = server.TryGetTarget(out var target);
        await connection.DisposeAsync();
        target?.Dispose();

        // Assert
        Assert.True(alive, "The node was collected while the connection was still in use");
    }

    [Fact]
    public async Task ConnectAsync_ToPortWithoutListener_ThrowsTailscaleException()
    {
        // Arrange
        using var timeout = CreateTimeout();
        var stopwatch = Stopwatch.StartNew();

        // Act
        var exception = await Record.ExceptionAsync(async delegate
        {
            await using var connection = await _fixture.Second.ConnectAsync(
                host: _fixture.FirstAddress.ToString(),
                9099,
                timeout.Token);
        });
        stopwatch.Stop();

        // Assert
        Assert.IsType<TailscaleException>(exception);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"The failed connection took {stopwatch.Elapsed}");
    }

    [Fact]
    public async Task ConnectAsync_WhenCanceled_ThrowsOperationCanceledException()
    {
        // Arrange
        // On a node that is not logged in, Dial waits until login completes or the call is canceled
        await using var server = _fixture.CreateServer(
            hostname: "canceled-connect",
            controlUrl: new Uri("http://127.0.0.1:9"));
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

        // Act
        var exception = await Record.ExceptionAsync(async delegate
        {
            await using var connection = await server
                .ConnectAsync("100.64.0.99", 80, cancel.Token)
                .WaitAsync(TimeSpan.FromSeconds(15));
        });

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(exception);
    }

    [Fact]
    public async Task WriteAsync_WhenCanceled_ThrowsAndClosesConnection()
    {
        // Arrange
        using var timeout = CreateTimeout();
        await using var pair = await ConnectedPair.CreateAsync(_fixture, 9013, timeout.Token);
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        // The other side does not read, so the write blocks once the data exceeds the buffers
        var payload = new byte[64 * 1024 * 1024];

        // Act
        var canceled = await Record.ExceptionAsync(async delegate
        {
            await pair.Client.WriteAsync(payload, cancel.Token);
        });
        var afterCancel = await Record.ExceptionAsync(async delegate
        {
            await pair.Client.WriteAsync(new byte[1], timeout.Token);
        });

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(canceled);
        var closed = Assert.IsType<IOException>(afterCancel);
        var inner = Assert.IsType<TailscaleException>(closed.InnerException);
        Assert.Equal(TailscaleErrorCode.Closed, inner.ErrorCode);
    }

    [Fact]
    public async Task ConnectAsync_WithInvalidArguments_Throws()
    {
        // Arrange
        var server = _fixture.Second;

        // Act
        var blankHost = await Record.ExceptionAsync(async delegate
        {
            await using var unexpected = await server.ConnectAsync(" ", 80);
        });
        var badPort = await Record.ExceptionAsync(async delegate
        {
            await using var unexpected = await server.ConnectAsync("first", 70000);
        });

        // Assert
        Assert.IsType<ArgumentException>(blankHost);
        Assert.IsType<ArgumentOutOfRangeException>(badPort);
    }

    [Fact]
    public async Task Members_AfterDispose_ThrowObjectDisposedException()
    {
        // Arrange
        using var timeout = CreateTimeout();
        var disposedServer = _fixture.CreateServer("disposed-connector");
        disposedServer.Dispose();
        await using var pair = await ConnectedPair.CreateAsync(_fixture, 9009, timeout.Token);
        await pair.Client.DisposeAsync();

        // Act
        var listen = Record.Exception(delegate
        {
            using var unexpected = disposedServer.Listen(9010);
        });
        var connect = await Record.ExceptionAsync(async delegate
        {
            await using var unexpected = await disposedServer.ConnectAsync(
                host: "first",
                port: 80,
                cancellationToken: timeout.Token);
        });
        var read = Record.Exception(delegate
        {
            var unexpected = pair.Client.Read(new byte[1]);
            Assert.Fail($"Expected ObjectDisposedException, but read {unexpected} bytes");
        });

        // Assert
        Assert.IsType<ObjectDisposedException>(listen);
        Assert.IsType<ObjectDisposedException>(connect);
        Assert.IsType<ObjectDisposedException>(read);
    }

    [Fact]
    public async Task Dispose_Server_ClosesItsListenersAndConnections()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var third = _fixture.CreateServer("third");
        await third.UpAsync(timeout.Token);
        using var secondListener = _fixture.Second.Listen(9011);
        var secondAccepting = secondListener.AcceptAsync(timeout.Token);
        var secondAddress = _fixture.Second.GetIPAddresses().First(IsIPv4);
        await using var thirdClient = await third.ConnectAsync(
            host: secondAddress.ToString(),
            port: 9011,
            cancellationToken: timeout.Token);
        await using var secondSide = await secondAccepting;
        using var thirdListener = third.Listen(9012);
        var pendingAccept = thirdListener.AcceptAsync(timeout.Token);
        var pendingRead = thirdClient.ReadAsync(new byte[16], timeout.Token).AsTask();

        // Act
        third.Dispose();
        var acceptError = await Record.ExceptionAsync(async delegate
        {
            await using var unexpected = await pendingAccept;
        });
        var readError = await Record.ExceptionAsync(async delegate
        {
            await pendingRead;
        });

        // Assert
        var closed = Assert.IsType<TailscaleException>(acceptError);
        Assert.Equal(TailscaleErrorCode.Closed, closed.ErrorCode);
        Assert.IsType<IOException>(readError);
    }

    private async Task<(TailscaleConnection Connection, WeakReference<TailscaleServer> Server)>
        ConnectFromUnreferencedServerAsync(int port, CancellationToken cancellationToken)
    {
        var server = _fixture.CreateServer("unreferenced-connector");
        await server.UpAsync(cancellationToken);
        var connection = await server.ConnectAsync(
            host: _fixture.FirstAddress.ToString(),
            port,
            cancellationToken);
        return (connection, new WeakReference<TailscaleServer>(server));
    }

    private static CancellationTokenSource CreateTimeout()
    {
        return new CancellationTokenSource(TimeSpan.FromSeconds(30));
    }

    private static bool IsIPv4(IPAddress address)
    {
        return address.AddressFamily == AddressFamily.InterNetwork;
    }

    private static async Task EchoAsync(Stream stream, int length, CancellationToken cancellationToken)
    {
        var buffer = new byte[64 * 1024];
        var remaining = length;
        while (remaining > 0)
        {
            var chunk = buffer.AsMemory(0, Math.Min(buffer.Length, remaining));
            var read = await stream.ReadAsync(chunk, cancellationToken);
            if (read == 0)
            {
                throw new EndOfStreamException("The other side closed the connection before all the data was transferred");
            }
            await stream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            remaining -= read;
        }
    }
}