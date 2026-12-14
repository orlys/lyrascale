<p align="center"><img src="../assets/icon.png" alt="Lyrascale" width="128" /></p>

# Lyrascale

[![NuGet](https://img.shields.io/nuget/v/Lyrascale)](https://www.nuget.org/packages/Lyrascale)

[English](../README.md) · **中文** · [हिन्दी](README.hi.md) · [Español](README.es.md) · [العربية](README.ar.md) · [Français](README.fr.md) · [বাংলা](README.bn.md) · [Português](README.pt-BR.md) · [Русский](README.ru.md) · [Bahasa Indonesia](README.id.md)

*本頁譯自[英文版 README](../README.md)，兩者不一致時以英文版為準。*

> **非官方套件。** 把 Tailscale 節點（tsnet）內嵌進 .NET 處理序的程式庫，與 Tailscale Inc. 無關，也未經其背書。「Tailscale」是 Tailscale Inc. 的註冊商標。

在 .NET 處理序裡執行使用者空間的 Tailscale 節點：不必安裝 Tailscale 用戶端就能加入 tailnet、連到其他機器，或在 tailnet 上提供服務。

## 需求

- .NET 10、64 位元處理序
- win-x64、linux-x64、linux-arm64、osx-arm64；Linux 需要 glibc 2.28 以上

## 安裝

```
dotnet add package Lyrascale
```

## 使用方式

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

// 在 tailnet 上提供服務
using TailscaleListener listener = server.Listen(8080);
await using TailscaleConnection incoming = await listener.AcceptAsync();

// 連進來的是誰：tailnet 位址背後的節點與使用者
TailscaleIdentity? peer = await server.WhoIsAsync(incoming.RemoteEndPoint!.Address);
Console.WriteLine($"{peer?.LoginName} on {peer?.NodeName}");

// 連到其他機器（MagicDNS 名稱或 tailnet IP）
await using TailscaleConnection outgoing = await server.ConnectAsync("other-machine", 22);

// 經由 tailnet 發 HTTP 請求
using HttpClient http = new(server.CreateHttpHandler());
string body = await http.GetStringAsync("http://other-machine:8080/");

// 在節點自己的位址上收送 UDP
using TailscaleUdpSocket udp = server.BindUdp(server.GetIPAddresses()[0], 9000);
UdpReceiveResult datagram = await udp.ReceiveAsync();
await udp.SendAsync(datagram.Buffer, datagram.RemoteEndPoint);
```

使用相依性插入的應用程式也可以改用`services.AddHttpClient("tailnet").ConfigurePrimaryHttpMessageHandler(() => server.CreateHttpHandler())`註冊這個處理常式，只要伺服器的存留期長於用戶端。

## ASP.NET Core

`Lyrascale.AspNetCore`套件讓 ASP.NET Core 應用程式在 tailnet 上提供服務：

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

// 呼叫端的 tailnet 位址：查出背後的節點與使用者
app.MapGet("/", async (HttpContext context, TailscaleServer tailnet) =>
    (await tailnet.WhoIsAsync(context.Connection.RemoteIpAddress!))?.LoginName);

await app.RunAsync();
```

`UseTailnet`也會把節點註冊成 singleton 服務，應用程式啟動節點時不等待登入。跟其他在程式碼裡設定的端點一樣，它會取代`ASPNETCORE_URLS`、`--urls`與`launchSettings.json`裡的 URL。要同時在別處接聽，就用`ConfigureKestrel`加上端點，例如`kestrel.ListenLocalhost(5000)`；從那些端點進來的請求沒有 tailnet 身分，`WhoIsAsync`會回傳`null`。tailnet 端點提供的是一般的 HTTP：tailnet 的流量本來就由 WireGuard 加密。

WebSocket 與 SignalR 照常可用。在 hub 裡，`Context.GetHttpContext()!.Connection.RemoteIpAddress`是呼叫端的 tailnet 位址。以`https://`載入的網頁無法開啟`ws://`端點。透過自己的節點`server`連過來的 .NET 用戶端，要把節點的處理常式傳進去：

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

## 注意事項

- **主機名稱**必填，就是節點在 tailnet 上的裝置名稱：只能用英文字母、數字與連字號，最多 63 個字元，開頭與結尾不能是連字號。
- **狀態目錄**存放節點私鑰，請保護它。沒設 `StateDirectory` 時，`Ephemeral` 的節點使用只有目前使用者能讀的臨時目錄，節點關閉後刪除（處理序當掉時會留下來）；其他節點使用本機應用程式資料目錄（`%LocalAppData%`、`$XDG_DATA_HOME` 或 `~/.local/share`、`~/Library/Application Support`）下小寫的`lyrascale/<hostname>`，所以同一個使用者的不同應用程式要用不同的主機名稱。同一個處理序裡的每個節點都要有自己的目錄。
- **登入。** 沒有 `AuthKey`、也沒有保存的狀態時，`UpAsync` 會等待互動登入；登入網址會寫到 `Log`。
- **日誌。** `UploadLogs` 為 `true` 時，節點才會把日誌上傳到 log.tailscale.com。tsnet 只能整個處理序一起關閉上傳：處理序裡只要有一個節點在 `UploadLogs` 關閉的情況下啟動，所有節點都不再上傳。要求 network flow log 的 tailnet會停止不上傳日誌的節點。
- **Windows 的 CET。** Go 執行階段不支援硬體強制堆疊保護（CET 陰影堆疊），而 .NET 預設替執行檔開啟它，處理序會偶發崩潰。所以本套件會把參考它的專案的 `CetCompat` 設成 `false`，執行檔因此沒有這項保護。用其他程式載入時也不能開啟它。
- **Windows 的 proxy。** 不論執行檔有沒有應用程式資訊清單，proxy 偵測都會忽略系統設定的 PAC 網址，只嘗試自動偵測（WPAD）。必須經過 PAC 的 proxy 才能上網時，請在啟動處理序前設定環境變數`HTTPS_PROXY`。
- **HttpClient 的 proxy。** `CreateHttpHandler` 建立的處理常式不使用系統或環境變數設定的 proxy。要經由 tailnet 上的 proxy，請設定處理常式的 `Proxy`，並把 `UseProxy` 設為 `true`。
- **tailnet 以外的目的地。** `CreateHttpHandler` 建立的處理常式不限制只連 tailnet。名稱依 tailnet 的DNS 設定解析（MagicDNS、搜尋網域、split DNS、全域 DNS 伺服器），設定沒有涵蓋的名稱改用本機的 DNS解析器。目的地不在 tailnet 的路由內（不是 tailnet 上的節點，也不在節點接受的子網路路由裡）時，連線直接從本機網路出去，不經 tailnet；tsnet 只有在 Windows 上預設接受子網路路由。處理常式不使用系統與環境變數的 proxy，所以這類請求也會略過本地網路要求的 proxy。解析不到的名稱丟出 `HttpRequestException`，內層是 `TailscaleException`。連一般網站請另外用普通的 `HttpClient`。
- **Linux 的訊號。** Microsoft 不支援在 .NET 處理序裡執行 Go 執行階段（<https://learn.microsoft.com/dotnet/standard/native-interop/abi-support#golang>）。Go 執行階段會干擾 .NET 用於 GC 與硬體例外的訊號；原生程式庫在 x64 與 arm64（glibc）上已處理這個問題。NativeAOT 與附加 netcoredbg 測過，其他偵錯工具沒有測過。有一種情況沒有處理：子處理序結束時送來的 `SIGCHLD` 仍可能在 goroutine 的小堆疊上處理，使處理序崩潰；壓力測試在 arm64 上很少遇到，x64 上沒遇過。另外，在有 AVX-512 的 x64 機器上，訊號在執行緒處理 `NullReferenceException` 的途中到達時，.NET 本身就可能以 `SIGSEGV` 崩潰，與是否使用本套件無關（<https://github.com/dotnet/runtime/issues/138394>）。
- **一個處理序只能有一個 Go 執行階段。** 不要在同一個處理序裡再載入其他 Go 編出的共用程式庫；原生程式庫也無法卸載，所以不要在可回收（collectible）的 `AssemblyLoadContext` 裡載入本套件：原生程式庫會持續回呼它。
- **TCP。** `ConnectAsync` 與 `Listen` 會在需要時啟動節點。`ConnectAsync` 會等到登入完成或被取消，`Listen` 不等；請先呼叫 `UpAsync`。
- **WhoIs。** `WhoIsAsync` 從節點目前的網路地圖查詢，位址不屬於任何節點時回傳 `null`；和 `ConnectAsync` 一樣，需要時會啟動節點。不包含 ACL grants 給的 capability。
- **UDP。** `BindUdp` 要綁定節點自己的位址，所以要先呼叫 `UpAsync`，IPv4 與 IPv6 也要各綁定一個。對方以 tailnet IP 指定，不能用 MagicDNS 名稱。不保證送達，也不保證順序。同時只能有一個`ReceiveAsync`，取消它不會丟掉資料包。`UdpClient` 與 HTTP/3 用的是作業系統的通訊端，不能搭配使用。IPv6 資料包請不要超過 1232 位元組：更大的要分段，而 tsnet 節點（到 1.106.4 仍是）與早於 1.102 的Tailscale 用戶端會丟棄這些分段。經由 DERP 中繼時，一次送出超過約 32 個封包會掉一部分，超過約 40 KB 的資料包（分段超過 32 個）大多收不到。
- **版本。** 套件版本是內嵌的 Tailscale 版本加第四碼：每個 Tailscale 版本從 .1 開始（例如 1.104.7.1），之後只改本套件的版本依序遞增（1.104.7.2）。版本號不遵循 SemVer，任何一版都可能有破壞性的 API 變更，請鎖定確切的版本。nuget.org 上只列出最新的版本：發佈新版時，較舊的版本會被 unlist，但以確切的版本參考時仍然可以還原。
- **Ephemeral 節點。** 要設 `Ephemeral`，auth key 也要是 ephemeral 的，節點關閉時裝置才會移除。用一般的 auth key 時，裝置會留在清單上，節點金鑰卻已過期。
- **Dispose。** `Dispose` 會阻塞到節點關閉為止，可能需要數秒。請優先使用 `await using`，在 UI 執行緒上尤其如此。
- **Stream。** 長度 0 的讀取直接回傳 0。取消 `ReadAsync` 後連線仍可使用；取消 `WriteAsync` 會關閉連線，因為可能已經送出部分資料。

## 開發

需要 .NET 10 SDK、Go 1.27 與 C 編譯器（Windows：`scoop install mingw-winlibs`；macOS：Xcode Command Line Tools；Linux：gcc）。

```
dotnet test Lyrascale.slnx
```

整合測試會為目前平台編出測試版原生檔（`-tags testcontrol`），讓兩個節點連上處理序內的control server，不會碰真實的 tailnet。

## 授權

BSD-3-Clause。原生二進位內含 `tailscale.com` 與其他 Go 模組，詳見 `THIRD_PARTY_NOTICES.md` 與套件裡的`licenses/` 資料夾。

圖示是 [Noun Project](https://thenounproject.com/) 上 Ahmad Arzaha 的 [lyra](https://thenounproject.com/icon/lyra-3977270/)（[CC BY 3.0](https://creativecommons.org/licenses/by/3.0/)），經裁切、縮放並加上白色圓角背景。