<p align="center"><img src="../assets/icon.png" alt="Lyrascale" width="128" /></p>

# Lyrascale

[![NuGet](https://img.shields.io/nuget/v/Lyrascale)](https://www.nuget.org/packages/Lyrascale)

[English](../README.md) · [中文](README.zh-TW.md) · **हिन्दी** · [Español](README.es.md) · [العربية](README.ar.md) · [Français](README.fr.md) · [বাংলা](README.bn.md) · [Português](README.pt-BR.md) · [Русский](README.ru.md) · [Bahasa Indonesia](README.id.md)

*यह पेज [अंग्रेज़ी README](../README.md) का अनुवाद है। दोनों में अंतर होने पर अंग्रेज़ी संस्करण ही मान्य होगा।*

> **अनाधिकारिक।** ये .NET bindings एक Tailscale node (tsnet) को in-process embed करती हैं। इनका Tailscale Inc. से कोई संबंध नहीं है, और न ही Tailscale Inc. ने इनका समर्थन किया है। "Tailscale", Tailscale Inc. का पंजीकृत ट्रेडमार्क (registered trademark) है।

अपने .NET process के अंदर एक userspace Tailscale node चलाएँ: Tailscale client install किए बिना किसी tailnet से जुड़ें, दूसरी machines से connect करें, या tailnet पर serve करें।

## आवश्यकताएँ

- .NET 10, 64-bit process
- win-x64, linux-x64, linux-arm64, osx-arm64; Linux पर glibc 2.28 या उसके बाद का संस्करण चाहिए

## इंस्टॉलेशन

```
dotnet add package Lyrascale
```

## उपयोग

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

// tailnet पर serve करें
using TailscaleListener listener = server.Listen(8080);
await using TailscaleConnection incoming = await listener.AcceptAsync();

// किसने connect किया: tailnet address के पीछे का node और user
TailscaleIdentity? peer = await server.WhoIsAsync(incoming.RemoteEndPoint!.Address);
Console.WriteLine($"{peer?.LoginName} on {peer?.NodeName}");

// दूसरी machine से connect करें (MagicDNS नाम या tailnet IP)
await using TailscaleConnection outgoing = await server.ConnectAsync("other-machine", 22);

// tailnet पर HTTP
using HttpClient http = new(server.CreateHttpHandler());
string body = await http.GetStringAsync("http://other-machine:8080/");

// इस node के अपने किसी address पर UDP
using TailscaleUdpSocket udp = server.BindUdp(server.GetIPAddresses()[0], 9000);
UdpReceiveResult datagram = await udp.ReceiveAsync();
await udp.SendAsync(datagram.Buffer, datagram.RemoteEndPoint);
```

जो application dependency injection का उपयोग करती है, वह इसके बजाय handler को
`services.AddHttpClient("tailnet").ConfigurePrimaryHttpMessageHandler(() => server.CreateHttpHandler())`
से register कर सकती है, बशर्ते server का lifetime client से लंबा हो।

## ASP.NET Core

`Lyrascale.AspNetCore` package एक ASP.NET Core app को tailnet पर serve करता है:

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

// caller का tailnet address उसके पीछे का node और user बताता है
app.MapGet("/", async (HttpContext context, TailscaleServer tailnet) =>
    (await tailnet.WhoIsAsync(context.Connection.RemoteIpAddress!))?.LoginName);

await app.RunAsync();
```

`UseTailnet` node को singleton service के रूप में भी register करता है, और app login की प्रतीक्षा किए बिना node को start करता है। code में set किए गए किसी भी endpoint की तरह, यह `ASPNETCORE_URLS`, `--urls` और `launchSettings.json` के URLs की जगह ले लेता है। कहीं और भी listen करने के लिए `ConfigureKestrel` से endpoints जोड़ें, जैसे `kestrel.ListenLocalhost(5000)`; उन endpoints पर आने वाले requests की कोई tailnet identity नहीं होती, और `WhoIsAsync` `null` लौटाता है। tailnet endpoint सादा HTTP serve करता है: tailnet traffic को WireGuard पहले से encrypt करता है।

WebSocket और SignalR हमेशा की तरह काम करते हैं। hub में `Context.GetHttpContext()!.Connection.RemoteIpAddress` caller का tailnet address होता है। `https://` से serve हुआ page `ws://` endpoint नहीं खोल सकता। जो .NET client अपने node `server` के ज़रिए app तक पहुँचता है, वह node का handler पास करता है:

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

## जानने योग्य बातें

- **होस्टनेम** अनिवार्य है: इसमें केवल अक्षर (letters), अंक और hyphen हो सकते हैं, अधिकतम 63 characters, और यह hyphen से शुरू या ख़त्म नहीं हो सकता। यही tailnet पर device का नाम होता है।
- **State directory** में node की private key रहती है; इसे सुरक्षित रखें। `StateDirectory` के बिना, `Ephemeral` node को एक अस्थायी directory मिलती है जिसे केवल वर्तमान user पढ़ सकता है, और node बंद होते ही वह delete हो जाती है (crash हुआ process उसे पीछे छोड़ देता है)। बाकी nodes, user की local application data directory (`%LocalAppData%`, `$XDG_DATA_HOME` या `~/.local/share`, `~/Library/Application Support`) के अंदर lower case में `lyrascale/<hostname>` का उपयोग करते हैं, इसलिए एक ही user की अलग-अलग apps को अलग-अलग होस्टनेम चाहिए। एक ही process के हर node को अपनी अलग directory चाहिए।
- **लॉगिन।** `AuthKey` के बिना और सहेजी गई state के बिना, `UpAsync` एक interactive login की प्रतीक्षा करता है; login URL `Log` में लिखा जाता है।
- **लॉग।** जब तक `UploadLogs` `true` न हो, nodes अपने logs log.tailscale.com पर upload नहीं करते। tsnet upload को केवल पूरे process के लिए बंद कर सकता है: process में जैसे ही कोई भी node `UploadLogs` बंद रखकर start होता है, फिर कोई भी node upload नहीं करता। जिस tailnet में network flow logs अनिवार्य हैं, वह upload न करने वाले nodes को रोक देता है।
- **Windows पर CET।** Go runtime hardware-enforced stack protection (CET shadow stacks) को support नहीं करता, जिसे .NET executables के लिए default रूप से enable करता है; इससे process कभी-कभी crash हो जाता। इसलिए यह package, उसे reference करने वाले projects में `CetCompat` को `false` पर set करता है, जिससे executable के लिए यह protection बंद हो जाती है। दूसरे hosts को भी इसे enable नहीं करना चाहिए।
- **Windows पर proxy।** Proxy detection, system proxy settings में configure किए गए PAC URL को अनदेखा करता है, चाहे application manifest हो या न हो; यह केवल automatic discovery (WPAD) आज़माता है। अगर network के लिए वही proxy ज़रूरी है, तो process start करने से पहले environment variable `HTTPS_PROXY` set करें।
- **HttpClient का proxy।** `CreateHttpHandler` से मिले handlers, system और environment proxies को अनदेखा करते हैं। tailnet पर किसी proxy से होकर जाने के लिए handler का `Proxy` set करें और `UseProxy` को `true` पर set करें।
- **tailnet के बाहर के destinations।** `CreateHttpHandler` से मिले handlers, requests को tailnet तक सीमित नहीं करते। नाम tailnet के DNS configuration (MagicDNS, search domains, split DNS, और global resolvers) से resolve किए जाते हैं, और जो नाम इस configuration में शामिल नहीं है, उसके लिए host के resolver का उपयोग होता है। ऐसे address से connection, जिसे tailnet route नहीं करता, यानी जो न तो कोई peer है और न ही node द्वारा स्वीकार किए गए किसी subnet route के अंदर है, सीधे host के network से बाहर जाता है (tsnet default रूप से केवल Windows पर subnet routes स्वीकार करता है)। क्योंकि handler system और environment proxies को अनदेखा करता है, ऐसा request local network के लिए ज़रूरी किसी भी proxy को भी bypass कर देता है। जो नाम resolve नहीं होता, वह `HttpRequestException` के साथ fail होता है, जिसका inner exception एक `TailscaleException` होता है। सामान्य websites के लिए एक regular `HttpClient` का उपयोग करें।
- **Linux पर signals।** Microsoft किसी .NET process में Go runtime को host करना support नहीं करता (<https://learn.microsoft.com/dotnet/standard/native-interop/abi-support#golang>)। Go runtime उन signals में दख़ल देता है जिनका उपयोग .NET garbage collection और hardware exceptions के लिए करता है; native library x64 और arm64 (glibc) पर इसका workaround करती है। NativeAOT और attached netcoredbg के साथ test किया गया है; दूसरे debuggers के साथ नहीं। एक case cover नहीं होता: `SIGCHLD`, जो किसी child process के exit होने पर आता है, अब भी किसी goroutine के छोटे stack पर handle होकर process को crash कर सकता है। Stress tests में यह arm64 पर कभी-कभार ही होता है और x64 पर कभी नहीं। इससे अलग, AVX-512 वाली x64 machines पर, जब कोई thread `NullReferenceException` handle कर रहा हो और उसी दौरान कोई signal आ जाए, तो .NET ख़ुद `SIGSEGV` के साथ crash हो सकता है, चाहे यह package इस्तेमाल हो या न हो (<https://github.com/dotnet/runtime/issues/138394>)।
- **हर process में केवल एक Go runtime।** उसी process में Go से build की गई कोई दूसरी shared library load न करें। Native library को unload नहीं किया जा सकता, इसलिए इस package को collectible `AssemblyLoadContext` में load न करें: native library उसमें callback करती रहती है।
- **TCP।** `ConnectAsync` और `Listen` ज़रूरत होने पर node को start करते हैं। `ConnectAsync` तब तक इंतज़ार करता है जब तक login पूरा न हो जाए या उसे cancel न कर दिया जाए; `Listen` इंतज़ार नहीं करता। पहले `UpAsync` call करें।
- **WhoIs।** `WhoIsAsync` node के मौजूदा network map में address खोजता है, और जिस address वाला कोई node नहीं है उसके लिए `null` लौटाता है। `ConnectAsync` की तरह, यह ज़रूरत होने पर node को start करता है। यह ACL grants द्वारा दी गई capabilities नहीं लौटाता।
- **UDP।** `BindUdp` node के अपने addresses में से एक लेता है, इसलिए पहले `UpAsync` call करें और IPv4 और IPv6 को अलग-अलग bind करें। Peers को tailnet IP से address किया जाता है, MagicDNS name से नहीं। Delivery और order की कोई guarantee नहीं है। एक समय में केवल एक `ReceiveAsync` pending रह सकता है; उसे cancel करने पर कोई datagram नहीं खोता। `UdpClient` और HTTP/3 operating system के sockets का उपयोग करते हैं, इसलिए वे इसका उपयोग नहीं कर सकते। IPv6 datagrams को 1232 bytes के भीतर रखें: इससे बड़े datagrams fragment होते हैं, और उन fragments को tsnet nodes (कम से कम 1.106.4 तक) और 1.102 से पुराने Tailscale clients drop कर देते हैं। DERP relay के ज़रिए, लगभग 32 से ज़्यादा packets के bursts में कुछ packets खो जाते हैं, और लगभग 40 KB से बड़े datagrams (32 से ज़्यादा fragments) शायद ही कभी पहुँचते हैं।
- **संस्करण।** Package का version, embedded Tailscale का version और उसके बाद एक चौथा भाग होता है: हर Tailscale version .1 से शुरू होता है (जैसे 1.104.7.1), और बाद की releases जो केवल इस package को बदलती हैं, वहाँ से आगे गिनती बढ़ाती हैं (1.104.7.2)। यह SemVer का पालन नहीं करता: किसी भी release में breaking API changes हो सकते हैं, इसलिए एक exact version pin करें। nuget.org पर केवल सबसे नया version listed रहता है: कोई version publish करने पर पुराने versions unlist हो जाते हैं, हालाँकि उनके exact version से reference करने पर वे अब भी restore होते हैं।
- **Ephemeral nodes।** `Ephemeral` set करें और एक ephemeral auth key का उपयोग करें; तब node बंद होने पर device हटा दिया जाता है। Regular key के साथ device list में बना रहता है, लेकिन उसकी node key expire हो चुकी होती है।
- **Dispose करना।** `Dispose` तब तक block करता है जब तक node बंद न हो जाए, जिसमें कुछ seconds लग सकते हैं। `await using` को प्राथमिकता दें, ख़ासकर UI thread पर।
- **Streams।** Zero-length read तुरंत 0 लौटाता है। `ReadAsync` को cancel करने पर connection उपयोग के लायक बना रहता है; `WriteAsync` को cancel करने पर connection बंद हो जाता है, क्योंकि data का कुछ हिस्सा भेजा जा चुका हो सकता है।

## डेवलपमेंट

पूर्व-आवश्यकताएँ: .NET 10 SDK, Go 1.27, एक C compiler (Windows: `scoop install mingw-winlibs`; macOS: Xcode Command Line Tools; Linux: gcc)।

```
dotnet test Lyrascale.slnx
```

Integration tests मौजूदा platform के लिए एक test-only native library (`-tags testcontrol`) build करते हैं और दो nodes को एक in-process control server के साथ चलाते हैं; वे कभी किसी असली tailnet को नहीं छूते।

## लाइसेंस

BSD-3-Clause। Native binaries में `tailscale.com` और दूसरे Go modules शामिल हैं; package में `THIRD_PARTY_NOTICES.md` और `licenses/` folder देखें।

आइकन [Noun Project](https://thenounproject.com/) से Ahmad Arzaha का [lyra](https://thenounproject.com/icon/lyra-3977270/) है ([CC BY 3.0](https://creativecommons.org/licenses/by/3.0/)), जिसे crop और resize करके एक सफ़ेद rounded background पर रखा गया है।