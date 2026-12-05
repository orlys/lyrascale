namespace Lyrascale.IntegrationTests;

using System.Net;
using System.Net.Sockets;
using System.Text;

[Collection(TailnetCollection.Name)]
public sealed class UdpTests
{
    private readonly TailnetFixture _fixture;

    public UdpTests(TailnetFixture fixture)
    {
        _fixture = fixture;
    }

    [Theory]
    [InlineData(AddressFamily.InterNetwork, 9101)]
    [InlineData(AddressFamily.InterNetworkV6, 9102)]
    public async Task SendAsync_BetweenNodes_RoundTripsWithSenderEndPoint(AddressFamily family, int port)
    {
        // Arrange
        using var timeout = CreateTimeout();
        using var pair = await UdpPair.CreateAsync(_fixture, port, family, timeout.Token);

        // Act
        await pair.Second.SendAsync("ping"u8.ToArray(), pair.First.LocalEndPoint, timeout.Token);
        var request = await pair.First.ReceiveAsync(timeout.Token);
        await pair.First.SendAsync("pong"u8.ToArray(), request.RemoteEndPoint, timeout.Token);
        var reply = await pair.Second.ReceiveAsync(timeout.Token);

        // Assert
        Assert.Equal("ping", Encoding.UTF8.GetString(request.Buffer));
        Assert.Equal(pair.Second.LocalEndPoint, request.RemoteEndPoint);
        Assert.Equal("pong", Encoding.UTF8.GetString(reply.Buffer));
        Assert.Equal(pair.First.LocalEndPoint, reply.RemoteEndPoint);
    }

    // An empty packet, a typical size, and the maximum. IPv4 includes sizes that need fragmentation; the
    // receiver in tailscale 1.106.4 drops IPv6 fragments, so IPv6 is tested only up to the unfragmented maximum
    [Theory]
    [InlineData(AddressFamily.InterNetwork, 9103, new[] { 0, 1, 1000, 1001, 8192, 65507 })]
    [InlineData(AddressFamily.InterNetworkV6, 9113, new[] { 0, 1, 1000, 1001, 1232 })]
    public async Task ReceiveAsync_WithDifferentSizes_KeepsDatagramBoundaries(
        AddressFamily family,
        int port,
        int[] sizes)
    {
        // Arrange
        using var timeout = CreateTimeout();
        using var pair = await UdpPair.CreateAsync(_fixture, port, family, timeout.Token);
        var datagrams = sizes.Select(CreatePayload).ToArray();
        List<byte[]> received = [];

        // Act
        foreach (var datagram in datagrams)
        {
            await pair.Second.SendAsync(datagram, pair.First.LocalEndPoint, timeout.Token);
            received.Add((await pair.First.ReceiveAsync(timeout.Token)).Buffer);
        }

        // Assert
        Assert.Equal(datagrams, received);
    }

    [Fact]
    public async Task ReceiveAsync_WhenSeveralDatagramsQueued_ReturnsOneAtATime()
    {
        // Arrange
        using var timeout = CreateTimeout();
        using var pair = await CreatePairAsync(9111, timeout.Token);
        int[] lengths = [1, 2, 3];
        List<int> received = [];

        // Act
        foreach (var length in lengths)
        {
            await pair.Second.SendAsync(
                datagram: CreatePayload(length),
                remoteEndPoint: pair.First.LocalEndPoint,
                cancellationToken: timeout.Token);
        }
        while (received.Count < 3)
        {
            received.Add((await pair.First.ReceiveAsync(timeout.Token)).Buffer.Length);
        }

        // Assert
        Assert.Equal([1, 2, 3], received.Order());
    }

    [Fact]
    public async Task SendAsync_FromManyCallers_DeliversEveryDatagram()
    {
        // Arrange
        using var timeout = CreateTimeout();
        using var pair = await CreatePairAsync(9104, timeout.Token);
        var expected = Enumerable.Range(0, 50).ToArray();
        List<int> received = [];

        // Act
        await Task.WhenAll(expected.Select(value =>
        {
            return pair.Second.SendAsync(
                datagram: BitConverter.GetBytes(value),
                remoteEndPoint: pair.First.LocalEndPoint,
                cancellationToken: timeout.Token);
        }));
        while (received.Count < expected.Length)
        {
            var datagram = await pair.First.ReceiveAsync(timeout.Token);
            received.Add(BitConverter.ToInt32(datagram.Buffer));
        }

        // Assert
        Assert.Equal(expected, received.Order());
    }

    [Fact]
    public async Task SendAsync_WhenDatagramTooLarge_ThrowsTailscaleExceptionAndSocketStaysUsable()
    {
        // Arrange
        using var timeout = CreateTimeout();
        using var pair = await CreatePairAsync(9105, timeout.Token);

        // Act
        var exception = await Record.ExceptionAsync(async delegate
        {
            await pair.Second.SendAsync(new byte[65508], pair.First.LocalEndPoint, timeout.Token);
        });
        await pair.Second.SendAsync("ok"u8.ToArray(), pair.First.LocalEndPoint, timeout.Token);
        var received = await pair.First.ReceiveAsync(timeout.Token);

        // Assert
        Assert.IsType<TailscaleException>(exception);
        Assert.Equal("ok", Encoding.UTF8.GetString(received.Buffer));
    }

