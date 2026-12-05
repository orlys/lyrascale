namespace Lyrascale.IntegrationTests;

using Lyrascale.Definitions;

using System.Runtime.InteropServices;

/// <summary>測試版原生檔才有的匯出：處理序內 control server 與控制代碼計數</summary>
internal static partial class TestControl
{
    public static Uri Start()
    {
        if (ControlStart(out var url, out var error) != NativeAbi.Ok)
        {
            throw new InvalidOperationException($"啟動測試用 control server 失敗：{Take(error)}");
        }
        var address = Take(url) ?? throw new InvalidOperationException("control server 沒有回傳網址");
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

    /// <summary>在 Go 程式碼裡解參考 nil</summary>
    public static int DereferenceNil()
    {
        return NilDereference();
    }

    /// <summary>原生檔連結的 tailscale.com 版本</summary>
    public static string TailscaleVersion()
    {
        if (TailscaleVersionCore(out var version) != NativeAbi.Ok)
        {
            throw new InvalidOperationException("原生檔沒有回傳 tailscale.com 的版本");
        }
        return Take(version) ?? throw new InvalidOperationException("原生檔沒有回傳 tailscale.com 的版本");
    }

    /// <summary>主機名稱為 <paramref name="hostname"/> 的節點目前使用的狀態目錄</summary>
    public static string ServerDirectory(string hostname)
    {
        if (ServerDirectoryCore(hostname, out var directory) != NativeAbi.Ok)
        {
            throw new InvalidOperationException($"找不到主機名稱為 {hostname} 的節點");
        }
        return Take(directory) ?? throw new InvalidOperationException("原生檔沒有回傳狀態目錄");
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