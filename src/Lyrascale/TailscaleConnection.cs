namespace Lyrascale;

using Lyrascale.Definitions;
using Lyrascale.Interop;

using System.Buffers;
using System.Net;
using System.Runtime.InteropServices;

/// <summary>tailnet 上的一條 TCP 連線</summary>
/// <remarks>
/// 同時最多一個讀取與一個寫入。長度 0 的讀取直接回傳 0，不等待資料。
/// 取消 <see cref="ReadAsync(Memory{byte}, CancellationToken)"/> 後連線仍可使用；
/// 取消 <see cref="WriteAsync(ReadOnlyMemory{byte}, CancellationToken)"/> 會關閉連線，
/// 因為無法確定已送出多少資料
/// </remarks>
public sealed class TailscaleConnection : Stream
{
    private readonly ConnectionHandle _handle;
    private readonly long _id;
    // 讓節點在連線還在使用時不被回收，否則完成項會關掉節點
    private readonly TailscaleServer _server;
    private volatile bool _disposed;

    internal TailscaleConnection(long id, TailscaleServer server)
    {
        _id = id;
        _server = server;
        _handle = new ConnectionHandle();
        Marshal.InitHandle(_handle, (nint)id);
        if (NativeMethods.ConnectionAddresses(
                connection: _handle,
                out var local,
                out var remote,
                out var error) != NativeAbi.Ok)
        {
            // 取不到位址：兩個端點維持 null，連線的錯誤留給之後的讀寫回報
            NativeText.Take(error);
            return;
        }
        LocalEndPoint = AddressParser.ParseEndPoint(NativeText.Take(local));
        RemoteEndPoint = AddressParser.ParseEndPoint(NativeText.Take(remote));
    }

    /// <summary>本端的 tailnet 位址與連接埠</summary>
    public IPEndPoint? LocalEndPoint { get; }

    /// <summary>對方的 tailnet 位址與連接埠</summary>
    public IPEndPoint? RemoteEndPoint { get; }

    /// <inheritdoc />
    public override bool CanRead
    {
        get
        {
            return !_disposed;
        }
    }

    /// <inheritdoc />
    public override bool CanWrite
    {
        get
        {
            return !_disposed;
        }
    }

    /// <inheritdoc />
    public override bool CanSeek
    {
        get
        {
            return false;
        }
    }

    /// <inheritdoc />
    public override long Length
    {
        get
        {
            throw new NotSupportedException();
        }
    }

    /// <inheritdoc />
    public override long Position
    {
        get
        {
            throw new NotSupportedException();
        }
        set
        {
            throw new NotSupportedException();
        }
    }

    /// <inheritdoc />
    public override int Read(byte[] buffer, int offset, int count)
    {
        ValidateBufferArguments(buffer, offset, count);
        return Read(buffer.AsSpan(offset, count));
    }

    /// <inheritdoc />
    public override unsafe int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (buffer.IsEmpty)
        {
            return 0;
        }
        fixed (byte* pointer = buffer)
        {
            var status = NativeMethods.ConnectionRead(
                connection: _handle,
                buffer: pointer,
                length: buffer.Length,
                out var read,
                out var error);
            ThrowIfFailed(status, error);
            return read;
        }
    }

    /// <inheritdoc />
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ValidateBufferArguments(buffer, offset, count);
        return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    /// <inheritdoc />
    public override async ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (buffer.IsEmpty)
        {
            // 長度 0 的讀取：不等待資料，直接回傳 0
            return 0;
        }
        // 固定緩衝區到原生完成回呼為止，由 NativeOperation 在回呼裡解除固定
        var pin = buffer.Pin();
        var length = buffer.Length;
        var operation = CreateOperation(cancellationToken);
        try
        {
            var read = await operation
                .RunAsync(
                    start: (nint state, out long id, out nint error) =>
                        StartRead(pin, length, state, out id, out error),
                    pin)
                .ConfigureAwait(false);
            return (int)read;
        }
        catch (TailscaleException exception)
        {
            // Stream 的讀寫錯誤以 IOException 回報
            throw new IOException(exception.Message, exception);
        }
    }

    /// <inheritdoc />
    public override void Write(byte[] buffer, int offset, int count)
    {
        ValidateBufferArguments(buffer, offset, count);
        Write(buffer.AsSpan(offset, count));
    }

    /// <inheritdoc />
    public override unsafe void Write(ReadOnlySpan<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (buffer.IsEmpty)
        {
            return;
        }
        fixed (byte* pointer = buffer)
        {
            var status = NativeMethods.ConnectionWrite(
                connection: _handle,
                buffer: pointer,
                length: buffer.Length,
                out var error);
            ThrowIfFailed(status, error);
        }
    }

    /// <inheritdoc />
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ValidateBufferArguments(buffer, offset, count);
        return WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    /// <inheritdoc />
    public override async ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (buffer.IsEmpty)
        {
            // 長度 0 的寫入：沒有資料要送
            return;
        }
        // 固定緩衝區到原生完成回呼為止，由 NativeOperation 在回呼裡解除固定
        var pin = buffer.Pin();
        var length = buffer.Length;
        var operation = CreateOperation(cancellationToken);
        try
        {
            await operation
                .RunAsync(
                    start: (nint state, out long id, out nint error) =>
                        StartWrite(pin, length, state, out id, out error),
                    pin)
                .ConfigureAwait(false);
        }
        catch (TailscaleException exception)
        {
            // Stream 的讀寫錯誤以 IOException 回報
            throw new IOException(exception.Message, exception);
        }
    }

    /// <inheritdoc />
    public override void Flush()
    {
    }

    /// <inheritdoc />
    public override Task FlushAsync(CancellationToken cancellationToken)
    {
        return cancellationToken.IsCancellationRequested
            ? Task.FromCanceled(cancellationToken)
            : Task.CompletedTask;
    }

    /// <inheritdoc />
    public override long Seek(long offset, SeekOrigin origin)
    {
        throw new NotSupportedException();
    }

    /// <inheritdoc />
    public override void SetLength(long value)
    {
        throw new NotSupportedException();
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            // 直接關閉原生連線，讓阻塞中的同步 Read 傳回；SafeHandle 之後再關一次只會得到 InvalidHandle
            NativeMethods.ConnectionClose((nint)_id);
            _handle.Dispose();
        }
        base.Dispose(disposing);
    }

    private unsafe int StartRead(MemoryHandle pin, int length, nint state, out long operation, out nint error)
    {
        return NativeMethods.ConnectionReadAsync(
            connection: _handle,
            buffer: (byte*)pin.Pointer,
            length,
            state,
            out operation,
            out error);
    }

    private unsafe int StartWrite(MemoryHandle pin, int length, nint state, out long operation, out nint error)
    {
        return NativeMethods.ConnectionWriteAsync(
            connection: _handle,
            buffer: (byte*)pin.Pointer,
            length,
            state,
            out operation,
            out error);
    }

    private void ThrowIfFailed(int status, nint error)
    {
        if (status == NativeAbi.Ok)
        {
            return;
        }
        var exception = NativeResult.CreateException(
            status,
            message: NativeText.Take(error),
            objectName: nameof(TailscaleConnection),
            disposed: _disposed,
            cancellationToken: CancellationToken.None);
        if (exception is TailscaleException)
        {
            throw new IOException(exception.Message, exception);
        }
        throw exception;
    }

    private NativeOperation CreateOperation(CancellationToken cancellationToken)
    {
        return new NativeOperation(nameof(TailscaleConnection), IsDisposed, cancellationToken);
    }

    private bool IsDisposed()
    {
        return _disposed;
    }
}