namespace Lyrascale.Interop;

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Channels;

/// <summary>向原生程式庫註冊回呼，並把日誌分派給各節點</summary>
internal static class NativeRuntime
{
    private static readonly ConcurrentDictionary<long, Channel<string>> s_logs = new();
    private static readonly Lazy<bool> s_initialized = new(Initialize);

    public static void EnsureInitialized()
    {
        _ = s_initialized.Value;
    }

    // 日誌由每個節點自己的背景工作依序投遞：委派不在 tsnet 的呼叫堆疊上執行，
    // 回頭呼叫同一個節點或同步等待其他執行緒（例如 UI 執行緒上的 Dispose）都不會死結
    // ponytail: 佇列滿了就丟棄新日誌；需要不丟日誌時再改成可設定的容量或背壓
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
            // 不取消：UnregisterLog 完成通道後，已排入的日誌仍要投遞完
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
                // 使用者 Log 委派的例外不能讓投遞停下
            }
        }
    }

    private static unsafe bool Initialize()
    {
        if (!Environment.Is64BitProcess)
        {
            throw new PlatformNotSupportedException("Lyrascale 只支援 64 位元處理序");
        }
        var status = NativeMethods.SetCallbacks(&OnComplete, &OnLog);
        NativeResult.ThrowIfFailed(status, "無法向原生程式庫註冊回呼", nameof(NativeRuntime), false);
        return true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void OnComplete(nint state, int status, long value, byte* text)
    {
        if (GCHandle.FromIntPtr(state).Target is not NativeOperation operation)
        {
            // 不是進行中的操作（原生端違反恰好回呼一次的約定）：例外穿過原生邊界會終止處理序，只能略過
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