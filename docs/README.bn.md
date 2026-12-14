<p align="center"><img src="../assets/icon.png" alt="Lyrascale" width="128" /></p>

# Lyrascale

[![NuGet](https://img.shields.io/nuget/v/Lyrascale)](https://www.nuget.org/packages/Lyrascale)

[English](../README.md) · [中文](README.zh-TW.md) · [हिन्दी](README.hi.md) · [Español](README.es.md) · [العربية](README.ar.md) · [Français](README.fr.md) · **বাংলা** · [Português](README.pt-BR.md) · [Русский](README.ru.md) · [Bahasa Indonesia](README.id.md)

*এই পৃষ্ঠাটি [ইংরেজি README](../README.md)-এর অনুবাদ। দুটির মধ্যে পার্থক্য থাকলে ইংরেজি সংস্করণটিই প্রযোজ্য।*

> **অফিসিয়াল নয়।** .NET bindings, যা একটি Tailscale node (tsnet) in-process এমবেড করে। Tailscale Inc.-এর
> সঙ্গে এর কোনো সম্পর্ক নেই এবং Tailscale Inc. এটি অনুমোদন করেনি। "Tailscale" হলো Tailscale Inc.-এর
> একটি নিবন্ধিত ট্রেডমার্ক।

আপনার .NET process-এর ভেতরে একটি userspace Tailscale node চালান: Tailscale client ইনস্টল না করেই
একটি tailnet-এ যোগ দিন, অন্য মেশিনে সংযোগ করুন, বা tailnet-এ সার্ভ করুন।

## প্রয়োজনীয়তা

- .NET 10, 64-bit process
- win-x64, linux-x64, linux-arm64, osx-arm64; Linux-এ glibc 2.28 বা তার পরের সংস্করণ লাগবে

## ইনস্টলেশন

```
dotnet add package Lyrascale
```

## ব্যবহার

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

// tailnet-এ সার্ভ করুন
using TailscaleListener listener = server.Listen(8080);
await using TailscaleConnection incoming = await listener.AcceptAsync();

// কে connect করেছে: tailnet address-এর পেছনের node ও user
TailscaleIdentity? peer = await server.WhoIsAsync(incoming.RemoteEndPoint!.Address);
Console.WriteLine($"{peer?.LoginName} on {peer?.NodeName}");

// অন্য মেশিনে সংযোগ করুন (MagicDNS নাম বা tailnet IP)
await using TailscaleConnection outgoing = await server.ConnectAsync("other-machine", 22);

// tailnet-এর মাধ্যমে HTTP
using HttpClient http = new(server.CreateHttpHandler());
string body = await http.GetStringAsync("http://other-machine:8080/");

// এই node-এর নিজের কোনো address-এ UDP
using TailscaleUdpSocket udp = server.BindUdp(server.GetIPAddresses()[0], 9000);
UdpReceiveResult datagram = await udp.ReceiveAsync();
await udp.SendAsync(datagram.Buffer, datagram.RemoteEndPoint);
```

dependency injection ব্যবহার করে এমন অ্যাপ্লিকেশন এর বদলে
`services.AddHttpClient("tailnet").ConfigurePrimaryHttpMessageHandler(() => server.CreateHttpHandler())`
দিয়ে handler রেজিস্টার করতে পারে, তবে শর্ত হলো server-কে client-এর চেয়ে বেশি সময় টিকে থাকতে হবে।

## ASP.NET Core

`Lyrascale.AspNetCore` প্যাকেজ একটি ASP.NET Core অ্যাপকে tailnet-এ সার্ভ করে:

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

// caller-এর tailnet address থেকে পেছনের node ও user জানা যায়
app.MapGet("/", async (HttpContext context, TailscaleServer tailnet) =>
    (await tailnet.WhoIsAsync(context.Connection.RemoteIpAddress!))?.LoginName);

await app.RunAsync();
```

`UseTailnet` node-টিকে singleton service হিসেবেও register করে, আর অ্যাপ login-এর অপেক্ষা না করেই node চালু করে। কোডে সেট করা যেকোনো endpoint-এর মতো, এটি `ASPNETCORE_URLS`, `--urls` ও `launchSettings.json`-এর URL-গুলোর জায়গা নেয়। অন্য কোথাও listen করতে চাইলে `ConfigureKestrel` দিয়ে endpoint যোগ করুন, যেমন `kestrel.ListenLocalhost(5000)`; সেসব endpoint-এ আসা request-এর কোনো tailnet পরিচয় থাকে না, আর `WhoIsAsync` `null` ফেরত দেয়। tailnet endpoint সাধারণ HTTP সার্ভ করে: tailnet-এর ট্রাফিক WireGuard আগেই এনক্রিপ্ট করে।

WebSocket ও SignalR আগের মতোই কাজ করে। hub-এর ভেতরে `Context.GetHttpContext()!.Connection.RemoteIpAddress` হলো caller-এর tailnet address। `https://` দিয়ে সার্ভ করা পেজ `ws://` endpoint খুলতে পারে না। যে .NET client নিজের node `server`-এর মাধ্যমে অ্যাপে পৌঁছায়, সে node-এর handler পাস করে:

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

## যা জানা দরকার

- **হোস্টনেম** আবশ্যক: অক্ষর, অঙ্ক ও হাইফেন, সর্বোচ্চ 63 অক্ষর, শুরুতে বা শেষে হাইফেন থাকতে পারবে না।
  এটিই tailnet-এ ডিভাইসের নাম।
- **স্টেট ডিরেক্টরি** node-এর private key রাখে; এটি সুরক্ষিত রাখুন। `StateDirectory` না থাকলে একটি
  `Ephemeral` node এমন একটি অস্থায়ী ডিরেক্টরি পায় যা শুধু বর্তমান ইউজার পড়তে পারে, এবং node বন্ধ হলে
  সেটি মুছে ফেলা হয় (process crash করলে সেটি থেকে যায়)। অন্য node-গুলো ইউজারের local application data
  ডিরেক্টরির (`%LocalAppData%`, `$XDG_DATA_HOME` বা `~/.local/share`, `~/Library/Application Support`)
  নিচে ছোট হাতের অক্ষরে (lower case) `lyrascale/<hostname>` ব্যবহার করে, তাই একই ইউজারের অ্যাপগুলোর
  আলাদা হোস্টনেম দরকার। একই process-এর প্রতিটি node-এর নিজস্ব ডিরেক্টরি দরকার।
- **লগইন।** `AuthKey` এবং সংরক্ষিত state কোনোটিই না থাকলে `UpAsync` একটি interactive লগইনের জন্য
  অপেক্ষা করে; লগইন URL `Log`-এ লেখা হয়।
- **লগ।** `UploadLogs` `true` না হলে node-গুলো তাদের লগ log.tailscale.com-এ আপলোড করে না। tsnet শুধু
  পুরো process-এর জন্য একসঙ্গে আপলোড বন্ধ করতে পারে: process-এর কোনো একটি node `UploadLogs` বন্ধ রেখে
  চালু হলেই আর কোনো node আপলোড করে না। যে tailnet-এ network flow logs বাধ্যতামূলক, সেটি আপলোড না করা
  node-গুলোকে থামিয়ে দেয়।
- **Windows-এ CET।** Go runtime hardware-enforced stack protection (CET shadow stacks) সাপোর্ট করে না,
  অথচ .NET ডিফল্টভাবে executable-এর জন্য এটি চালু করে; ফলে process মাঝে মাঝে crash করত। তাই যে
  প্রজেক্টগুলো এই package-কে reference করে, সেগুলোতে package-টি `CetCompat`-কে `false` সেট করে, যা
  executable-এর জন্য এই সুরক্ষা বন্ধ করে দেয়। অন্য host-গুলোতেও এটি চালু করা যাবে না।
- **Windows-এ proxy।** application manifest থাকুক বা না থাকুক, proxy detection সিস্টেমের proxy
  সেটিংসে কনফিগার করা PAC URL উপেক্ষা করে; এটি শুধু automatic discovery (WPAD) চেষ্টা করে। নেটওয়ার্কে
  যদি সেই proxy বাধ্যতামূলক হয়, তাহলে process চালু করার আগে environment variable `HTTPS_PROXY` সেট করুন।
- **HttpClient-এর proxy।** `CreateHttpHandler` থেকে পাওয়া handler-গুলো সিস্টেম ও environment-এর proxy
  উপেক্ষা করে। tailnet-এর কোনো proxy-র মাধ্যমে যেতে হলে handler-এর `Proxy` সেট করুন এবং `UseProxy`-কে
  `true` সেট করুন।
- **tailnet-এর বাইরের গন্তব্য।** `CreateHttpHandler` থেকে পাওয়া handler-গুলো request-কে tailnet-এর
  মধ্যে সীমাবদ্ধ রাখে না। নামগুলো tailnet-এর DNS কনফিগারেশন (MagicDNS, search domains, split DNS, এবং
  global resolvers) দিয়ে resolve করা হয়, আর যে নাম কনফিগারেশনের আওতায় পড়ে না সেটির জন্য host-এর
  resolver ব্যবহার হয়। যে address-কে tailnet route করে না, অর্থাৎ যেটি কোনো peer নয় এবং node-এর গ্রহণ
  করা কোনো subnet route-এর ভেতরেও নয়, সেখানে সংযোগ সরাসরি host-এর নেটওয়ার্ক দিয়ে বেরিয়ে যায় (tsnet
  শুধু Windows-এ ডিফল্টভাবে subnet route গ্রহণ করে)। handler যেহেতু সিস্টেম ও environment-এর proxy
  উপেক্ষা করে, এমন request লোকাল নেটওয়ার্কের প্রয়োজনীয় যেকোনো proxy-ও এড়িয়ে যায়। যে নাম resolve হয়
  না, সেটি `HttpRequestException` দিয়ে ব্যর্থ হয়, যার inner exception একটি `TailscaleException`। সাধারণ
  ওয়েবসাইটের জন্য একটি সাধারণ `HttpClient` ব্যবহার করুন।
- **Linux-এ signal।** Microsoft কোনো .NET process-এ Go runtime হোস্ট করা সাপোর্ট করে না
  (<https://learn.microsoft.com/dotnet/standard/native-interop/abi-support#golang>)। garbage collection
  ও hardware exception-এর জন্য .NET যে signal-গুলো ব্যবহার করে, Go runtime সেগুলোতে হস্তক্ষেপ করে;
  native library x64 ও arm64 (glibc)-এ এর একটি workaround করে। NativeAOT এবং attach করা netcoredbg
  পরীক্ষা করা হয়েছে; অন্য debugger-গুলো পরীক্ষা করা হয়নি। একটি ক্ষেত্র কভার করা হয়নি: `SIGCHLD`, যা
  কোনো child process শেষ হলে আসে, এখনও কোনো goroutine-এর ছোট stack-এ handle হয়ে process-কে crash
  করাতে পারে। stress test-এ এটি arm64-এ কদাচিৎ দেখা গেছে, x64-এ কখনো দেখা যায়নি। এর বাইরে আলাদাভাবে,
  AVX-512 আছে এমন x64 মেশিনে কোনো thread যখন একটি `NullReferenceException` handle করছে, তখন signal
  এলে .NET নিজেই `SIGSEGV` দিয়ে crash করতে পারে, এই package থাকুক বা না থাকুক
  (<https://github.com/dotnet/runtime/issues/138394>)।
- **প্রতি process-এ একটি Go runtime।** একই process-এ Go দিয়ে build করা অন্য কোনো shared library লোড
  করবেন না। native library আনলোড করা যায় না, তাই এই package-কে কোনো collectible `AssemblyLoadContext`-এ
  লোড করবেন না: native library সেটিতে বারবার callback করতে থাকে।
- **TCP।** `ConnectAsync` ও `Listen` প্রয়োজনে node চালু করে। `ConnectAsync` লগইন সম্পূর্ণ হওয়া বা
  cancel হওয়া পর্যন্ত অপেক্ষা করে; `Listen` অপেক্ষা করে না। আগে `UpAsync` কল করুন।
- **WhoIs।** `WhoIsAsync` node-এর বর্তমান network map-এ address-টি খোঁজে, এবং যে address কোনো node-এর
  নয় তার জন্য `null` রিটার্ন করে। `ConnectAsync`-এর মতো এটিও প্রয়োজনে node চালু করে। ACL grants দিয়ে
  দেওয়া capability-গুলো এটি রিটার্ন করে না।
- **UDP।** `BindUdp` node-এর নিজস্ব address-গুলোর একটি নেয়, তাই আগে `UpAsync` কল করুন এবং IPv4 ও IPv6
  আলাদাভাবে bind করুন। peer-দের address করা হয় tailnet IP দিয়ে, MagicDNS নাম দিয়ে নয়। delivery ও ক্রম
  নিশ্চিত নয়। একসঙ্গে শুধু একটি `ReceiveAsync` pending থাকতে পারে; সেটি cancel করলে কোনো datagram
  হারায় না। `UdpClient` ও HTTP/3 অপারেটিং সিস্টেমের socket ব্যবহার করে, তাই এটি ব্যবহার করতে পারে না।
  IPv6 datagram 1232 বাইটের মধ্যে রাখুন: এর চেয়ে বড়গুলো fragment হয়, আর সেই fragment-গুলো tsnet node
  (অন্তত 1.106.4 পর্যন্ত) এবং 1.102-এর চেয়ে পুরোনো Tailscale client ফেলে দেয়। DERP relay দিয়ে গেলে
  প্রায় 32টির বেশি packet-এর burst-এ কিছু packet হারিয়ে যায়, আর প্রায় 40 KB-এর বেশি datagram (32টির
  বেশি fragment) কদাচিৎ পৌঁছায়।
- **ভার্সন।** package-এর ভার্সন হলো এমবেড করা Tailscale-এর ভার্সন, সঙ্গে একটি চতুর্থ অংশ: প্রতিটি
  Tailscale ভার্সন .1 থেকে শুরু হয় (যেমন 1.104.7.1), এবং পরের যে release-গুলো শুধু এই package-এ
  পরিবর্তন আনে সেগুলো সেখান থেকে ক্রমে বাড়ে (1.104.7.2)। এটি SemVer অনুসরণ করে না: যেকোনো release-এ
  breaking API change থাকতে পারে, তাই একটি নির্দিষ্ট (exact) ভার্সন pin করুন। nuget.org-এ শুধু সবচেয়ে
  নতুন ভার্সনটি listed থাকে: কোনো ভার্সন publish করলে পুরোনোগুলো unlist হয়ে যায়, তবে নির্দিষ্ট ভার্সন
  দিয়ে reference করলে সেগুলো এখনও restore হয়।
- **Ephemeral node।** `Ephemeral` সেট করুন এবং একটি ephemeral auth key ব্যবহার করুন; তাহলে node বন্ধ
  হলে ডিভাইসটি সরিয়ে ফেলা হয়। সাধারণ key দিয়ে ডিভাইসটি তালিকায় থেকে যায়, কিন্তু তার node key-এর
  মেয়াদ শেষ হয়ে যায়।
- **Dispose করা।** node বন্ধ না হওয়া পর্যন্ত `Dispose` block করে থাকে, যাতে কয়েক সেকেন্ড লাগতে পারে।
  `await using` ব্যবহার করাই ভালো, বিশেষ করে UI thread-এ।
- **Stream।** শূন্য দৈর্ঘ্যের read সঙ্গে সঙ্গে 0 রিটার্ন করে। `ReadAsync` cancel করলে connection
  ব্যবহারযোগ্য থাকে; `WriteAsync` cancel করলে connection বন্ধ হয়ে যায়, কারণ ডেটার কিছু অংশ হয়তো
  ইতিমধ্যে পাঠানো হয়ে গেছে।

## ডেভেলপমেন্ট

পূর্বশর্ত: .NET 10 SDK, Go 1.27, একটি C compiler (Windows: `scoop install mingw-winlibs`;
macOS: Xcode Command Line Tools; Linux: gcc)।

```
dotnet test Lyrascale.slnx
```

integration test-গুলো বর্তমান platform-এর জন্য শুধু টেস্টে ব্যবহারের একটি native library
(`-tags testcontrol`) build করে এবং একটি in-process control server-এর সঙ্গে দুটি node চালায়; এগুলো
কখনো কোনো আসল tailnet স্পর্শ করে না।

## লাইসেন্স

BSD-3-Clause। native binary-গুলোতে `tailscale.com` এবং অন্যান্য Go module রয়েছে; বিস্তারিত জানতে
`THIRD_PARTY_NOTICES.md` এবং package-এর ভেতরের `licenses/` ফোল্ডারটি দেখুন।

আইকনটি Ahmad Arzaha-র তৈরি [lyra](https://thenounproject.com/icon/lyra-3977270/),
[Noun Project](https://thenounproject.com/) থেকে নেওয়া
([CC BY 3.0](https://creativecommons.org/licenses/by/3.0/)); এটিকে crop ও resize করে গোল কোণযুক্ত
সাদা ব্যাকগ্রাউন্ডে বসানো হয়েছে।