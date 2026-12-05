namespace Lyrascale;

using Lyrascale.Definitions;
using Lyrascale.Interop;

using System.Globalization;
using System.Net;

/// <summary>內嵌在目前處理序裡的 Tailscale 節點</summary>
/// <remarks>
/// 建構時只建立原生物件並寫入設定，不連網。<see cref="UpAsync"/> 啟動節點並等到連上 tailnet；
/// 連線、監聽、UDP 與 WhoIs 在節點尚未啟動時也會自動啟動它；<see cref="GetIPAddresses"/> 與
/// <see cref="GetStateAsync"/> 不會。
/// 同一個處理序可以建立多個節點，但每個節點要有自己的狀態目錄：各自設定
/// <see cref="TailscaleServerOptions.StateDirectory"/>、用不同的
/// <see cref="TailscaleServerOptions.Hostname"/>，或是沒設狀態目錄的 ephemeral 節點（各自用臨時目錄）
/// </remarks>
public sealed class TailscaleServer : IDisposable, IAsyncDisposable
{
    private readonly ServerHandle _handle;
    private readonly long _id;
    private volatile bool _disposed;

    /// <summary>以指定設定建立節點</summary>
    /// <param name="options">節點設定</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="options"/> 為 <see langword="null"/>
    /// </exception>
    /// <exception cref="ArgumentException">設定值不正確</exception>
    /// <exception cref="InvalidOperationException">
    /// 沒設 <see cref="TailscaleServerOptions.StateDirectory"/>，也找不到預設的狀態目錄
    /// </exception>
    /// <exception cref="PlatformNotSupportedException">目前處理序不是 64 位元</exception>
    /// <exception cref="DllNotFoundException">找不到原生程式庫 <c>lyrascale_native</c></exception>
    /// <exception cref="TailscaleException">原生層拒絕設定值</exception>
    public TailscaleServer(TailscaleServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        NativeRuntime.EnsureInitialized();
        if (NativeMethods.ServerNew(out _handle) is not NativeAbi.Ok and var status)
        {
            _handle.SetHandleAsInvalid();
            NativeResult.ThrowIfFailed(status, null, nameof(TailscaleServer), false);
        }
        _id = _handle.DangerousGetHandle();
        try
        {
            Configure(options);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>連上 tailnet，並等到節點可以使用</summary>
    /// <remarks>
    /// 沒有 auth key、也沒有保存的狀態時，會一直等到使用者完成互動登入；登入網址會寫到
    /// <see cref="TailscaleServerOptions.Log"/>
    /// </remarks>
    /// <param name="cancellationToken">取消等待</param>
    /// <exception cref="OperationCanceledException">已取消</exception>
    /// <exception cref="ObjectDisposedException">節點已 Dispose</exception>
    /// <exception cref="TailscaleException">連線或登入失敗</exception>
    public async Task UpAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var operation = CreateOperation(cancellationToken);
        await operation
            .RunAsync(
                (nint state, out long id, out nint error) =>
                    NativeMethods.ServerUpAsync(_handle, state, out id, out error))
            .ConfigureAwait(false);
    }

    /// <summary>取得節點目前的 Tailscale IP 位址</summary>
    /// <remarks>節點尚未啟動或尚未取得位址時回傳空清單</remarks>
    /// <exception cref="ObjectDisposedException">節點已 Dispose</exception>
    /// <exception cref="TailscaleException">原生層取得位址失敗</exception>
    public IReadOnlyList<IPAddress> GetIPAddresses()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var status = NativeMethods.ServerIPAddresses(_handle, out var addresses, out var error);
        Check(status, error);
        return AddressParser.ParseIPAddresses(NativeText.Take(addresses) ?? string.Empty);
    }

