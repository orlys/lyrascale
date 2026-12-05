namespace Lyrascale;

using Lyrascale.Definitions;
using Lyrascale.Interop;

using System.Globalization;
using System.Net;

/// <summary>A Tailscale node embedded in the current process</summary>
/// <remarks>
/// Construction only creates the native object and applies the options; it does not touch the network.
/// <see cref="UpAsync"/> starts the node and waits until it joins the tailnet.
/// Connecting, listening, UDP, and WhoIs also start the node automatically if it has not started yet;
/// <see cref="GetIPAddresses"/> and <see cref="GetStateAsync"/> do not.
/// A process can create several nodes, but each node needs its own state directory: set a different
/// <see cref="TailscaleServerOptions.StateDirectory"/> for each, use a different
/// <see cref="TailscaleServerOptions.Hostname"/>, or use ephemeral nodes without a state directory
/// (each gets its own temporary directory)
/// </remarks>
public sealed class TailscaleServer : IDisposable, IAsyncDisposable
{
    private readonly ServerHandle _handle;
    private readonly long _id;
    private volatile bool _disposed;

    /// <summary>Creates a node with the specified options</summary>
    /// <param name="options">The node options</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="options"/> is <see langword="null"/>
    /// </exception>
    /// <exception cref="ArgumentException">An option value is invalid</exception>
    /// <exception cref="InvalidOperationException">
    /// <see cref="TailscaleServerOptions.StateDirectory"/> is not set and no default state directory can be found
    /// </exception>
    /// <exception cref="PlatformNotSupportedException">The current process is not 64-bit</exception>
    /// <exception cref="DllNotFoundException">The native library <c>lyrascale_native</c> cannot be found</exception>
    /// <exception cref="TailscaleException">The native layer rejected an option value</exception>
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

    /// <summary>Connects to the tailnet and waits until the node is ready to use</summary>
    /// <remarks>
    /// Without an auth key or saved state, waits until the user completes an interactive login; the login URL
    /// is written to <see cref="TailscaleServerOptions.Log"/>
    /// </remarks>
    /// <param name="cancellationToken">Cancels the wait</param>
    /// <exception cref="OperationCanceledException">The operation was canceled</exception>
    /// <exception cref="ObjectDisposedException">The node has been disposed</exception>
    /// <exception cref="TailscaleException">Connecting or logging in failed</exception>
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

