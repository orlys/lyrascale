namespace Lyrascale.IntegrationTests;

using Lyrascale.Definitions;

using System.Runtime.InteropServices;

/// <summary>
/// Exports that only the test build of the native library has: the in-process control server and handle counts
/// </summary>
internal static partial class TestControl
{
    public static Uri Start()
    {
        if (ControlStart(out var url, out var error) != NativeAbi.Ok)
        {
            throw new InvalidOperationException($"Failed to start the test control server: {Take(error)}");
        }
        var address = Take(url) ?? throw new InvalidOperationException("The control server did not return a URL");
        return new Uri(address);
    }

    public static void Stop()
    {
        ControlStop();
    }

    public static NativeHandleCounts HandleCounts()
    {
        HandleCountsCore(
            out var servers,
            out var listeners,
            out var connections,
            out var udpSockets,
            out var operations);
        return new NativeHandleCounts
        {
            Servers = servers,
            Listeners = listeners,
            Connections = connections,
            UdpSockets = udpSockets,
            Operations = operations,
        };
    }

    /// <summary>Dereferences nil in Go code</summary>
    public static int DereferenceNil()
    {
        return NilDereference();
    }

    /// <summary>The tailscale.com version that the native library links</summary>
    public static string TailscaleVersion()
    {
        if (TailscaleVersionCore(out var version) != NativeAbi.Ok)
        {
            throw new InvalidOperationException("The native library did not return the tailscale.com version");
        }
        return Take(version) ?? throw new InvalidOperationException("The native library did not return the tailscale.com version");
    }

    /// <summary>The state directory currently used by the node whose host name is <paramref name="hostname"/></summary>
    public static string ServerDirectory(string hostname)
    {
        if (ServerDirectoryCore(hostname, out var directory) != NativeAbi.Ok)
        {
            throw new InvalidOperationException($"Cannot find a node with the host name {hostname}");
        }
        return Take(directory) ?? throw new InvalidOperationException("The native library did not return the state directory");
    }

    private static string? Take(nint pointer)
    {
        if (pointer == nint.Zero)
        {
            return null;
        }
        try
        {
            return Marshal.PtrToStringUTF8(pointer);
        }
        finally
        {
            Free(pointer);
        }
    }

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_test_control_start")]
    private static partial int ControlStart(out nint url, out nint error);

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_test_control_stop")]
    private static partial int ControlStop();

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_test_nil_dereference")]
    private static partial int NilDereference();

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_test_tailscale_version")]
    private static partial int TailscaleVersionCore(out nint version);

    [LibraryImport(
        NativeAbi.LibraryName,
        EntryPoint = "lyrascale_test_server_directory",
        StringMarshalling = StringMarshalling.Utf8)]
    private static partial int ServerDirectoryCore(string hostname, out nint directory);

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_test_handle_counts")]
    private static partial int HandleCountsCore(
        out long servers,
        out long listeners,
        out long connections,
        out long udpSockets,
        out long operations);

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_free")]
    private static partial void Free(nint pointer);
}