namespace Lyrascale.IntegrationTests.Host;

using Lyrascale.Definitions;

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

/// <summary>Linux：原生檔載入前後註冊的 .NET 訊號處理常式都要正常收到訊號</summary>
/// <remarks>
/// 在原生檔載入之前與之後各註冊一個 .NET 的訊號處理常式，再對一條不停呼叫原生檔的執行緒狂送
/// 訊號。印出四個數字，都要大於 0：處理常式收到的次數、擋著訊號的執行緒數、處理序第一次呼叫
/// 原生檔時是否擋著訊號（要用測試版原生檔），以及載入前的處理常式是否沒有 SA_ONSTACK。
/// 崩潰就是 <c>src/Lyrascale.Native/signal_linux.c</c> 沒處理好。
/// 不對丟 NullReferenceException 的執行緒狂送訊號：AVX-512 的機器上，沒有 Go 的 .NET 也會
/// 崩潰（dotnet/runtime#138394）
/// </remarks>
[SupportedOSPlatform("linux")]
internal static partial class Signals
{
    private const int SIGUSR2 = 12;
    private const int SIGWINCH = 28;
    private const int SA_ONSTACK = 0x08000000;
    private static readonly TimeSpan s_duration = TimeSpan.FromSeconds(5);

    public static void Run(string stateDirectory)
    {
        var handled = default(int);
        // Go 會替載入前就有的處理常式加上 SA_ONSTACK，
        // NullReferenceException 處理中途到達的訊號會蓋掉訊號框架
        using var before = PosixSignalRegistration.Create(
            signal: PosixSignal.SIGWINCH,
            handler: static delegate
            {
                // 只要處理常式存在：測的是 Go 改過的旗標，不是訊號本身
            });
        // 載入原生檔的這次呼叫在 Go 的 init 函式跑完之前就進入 Go
        var first = SignalBlocked(SIGWINCH);
        using var server = new TailscaleServer(new TailscaleServerOptions
        {
            StateDirectory = stateDirectory,
            Hostname = "signals",
        });
        var restored = (GetFlags(SIGWINCH) & SA_ONSTACK) == 0 ? 1 : 0;
        // 載入後才註冊的沒有 SA_ONSTACK，執行緒跑 Go 程式碼時到達會落在 goroutine 的堆疊上
        using var after = PosixSignalRegistration.Create((PosixSignal)SIGUSR2, context =>
        {
            // SIGUSR2 預設會結束處理序
            context.Cancel = true;
            Interlocked.Increment(ref handled);
        });
        var target = default(int);
        var elapsed = Stopwatch.StartNew();
        var worker = new Thread(delegate ()
        {
            Volatile.Write(ref target, GetThreadId());
            while (elapsed.Elapsed < s_duration)
            {
                server.GetIPAddresses();
            }
        });

        worker.Start();
        // 直接送給那條執行緒；送給整個處理序時，核心多半交給主執行緒
        var process = Environment.ProcessId;
        while (worker.IsAlive)
        {
            SendSignal(process, Volatile.Read(ref target), SIGUSR2);
            Thread.SpinWait(200);
        }
        // 工作停了，只剩 Go 自己的執行緒擋著 .NET 的訊號
        var blocking = Directory
            .GetDirectories("/proc/self/task")
            .Count(static task => BlocksSignal(task, SIGUSR2));
        var report = string.Create(
            provider: CultureInfo.InvariantCulture,
            handler: $"{Volatile.Read(ref handled)} {blocking} {first} {restored}");
        Console.Write(report);
    }

    // SigBlk 的第 n 個位元是訊號 n + 1
    private static bool BlocksSignal(string task, int signal)
    {
        try
        {
            var entry = File
                .ReadLines(Path.Combine(task, "status"))
                .First(static line => line.StartsWith("SigBlk:", StringComparison.Ordinal));
            var mask = ulong.Parse(
                s: entry[7..],
                style: NumberStyles.HexNumber,
                provider: CultureInfo.InvariantCulture);
            return ((mask >> (signal - 1)) & 1) != 0;
        }
        catch (IOException)
        {
            // 執行緒已經結束，讀不到它的 status
            return false;
        }
    }

    // glibc 的 struct sigaction：處理常式、128 位元組的遮罩、旗標
    private static unsafe int GetFlags(int signal)
    {
        var action = stackalloc byte[256];
        GetAction(signal, null, action);
        return *(int*)(action + 8 + 128);
    }

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_test_signal_blocked")]
    private static partial int SignalBlocked(int signal);

    [LibraryImport("libc.so.6", EntryPoint = "sigaction")]
    private static unsafe partial int GetAction(int signal, byte* action, byte* old);

    [LibraryImport("libc.so.6", EntryPoint = "gettid")]
    private static partial int GetThreadId();

    [LibraryImport("libc.so.6", EntryPoint = "tgkill")]
    private static partial int SendSignal(int process, int thread, int signal);
}