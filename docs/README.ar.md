<p align="center"><img src="../assets/icon.png" alt="Lyrascale" width="128" /></p>

# Lyrascale

[![NuGet](https://img.shields.io/nuget/v/Lyrascale)](https://www.nuget.org/packages/Lyrascale)

[English](../README.md) · [中文](README.zh-TW.md) · [हिन्दी](README.hi.md) · [Español](README.es.md) · **العربية** · [Français](README.fr.md) · [বাংলা](README.bn.md) · [Português](README.pt-BR.md) · [Русский](README.ru.md) · [Bahasa Indonesia](README.id.md)

*هذه الصفحة مترجمة من [ملف README الإنجليزي](../README.md)، وعند وجود اختلاف بين النسختين تُعتمد النسخة الإنجليزية.*

> **غير رسمية.** روابط .NET (bindings) تُضمِّن عقدة Tailscale (tsnet) داخل العملية نفسها. غير تابعة لشركة
> Tailscale Inc. ولا معتمدة منها. «Tailscale» علامة تجارية مسجلة لشركة Tailscale Inc.

شغّل عقدة Tailscale تعمل في مساحة المستخدم داخل عملية .NET الخاصة بك: انضم إلى tailnet دون تثبيت عميل
Tailscale، أو اتصل بأجهزة أخرى، أو قدّم خدمات على الـ tailnet.

## المتطلبات

- بيئة .NET 10، وعملية 64 بت
- المنصات: win-x64، linux-x64، linux-arm64، osx-arm64؛ ويحتاج Linux إلى glibc 2.28 أو أحدث

## التثبيت

```
dotnet add package Lyrascale
```

## الاستخدام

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

// تقديم خدمات على الـ tailnet
using TailscaleListener listener = server.Listen(8080);
await using TailscaleConnection incoming = await listener.AcceptAsync();

// من اتصل: العقدة والمستخدم وراء عنوان في الـ tailnet
TailscaleIdentity? peer = await server.WhoIsAsync(incoming.RemoteEndPoint!.Address);
Console.WriteLine($"{peer?.LoginName} on {peer?.NodeName}");

// الاتصال بجهاز آخر (اسم MagicDNS أو عنوان IP في الـ tailnet)
await using TailscaleConnection outgoing = await server.ConnectAsync("other-machine", 22);

// HTTP عبر الـ tailnet
using HttpClient http = new(server.CreateHttpHandler());
string body = await http.GetStringAsync("http://other-machine:8080/");

// UDP على أحد عناوين هذه العقدة
using TailscaleUdpSocket udp = server.BindUdp(server.GetIPAddresses()[0], 9000);
UdpReceiveResult datagram = await udp.ReceiveAsync();
await udp.SendAsync(datagram.Buffer, datagram.RemoteEndPoint);
```

يمكن للتطبيق الذي يستخدم حقن التبعيات (dependency injection) أن يسجّل المعالج بدلًا من ذلك عبر
`services.AddHttpClient("tailnet").ConfigurePrimaryHttpMessageHandler(() => server.CreateHttpHandler())`
ما دام عمر الخادم أطول من عمر العميل.

## ASP.NET Core

تتيح حزمة `Lyrascale.AspNetCore` تقديم تطبيق ASP.NET Core على الـ tailnet:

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

// عنوان المتصل في الـ tailnet يحدد العقدة والمستخدم وراءه
app.MapGet("/", async (HttpContext context, TailscaleServer tailnet) =>
    (await tailnet.WhoIsAsync(context.Connection.RemoteIpAddress!))?.LoginName);

await app.RunAsync();
```

يسجّل `UseTailnet` العقدة أيضًا كخدمة singleton، ويشغّل التطبيق العقدة دون انتظار تسجيل الدخول. ومثل أي نقطة نهاية تُضبط في الكود، يحل محل عناوين URL المأخوذة من `ASPNETCORE_URLS` و`--urls` و`launchSettings.json`. للاستماع في مكان آخر أيضًا، أضف نقاط نهاية عبر `ConfigureKestrel`، مثل `kestrel.ListenLocalhost(5000)`؛ والطلبات التي تصل عبرها ليست لها هوية في الـ tailnet، ويعيد `WhoIsAsync` القيمة `null`. تقدّم نقطة نهاية الـ tailnet بروتوكول HTTP العادي: فـ WireGuard يشفّر حركة مرور الـ tailnet أصلًا.

يعمل WebSocket وSignalR كالمعتاد. داخل الـ hub يكون `Context.GetHttpContext()!.Connection.RemoteIpAddress` هو عنوان المتصل في الـ tailnet. لا تستطيع صفحة مقدَّمة عبر `https://` فتح نقطة النهاية `ws://`. أما عميل .NET الذي يصل إلى التطبيق عبر عقدته الخاصة `server` فيمرّر معالج العقدة:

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

## أمور ينبغي معرفتها

- **اسم المضيف** إلزامي: أحرف وأرقام وشرطات، بحد أقصى 63 حرفًا، ولا يبدأ بشرطة ولا ينتهي بها. وهو اسم الجهاز
  على الـ tailnet.
- **دليل الحالة** يحفظ المفتاح الخاص للعقدة؛ فاحمِه. في غياب `StateDirectory` تحصل العقدة ذات الخيار
  `Ephemeral` على دليل مؤقت لا يقرؤه إلا المستخدم الحالي، ويُحذف بمجرد إغلاق العقدة (لكنه يبقى إذا تعطلت
  العملية). أما العقد الأخرى فتستخدم `lyrascale/<hostname>` بأحرف صغيرة داخل دليل بيانات التطبيقات المحلية
  للمستخدم (`%LocalAppData%`، `$XDG_DATA_HOME` أو `~/.local/share`، `~/Library/Application Support`)، لذا تحتاج
  تطبيقات المستخدم نفسه إلى أسماء مضيف مختلفة. وتحتاج كل عقدة في العملية نفسها إلى دليل خاص بها.
- **تسجيل الدخول.** في غياب `AuthKey` وغياب حالة محفوظة، ينتظر `UpAsync` تسجيل دخول تفاعليًا؛ ويُكتب رابط تسجيل
  الدخول إلى `Log`.
- **السجلات.** لا ترفع العقد سجلاتها إلى log.tailscale.com ما لم تكن قيمة `UploadLogs` هي `true`. ولا يستطيع
  tsnet إيقاف الرفع إلا للعملية كلها: فبمجرد أن تبدأ أي عقدة في العملية والخيار `UploadLogs` معطّل، لا ترفع أي
  عقدة سجلاتها. والـ tailnet التي تشترط سجلات تدفق الشبكة (network flow logs) توقف العقد التي لا ترفع سجلاتها.
- **حماية CET على Windows.** لا يدعم وقت تشغيل Go حماية المكدس المفروضة على مستوى العتاد (مكدسات الظل في CET)،
  التي تفعّلها .NET للملفات التنفيذية افتراضيًا؛ وإلا لتعطلت العملية من حين لآخر. لذلك تضبط الحزمة `CetCompat`
  على `false` في المشاريع التي تضيفها مرجعًا، ما يعطّل هذه الحماية للملف التنفيذي. ويجب ألا تفعّلها البرامج
  المضيفة الأخرى أيضًا.
- **الوكيل (proxy) على Windows.** يتجاهل اكتشاف الوكيل عنوان URL لملف PAC المضبوط في إعدادات الوكيل في النظام،
  سواء وُجد بيان للتطبيق (application manifest) أم لا؛ ولا يجرّب إلا الاكتشاف التلقائي (WPAD). إذا كانت الشبكة
  تتطلب ذلك الوكيل، فاضبط متغير البيئة `HTTPS_PROXY` قبل بدء العملية.
- **الوكيل في HttpClient.** تتجاهل المعالجات الناتجة من `CreateHttpHandler` الوكيل المضبوط في النظام وفي متغيرات
  البيئة. للمرور عبر وكيل على الـ tailnet، اضبط الخاصية `Proxy` للمعالج واضبط `UseProxy` على `true`.
- **الوجهات خارج الـ tailnet.** لا تقصر المعالجات الناتجة من `CreateHttpHandler` الطلبات على الـ tailnet. تُحلّ
  الأسماء وفق إعدادات DNS الخاصة بالـ tailnet (MagicDNS، ونطاقات البحث، وتقسيم DNS (split DNS)، والمحلّلات
  العامة)، والاسم الذي لا تغطيه هذه الإعدادات يُحال إلى محلّل DNS الخاص بالمضيف. أما الاتصال بعنوان لا توجّهه
  الـ tailnet، أي عنوان لا يخص نظيرًا ولا يقع داخل مسار شبكة فرعية (subnet route) تقبله العقدة، فيخرج مباشرة
  عبر شبكة المضيف (يقبل tsnet مسارات الشبكات الفرعية افتراضيًا على Windows فقط). ولأن المعالج يتجاهل الوكيل
  المضبوط في النظام وفي متغيرات البيئة، فإن مثل هذا الطلب يتخطى أيضًا أي وكيل تشترطه الشبكة المحلية. والاسم
  الذي يتعذر حلّه يفشل بالاستثناء `HttpRequestException`، ويكون استثناؤه الداخلي من النوع
  `TailscaleException`. استخدم `HttpClient` عاديًا للمواقع العادية.
- **الإشارات على Linux.** لا تدعم Microsoft استضافة وقت تشغيل Go داخل عملية .NET
  (<https://learn.microsoft.com/dotnet/standard/native-interop/abi-support#golang>). إذ يتداخل وقت تشغيل Go مع
  الإشارات التي تستخدمها .NET لجمع البيانات المهملة (garbage collection) ولاستثناءات العتاد؛ وتتحايل المكتبة
  الأصلية على ذلك على x64 وarm64 (glibc). وقد اختُبر NativeAOT واختُبر netcoredbg مُرفقًا بالعملية؛ أما مصححات
  الأخطاء الأخرى فلم تُختبر. وهناك حالة واحدة غير مغطاة: الإشارة `SIGCHLD`، التي تصل عند خروج عملية فرعية، قد
  تظل تُعالَج على المكدس الصغير لإحدى الـ goroutine فتتعطل العملية. وقد صادفت اختبارات الإجهاد ذلك نادرًا على
  arm64 ولم تصادفه قط على x64. وبمعزل عن ذلك، على أجهزة x64 التي تدعم AVX-512، قد تتعطل .NET نفسها بالإشارة
  `SIGSEGV` عندما تصل إشارة بينما يعالج خيطٌ استثناء `NullReferenceException`، سواء استُخدمت هذه الحزمة أم لا
  (<https://github.com/dotnet/runtime/issues/138394>).
- **وقت تشغيل Go واحد لكل عملية.** لا تحمّل مكتبة مشتركة أخرى مبنية بلغة Go في العملية نفسها. ولا يمكن إلغاء
  تحميل المكتبة الأصلية، لذا لا تحمّل هذه الحزمة في `AssemblyLoadContext` قابل للجمع (collectible): فالمكتبة
  الأصلية تواصل الاستدعاء الرجعي إليها.
- **بروتوكول TCP.** يبدأ `ConnectAsync` و`Listen` تشغيل العقدة عند الحاجة. ينتظر `ConnectAsync` حتى يكتمل تسجيل
  الدخول أو يُلغى الاستدعاء؛ أما `Listen` فلا ينتظر. استدعِ `UpAsync` أولًا.
- **استعلام WhoIs.** يبحث `WhoIsAsync` عن العنوان في خريطة الشبكة الحالية للعقدة، ويعيد `null` للعنوان الذي لا
  يخص أي عقدة. ومثل `ConnectAsync`، يبدأ تشغيل العقدة عند الحاجة. ولا يعيد الصلاحيات (capabilities) الممنوحة
  عبر ACL grants.
- **بروتوكول UDP.** يأخذ `BindUdp` أحد عناوين العقدة نفسها، لذا استدعِ `UpAsync` أولًا واربط IPv4 وIPv6 كلًا على
  حدة. تُخاطَب النظائر بعنوان IP في الـ tailnet، لا باسم MagicDNS. لا يُضمن التسليم ولا الترتيب. لا يُسمح إلا
  باستدعاء `ReceiveAsync` واحد معلّق في كل مرة؛ وإلغاؤه لا يُفقد أي مخطط بيانات (datagram). يستخدم `UdpClient`
  وHTTP/3 مقابس نظام التشغيل ولا يمكنهما استخدامه. اجعل مخططات بيانات IPv6 في حدود 1232 بايت: فالأكبر منها
  تُجزّأ، وتُسقط أجزاءَها عقدُ tsnet (حتى الإصدار 1.106.4 على الأقل) وعملاءُ Tailscale الأقدم من 1.102. وعبر
  مُرحِّل DERP، تفقد الدفعات التي تزيد على نحو 32 حزمة بعضًا منها، ونادرًا ما تصل مخططات البيانات التي تتجاوز
  نحو 40 KB (أكثر من 32 جزءًا).
- **الإصدارات.** رقم إصدار الحزمة هو إصدار Tailscale المضمَّن مضافًا إليه جزء رابع: يبدأ الجزء الرابع لكل إصدار
  من Tailscale بالرقم 1 (مثل 1.104.7.1)، والإصدارات اللاحقة التي لا تغيّر إلا هذه الحزمة تتزايد بدءًا من هناك
  (1.104.7.2). ولا يتبع الترقيم SemVer: فقد يحتوي أي إصدار على تغييرات كاسرة في الواجهة البرمجية (API)، لذا
  ثبّت إصدارًا محددًا بدقة. لا يبقى مُدرجًا على nuget.org إلا أحدث إصدار: فنشر إصدار ما يُلغي إدراج (unlist)
  الإصدارات الأقدم، التي تظل قابلة للاستعادة (restore) عند الإشارة إليها برقم إصدارها الدقيق.
- **العقد المؤقتة (Ephemeral).** اضبط `Ephemeral` واستخدم مفتاح مصادقة مؤقتًا (ephemeral auth key)؛ عندها
  يُزال الجهاز عند إغلاق العقدة. أما مع مفتاح عادي فيبقى الجهاز مُدرجًا لكن مفتاح العقدة يكون قد انتهت صلاحيته.
- **التخلّص (Disposing).** يحجب `Dispose` التنفيذ حتى تُغلق العقدة، وقد يستغرق ذلك بضع ثوانٍ. فضّل
  `await using`، خاصة على خيط واجهة المستخدم.
- **التدفقات (Streams).** القراءة بطول صفري تعيد 0 فورًا. إلغاء `ReadAsync` يُبقي الاتصال صالحًا للاستخدام؛ أما
  إلغاء `WriteAsync` فيُغلقه، لأن جزءًا من البيانات ربما يكون قد أُرسل.

## التطوير

المتطلبات المسبقة: .NET 10 SDK، وGo 1.27، ومترجم C (Windows: `scoop install mingw-winlibs`؛
macOS: Xcode Command Line Tools؛ Linux: gcc).

```
dotnet test Lyrascale.slnx
```

تبني اختبارات التكامل مكتبة أصلية مخصّصة للاختبار فقط (`-tags testcontrol`) للمنصة الحالية، وتشغّل عقدتين
مقابل خادم تحكم (control server) داخل العملية؛ ولا تلمس أبدًا أي tailnet حقيقية.

## الترخيص

رخصة BSD-3-Clause. تحتوي الملفات الثنائية الأصلية على `tailscale.com` ووحدات Go أخرى؛ راجع
`THIRD_PARTY_NOTICES.md` ومجلد `licenses/` في الحزمة.

الأيقونة هي [lyra](https://thenounproject.com/icon/lyra-3977270/) من تصميم Ahmad Arzaha من
[Noun Project](https://thenounproject.com/)
([CC BY 3.0](https://creativecommons.org/licenses/by/3.0/))، وقد قُصّت وغُيّر حجمها ووُضعت على خلفية بيضاء
مستديرة الزوايا.