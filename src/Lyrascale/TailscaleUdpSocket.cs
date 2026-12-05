namespace Lyrascale;

using Lyrascale.Interop;

using System.Buffers;
using System.Net;
using System.Net.Sockets;

/// <summary>綁定在節點 tailnet 位址上的 UDP 通訊端</summary>
/// <remarks>
/// 同時最多一個接收；傳送可以同時進行。UDP 不保證送達，也不保證順序。
/// 封包只走 tailnet，不會從作業系統的網路送出
/// </remarks>
public sealed class TailscaleUdpSocket : IDisposable
{
    private readonly UdpHandle _handle;
    // 讓節點在通訊端還在使用時不被回收，否則完成項會關掉節點
    private readonly TailscaleServer _server;
    private volatile bool _disposed;

    internal TailscaleUdpSocket(UdpHandle handle, IPEndPoint localEndPoint, TailscaleServer server)
    {
        _handle = handle;
        _server = server;
        LocalEndPoint = localEndPoint;
    }

    /// <summary>綁定的 tailnet 位址與連接埠</summary>
    public IPEndPoint LocalEndPoint { get; }

    /// <summary>傳送一個封包</summary>
    /// <remarks>
    /// 完成只代表已交給節點送出，不代表對方收到。取消只在開始傳送前有效。
    /// IPv6 超過 1232 位元組的封包要分段；對方若是 tsnet 節點（包括本套件）或 1.102 以前的用戶端，會收不到
    /// </remarks>
    /// <param name="datagram">封包內容，可以是空的；IPv4 最多 65507 位元組</param>
    /// <param name="remoteEndPoint">
    /// 對方的 tailnet 位址與連接埠，位址類型要與 <see cref="LocalEndPoint"/> 相同
    /// </param>
    /// <param name="cancellationToken">取消傳送</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="remoteEndPoint"/> 為 <see langword="null"/>
    /// </exception>
    /// <exception cref="OperationCanceledException">已取消</exception>
    /// <exception cref="ObjectDisposedException">通訊端已 Dispose</exception>
    /// <exception cref="TailscaleException">節點已關閉，或封包送不出去，例如太大</exception>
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

    /// <summary>等待下一個封包</summary>
    /// <remarks>取消等待不會丟掉封包：已經到達的封包會留給下一次呼叫</remarks>
    /// <param name="cancellationToken">取消等待</param>
    /// <exception cref="OperationCanceledException">已取消</exception>
    /// <exception cref="ObjectDisposedException">通訊端已 Dispose</exception>
    /// <exception cref="TailscaleException">節點已關閉或接收失敗</exception>
    public async Task<UdpReceiveResult> ReceiveAsync(CancellationToken cancellationToken = default)
    {
        const int MAX_DATAGRAM_SIZE = 65535;

        ObjectDisposedException.ThrowIf(_disposed, this);
        // ponytail: 借一塊裝得下任何封包的緩衝區再複製出來，不會截斷；要追效能時改成由呼叫端提供緩衝區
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
                throw new InvalidOperationException("原生層沒有回傳對方的位址");
            var remoteEndPoint = IPEndPoint.Parse(remoteAddress);
            var datagram = buffer.AsSpan(0, (int)received).ToArray();
            return new UdpReceiveResult(datagram, remoteEndPoint);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>關閉通訊端</summary>
    /// <remarks>
    /// 進行中的 <see cref="ReceiveAsync"/> 以 <see cref="ObjectDisposedException"/> 結束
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