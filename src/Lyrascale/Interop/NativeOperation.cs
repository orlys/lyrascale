namespace Lyrascale.Interop;

using Lyrascale.Definitions;

using System.Buffers;
using System.Runtime.InteropServices;

/// <summary>一個進行中的原生非同步操作，由原生完成回呼結束</summary>
/// <remarks>
/// 固定住的緩衝區與指向自己的 GCHandle 只在完成回呼裡釋放，
/// 所以操作進行中 Dispose 擁有者時，原生端仍能安全寫入緩衝區。
/// ponytail: 每次操作配置一個 TaskCompletionSource 與一個 GCHandle；要追效能時改成從集區取用的
/// IValueTaskSource
/// </remarks>
internal sealed class NativeOperation
{
    private static readonly Action<object?> s_cancel = CancelNative;

    private readonly TaskCompletionSource<long> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly string _objectName;
    private readonly Func<bool> _isDisposed;
    private readonly CancellationToken _cancellationToken;
    private GCHandle _self;
    private MemoryHandle _pin;

    public NativeOperation(string objectName, Func<bool> isDisposed, CancellationToken cancellationToken)
    {
        _objectName = objectName;
        _isDisposed = isDisposed;
        _cancellationToken = cancellationToken;
    }

    /// <summary>原生端隨完成結果帶回的文字（例如 WhoIs 的 JSON）</summary>
    public string? Text { get; private set; }

    /// <summary>啟動原生操作並等待完成回呼</summary>
    /// <remarks>
    /// 接手 <paramref name="pin"/>：不論成功、失敗或取消，都會解除固定。
    /// 取消時要求原生端取消，等完成回呼才結束
    /// </remarks>
    /// <param name="start">呼叫原生非同步函式</param>
    /// <param name="pin">原生端讀寫的緩衝區；沒有時為 <see langword="default"/></param>
    /// <returns>原生端隨完成結果帶回的數值，例如讀到的位元組數或新連線的控制代碼</returns>
    /// <exception cref="OperationCanceledException">已取消</exception>
    /// <exception cref="ObjectDisposedException">擁有者已 Dispose</exception>
    /// <exception cref="TailscaleException">原生操作失敗</exception>
    public async Task<long> RunAsync(StartFunction start, MemoryHandle pin = default)
    {
        _pin = pin;
        if (_cancellationToken.IsCancellationRequested)
        {
            _pin.Dispose();
            _cancellationToken.ThrowIfCancellationRequested();
        }
        var operation = Begin(start);
        using var registration = _cancellationToken.UnsafeRegister(s_cancel, operation);
        return await _completion.Task.ConfigureAwait(false);
    }

    /// <summary>由原生完成回呼呼叫，每個已啟動的操作恰好一次</summary>
    public void Complete(int status, long value, string? text)
    {
        Text = text;
        try
        {
            Release();
        }
        catch (Exception unpinException)
        {
            // 使用者的 MemoryManager 可能在 Unpin 丟例外；例外逸出原生回呼會終止處理序
            _completion.TrySetException(unpinException);
            return;
        }
        if (status == NativeAbi.Ok)
        {
            _completion.TrySetResult(value);
            return;
        }
        var exception = NativeResult.CreateException(
            status,
            message: text,
            objectName: _objectName,
            disposed: _isDisposed(),
            cancellationToken: _cancellationToken);
        if (exception is OperationCanceledException)
        {
            // 原生端回報取消：以呼叫端的取消權杖結束，而不是包成一般的例外
            _completion.TrySetCanceled(_cancellationToken);
            return;
        }
        _completion.TrySetException(exception);
    }

    private long Begin(StartFunction start)
    {
        _self = GCHandle.Alloc(this);
        var (status, operation, error) = Start(start);
        if (status != NativeAbi.Ok)
        {
            // 原生端回傳失敗時不會回呼，資源在這裡釋放
            Release();
            throw NativeResult.CreateException(
                status,
                message: NativeText.Take(error),
                objectName: _objectName,
                disposed: _isDisposed(),
                cancellationToken: _cancellationToken);
        }
        return operation;
    }

    private (int Status, long Operation, nint Error) Start(StartFunction start)
    {
        try
        {
            var status = start(GCHandle.ToIntPtr(_self), out var operation, out var error);
            return (status, operation, error);
        }
        catch
        {
            // 啟動前就丟出例外（例如控制代碼已釋放）：原生端不會回呼，資源在這裡釋放
            Release();
            throw;
        }
    }

    private void Release()
    {
        try
        {
            _pin.Dispose();
        }
        finally
        {
            _self.Free();
        }
    }

    private static void CancelNative(object? state)
    {
        if (state is long operation)
        {
            NativeMethods.Cancel(operation);
        }
    }
}