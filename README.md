<p align="center"><img src="assets/icon.png" alt="Lyrascale" width="128" /></p>

# Lyrascale

[![NuGet](https://img.shields.io/nuget/v/Lyrascale)](https://www.nuget.org/packages/Lyrascale)

**English** · [中文](docs/README.zh-TW.md) · [हिन्दी](docs/README.hi.md) · [Español](docs/README.es.md) · [العربية](docs/README.ar.md) · [Français](docs/README.fr.md) · [বাংলা](docs/README.bn.md) · [Português](docs/README.pt-BR.md) · [Русский](docs/README.ru.md) · [Bahasa Indonesia](docs/README.id.md)

> **Unofficial.** .NET bindings that embed a Tailscale node (tsnet) in-process. Not affiliated
> with or endorsed by Tailscale Inc. "Tailscale" is a registered trademark of Tailscale Inc.

Run a userspace Tailscale node inside your .NET process: join a tailnet without installing the
Tailscale client, connect to other machines, or serve on the tailnet.

## Requirements

- .NET 10, 64-bit process
- win-x64, linux-x64, linux-arm64, osx-arm64; Linux needs glibc 2.28 or later

## Installation

```
dotnet add package Lyrascale
```

## Usage

```csharp
using Lyrascale;

using System.Net.Sockets;

await using TailscaleServer server = new(new TailscaleServerOptions
{
    StateDirectory = "/var/lib/myapp/tailscale",
    Hostname = "myapp",
    AuthKey = Environment.GetEnvironmentVariable("TS_AUTHKEY"),
});
await server.UpAsync();

// Serve on the tailnet
using TailscaleListener listener = server.Listen(8080);
await using TailscaleConnection incoming = await listener.AcceptAsync();

// Who connected: node and user behind a tailnet address
TailscaleIdentity? peer = await server.WhoIsAsync(incoming.RemoteEndPoint!.Address);
Console.WriteLine($"{peer?.LoginName} on {peer?.NodeName}");

// Connect to another machine (MagicDNS name or tailnet IP)
await using TailscaleConnection outgoing = await server.ConnectAsync("other-machine", 22);

// HTTP over the tailnet
using HttpClient http = new(server.CreateHttpHandler());
string body = await http.GetStringAsync("http://other-machine:8080/");

// UDP on one of this node's own addresses
using TailscaleUdpSocket udp = server.BindUdp(server.GetIPAddresses()[0], 9000);
UdpReceiveResult datagram = await udp.ReceiveAsync();
await udp.SendAsync(datagram.Buffer, datagram.RemoteEndPoint);
```

An application that uses dependency injection can register the handler with
`services.AddHttpClient("tailnet").ConfigurePrimaryHttpMessageHandler(() => server.CreateHttpHandler())`
instead, as long as the server outlives the client.

## ASP.NET Core

The `Lyrascale.AspNetCore` package serves an ASP.NET Core app on the tailnet:

```
dotnet add package Lyrascale.AspNetCore
```

```csharp
using Lyrascale;

await using TailscaleServer server = new(new TailscaleServerOptions
{
    Hostname = "myapp",
    AuthKey = Environment.GetEnvironmentVariable("TS_AUTHKEY"),
});

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseTailnet(server, 80);
WebApplication app = builder.Build();

// The caller's tailnet address identifies the node and user behind it
app.MapGet("/", async (HttpContext context, TailscaleServer tailnet) =>
    (await tailnet.WhoIsAsync(context.Connection.RemoteIpAddress!))?.LoginName);

await app.RunAsync();
```

`UseTailnet` also registers the node as a singleton service, and the app starts the node
without waiting for login. Like any endpoint set in code, it replaces the URLs from
`ASPNETCORE_URLS`, `--urls` and `launchSettings.json`. To listen elsewhere too, add endpoints
with `ConfigureKestrel`, such as `kestrel.ListenLocalhost(5000)`; requests on them have no
tailnet identity, and `WhoIsAsync` returns `null`. The tailnet endpoint serves plain HTTP:
WireGuard already encrypts tailnet traffic.

WebSockets and SignalR work as usual. In a hub,
`Context.GetHttpContext()!.Connection.RemoteIpAddress` is the caller's tailnet address. A page
served over `https://` cannot open the `ws://` endpoint. A .NET client that reaches the app
through its own node `server` passes the node's handler:

```csharp
using Microsoft.AspNetCore.SignalR.Client;

using System.Net.WebSockets;

using HttpMessageInvoker invoker = new(server.CreateHttpHandler());

using ClientWebSocket webSocket = new();
await webSocket.ConnectAsync(new Uri("ws://myapp/ws"), invoker, CancellationToken.None);

HubConnection hub = new HubConnectionBuilder()
    .WithUrl("http://myapp/chat", options =>
    {
        options.HttpMessageHandlerFactory = _ => server.CreateHttpHandler();
        options.WebSocketFactory = async (context, cancellationToken) =>
        {
            ClientWebSocket socket = new();
            await socket.ConnectAsync(context.Uri, invoker, cancellationToken);
            return socket;
        };
    })
    .Build();
```

## Things to know

- **Hostname** is required: letters, digits and hyphens, at most 63 characters, not starting
  or ending with a hyphen. It is the device name on the tailnet.
- **State directory** holds the node's private key; protect it. Without `StateDirectory`, an
  `Ephemeral` node gets a temporary directory that only the current user can read, deleted once
  the node closes (a crashed process leaves it behind). Other nodes use `lyrascale/<hostname>`
  in lower case under the user's local application data directory (`%LocalAppData%`,
  `$XDG_DATA_HOME` or `~/.local/share`, `~/Library/Application Support`), so apps of the same
  user need different hostnames. Each
  node in the same process needs its own directory.
- **Login.** Without `AuthKey` and without saved state, `UpAsync` waits for an interactive
  login; the login URL is written to `Log`.
- **Logs.** Nodes do not upload their logs to log.tailscale.com unless `UploadLogs` is `true`.
  tsnet can only turn uploads off for the whole process: once any node in the process starts with
  `UploadLogs` off, no node uploads. A tailnet that requires network flow logs stops nodes that do
  not upload.
- **CET on Windows.** The Go runtime does not support hardware-enforced stack protection (CET
  shadow stacks), which .NET enables for executables by default; the process would crash
  occasionally. The package therefore sets `CetCompat` to `false` in projects that reference
  it, which turns this protection off for the executable. Other hosts must not enable it
  either.
- **Proxies on Windows.** Proxy detection ignores the PAC URL configured in the system proxy
  settings, with or without an application manifest; it only tries automatic discovery
  (WPAD). If the network requires that proxy, set the environment variable `HTTPS_PROXY`
  before starting the process.
- **HttpClient proxy.** Handlers from `CreateHttpHandler` ignore system and environment
  proxies. To go through a proxy on the tailnet, set the handler's `Proxy` and set `UseProxy`
  to `true`.
- **Destinations outside the tailnet.** Handlers from `CreateHttpHandler` do not limit requests
  to the tailnet. Names are resolved with the tailnet's DNS configuration (MagicDNS, search
  domains, split DNS, and global resolvers), and a name that the configuration does not cover
  falls back to the host's resolver. A connection to an address that the tailnet does not route,
  that is, neither a peer nor inside a subnet route the node accepts, leaves directly through the
  host's network (tsnet accepts subnet routes by default on Windows only). Because the handler
  ignores system and environment proxies, such a request also skips any proxy the local network
  requires. A name that does not resolve fails with `HttpRequestException`, whose inner
  exception is a `TailscaleException`. Use a regular `HttpClient` for ordinary websites.
