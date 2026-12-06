<p align="center"><img src="../assets/icon.png" alt="Lyrascale" width="128" /></p>

# Lyrascale

[![NuGet](https://img.shields.io/nuget/v/Lyrascale)](https://www.nuget.org/packages/Lyrascale)

[English](../README.md) · **简体中文** · [正體中文](README.zh-TW.md) · [हिन्दी](README.hi.md) · [Español](README.es.md) · [العربية](README.ar.md) · [Français](README.fr.md) · [বাংলা](README.bn.md) · [Português](README.pt-BR.md) · [Русский](README.ru.md) · [Bahasa Indonesia](README.id.md)

*本页译自[英文版 README](../README.md)，两者不一致时以英文版为准。*

> **非官方。** 在进程内嵌入 Tailscale 节点（tsnet）的 .NET 绑定。与 Tailscale Inc. 无关联，也未获其认可。“Tailscale”是 Tailscale Inc. 的注册商标。

在你的 .NET 进程中运行用户态 Tailscale 节点：无需安装 Tailscale 客户端即可加入 tailnet、连接其他机器，或在 tailnet 上提供服务。

## 要求

- .NET 10，64 位进程
- win-x64、linux-x64、linux-arm64、osx-arm64；Linux 需要 glibc 2.28 或更高版本

## 安装

```
dotnet add package Lyrascale
```

## 用法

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

使用依赖注入的应用程序也可以改用 `services.AddHttpClient("tailnet").ConfigurePrimaryHttpMessageHandler(() => server.CreateHttpHandler())` 注册该处理程序，只要服务器的生命周期长于客户端即可。

## 注意事项

- **主机名**为必填项：只能包含字母、数字和连字符，最多 63 个字符，不能以连字符开头或结尾。它就是节点在 tailnet 上的设备名称。
- **状态目录**存放节点的私钥，请妥善保护。未设置 `StateDirectory` 时，`Ephemeral` 节点会获得一个仅当前用户可读的临时目录，节点关闭后即被删除（进程崩溃时会残留下来）。其他节点使用用户本地应用程序数据目录（`%LocalAppData%`、`$XDG_DATA_HOME` 或 `~/.local/share`、`~/Library/Application Support`）下小写的 `lyrascale/<hostname>`，因此同一用户的不同应用程序需要使用不同的主机名。同一进程中的每个节点都需要各自的目录。
- **登录。** 未提供 `AuthKey` 且没有已保存的状态时，`UpAsync` 会等待交互式登录；登录 URL 会写入 `Log`。
- **日志。** 除非 `UploadLogs` 为 `true`，否则节点不会将日志上传到 log.tailscale.com。tsnet 只能对整个进程关闭上传：一旦进程中有任何节点在 `UploadLogs` 关闭的情况下启动，所有节点都不会再上传。要求网络流日志（network flow logs）的 tailnet 会停止不上传日志的节点。
- **Windows 上的 CET。** Go 运行时不支持硬件强制的栈保护（CET 影子栈），而 .NET 默认为可执行文件启用这项保护，启用后进程会偶发崩溃。因此，本包会在引用它的项目中将 `CetCompat` 设为 `false`，从而为可执行文件关闭这项保护。其他宿主程序也不得启用它。
- **Windows 上的代理。** 无论有没有应用程序清单，代理检测都会忽略系统代理设置中配置的 PAC URL，只尝试自动发现（WPAD）。如果网络必须经过该代理，请在启动进程前设置环境变量 `HTTPS_PROXY`。
- **HttpClient 的代理。** `CreateHttpHandler` 创建的处理程序会忽略系统代理和环境变量中的代理。要通过 tailnet 上的代理访问，请设置处理程序的 `Proxy`，并将 `UseProxy` 设为 `true`。
- **tailnet 之外的目标。** `CreateHttpHandler` 创建的处理程序不会把请求限制在 tailnet 内。名称按 tailnet 的 DNS 配置解析（MagicDNS、搜索域、split DNS 和全局解析器），配置未覆盖的名称则回退到主机的解析器。连接到 tailnet 不路由的地址（即既不是对等节点，也不在节点接受的子网路由内）时，连接会直接经由主机的网络发出（tsnet 仅在 Windows 上默认接受子网路由）。由于处理程序会忽略系统代理和环境变量中的代理，这类请求也会绕过本地网络要求使用的任何代理。无法解析的名称会以 `HttpRequestException` 失败，其内部异常为 `TailscaleException`。访问普通网站请使用常规的 `HttpClient`。
- **Linux 上的信号。** Microsoft 不支持在 .NET 进程中托管 Go 运行时（<https://learn.microsoft.com/dotnet/standard/native-interop/abi-support#golang>）。Go 运行时会干扰 .NET 用于垃圾回收和硬件异常的信号；原生库在 x64 和 arm64（glibc）上规避了这一问题。NativeAOT 和附加 netcoredbg 的情况已经过测试，其他调试器未经测试。有一种情况未能覆盖：子进程退出时到达的 `SIGCHLD` 仍可能在 goroutine 的小栈上被处理，导致进程崩溃。压力测试中，这种情况在 arm64 上很少出现，在 x64 上从未出现。另外，在支持 AVX-512 的 x64 机器上，如果线程正在处理 `NullReferenceException` 时有信号到达，.NET 本身就可能因 `SIGSEGV` 而崩溃，与是否使用本包无关（<https://github.com/dotnet/runtime/issues/138394>）。
- **每个进程只能有一个 Go 运行时。** 不要在同一进程中再加载其他由 Go 构建的共享库。原生库无法卸载，因此不要在可回收（collectible）的 `AssemblyLoadContext` 中加载本包：原生库会持续回调它。
- **TCP。** `ConnectAsync` 和 `Listen` 会在需要时启动节点。`ConnectAsync` 会一直等待，直到登录完成或被取消；`Listen` 不会等待。请先调用 `UpAsync`。
- **WhoIs。** `WhoIsAsync` 在节点当前的网络映射（network map）中查找该地址，对于不属于任何节点的地址返回 `null`。与 `ConnectAsync` 一样，它会在需要时启动节点。它不返回通过 ACL grants 授予的 capability。
- **UDP。** `BindUdp` 接受节点自己的某个地址，因此请先调用 `UpAsync`，并分别绑定 IPv4 和 IPv6。对端通过 tailnet IP 寻址，而不是通过 MagicDNS 名称。不保证送达，也不保证顺序。同一时间只能有一个挂起的 `ReceiveAsync`；取消它不会丢失数据报。`UdpClient` 和 HTTP/3 使用操作系统的套接字，无法使用它。IPv6 数据报请保持在 1232 字节以内：更大的数据报会被分片，而这些分片会被 tsnet 节点（至少到 1.106.4 为止）以及早于 1.102 的 Tailscale 客户端丢弃。经由 DERP 中继时，一次突发发送超过约 32 个数据包会丢失其中一部分，超过约 40 KB（多于 32 个分片）的数据报很少能送达。
- **版本。** 包版本号是内嵌的 Tailscale 版本号加上第四段：每个 Tailscale 版本从 .1 开始（例如 1.104.7.1），之后仅修改本包的发布依次递增（1.104.7.2）。版本号不遵循 SemVer：任何一个版本都可能包含破坏性的 API 变更，因此请锁定确切的版本。nuget.org 上只有最新版本保持列出状态：发布新版本时会取消列出（unlist）较旧的版本，但按确切版本引用时，这些版本仍可还原。
- **Ephemeral 节点。** 设置 `Ephemeral` 并使用 ephemeral auth key，节点关闭时设备就会被移除。使用普通的 auth key 时，设备会留在列表中，但其节点密钥已过期。
- **释放。** `Dispose` 会阻塞直到节点关闭，可能需要几秒钟。请优先使用 `await using`，在 UI 线程上尤其如此。
- **流。** 长度为 0 的读取会立即返回 0。取消 `ReadAsync` 后连接仍可使用；取消 `WriteAsync` 则会关闭连接，因为部分数据可能已经发出。

## 开发

前置条件：.NET 10 SDK、Go 1.27、C 编译器（Windows：`scoop install mingw-winlibs`；macOS：Xcode Command Line Tools；Linux：gcc）。

```
dotnet test Lyrascale.slnx
```

集成测试会为当前平台构建仅供测试的原生库（`-tags testcontrol`），并让两个节点连接进程内的控制服务器（control server）；它们从不接触真实的 tailnet。

## 许可证

BSD-3-Clause。原生二进制文件包含 `tailscale.com` 及其他 Go 模块；请参阅 `THIRD_PARTY_NOTICES.md` 以及包内的 `licenses/` 文件夹。

图标为 [Noun Project](https://thenounproject.com/) 上 Ahmad Arzaha 创作的 [lyra](https://thenounproject.com/icon/lyra-3977270/)（[CC BY 3.0](https://creativecommons.org/licenses/by/3.0/)），经过裁剪、缩放，并置于白色圆角背景上。