    /// <summary>取得節點目前的狀態</summary>
    /// <remarks>
    /// 不會啟動節點：節點還沒啟動時回傳 <see cref="TailscaleNodeState.NoState"/>
    /// </remarks>
    /// <param name="cancellationToken">取消等待</param>
    /// <exception cref="OperationCanceledException">已取消</exception>
    /// <exception cref="ObjectDisposedException">節點已 Dispose</exception>
    /// <exception cref="TailscaleException">取得狀態失敗或逾時（10 秒）</exception>
    public async Task<TailscaleNodeState> GetStateAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var operation = CreateOperation(cancellationToken);
        var value = await operation
            .RunAsync(
                (nint state, out long id, out nint error) =>
                    NativeMethods.ServerStateAsync(_handle, state, out id, out error))
            .ConfigureAwait(false);
        var nodeState = (TailscaleNodeState)value;
        // 原生層只回傳對應過的狀態；不認得的值在這裡擋下，不讓它變成未定義的列舉值（rules 068）
        if (!Enum.IsDefined(nodeState))
        {
            throw new InvalidOperationException(string.Create(
                CultureInfo.InvariantCulture,
                $"原生層回傳未定義的節點狀態 {value}"));
        }
        return nodeState;
    }

    /// <summary>查出 tailnet 位址屬於哪個節點與使用者</summary>
    /// <remarks>
    /// 常用來查 <see cref="TailscaleConnection.RemoteEndPoint"/> 的位址。查詢只看節點目前的網路地圖。
    /// 節點尚未啟動時會自動啟動，但不等登入完成；還沒連上 tailnet 時回傳 <see langword="null"/>
    /// </remarks>
    /// <param name="address">tailnet 上的 IP 位址</param>
    /// <param name="cancellationToken">取消等待</param>
    /// <returns>位址所屬的節點與使用者；不屬於任何節點時為 <see langword="null"/></returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="address"/> 為 <see langword="null"/>
    /// </exception>
    /// <exception cref="OperationCanceledException">已取消</exception>
    /// <exception cref="ObjectDisposedException">節點已 Dispose</exception>
    /// <exception cref="TailscaleException">查詢失敗或逾時（10 秒）</exception>
    public async Task<TailscaleIdentity?> WhoIsAsync(IPAddress address, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(address);
        ObjectDisposedException.ThrowIf(_disposed, this);
        var text = address.ToString();
        var operation = CreateOperation(cancellationToken);
        await operation
            .RunAsync(
                (nint state, out long id, out nint error) =>
                    NativeMethods.ServerWhoIsAsync(_handle, text, state, out id, out error))
            .ConfigureAwait(false);
        return operation.Text is { Length: > 0 } json ? TailscaleIdentity.FromJson(json) : null;
    }

    /// <summary>以 TCP 連到 tailnet 上的主機</summary>
    /// <remarks>
    /// 節點尚未啟動時會自動啟動；還沒登入時，會等到登入完成或被取消。建議先呼叫 <see cref="UpAsync"/>
    /// </remarks>
    /// <param name="host">MagicDNS 名稱或 tailnet IP</param>
    /// <param name="port">TCP 連接埠</param>
    /// <param name="cancellationToken">取消連線</param>
    /// <exception cref="ArgumentException"><paramref name="host"/> 為空白</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="port"/> 不在 1–65535</exception>
    /// <exception cref="OperationCanceledException">已取消</exception>
    /// <exception cref="ObjectDisposedException">節點已 Dispose</exception>
    /// <exception cref="TailscaleException">連線失敗</exception>
    public async Task<TailscaleConnection> ConnectAsync(
        string host,
        int port,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ValidatePort(port);
        ObjectDisposedException.ThrowIf(_disposed, this);
        var address = AddressParser.FormatHostPort(host, port);
        var operation = CreateOperation(cancellationToken);
        var connection = await operation
            .RunAsync(
                (nint state, out long id, out nint error) =>
                    NativeMethods.DialAsync(_handle, "tcp", address, state, out id, out error))
            .ConfigureAwait(false);
        return new TailscaleConnection(connection, this);
    }

    /// <summary>在 tailnet 上監聽指定的 TCP 連接埠</summary>
    /// <remarks>節點尚未啟動時會自動啟動，但不等登入完成；建議先呼叫 <see cref="UpAsync"/></remarks>
    /// <param name="port">TCP 連接埠</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="port"/> 不在 1–65535</exception>
    /// <exception cref="ObjectDisposedException">節點已 Dispose</exception>
    /// <exception cref="TailscaleException">監聽失敗，例如連接埠已被使用</exception>
    public TailscaleListener Listen(int port)
    {
        ValidatePort(port);
        ObjectDisposedException.ThrowIf(_disposed, this);
        var address = string.Create(CultureInfo.InvariantCulture, $":{port}");
        if (NativeMethods.Listen(
                server: _handle,
                network: "tcp",
                address,
                out var listener,
                out var error) is not NativeAbi.Ok and var status)
        {
            listener.SetHandleAsInvalid();
            Check(status, error);
        }
        return new TailscaleListener(listener, port, this);
    }

    /// <summary>在節點的 tailnet 位址上綁定 UDP 通訊端，用來收送封包</summary>
    /// <remarks>
    /// 節點要先取得位址，請先呼叫 <see cref="UpAsync"/>。IPv4 與 IPv6 要各綁定一個，
    /// 不能用 <see cref="IPAddress.Any"/>
    /// </remarks>
    /// <param name="address">節點自己的位址，取自 <see cref="GetIPAddresses"/></param>
    /// <param name="port">
    /// UDP 連接埠；<c>0</c> 代表自動選擇，結果見 <see cref="TailscaleUdpSocket.LocalEndPoint"/>
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="address"/> 為 <see langword="null"/>
    /// </exception>
    /// <exception cref="ArgumentException"><paramref name="address"/> 不是節點目前的位址</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="port"/> 不在 0–65535</exception>
    /// <exception cref="ObjectDisposedException">節點已 Dispose</exception>
    /// <exception cref="TailscaleException">綁定失敗，例如連接埠已被使用</exception>
    public TailscaleUdpSocket BindUdp(IPAddress address, int port)
    {
        ArgumentNullException.ThrowIfNull(address);
        // IPEndPoint 會檢查連接埠的範圍
        var endPoint = new IPEndPoint(address, port).ToString();
        if (!GetIPAddresses().Contains(address))
        {
            // 不是節點目前的位址：原生層會接受，但綁定後收不到封包
            throw new ArgumentException(
                message: "不是節點目前的位址；請先呼叫 UpAsync，再從 GetIPAddresses 取得",
                paramName: nameof(address));
        }
        if (NativeMethods.UdpBind(
                server: _handle,
                address: endPoint,
                out var socket,
                out var local,
                out var error) is not NativeAbi.Ok and var status)
        {
            socket.SetHandleAsInvalid();
            Check(status, error);
        }
        var localEndPoint = NativeText.Take(local) ??
            throw new InvalidOperationException("原生層沒有回傳綁定的位址");
        return new TailscaleUdpSocket(socket, IPEndPoint.Parse(localEndPoint), this);
    }

    /// <summary>建立經由這個節點連線的 HTTP 處理常式，給 <see cref="HttpClient"/> 連 tailnet 上的服務</summary>
    /// <remarks>
    /// 處理常式的生命週期由呼叫端管理；節點 Dispose 後，這個處理常式建立新連線會失敗。
    /// 不使用系統或環境變數設定的 Proxy；要經由 tailnet 上的 Proxy，請設定
    /// <see cref="SocketsHttpHandler.Proxy"/> 並把 <see cref="SocketsHttpHandler.UseProxy"/> 設為
    /// <see langword="true"/>
    /// </remarks>
    /// <exception cref="ObjectDisposedException">節點已 Dispose</exception>
    public SocketsHttpHandler CreateHttpHandler()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new SocketsHttpHandler
        {
            ConnectCallback = ConnectForHttpAsync,
            // 系統 Proxy 到不了 tailnet，還會收到請求內容；tsnet 的 HTTPClient 也不用 Proxy
            UseProxy = false,
        };
    }

    /// <summary>關閉節點，連同它的接聽程式、連線與 UDP 通訊端</summary>
    /// <remarks>
    /// 會等 tsnet 關閉才傳回，可能需要數秒。節點本身進行中的操作以
    /// <see cref="ObjectDisposedException"/> 結束；接聽程式與 UDP 通訊端上的以
    /// <see cref="TailscaleException"/> 結束，連線的讀寫以 <see cref="IOException"/> 結束。
    /// 其他執行緒正在呼叫這個節點，或同時 Dispose 時，可能提早傳回
    /// </remarks>
    public void Dispose()
    {
        if (BeginDispose())
        {
            _handle.Dispose();
        }
    }

    /// <summary>關閉節點，連同它的接聽程式、連線與 UDP 通訊端，不卡住呼叫端</summary>
    /// <remarks>
    /// 等待結束時 tsnet 已經關閉；其餘行為與 <see cref="Dispose"/> 相同。
    /// 關閉期間會占用一條執行緒集區的執行緒
    /// </remarks>
    public ValueTask DisposeAsync()
    {
        return BeginDispose() ? new ValueTask(Task.Run(_handle.Dispose)) : ValueTask.CompletedTask;
    }

    private bool BeginDispose()
    {
        if (_disposed)
        {
            return false;
        }
        _disposed = true;
        _handle.WaitOnRelease = true;
        return true;
    }

    private async ValueTask<Stream> ConnectForHttpAsync(
        SocketsHttpConnectionContext context,
        CancellationToken cancellationToken)
    {
        var endPoint = context.DnsEndPoint;
        var connection = ConnectAsync(endPoint.Host, endPoint.Port, cancellationToken);
        return await connection.ConfigureAwait(false);
    }

    private void Configure(TailscaleServerOptions options)
    {
        if (options.ResolveStateDirectory() is { } directory)
        {
            Check(NativeMethods.ServerSetDirectory(_handle, directory, out var error), error);
        }
        Check(NativeMethods.ServerSetHostname(_handle, options.Hostname, out var hostnameError), hostnameError);
        if (options.AuthKey is { } authKey)
        {
            Check(NativeMethods.ServerSetAuthKey(_handle, authKey, out var error), error);
        }
        if (options.ControlUrl is { AbsoluteUri: var controlUrl })
        {
            Check(NativeMethods.ServerSetControlUrl(_handle, controlUrl, out var error), error);
        }
        var status = NativeMethods.ServerSetEphemeral(
            server: _handle,
            value: options.Ephemeral ? 1 : 0,
            out var ephemeralError);
        Check(status, ephemeralError);
        var uploadStatus = NativeMethods.ServerSetUploadLogs(
            server: _handle,
            value: options.UploadLogs ? 1 : 0,
            out var uploadError);
        Check(uploadStatus, uploadError);
        if (options.Log is { } log)
        {
            NativeRuntime.RegisterLog(_id, log);
            Check(NativeMethods.ServerSetLog(_handle, 1, out var error), error);
        }
    }

    private void Check(int status, nint error)
    {
        if (status == NativeAbi.Ok)
        {
            return;
        }
        NativeResult.ThrowIfFailed(
            status,
            message: NativeText.Take(error),
            objectName: nameof(TailscaleServer),
            disposed: _disposed);
    }

    private NativeOperation CreateOperation(CancellationToken cancellationToken)
    {
        return new NativeOperation(nameof(TailscaleServer), IsDisposed, cancellationToken);
    }

    private bool IsDisposed()
    {
        return _disposed;
    }

    private static void ValidatePort(int port)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(port);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, IPEndPoint.MaxPort);
    }
}