    [Fact]
    public async Task SendAsync_ToOtherAddressFamily_ThrowsTailscaleException()
    {
        // Arrange
        using var timeout = CreateTimeout();
        using var socket = Bind(_fixture.First, 0);
        var remoteAddress = UdpPair.AddressOf(_fixture.Second, AddressFamily.InterNetworkV6);
        var remote = new IPEndPoint(remoteAddress, 9106);

        // Act
        var exception = await Record.ExceptionAsync(async delegate
        {
            await socket.SendAsync(new byte[1], remote, timeout.Token);
        });

        // Assert
        Assert.IsType<TailscaleException>(exception);
    }

    [Fact]
    public async Task SendAsync_ToMappedIPv4Address_DeliversDatagram()
    {
        // Arrange
        using var timeout = CreateTimeout();
        using var pair = await CreatePairAsync(9107, timeout.Token);
        var mapped = new IPEndPoint(_fixture.FirstAddress.MapToIPv6(), 9107);

        // Act
        await pair.Second.SendAsync("mapped"u8.ToArray(), mapped, timeout.Token);
        var received = await pair.First.ReceiveAsync(timeout.Token);

        // Assert
        Assert.Equal("mapped", Encoding.UTF8.GetString(received.Buffer));
    }

    [Fact]
    public async Task SendAsync_WhenAlreadyCanceled_ThrowsOperationCanceledException()
    {
        // Arrange
        using var socket = Bind(_fixture.First, 0);

        // Act
        var exception = await Record.ExceptionAsync(async delegate
        {
            await socket.SendAsync(
                datagram: new byte[1],
                remoteEndPoint: socket.LocalEndPoint,
                cancellationToken: new CancellationToken(canceled: true));
        });

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(exception);
    }