- **Signals on Linux.** Microsoft does not support hosting the Go runtime in a .NET process
  (<https://learn.microsoft.com/dotnet/standard/native-interop/abi-support#golang>). The Go
  runtime interferes with the signals .NET uses for garbage collection and hardware
  exceptions; the native library works around that on x64 and arm64 (glibc). NativeAOT and an
  attached netcoredbg are tested; other debuggers are not. One case is not covered: `SIGCHLD`,
  which arrives when a child process exits, can still be handled on a goroutine's small stack
  and crash the process. Stress tests hit this rarely on arm64 and never on x64. Separately,
  on x64 machines with AVX-512, .NET itself can crash with `SIGSEGV` when a signal arrives
  while a thread is handling a `NullReferenceException`, with or without this package
  (<https://github.com/dotnet/runtime/issues/138394>).
- **One Go runtime per process.** Do not load another Go-built shared library into the same
  process. The native library cannot be unloaded, so do not load this package in a
  collectible `AssemblyLoadContext`: the native library keeps calling back into it.
- **TCP.** `ConnectAsync` and `Listen` start the node if needed. `ConnectAsync` waits until
  login completes or it is canceled; `Listen` does not wait. Call `UpAsync` first.
- **WhoIs.** `WhoIsAsync` looks the address up in the node's current network map, and returns
  `null` for an address no node has. Like `ConnectAsync`, it starts the node if needed. It
  does not return capabilities granted by ACL grants.
- **UDP.** `BindUdp` takes one of the node's own addresses, so call `UpAsync` first and bind
  IPv4 and IPv6 separately. Peers are addressed by tailnet IP, not by MagicDNS name. Delivery
  and order are not guaranteed. Only one `ReceiveAsync` may be pending at a time; canceling it
  loses no datagram. `UdpClient` and HTTP/3 use operating system sockets and cannot use it.
  Keep IPv6 datagrams within 1232 bytes: larger ones are fragmented, and the fragments are
  dropped by tsnet nodes (up to at least 1.106.4) and by Tailscale clients older than 1.102.
  Through a DERP relay, bursts of more than about 32 packets lose some of them, and datagrams
  over about 40 KB (more than 32 fragments) rarely arrive.
- **Versions.** The package version is the version of the embedded Tailscale plus a fourth
  part: each Tailscale version starts at .1 (such as 1.104.7.1), and later releases that change
  only this package count up from there (1.104.7.2). It does not follow
  SemVer: any release may contain breaking API changes, so pin an exact version. Only the
  newest version stays listed on nuget.org: publishing a version unlists the older ones, which
  still restore when referenced by their exact version.
- **Ephemeral nodes.** Set `Ephemeral` and use an ephemeral auth key; the device is then
  removed when the node closes. With a regular key the device stays listed but its node key
  has expired.
- **Disposing.** `Dispose` blocks until the node has closed, which can take a few seconds.
  Prefer `await using`, especially on a UI thread.
- **Streams.** A zero-length read returns 0 immediately. Canceling `ReadAsync` keeps the
  connection usable; canceling `WriteAsync` closes it, because part of the data may have been
  sent.

## Development

Prerequisites: .NET 10 SDK, Go 1.27, a C compiler (Windows: `scoop install mingw-winlibs`;
macOS: Xcode Command Line Tools; Linux: gcc).

```
dotnet test Lyrascale.slnx
```

The integration tests build a test-only native library (`-tags testcontrol`) for the current
platform and run two nodes against an in-process control server; they never touch a real
tailnet.

## License

BSD-3-Clause. The native binaries contain `tailscale.com` and other Go modules; see
`THIRD_PARTY_NOTICES.md` and the `licenses/` folder in the package.

The icon is [lyra](https://thenounproject.com/icon/lyra-3977270/) by Ahmad Arzaha from
[Noun Project](https://thenounproject.com/)
([CC BY 3.0](https://creativecommons.org/licenses/by/3.0/)), cropped, resized, and placed on a
white rounded background.