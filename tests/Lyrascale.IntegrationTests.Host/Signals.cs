namespace Lyrascale.IntegrationTests.Host;

using Lyrascale.Definitions;

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

/// <summary>
/// Linux: .NET signal handlers registered both before and after the native library loads must still receive signals
/// </summary>
/// <remarks>
/// Registers one .NET signal handler before the native library loads and one after, then floods a thread that keeps
/// calling the native library with signals. Prints four numbers, all of which must be greater than 0: the number of
/// signals the handlers received, the number of threads blocking the signals, whether the signals were blocked when
/// the process first called the native library (requires the test build of the native library), and whether the
/// handler registered before loading lacks SA_ONSTACK.
/// A crash means <c>src/Lyrascale.Native/signal_linux.c</c> does not handle something correctly.
/// Does not flood a thread that throws NullReferenceException with signals: on AVX-512 machines, .NET crashes even
/// without Go (dotnet/runtime#138394)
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
        // Go adds SA_ONSTACK to handlers that exist before it loads, so a signal that arrives in the middle of
        // handling a NullReferenceException overwrites the signal frame
        using var before = PosixSignalRegistration.Create(
            signal: PosixSignal.SIGWINCH,
            handler: static delegate
            {
                // The handler only needs to exist: the test checks the flags Go changed, not the signal itself
            });
        // This call, which loads the native library, enters Go before Go's init functions have finished
        var first = SignalBlocked(SIGWINCH);
        using var server = new TailscaleServer(new TailscaleServerOptions
        {
            StateDirectory = stateDirectory,
            Hostname = "signals",
        });
        var restored = (GetFlags(SIGWINCH) & SA_ONSTACK) == 0 ? 1 : 0;
        // A handler registered after loading has no SA_ONSTACK, so a signal that arrives while the thread runs
        // Go code would land on the goroutine's stack
        using var after = PosixSignalRegistration.Create((PosixSignal)SIGUSR2, context =>
        {
            // SIGUSR2 terminates the process by default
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
        // Send directly to that thread; when a signal is sent to the whole process, the kernel usually delivers
        // it to the main thread
        var process = Environment.ProcessId;
        while (worker.IsAlive)
        {
            SendSignal(process, Volatile.Read(ref target), SIGUSR2);
            Thread.SpinWait(200);
        }
        // The worker has stopped, so only Go's own threads still block the .NET signals
        var blocking = Directory
            .GetDirectories("/proc/self/task")
            .Count(static task => BlocksSignal(task, SIGUSR2));
        var report = string.Create(
            provider: CultureInfo.InvariantCulture,
            handler: $"{Volatile.Read(ref handled)} {blocking} {first} {restored}");
        Console.Write(report);
    }

    // Bit n of SigBlk is signal n + 1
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
            // The thread has already exited, so its status cannot be read
            return false;
        }
    }

    // glibc's struct sigaction: the handler, a 128-byte mask, and the flags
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