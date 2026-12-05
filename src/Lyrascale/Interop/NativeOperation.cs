namespace Lyrascale.Interop;

using Lyrascale.Definitions;

using System.Buffers;
using System.Runtime.InteropServices;

/// <summary>A pending native asynchronous operation, ended by the native completion callback</summary>
/// <remarks>
/// The pinned buffer and the GCHandle that points to this object are released only in the completion callback,
/// so the native side can still safely write to the buffer when the owner is disposed mid-operation.
/// ponytail: each operation allocates one TaskCompletionSource and one GCHandle; when performance matters,
/// switch to a pooled IValueTaskSource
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

    /// <summary>The text that the native side returns with the completion result (for example, WhoIs JSON)</summary>
    public string? Text { get; private set; }

    /// <summary>Starts the native operation and waits for the completion callback</summary>
    /// <remarks>
    /// Takes ownership of <paramref name="pin"/>: it is unpinned whether the operation succeeds, fails, or is
    /// canceled. On cancellation, asks the native side to cancel and ends only after the completion callback
    /// </remarks>
    /// <param name="start">Calls the native asynchronous function</param>
    /// <param name="pin">The buffer the native side reads or writes; <see langword="default"/> when there is none</param>
    /// <returns>
    /// The value that the native side returns with the completion result, for example the number of bytes read or
    /// the handle of a new connection
    /// </returns>
    /// <exception cref="OperationCanceledException">The operation was canceled</exception>
    /// <exception cref="ObjectDisposedException">The owner has been disposed</exception>
    /// <exception cref="TailscaleException">The native operation failed</exception>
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

    /// <summary>Called by the native completion callback, exactly once for each started operation</summary>
    public void Complete(int status, long value, string? text)
    {
        Text = text;
        try
        {
            Release();
        }
        catch (Exception unpinException)
        {
            // A user's MemoryManager may throw from Unpin; an exception escaping the native callback
            // would terminate the process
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
            // The native side reported cancellation: end with the caller's cancellation token instead of
            // wrapping it in a general exception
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
            // The native side does not call back when it returns a failure, so release the resources here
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
            // An exception was thrown before the start (for example, the handle was already released):
            // the native side does not call back, so release the resources here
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