    /// <summary>Gets the node's current Tailscale IP addresses</summary>
    /// <remarks>Returns an empty list if the node has not started or has no addresses yet</remarks>
    /// <exception cref="ObjectDisposedException">The node has been disposed</exception>
    /// <exception cref="TailscaleException">The native layer failed to get the addresses</exception>
    public IReadOnlyList<IPAddress> GetIPAddresses()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var status = NativeMethods.ServerIPAddresses(_handle, out var addresses, out var error);
        Check(status, error);
        return AddressParser.ParseIPAddresses(NativeText.Take(addresses) ?? string.Empty);
    }

    /// <summary>Gets the node's current state</summary>
    /// <remarks>
    /// Does not start the node: returns <see cref="TailscaleNodeState.NoState"/> if the node has not started yet
    /// </remarks>
    /// <param name="cancellationToken">Cancels the wait</param>
    /// <exception cref="OperationCanceledException">The operation was canceled</exception>
    /// <exception cref="ObjectDisposedException">The node has been disposed</exception>
    /// <exception cref="TailscaleException">Getting the state failed or timed out (10 seconds)</exception>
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
        // The native layer only returns mapped states; reject unknown values here so they
        // do not become undefined enum values (rules 068)
        if (!Enum.IsDefined(nodeState))
        {
            throw new InvalidOperationException(string.Create(
                CultureInfo.InvariantCulture,
                $"The native layer returned an undefined node state {value}"));
        }
        return nodeState;
    }

    /// <summary>Finds the node and user that a tailnet address belongs to</summary>
    /// <remarks>
    /// Commonly used to look up the address in <see cref="TailscaleConnection.RemoteEndPoint"/>. The lookup only
    /// uses the node's current network map.
    /// Starts the node automatically if it has not started, but does not wait for login to finish; returns
    /// <see langword="null"/> while the node is not yet connected to the tailnet
    /// </remarks>
    /// <param name="address">An IP address on the tailnet</param>
    /// <param name="cancellationToken">Cancels the wait</param>
    /// <returns>
    /// The node and user that the address belongs to; <see langword="null"/> if it belongs to no node
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="address"/> is <see langword="null"/>
    /// </exception>
    /// <exception cref="OperationCanceledException">The operation was canceled</exception>
    /// <exception cref="ObjectDisposedException">The node has been disposed</exception>
    /// <exception cref="TailscaleException">The lookup failed or timed out (10 seconds)</exception>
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

    /// <summary>Opens a TCP connection to a host on the tailnet</summary>
    /// <remarks>
    /// Starts the node automatically if it has not started; if it has not logged in yet, waits until login
    /// completes or the call is canceled. Calling <see cref="UpAsync"/> first is recommended
    /// </remarks>
    /// <param name="host">A MagicDNS name or tailnet IP</param>
    /// <param name="port">The TCP port</param>
    /// <param name="cancellationToken">Cancels the connection attempt</param>
    /// <exception cref="ArgumentException"><paramref name="host"/> is empty or white space</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="port"/> is not in the range 1–65535</exception>
    /// <exception cref="OperationCanceledException">The operation was canceled</exception>
    /// <exception cref="ObjectDisposedException">The node has been disposed</exception>
    /// <exception cref="TailscaleException">The connection failed</exception>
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

    /// <summary>Listens on the specified TCP port on the tailnet</summary>
    /// <remarks>
    /// Starts the node automatically if it has not started, but does not wait for login to finish; calling
    /// <see cref="UpAsync"/> first is recommended
    /// </remarks>
    /// <param name="port">The TCP port</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="port"/> is not in the range 1–65535</exception>
    /// <exception cref="ObjectDisposedException">The node has been disposed</exception>
    /// <exception cref="TailscaleException">Listening failed, for example because the port is already in use</exception>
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

    /// <summary>Binds a UDP socket to the node's tailnet address for sending and receiving packets</summary>
    /// <remarks>
    /// The node needs an address first, so call <see cref="UpAsync"/> first. IPv4 and IPv6 each need their
    /// own socket; <see cref="IPAddress.Any"/> cannot be used
    /// </remarks>
    /// <param name="address">The node's own address, taken from <see cref="GetIPAddresses"/></param>
    /// <param name="port">
    /// The UDP port; <c>0</c> picks one automatically, and the result is in
    /// <see cref="TailscaleUdpSocket.LocalEndPoint"/>
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="address"/> is <see langword="null"/>
    /// </exception>
    /// <exception cref="ArgumentException"><paramref name="address"/> is not a current address of the node</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="port"/> is not in the range 0–65535</exception>
    /// <exception cref="ObjectDisposedException">The node has been disposed</exception>
    /// <exception cref="TailscaleException">Binding failed, for example because the port is already in use</exception>
    public TailscaleUdpSocket BindUdp(IPAddress address, int port)
    {
        ArgumentNullException.ThrowIfNull(address);
        // IPEndPoint validates the port range
        var endPoint = new IPEndPoint(address, port).ToString();
        if (!GetIPAddresses().Contains(address))
        {
            // Not a current address of the node: the native layer accepts it, but the socket
            // never receives packets after binding
            throw new ArgumentException(
                message: "Not a current address of the node; call UpAsync first, then get one from GetIPAddresses",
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
            throw new InvalidOperationException("The native layer did not return the bound address");
        return new TailscaleUdpSocket(socket, IPEndPoint.Parse(localEndPoint), this);
    }

    /// <summary>
    /// Creates an HTTP handler that connects through this node, so that <see cref="HttpClient"/> can reach
    /// services on the tailnet
    /// </summary>
    /// <remarks>
    /// The caller manages the handler's lifetime; after the node is disposed, the handler fails to open new
    /// connections. The handler does not use proxies configured by the system or by environment variables; to go
    /// through a proxy on the tailnet, set <see cref="SocketsHttpHandler.Proxy"/> and set
    /// <see cref="SocketsHttpHandler.UseProxy"/> to <see langword="true"/>.
    /// Requests are not limited to the tailnet. Names are resolved with the tailnet's DNS configuration (MagicDNS,
    /// search domains, split DNS, and global resolvers), and a name that the configuration does not cover falls back
    /// to the host's resolver. A connection to an address that the tailnet does not route, that is, neither a peer
    /// nor inside a subnet route the node accepts, leaves directly through the host's network; because the handler
    /// ignores system and environment proxies, such a request also skips any proxy the local network requires. tsnet
    /// accepts subnet routes by default on Windows only. A name that does not resolve fails with an
    /// <see cref="HttpRequestException"/> whose inner exception is a <see cref="TailscaleException"/>. Use a regular
    /// <see cref="HttpClient"/> for ordinary websites
    /// </remarks>
    /// <exception cref="ObjectDisposedException">The node has been disposed</exception>
    public SocketsHttpHandler CreateHttpHandler()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new SocketsHttpHandler
        {
            ConnectCallback = ConnectForHttpAsync,
            // The system proxy cannot reach the tailnet and would see the request contents;
            // tsnet's HTTPClient does not use a proxy either
            UseProxy = false,
        };
    }

    /// <summary>Shuts down the node, along with its listeners, connections, and UDP sockets</summary>
    /// <remarks>
    /// Returns only after tsnet shuts down, which can take several seconds. Pending operations on the node itself
    /// end with <see cref="ObjectDisposedException"/>; those on listeners and UDP sockets end with
    /// <see cref="TailscaleException"/>, and connection reads and writes end with <see cref="IOException"/>.
    /// May return early if other threads are calling this node or disposing it at the same time
    /// </remarks>
    public void Dispose()
    {
        if (BeginDispose())
        {
            _handle.Dispose();
        }
    }

    /// <summary>
    /// Shuts down the node, along with its listeners, connections, and UDP sockets, without blocking the caller
    /// </summary>
    /// <remarks>
    /// When the wait completes, tsnet has shut down; otherwise behaves like <see cref="Dispose"/>.
    /// Shutting down occupies one thread-pool thread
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