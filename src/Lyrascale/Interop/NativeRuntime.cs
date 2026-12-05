namespace Lyrascale.Interop;

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Channels;

/// <summary>Registers callbacks with the native library and dispatches logs to each node</summary>
internal static class NativeRuntime
{
    private static readonly ConcurrentDictionary<long, Channel<string>> s_logs = new();
    private static readonly Lazy<bool> s_initialized = new(Initialize);

    public static void EnsureInitialized()
    {
        _ = s_initialized.Value;
    }

    // Each node's own background task delivers its logs in order: the delegate does not run on tsnet's
    // call stack, so calling back into the same node or waiting synchronously on another thread (for
    // example, Dispose on the UI thread) cannot deadlock
    // ponytail: new log entries are dropped when the queue is full; switch to a configurable capacity or
    // backpressure when logs must not be dropped
    public static void RegisterLog(long server, Action<string> log)
    {
        const int LOG_CAPACITY = 1024;

        var channel = Channel.CreateBounded<string>(new BoundedChannelOptions(LOG_CAPACITY)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
        });
        s_logs[server] = channel;
        _ = Task.Run(delegate
        {
            // No cancellation: after UnregisterLog completes the channel, queued logs must still be delivered
            return PumpLogAsync(channel.Reader, log, CancellationToken.None);
        });
    }

    public static void UnregisterLog(long server)
    {
        if (s_logs.TryRemove(server, out var channel))
        {
            channel.Writer.TryComplete();
        }
    }

    private static async Task PumpLogAsync(
        ChannelReader<string> reader,
        Action<string> log,
        CancellationToken cancellationToken)
    {
        var messages = reader.ReadAllAsync(cancellationToken);
        await foreach (var message in messages.ConfigureAwait(false))
        {
            try
            {
                log(message);
            }
            catch (Exception)
            {
                // An exception from the user's Log delegate must not stop the delivery
            }
        }
    }

    private static unsafe bool Initialize()
    {
        if (!Environment.Is64BitProcess)
        {
            throw new PlatformNotSupportedException("Lyrascale supports only 64-bit processes");
        }
        var status = NativeMethods.SetCallbacks(&OnComplete, &OnLog);
        NativeResult.ThrowIfFailed(status, "Cannot register callbacks with the native library", nameof(NativeRuntime), false);
        return true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void OnComplete(nint state, int status, long value, byte* text)
    {
        if (GCHandle.FromIntPtr(state).Target is not NativeOperation operation)
        {
            // Not a pending operation (the native side broke the exactly-once callback contract): an
            // exception crossing the native boundary would terminate the process, so ignore it
            return;
        }
        operation.Complete(status, value, Marshal.PtrToStringUTF8((nint)text));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void OnLog(long server, byte* message)
    {
        if (s_logs.TryGetValue(server, out var channel))
        {
            channel.Writer.TryWrite(Marshal.PtrToStringUTF8((nint)message) ?? string.Empty);
        }
    }
}