    [Fact]
    public async Task ReceiveAsync_WhenCanceled_ThrowsAndSocketStaysUsable()
    {
        // Arrange
        using var timeout = CreateTimeout();
        using var pair = await CreatePairAsync(9108, timeout.Token);
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));

        // Act
        var canceled = await Record.ExceptionAsync(async delegate
        {
            await pair.First
                .ReceiveAsync(cancel.Token)
                .WaitAsync(TimeSpan.FromSeconds(15), timeout.Token);
        });
        await pair.Second.SendAsync("ok"u8.ToArray(), pair.First.LocalEndPoint, timeout.Token);
        var received = await pair.First.ReceiveAsync(timeout.Token);

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(canceled);
        Assert.Equal("ok", Encoding.UTF8.GetString(received.Buffer));
    }

    [Fact]
    public async Task ReceiveAsync_WhenCancelRacesWithDatagram_LosesNothing()
    {
        // Arrange
        using var timeout = CreateTimeout();
        using var pair = await CreatePairAsync(9112, timeout.Token);
        var random = new Random(1234);
        var expected = Enumerable.Range(0, 300).ToArray();
        List<int> received = [];

        // Act
        foreach (var value in expected)
        {
            using var cancel = new CancellationTokenSource();
            var receiving = pair.First.ReceiveAsync(cancel.Token);
            await pair.Second.SendAsync(
                datagram: BitConverter.GetBytes(value),
                remoteEndPoint: pair.First.LocalEndPoint,
                cancellationToken: timeout.Token);
            // Make the cancellation land at different points before and after the packet arrives
            Thread.SpinWait(random.Next(20_000));
            await cancel.CancelAsync();
            var result = default(UdpReceiveResult);
            try
            {
                result = await receiving.WaitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                result = await pair.First.ReceiveAsync(timeout.Token);
            }
            received.Add(BitConverter.ToInt32(result.Buffer));
        }

        // Assert
        Assert.Equal(expected, received);
    }

    [Fact]
    public async Task ReceiveAsync_WhenSocketDisposed_ThrowsObjectDisposedException()
    {
        // Arrange
        using var timeout = CreateTimeout();
        var socket = Bind(_fixture.First, 0);
        var receiving = socket.ReceiveAsync(timeout.Token);

        // Act
        socket.Dispose();
        var exception = await Record.ExceptionAsync(async delegate
        {
            await receiving;
        });

        // Assert
        Assert.IsType<ObjectDisposedException>(exception);
    }

    [Fact]
    public async Task ReceiveAsync_WhenServerDisposed_ThrowsTailscaleExceptionWithClosed()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var server = _fixture.CreateServer("udp-closed");
        await server.UpAsync(timeout.Token);
        using var socket = Bind(server, 0);
        var receiving = socket.ReceiveAsync(timeout.Token);

        // Act
        await server.DisposeAsync();
        var exception = await Record.ExceptionAsync(async delegate
        {
            await receiving;
        });

        // Assert
        var closed = Assert.IsType<TailscaleException>(exception);
        Assert.Equal(TailscaleErrorCode.Closed, closed.ErrorCode);
    }

    [Fact]
    public async Task Members_AfterDispose_ThrowObjectDisposedException()
    {
        // Arrange
        var disposedServer = _fixture.CreateServer("udp-disposed");
        disposedServer.Dispose();
        var socket = Bind(_fixture.First, 0);
        socket.Dispose();
        socket.Dispose();

        // Act
        var bind = Record.Exception(delegate
        {
            using var unexpected = disposedServer.BindUdp(_fixture.FirstAddress, 0);
        });
        var send = await Record.ExceptionAsync(async delegate
        {
            await socket.SendAsync(new byte[1], socket.LocalEndPoint);
        });
        var receive = await Record.ExceptionAsync(async delegate
        {
            await socket.ReceiveAsync();
        });

        // Assert
        Assert.IsType<ObjectDisposedException>(bind);
        Assert.IsType<ObjectDisposedException>(send);
        Assert.IsType<ObjectDisposedException>(receive);
    }

    [Fact]
    public void BindUdp_WithPortZero_AssignsPort()
    {
        // Arrange
        using var socket = Bind(_fixture.First, 0);

        // Act
        var endPoint = socket.LocalEndPoint;

        // Assert
        Assert.Equal(_fixture.FirstAddress, endPoint.Address);
        Assert.NotEqual(0, endPoint.Port);
    }

    [Fact]
    public void BindUdp_WhenPortInUse_ThrowsUntilFirstSocketDisposed()
    {
        // Arrange
        var first = Bind(_fixture.First, 9109);

        // Act
        var inUse = Record.Exception(delegate
        {
            using var unexpected = Bind(_fixture.First, 9109);
        });
        first.Dispose();
        var afterDispose = Record.Exception(delegate
        {
            using var second = Bind(_fixture.First, 9109);
        });

        // Assert
        Assert.IsType<TailscaleException>(inUse);
        Assert.Null(afterDispose);
    }

    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("::")]
    [InlineData("100.64.200.200")]
    public void BindUdp_WithAddressNotOwned_ThrowsArgumentException(string address)
    {
        // Arrange
        var local = IPAddress.Parse(address);

        // Act
        var exception = Record.Exception(delegate
        {
            using var unexpected = _fixture.First.BindUdp(local, 9110);
        });

        // Assert
        Assert.IsType<ArgumentException>(exception);
    }

    [Fact]
    public void BindUdp_BeforeUp_ThrowsArgumentException()
    {
        // Arrange
        using var server = _fixture.CreateServer("udp-idle");

        // Act
        var exception = Record.Exception(delegate
        {
            using var unexpected = server.BindUdp(_fixture.FirstAddress, 0);
        });

        // Assert
        Assert.IsType<ArgumentException>(exception);
    }

    [Fact]
    public async Task Members_WithInvalidArguments_Throw()
    {
        // Arrange
        using var socket = Bind(_fixture.First, 0);

        // Act
        var nullAddress = Record.Exception(delegate
        {
            using var unexpected = _fixture.First.BindUdp(null!, 0);
        });
        var negativePort = Record.Exception(delegate
        {
            using var unexpected = _fixture.First.BindUdp(_fixture.FirstAddress, -1);
        });
        var largePort = Record.Exception(delegate
        {
            using var unexpected = _fixture.First.BindUdp(_fixture.FirstAddress, 65536);
        });
        var nullRemote = await Record.ExceptionAsync(async delegate
        {
            await socket.SendAsync(new byte[1], null!);
        });

        // Assert
        Assert.IsType<ArgumentNullException>(nullAddress);
        Assert.IsType<ArgumentOutOfRangeException>(negativePort);
        Assert.IsType<ArgumentOutOfRangeException>(largePort);
        Assert.IsType<ArgumentNullException>(nullRemote);
    }

    [Fact]
    public async Task BindUdp_WhenServerNotReferenced_KeepsServerAlive()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var (socket, server) = await BindOnUnreferencedServerAsync(timeout.Token);

        // Act
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var alive = server.TryGetTarget(out var target);
        socket.Dispose();
        target?.Dispose();

        // Assert
        Assert.True(alive, "The node was collected while the UDP socket was still in use");
    }

    private Task<UdpPair> CreatePairAsync(int port, CancellationToken cancellationToken)
    {
        return UdpPair.CreateAsync(_fixture, port, AddressFamily.InterNetwork, cancellationToken);
    }

    private async Task<(TailscaleUdpSocket Socket, WeakReference<TailscaleServer> Server)>
        BindOnUnreferencedServerAsync(CancellationToken cancellationToken)
    {
        var server = _fixture.CreateServer("unreferenced-udp");
        await server.UpAsync(cancellationToken);
        return (Bind(server, 0), new WeakReference<TailscaleServer>(server));
    }

    private static TailscaleUdpSocket Bind(TailscaleServer server, int port)
    {
        return server.BindUdp(UdpPair.AddressOf(server, AddressFamily.InterNetwork), port);
    }

    private static byte[] CreatePayload(int length)
    {
        var payload = new byte[length];
        new Random(length).NextBytes(payload);
        return payload;
    }

    private static CancellationTokenSource CreateTimeout()
    {
        return new CancellationTokenSource(TimeSpan.FromSeconds(30));
    }
}