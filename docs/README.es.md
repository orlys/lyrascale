<p align="center"><img src="../assets/icon.png" alt="Lyrascale" width="128" /></p>

# Lyrascale

[![NuGet](https://img.shields.io/nuget/v/Lyrascale)](https://www.nuget.org/packages/Lyrascale)

[English](../README.md) · [中文](README.zh-TW.md) · [हिन्दी](README.hi.md) · **Español** · [العربية](README.ar.md) · [Français](README.fr.md) · [বাংলা](README.bn.md) · [Português](README.pt-BR.md) · [Русский](README.ru.md) · [Bahasa Indonesia](README.id.md)

*Esta página es una traducción del [README en inglés](../README.md). Si ambas versiones difieren, prevalece la versión en inglés.*

> **No oficial.** Bindings de .NET que incrustan un nodo de Tailscale (tsnet) en el propio proceso.
> No tiene afiliación con Tailscale Inc. ni cuenta con su respaldo. "Tailscale" es una marca
> registrada de Tailscale Inc.

Permite ejecutar un nodo de Tailscale en espacio de usuario dentro del propio proceso .NET: unirse a
una tailnet sin instalar el cliente de Tailscale, conectarse a otras máquinas u ofrecer servicios en
la tailnet.

## Requisitos

- .NET 10, proceso de 64 bits
- win-x64, linux-x64, linux-arm64, osx-arm64; Linux requiere glibc 2.28 o posterior

## Instalación

```
dotnet add package Lyrascale
```

## Uso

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

// Ofrecer servicios en la tailnet
using TailscaleListener listener = server.Listen(8080);
await using TailscaleConnection incoming = await listener.AcceptAsync();

// Quién se conectó: el nodo y el usuario detrás de una dirección de la tailnet
TailscaleIdentity? peer = await server.WhoIsAsync(incoming.RemoteEndPoint!.Address);
Console.WriteLine($"{peer?.LoginName} on {peer?.NodeName}");

// Conectarse a otra máquina (nombre MagicDNS o IP de la tailnet)
await using TailscaleConnection outgoing = await server.ConnectAsync("other-machine", 22);

// HTTP a través de la tailnet
using HttpClient http = new(server.CreateHttpHandler());
string body = await http.GetStringAsync("http://other-machine:8080/");

// UDP en una de las direcciones propias de este nodo
using TailscaleUdpSocket udp = server.BindUdp(server.GetIPAddresses()[0], 9000);
UdpReceiveResult datagram = await udp.ReceiveAsync();
await udp.SendAsync(datagram.Buffer, datagram.RemoteEndPoint);
```

Una aplicación que usa inyección de dependencias puede, en su lugar, registrar el controlador con
`services.AddHttpClient("tailnet").ConfigurePrimaryHttpMessageHandler(() => server.CreateHttpHandler())`,
siempre que la vida útil del servidor supere la del cliente.

## ASP.NET Core

El paquete `Lyrascale.AspNetCore` sirve una aplicación ASP.NET Core en la tailnet:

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

// La dirección de la tailnet de quien llama identifica el nodo y el usuario detrás de ella
app.MapGet("/", async (HttpContext context, TailscaleServer tailnet) =>
    (await tailnet.WhoIsAsync(context.Connection.RemoteIpAddress!))?.LoginName);

await app.RunAsync();
```

`UseTailnet` también registra el nodo como servicio singleton, y la aplicación inicia el nodo sin esperar al inicio de sesión. Como cualquier punto de conexión configurado en código, reemplaza las URL de `ASPNETCORE_URLS`, `--urls` y `launchSettings.json`. Para escuchar también en otro sitio, hay que agregar puntos de conexión con `ConfigureKestrel`, como `kestrel.ListenLocalhost(5000)`; las solicitudes que llegan por ellos no tienen identidad de la tailnet y `WhoIsAsync` devuelve `null`. El punto de conexión de la tailnet sirve HTTP sin cifrar: WireGuard ya cifra el tráfico de la tailnet.

WebSocket y SignalR funcionan como siempre. En un hub, `Context.GetHttpContext()!.Connection.RemoteIpAddress` es la dirección de la tailnet de quien llama. Una página servida por `https://` no puede abrir el punto de conexión `ws://`. Un cliente .NET que llega a la aplicación a través de su propio nodo `server` pasa el controlador del nodo:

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

## Aspectos a tener en cuenta

- **Nombre de host** (obligatorio): letras, dígitos y guiones, como máximo 63 caracteres, sin
  guion al principio ni al final. Es el nombre del dispositivo en la tailnet.
- **Directorio de estado**: guarda la clave privada del nodo, por lo que hay que protegerlo. Sin
  `StateDirectory`, un nodo `Ephemeral` recibe un directorio temporal que solo puede leer el usuario
  actual y que se elimina cuando el nodo se cierra (si el proceso termina abruptamente, el directorio
  permanece). Los demás nodos usan `lyrascale/<hostname>` en minúsculas dentro del directorio local
  de datos de aplicación del usuario (`%LocalAppData%`, `$XDG_DATA_HOME` o `~/.local/share`,
  `~/Library/Application Support`), por lo que las aplicaciones de un mismo usuario necesitan nombres
  de host distintos. Cada nodo del mismo proceso necesita su propio directorio.
- **Inicio de sesión.** Sin `AuthKey` y sin estado guardado, `UpAsync` espera un inicio de sesión
  interactivo; la URL de inicio de sesión se escribe en `Log`.
- **Registros.** Los nodos no suben sus registros a log.tailscale.com a menos que `UploadLogs` sea
  `true`. tsnet solo puede desactivar la subida para todo el proceso: en cuanto cualquier nodo del
  proceso se inicia con `UploadLogs` desactivado, ningún nodo sube registros. Una tailnet que exige
  registros de flujo de red detiene los nodos que no suben registros.
- **CET en Windows.** El runtime de Go no admite la protección de pila aplicada por hardware (pilas
  de sombra de CET), que .NET habilita de forma predeterminada en los ejecutables; el proceso se
  cerraría inesperadamente de vez en cuando. Por eso, el paquete establece `CetCompat` en `false` en
  los proyectos que lo referencian, lo que desactiva esta protección en el ejecutable. Los demás
  hosts tampoco deben habilitarla.
- **Proxies en Windows.** La detección de proxy ignora la URL de PAC definida en la configuración de
  proxy del sistema, con o sin manifiesto de aplicación; solo intenta la detección automática
  (WPAD). Si la red requiere ese proxy, hay que establecer la variable de entorno `HTTPS_PROXY`
  antes de iniciar el proceso.
- **Proxy de HttpClient.** Los controladores creados por `CreateHttpHandler` ignoran los proxies del
  sistema y los de las variables de entorno. Para pasar por un proxy de la tailnet, hay que asignar
  `Proxy` en el controlador y establecer `UseProxy` en `true`.
- **Destinos fuera de la tailnet.** Los controladores creados por `CreateHttpHandler` no limitan las
  solicitudes a la tailnet. Los nombres se resuelven con la configuración DNS de la tailnet
  (MagicDNS, dominios de búsqueda, split DNS y resolutores globales), y un nombre que la
  configuración no cubre recurre al resolutor del host. Una conexión a una dirección que la tailnet
  no enruta, es decir, que no es un nodo par ni está dentro de una ruta de subred que el nodo acepta,
  sale directamente por la red del host (tsnet acepta rutas de subred de forma predeterminada solo
  en Windows). Como el controlador ignora los proxies del sistema y los de las variables de entorno,
  una solicitud así también omite cualquier proxy que requiera la red local. Un nombre que no se
  resuelve falla con `HttpRequestException`, cuya excepción interna es una `TailscaleException`.
  Para sitios web comunes, conviene usar un `HttpClient` normal.
- **Señales en Linux.** Microsoft no admite hospedar el runtime de Go en un proceso .NET
  (<https://learn.microsoft.com/dotnet/standard/native-interop/abi-support#golang>). El runtime de
  Go interfiere con las señales que .NET usa para la recolección de basura y las excepciones de
  hardware; la biblioteca nativa lo soluciona en x64 y arm64 (glibc). Se han probado NativeAOT y
  netcoredbg asociado al proceso; otros depuradores, no. Hay un caso que no está cubierto: `SIGCHLD`,
  que llega cuando termina un proceso hijo, todavía puede atenderse en la pila pequeña de una
  goroutine y provocar el cierre inesperado del proceso. Las pruebas de estrés lo provocan rara vez
  en arm64 y nunca en x64. Por otra parte, en máquinas x64 con AVX-512, el propio .NET puede
  cerrarse inesperadamente con `SIGSEGV` cuando llega una señal mientras un hilo está manejando una
  `NullReferenceException`, con o sin este paquete
  (<https://github.com/dotnet/runtime/issues/138394>).
- **Un solo runtime de Go por proceso.** No se debe cargar otra biblioteca compartida compilada con
  Go en el mismo proceso. La biblioteca nativa no se puede descargar, así que este paquete no debe
  cargarse en un `AssemblyLoadContext` recolectable: la biblioteca nativa sigue haciendo callbacks
  hacia él.
- **TCP.** `ConnectAsync` y `Listen` inician el nodo si es necesario. `ConnectAsync` espera hasta
  que se completa el inicio de sesión o hasta que se cancela; `Listen` no espera. Hay que llamar
  primero a `UpAsync`.
- **WhoIs.** `WhoIsAsync` busca la dirección en el mapa de red actual del nodo y devuelve `null`
  para una dirección que no pertenece a ningún nodo. Al igual que `ConnectAsync`, inicia el nodo si
  es necesario. No devuelve las capacidades concedidas mediante grants de ACL.
- **UDP.** `BindUdp` recibe una de las direcciones propias del nodo, así que hay que llamar primero
  a `UpAsync` y enlazar IPv4 e IPv6 por separado. A los nodos pares se les indica por su IP de la
  tailnet, no por su nombre MagicDNS. No se garantizan ni la entrega ni el orden. Solo puede haber un
  `ReceiveAsync` pendiente a la vez; cancelarlo no hace perder ningún datagrama. `UdpClient` y
  HTTP/3 usan sockets del sistema operativo y no pueden usarlo. Los datagramas IPv6 no deben superar
  los 1232 bytes: los más grandes se fragmentan, y los fragmentos los descartan los nodos tsnet
  (hasta la versión 1.106.4 como mínimo) y los clientes de Tailscale anteriores a la 1.102. A través
  de un relé DERP, las ráfagas de más de unos 32 paquetes pierden algunos de ellos, y los datagramas
  de más de unos 40 KB (más de 32 fragmentos) rara vez llegan.
- **Versiones.** La versión del paquete es la versión del Tailscale incrustado más un cuarto
  componente: cada versión de Tailscale empieza en .1 (por ejemplo, 1.104.7.1), y las publicaciones
  posteriores que solo cambian este paquete se numeran a partir de ahí (1.104.7.2). No sigue
  SemVer: cualquier publicación puede contener cambios incompatibles en la API, así que conviene
  fijar una versión exacta. Solo la versión más reciente permanece listada en nuget.org: al publicar
  una versión, las anteriores se retiran de la lista, aunque se pueden seguir restaurando si se
  referencian por su versión exacta.
- **Nodos efímeros.** Hay que establecer `Ephemeral` y usar una clave de autenticación efímera; así,
  el dispositivo se elimina cuando el nodo se cierra. Con una clave normal, el dispositivo sigue
  apareciendo en la lista, pero su clave de nodo ha expirado.
- **Liberación de recursos.** `Dispose` se bloquea hasta que el nodo se ha cerrado, lo que puede
  tardar unos segundos. Es preferible `await using`, sobre todo en un hilo de interfaz de usuario.
- **Flujos.** Una lectura de longitud cero devuelve 0 de inmediato. Cancelar `ReadAsync` deja la
  conexión utilizable; cancelar `WriteAsync` la cierra, porque es posible que parte de los datos ya
  se haya enviado.

## Desarrollo

Requisitos previos: SDK de .NET 10, Go 1.27, un compilador de C (Windows: `scoop install mingw-winlibs`;
macOS: Xcode Command Line Tools; Linux: gcc).

```
dotnet test Lyrascale.slnx
```

Las pruebas de integración compilan una biblioteca nativa exclusiva para pruebas (`-tags testcontrol`)
para la plataforma actual y ejecutan dos nodos contra un servidor de control dentro del proceso;
nunca tocan una tailnet real.

## Licencia

BSD-3-Clause. Los binarios nativos contienen `tailscale.com` y otros módulos de Go; véanse
`THIRD_PARTY_NOTICES.md` y la carpeta `licenses/` del paquete.

El icono es [lyra](https://thenounproject.com/icon/lyra-3977270/), de Ahmad Arzaha, de
[Noun Project](https://thenounproject.com/)
([CC BY 3.0](https://creativecommons.org/licenses/by/3.0/)), recortado, redimensionado y colocado
sobre un fondo blanco con esquinas redondeadas.