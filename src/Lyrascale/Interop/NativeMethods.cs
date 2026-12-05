namespace Lyrascale.Interop;

using Lyrascale.Definitions;

using System.Runtime.InteropServices;

/// <summary>Entry points of the native library <c>lyrascale_native</c></summary>
/// <remarks>
/// Out parameters are read only when the status code is <see cref="NativeAbi.Ok"/>; on failure the native
/// side writes only <c>error</c>
/// </remarks>
internal static unsafe partial class NativeMethods
{
    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_set_callbacks")]
    public static partial int SetCallbacks(
        delegate* unmanaged[Cdecl]<nint, int, long, byte*, void> complete,
        delegate* unmanaged[Cdecl]<long, byte*, void> log);

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_free")]
    public static partial void Free(nint pointer);

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_cancel")]
    public static partial int Cancel(long operation);

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_server_new")]
    public static partial int ServerNew(out ServerHandle server);

    [LibraryImport(
        NativeAbi.LibraryName,
        EntryPoint = "lyrascale_server_set_dir",
        StringMarshalling = StringMarshalling.Utf8)]
    public static partial int ServerSetDirectory(ServerHandle server, string value, out nint error);

    [LibraryImport(
        NativeAbi.LibraryName,
        EntryPoint = "lyrascale_server_set_hostname",
        StringMarshalling = StringMarshalling.Utf8)]
    public static partial int ServerSetHostname(ServerHandle server, string value, out nint error);

    [LibraryImport(
        NativeAbi.LibraryName,
        EntryPoint = "lyrascale_server_set_auth_key",
        StringMarshalling = StringMarshalling.Utf8)]
    public static partial int ServerSetAuthKey(ServerHandle server, string value, out nint error);

    [LibraryImport(
        NativeAbi.LibraryName,
        EntryPoint = "lyrascale_server_set_control_url",
        StringMarshalling = StringMarshalling.Utf8)]
    public static partial int ServerSetControlUrl(ServerHandle server, string value, out nint error);

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_server_set_ephemeral")]
    public static partial int ServerSetEphemeral(ServerHandle server, int value, out nint error);

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_server_set_upload_logs")]
    public static partial int ServerSetUploadLogs(ServerHandle server, int value, out nint error);

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_server_set_log")]
    public static partial int ServerSetLog(ServerHandle server, int enabled, out nint error);

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_server_up_async")]
    public static partial int ServerUpAsync(
        ServerHandle server,
        nint state,
        out long operation,
        out nint error);

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_server_ips")]
    public static partial int ServerIPAddresses(ServerHandle server, out nint addresses, out nint error);

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_server_state_async")]
    public static partial int ServerStateAsync(
        ServerHandle server,
        nint state,
        out long operation,
        out nint error);

    [LibraryImport(
        NativeAbi.LibraryName,
        EntryPoint = "lyrascale_server_whois_async",
        StringMarshalling = StringMarshalling.Utf8)]
    public static partial int ServerWhoIsAsync(
        ServerHandle server,
        string address,
        nint state,
        out long operation,
        out nint error);

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_server_close")]
    public static partial int ServerClose(nint server, int wait);

    [LibraryImport(
        NativeAbi.LibraryName,
        EntryPoint = "lyrascale_dial_async",
        StringMarshalling = StringMarshalling.Utf8)]
    public static partial int DialAsync(
        ServerHandle server,
        string network,
        string address,
        nint state,
        out long operation,
        out nint error);

    [LibraryImport(
        NativeAbi.LibraryName,
        EntryPoint = "lyrascale_listen",
        StringMarshalling = StringMarshalling.Utf8)]
    public static partial int Listen(
        ServerHandle server,
        string network,
        string address,
        out ListenerHandle listener,
        out nint error);

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_accept_async")]
    public static partial int AcceptAsync(
        ListenerHandle listener,
        nint state,
        out long operation,
        out nint error);

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_listener_close")]
    public static partial int ListenerClose(nint listener);

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_conn_read")]
    public static partial int ConnectionRead(
        ConnectionHandle connection,
        byte* buffer,
        int length,
        out int read,
        out nint error);

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_conn_write")]
    public static partial int ConnectionWrite(
        ConnectionHandle connection,
        byte* buffer,
        int length,
        out nint error);

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_conn_read_async")]
    public static partial int ConnectionReadAsync(
        ConnectionHandle connection,
        byte* buffer,
        int length,
        nint state,
        out long operation,
        out nint error);

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_conn_write_async")]
    public static partial int ConnectionWriteAsync(
        ConnectionHandle connection,
        byte* buffer,
        int length,
        nint state,
        out long operation,
        out nint error);

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_conn_addresses")]
    public static partial int ConnectionAddresses(
        ConnectionHandle connection,
        out nint local,
        out nint remote,
        out nint error);

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_conn_close")]
    public static partial int ConnectionClose(nint connection);

    [LibraryImport(
        NativeAbi.LibraryName,
        EntryPoint = "lyrascale_udp_bind",
        StringMarshalling = StringMarshalling.Utf8)]
    public static partial int UdpBind(
        ServerHandle server,
        string address,
        out UdpHandle socket,
        out nint local,
        out nint error);

    [LibraryImport(
        NativeAbi.LibraryName,
        EntryPoint = "lyrascale_udp_send_async",
        StringMarshalling = StringMarshalling.Utf8)]
    public static partial int UdpSendAsync(
        UdpHandle socket,
        byte* buffer,
        int length,
        string address,
        nint state,
        out long operation,
        out nint error);

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_udp_receive_async")]
    public static partial int UdpReceiveAsync(
        UdpHandle socket,
        byte* buffer,
        int length,
        nint state,
        out long operation,
        out nint error);

    [LibraryImport(NativeAbi.LibraryName, EntryPoint = "lyrascale_udp_close")]
    public static partial int UdpClose(nint socket);
}