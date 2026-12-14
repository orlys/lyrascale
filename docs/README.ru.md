<p align="center"><img src="../assets/icon.png" alt="Lyrascale" width="128" /></p>

# Lyrascale

[![NuGet](https://img.shields.io/nuget/v/Lyrascale)](https://www.nuget.org/packages/Lyrascale)

[English](../README.md) · [中文](README.zh-TW.md) · [हिन्दी](README.hi.md) · [Español](README.es.md) · [العربية](README.ar.md) · [Français](README.fr.md) · [বাংলা](README.bn.md) · [Português](README.pt-BR.md) · **Русский** · [Bahasa Indonesia](README.id.md)

*Эта страница — перевод [README на английском](../README.md). Если они расходятся, действует английская версия.*

> **Неофициальный пакет.** Привязки для .NET, которые встраивают узел Tailscale (tsnet) в процесс.
> Проект не связан с Tailscale Inc. и не одобрен ею. «Tailscale» — зарегистрированный товарный знак
> Tailscale Inc.

Запускайте узел Tailscale в пользовательском пространстве (userspace) внутри своего процесса .NET:
подключайтесь к tailnet без установки клиента Tailscale, соединяйтесь с другими машинами или
предоставляйте сервисы в tailnet.

## Требования

- .NET 10, 64-битный процесс
- win-x64, linux-x64, linux-arm64, osx-arm64; для Linux нужна glibc 2.28 или новее

## Установка

```
dotnet add package Lyrascale
```

## Использование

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

// Обслуживание в tailnet
using TailscaleListener listener = server.Listen(8080);
await using TailscaleConnection incoming = await listener.AcceptAsync();

// Кто подключился: узел и пользователь за адресом в tailnet
TailscaleIdentity? peer = await server.WhoIsAsync(incoming.RemoteEndPoint!.Address);
Console.WriteLine($"{peer?.LoginName} on {peer?.NodeName}");

// Подключение к другой машине (имя MagicDNS или IP в tailnet)
await using TailscaleConnection outgoing = await server.ConnectAsync("other-machine", 22);

// HTTP через tailnet
using HttpClient http = new(server.CreateHttpHandler());
string body = await http.GetStringAsync("http://other-machine:8080/");

// UDP на одном из собственных адресов узла
using TailscaleUdpSocket udp = server.BindUdp(server.GetIPAddresses()[0], 9000);
UdpReceiveResult datagram = await udp.ReceiveAsync();
await udp.SendAsync(datagram.Buffer, datagram.RemoteEndPoint);
```

Приложение, использующее внедрение зависимостей, может вместо этого зарегистрировать обработчик через
`services.AddHttpClient("tailnet").ConfigurePrimaryHttpMessageHandler(() => server.CreateHttpHandler())`,
если сервер живёт дольше клиента.

## ASP.NET Core

Пакет `Lyrascale.AspNetCore` позволяет обслуживать приложение ASP.NET Core в tailnet:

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

// Адрес вызывающего в tailnet указывает на узел и пользователя за ним
app.MapGet("/", async (HttpContext context, TailscaleServer tailnet) =>
    (await tailnet.WhoIsAsync(context.Connection.RemoteIpAddress!))?.LoginName);

await app.RunAsync();
```

`UseTailnet` также регистрирует узел как singleton-сервис, а приложение запускает узел, не дожидаясь входа. Как и при любой конечной точке, заданной в коде, URL из `ASPNETCORE_URLS`, `--urls` и `launchSettings.json` при этом не используются. Чтобы слушать и в других местах, добавьте конечные точки через `ConfigureKestrel`, например `kestrel.ListenLocalhost(5000)`; у запросов, пришедших на них, нет удостоверения tailnet, и `WhoIsAsync` возвращает `null`. Конечная точка tailnet обслуживает обычный HTTP: трафик tailnet и так шифруется WireGuard.

WebSocket и SignalR работают как обычно. В хабе `Context.GetHttpContext()!.Connection.RemoteIpAddress` — адрес вызывающего в tailnet. Страница, загруженная по `https://`, не может открыть конечную точку `ws://`. Клиент .NET, который обращается к приложению через собственный узел `server`, передаёт обработчик этого узла:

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

## Что нужно знать

- **Имя хоста** обязательно: латинские буквы, цифры и дефисы, не более 63 символов, без дефиса
  в начале и в конце. Это имя устройства в tailnet.
- **Каталог состояния** хранит закрытый ключ узла; защитите его. Без `StateDirectory` узел с
  `Ephemeral` получает временный каталог, доступный для чтения только текущему пользователю; каталог
  удаляется после закрытия узла (при аварийном завершении процесса он остаётся). Остальные узлы
  используют `lyrascale/<hostname>` в нижнем регистре внутри локального каталога данных приложений
  пользователя (`%LocalAppData%`, `$XDG_DATA_HOME` или `~/.local/share`, `~/Library/Application Support`),
  поэтому приложениям одного пользователя нужны разные имена хостов. Каждому узлу в одном процессе
  нужен собственный каталог.
- **Вход.** Без `AuthKey` и без сохранённого состояния `UpAsync` ожидает интерактивного входа;
  URL для входа записывается в `Log`.
- **Логи.** Узлы не отправляют свои логи на log.tailscale.com, если `UploadLogs` не равно `true`.
  tsnet умеет отключать отправку только для всего процесса сразу: как только любой узел в процессе
  запускается с выключенным `UploadLogs`, логи не отправляет ни один узел. Tailnet, который требует
  журналы сетевых потоков (network flow logs), останавливает узлы, не отправляющие логи.
- **CET в Windows.** Среда выполнения Go не поддерживает аппаратную защиту стека (теневые стеки
  CET), которую .NET по умолчанию включает для исполняемых файлов; процесс время от времени аварийно
  завершался бы. Поэтому пакет устанавливает `CetCompat` в `false` в проектах, которые на него
  ссылаются, и это отключает защиту для исполняемого файла. Другие хост-приложения тоже не должны её
  включать.
- **Прокси в Windows.** Обнаружение прокси игнорирует URL файла PAC, заданный в системных настройках
  прокси, независимо от наличия манифеста приложения; оно пробует только автоматическое обнаружение
  (WPAD). Если сеть требует этот прокси, задайте переменную окружения `HTTPS_PROXY` до запуска
  процесса.
- **Прокси для HttpClient.** Обработчики из `CreateHttpHandler` игнорируют системные прокси и прокси
  из переменных окружения. Чтобы работать через прокси в tailnet, задайте свойство `Proxy` обработчика
  и установите `UseProxy` в `true`.
- **Адреса назначения вне tailnet.** Обработчики из `CreateHttpHandler` не ограничивают запросы
  пределами tailnet. Имена разрешаются по DNS-конфигурации tailnet (MagicDNS, домены поиска, split DNS
  и глобальные резолверы), а для имени, которое конфигурация не покрывает, используется резолвер хоста.
  Соединение с адресом, который tailnet не маршрутизирует, то есть который не является пиром и не входит
  в маршрут подсети, принимаемый узлом, уходит напрямую через сеть хоста (tsnet по умолчанию принимает
  маршруты подсетей только в Windows). Поскольку обработчик игнорирует системные прокси и прокси из
  переменных окружения, такой запрос также обходит любой прокси, которого требует локальная сеть. Если
  имя не удаётся разрешить, выбрасывается `HttpRequestException` с внутренним исключением
  `TailscaleException`. Для обычных веб-сайтов используйте обычный `HttpClient`.
- **Сигналы в Linux.** Microsoft не поддерживает размещение среды выполнения Go в процессе .NET
  (<https://learn.microsoft.com/dotnet/standard/native-interop/abi-support#golang>). Среда выполнения
  Go мешает работе сигналов, которые .NET использует для сборки мусора и аппаратных исключений;
  нативная библиотека обходит эту проблему на x64 и arm64 (glibc). NativeAOT и подключённый netcoredbg
  протестированы, другие отладчики — нет. Один случай не покрыт: `SIGCHLD`, который приходит при
  завершении дочернего процесса, всё ещё может быть обработан на маленьком стеке горутины и привести
  к аварийному завершению процесса. В стресс-тестах это изредка случается на arm64 и ни разу не
  случилось на x64. Отдельно: на машинах x64 с AVX-512 сама .NET может аварийно завершиться с
  `SIGSEGV`, если сигнал приходит, пока поток обрабатывает `NullReferenceException`, независимо от того,
  используется этот пакет или нет (<https://github.com/dotnet/runtime/issues/138394>).
- **Одна среда выполнения Go на процесс.** Не загружайте в тот же процесс другую разделяемую
  библиотеку, собранную на Go. Нативную библиотеку нельзя выгрузить, поэтому не загружайте этот пакет
  в выгружаемый (collectible) `AssemblyLoadContext`: нативная библиотека продолжает выполнять в него
  обратные вызовы.
- **TCP.** `ConnectAsync` и `Listen` при необходимости запускают узел. `ConnectAsync` ждёт, пока вход
  не завершится или вызов не будет отменён; `Listen` не ждёт. Сначала вызовите `UpAsync`.
- **WhoIs.** `WhoIsAsync` ищет адрес в текущей сетевой карте (network map) узла и возвращает `null`
  для адреса, который не принадлежит ни одному узлу. Как и `ConnectAsync`, при необходимости он
  запускает узел. Возможности (capabilities), выданные через гранты ACL (ACL grants), он не возвращает.
- **UDP.** `BindUdp` принимает один из собственных адресов узла, поэтому сначала вызовите `UpAsync`
  и привязывайте IPv4 и IPv6 по отдельности. К пирам обращаются по IP в tailnet, а не по имени
  MagicDNS. Доставка и порядок не гарантируются. Одновременно может ожидать только один
  `ReceiveAsync`; его отмена не приводит к потере датаграмм. `UdpClient` и HTTP/3 используют сокеты
  операционной системы и не могут работать через него. Держите датаграммы IPv6 в пределах 1232 байт:
  более крупные фрагментируются, а фрагменты отбрасываются узлами tsnet (как минимум до 1.106.4) и
  клиентами Tailscale версий ниже 1.102. При передаче через ретранслятор DERP из пачки более чем
  примерно 32 пакетов часть теряется, а датаграммы больше примерно 40 KB (более 32 фрагментов) доходят
  редко.
- **Версии.** Версия пакета — это версия встроенного Tailscale плюс четвёртая часть: для каждой
  версии Tailscale она начинается с .1 (например, 1.104.7.1), а последующие выпуски, которые меняют
  только этот пакет, увеличивают её дальше (1.104.7.2). Нумерация не следует
  SemVer: любой выпуск может содержать ломающие изменения API, поэтому фиксируйте точную версию. На
  nuget.org в списке остаётся только самая новая версия: публикация версии скрывает из списка
  (unlist) более старые, но они по-прежнему восстанавливаются, если ссылаться на точную версию.
- **Эфемерные узлы.** Установите `Ephemeral` и используйте эфемерный ключ авторизации (auth key);
  тогда устройство удаляется при закрытии узла. С обычным ключом устройство остаётся в списке, но
  срок действия его ключа узла уже истёк.
- **Освобождение ресурсов.** `Dispose` блокирует выполнение, пока узел не закроется, что может занять
  несколько секунд. Предпочитайте `await using`, особенно в потоке UI.
- **Потоки данных.** Чтение нулевой длины сразу возвращает 0. Отмена `ReadAsync` оставляет
  соединение пригодным к использованию; отмена `WriteAsync` закрывает его, поскольку часть данных
  могла уже быть отправлена.

## Разработка

Что потребуется: .NET 10 SDK, Go 1.27, компилятор C (Windows: `scoop install mingw-winlibs`;
macOS: Xcode Command Line Tools; Linux: gcc).

```
dotnet test Lyrascale.slnx
```

Интеграционные тесты собирают нативную библиотеку только для тестов (`-tags testcontrol`) под текущую
платформу и запускают два узла с управляющим сервером (control server) внутри процесса; к настоящему
tailnet они никогда не обращаются.

## Лицензия

BSD-3-Clause. Нативные двоичные файлы содержат `tailscale.com` и другие модули Go; см.
`THIRD_PARTY_NOTICES.md` и папку `licenses/` в пакете.

Значок — [lyra](https://thenounproject.com/icon/lyra-3977270/) автора Ahmad Arzaha с
[Noun Project](https://thenounproject.com/)
([CC BY 3.0](https://creativecommons.org/licenses/by/3.0/)); он обрезан, масштабирован и помещён
на белый фон со скруглёнными углами.