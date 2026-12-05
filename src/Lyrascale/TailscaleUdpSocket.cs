namespace Lyrascale;

using Lyrascale.Interop;

using System.Buffers;
using System.Net;
using System.Net.Sockets;

/// <summary>A UDP socket bound to the node's tailnet address</summary>
/// <remarks>
/// At most one receive can be in progress at a time; sends can run concurrently. UDP guarantees neither delivery
/// nor ordering. Packets travel only over the tailnet and are never sent through the operating system's network
/// </remarks>
public sealed class TailscaleUdpSocket : IDisposable
{
    private readonly UdpHandle _handle;
    // Keeps the node from being collected while the socket is in use; otherwise its finalizer would
    // shut the node down
    private readonly TailscaleServer _server;
    private volatile bool _disposed;

    internal TailscaleUdpSocket(UdpHandle handle, IPEndPoint localEndPoint, TailscaleServer server)
    {
        _handle = handle;
        _server = server;
        LocalEndPoint = localEndPoint;
    }

    /// <summary>The bound tailnet address and port</summary>
    public IPEndPoint LocalEndPoint { get; }

    /// <summary>Sends a packet</summary>
    /// <remarks>
    /// Completion only means the packet was handed to the node to send, not that the remote side received it.
    /// Cancellation only takes effect before sending starts.
    /// IPv6 packets larger than 1232 bytes must be fragmented; a remote tsnet node (including this package) or
    /// a client older than 1.102 does not receive them
    /// </remarks>
    /// <param name="datagram">The packet contents, which can be empty; at most 65507 bytes for IPv4</param>
    /// <param name="remoteEndPoint">
    /// The remote tailnet address and port, which must be the same address family as <see cref="LocalEndPoint"/>
    /// </param>
    /// <param name="cancellationToken">Cancels the send</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="remoteEndPoint"/> is <see langword="null"/>
    /// </exception>
    /// <exception cref="OperationCanceledException">The operation was canceled</exception>
    /// <exception cref="ObjectDisposedException">The socket has been disposed</exception>
    /// <exception cref="TailscaleException">
    /// The node has shut down, or the packet cannot be sent, for example because it is too large
    /// </exception>
    public async Task SendAsync(
        ReadOnlyMemory<byte> datagram,
        IPEndPoint remoteEndPoint,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(remoteEndPoint);
        ObjectDisposedException.ThrowIf(_disposed, this);
        var address = remoteEndPoint.ToString();
        var pin = datagram.Pin();
        var length = datagram.Length;
        var operation = CreateOperation(cancellationToken);
        await operation
            .RunAsync(
                start: (nint state, out long id, out nint error) =>
                    StartSend(pin, length, address, state, out id, out error),
                pin)
            .ConfigureAwait(false);
    }

    /// <summary>Waits for the next packet</summary>
    /// <remarks>Canceling the wait does not drop packets: a packet that has already arrived is kept for the next call</remarks>
    /// <param name="cancellationToken">Cancels the wait</param>
    /// <exception cref="OperationCanceledException">The operation was canceled</exception>
    /// <exception cref="ObjectDisposedException">The socket has been disposed</exception>
    /// <exception cref="TailscaleException">The node has shut down or receiving failed</exception>
    public async Task<UdpReceiveResult> ReceiveAsync(CancellationToken cancellationToken = default)
    {
        const int MAX_DATAGRAM_SIZE = 65535;

        ObjectDisposedException.ThrowIf(_disposed, this);
        // ponytail: rents a buffer large enough for any packet and copies the data out, so nothing is
        // truncated; when performance matters, let the caller provide the buffer instead
        var buffer = ArrayPool<byte>.Shared.Rent(MAX_DATAGRAM_SIZE);
        try
        {
            var pin = buffer.AsMemory().Pin();
            var operation = CreateOperation(cancellationToken);
            var received = await operation
                .RunAsync(
                    start: (nint state, out long id, out nint error) =>
                        StartReceive(pin, buffer.Length, state, out id, out error),
                    pin)
                .ConfigureAwait(false);
            var remoteAddress = operation.Text ??
                throw new InvalidOperationException("The native layer did not return the remote address");
            var remoteEndPoint = IPEndPoint.Parse(remoteAddress);
            var datagram = buffer.AsSpan(0, (int)received).ToArray();
            return new UdpReceiveResult(datagram, remoteEndPoint);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>Closes the socket</summary>
    /// <remarks>
    /// A pending <see cref="ReceiveAsync"/> ends with <see cref="ObjectDisposedException"/>
    /// </remarks>
    public void Dispose()
    {
        _disposed = true;
        _handle.Dispose();
    }

    private unsafe int StartSend(
        MemoryHandle pin,
        int length,
        string address,
        nint state,
        out long operation,
        out nint error)
    {
        return NativeMethods.UdpSendAsync(
            socket: _handle,
            buffer: (byte*)pin.Pointer,
            length,
            address,
            state,
            out operation,
            out error);
    }

    private unsafe int StartReceive(MemoryHandle pin, int length, nint state, out long operation, out nint error)
    {
        return NativeMethods.UdpReceiveAsync(
            socket: _handle,
            buffer: (byte*)pin.Pointer,
            length,
            state,
            out operation,
            out error);
    }

    private NativeOperation CreateOperation(CancellationToken cancellationToken)
    {
        return new NativeOperation(nameof(TailscaleUdpSocket), IsDisposed, cancellationToken);
    }

    private bool IsDisposed()
    {
        return _disposed;
    }
}