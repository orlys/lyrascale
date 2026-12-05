namespace Lyrascale;

using Lyrascale.Definitions;
using Lyrascale.Interop;

using System.Buffers;
using System.Net;
using System.Runtime.InteropServices;

/// <summary>A TCP connection on the tailnet</summary>
/// <remarks>
/// At most one read and one write can be in progress at a time. A zero-length read returns 0 immediately
/// without waiting for data.
/// The connection remains usable after a <see cref="ReadAsync(Memory{byte}, CancellationToken)"/> is canceled;
/// canceling <see cref="WriteAsync(ReadOnlyMemory{byte}, CancellationToken)"/> closes the connection,
/// because there is no way to know how much data was already sent
/// </remarks>
public sealed class TailscaleConnection : Stream
{
    private readonly ConnectionHandle _handle;
    private readonly long _id;
    // Keeps the node from being collected while the connection is in use; otherwise its finalizer would
    // shut the node down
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
            // The addresses are unavailable: both endpoints stay null, and later reads and writes
            // report the connection error
            NativeText.Take(error);
            return;
        }
        LocalEndPoint = AddressParser.ParseEndPoint(NativeText.Take(local));
        RemoteEndPoint = AddressParser.ParseEndPoint(NativeText.Take(remote));
    }

    /// <summary>The local tailnet address and port</summary>
    public IPEndPoint? LocalEndPoint { get; }

    /// <summary>The remote tailnet address and port</summary>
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
            // A zero-length read: return 0 immediately without waiting for data
            return 0;
        }
        // Pin the buffer until the native completion callback; NativeOperation unpins it in the callback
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
            // Stream read and write errors are reported as IOException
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
            // A zero-length write: there is no data to send
            return;
        }
        // Pin the buffer until the native completion callback; NativeOperation unpins it in the callback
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
            // Stream read and write errors are reported as IOException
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
            // Close the native connection directly so a blocked synchronous Read returns; when the SafeHandle
            // closes it again later, it only gets InvalidHandle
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