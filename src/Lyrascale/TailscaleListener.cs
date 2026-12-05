namespace Lyrascale;

using Lyrascale.Interop;

/// <summary>在 tailnet 上監聽 TCP 連線</summary>
public sealed class TailscaleListener : IDisposable
{
    private readonly ListenerHandle _handle;
    // 也讓節點在接聽程式還在使用時不被回收，否則完成項會關掉節點
    private readonly TailscaleServer _server;
    private volatile bool _disposed;

    internal TailscaleListener(ListenerHandle handle, int port, TailscaleServer server)
    {
        _handle = handle;
        _server = server;
        Port = port;
    }

    /// <summary>監聽的 TCP 連接埠</summary>
    public int Port { get; }

    /// <summary>等待下一條連入的連線</summary>
    /// <remarks>取消等待不會丟掉連線：已經到達的連線會留給下一次呼叫</remarks>
    /// <param name="cancellationToken">取消等待</param>
    /// <exception cref="OperationCanceledException">已取消</exception>
    /// <exception cref="ObjectDisposedException">接聽程式已 Dispose</exception>
    /// <exception cref="TailscaleException">節點已關閉或監聽失敗</exception>
    public async Task<TailscaleConnection> AcceptAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var operation = new NativeOperation(
            objectName: nameof(TailscaleListener),
            isDisposed: IsDisposed,
            cancellationToken);
        var connection = await operation
            .RunAsync(
                (nint state, out long id, out nint error) =>
                    NativeMethods.AcceptAsync(_handle, state, out id, out error))
            .ConfigureAwait(false);
        return new TailscaleConnection(connection, _server);
    }

    /// <summary>停止監聽</summary>
    /// <remarks>
    /// 進行中的 <see cref="AcceptAsync"/> 以 <see cref="ObjectDisposedException"/> 結束
    /// </remarks>
    public void Dispose()
    {
        _disposed = true;
        _handle.Dispose();
    }

    private bool IsDisposed()
    {
        return _disposed;
    }
}