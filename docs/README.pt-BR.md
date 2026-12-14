<p align="center"><img src="../assets/icon.png" alt="Lyrascale" width="128" /></p>

# Lyrascale

[![NuGet](https://img.shields.io/nuget/v/Lyrascale)](https://www.nuget.org/packages/Lyrascale)

[English](../README.md) · [中文](README.zh-TW.md) · [हिन्दी](README.hi.md) · [Español](README.es.md) · [العربية](README.ar.md) · [Français](README.fr.md) · [বাংলা](README.bn.md) · **Português** · [Русский](README.ru.md) · [Bahasa Indonesia](README.id.md)

*Esta página é uma tradução do [README em inglês](../README.md). Se os dois divergirem, vale a versão em inglês.*

> **Não oficial.** Bindings .NET que incorporam um nó Tailscale (tsnet) no próprio processo. Não é
> afiliado à Tailscale Inc. nem endossado por ela. "Tailscale" é uma marca registrada da Tailscale Inc.

Execute um nó Tailscale em espaço de usuário dentro do seu processo .NET: entre em uma tailnet sem
instalar o cliente Tailscale, conecte-se a outras máquinas ou ofereça serviços na tailnet.

## Requisitos

- .NET 10, processo de 64 bits
- win-x64, linux-x64, linux-arm64, osx-arm64; no Linux é necessário glibc 2.28 ou posterior

## Instalação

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

// Oferecer serviços na tailnet
using TailscaleListener listener = server.Listen(8080);
await using TailscaleConnection incoming = await listener.AcceptAsync();

// Quem se conectou: o nó e o usuário por trás de um endereço da tailnet
TailscaleIdentity? peer = await server.WhoIsAsync(incoming.RemoteEndPoint!.Address);
Console.WriteLine($"{peer?.LoginName} on {peer?.NodeName}");

// Conectar-se a outra máquina (nome MagicDNS ou IP da tailnet)
await using TailscaleConnection outgoing = await server.ConnectAsync("other-machine", 22);

// HTTP pela tailnet
using HttpClient http = new(server.CreateHttpHandler());
string body = await http.GetStringAsync("http://other-machine:8080/");

// UDP em um dos endereços do próprio nó
using TailscaleUdpSocket udp = server.BindUdp(server.GetIPAddresses()[0], 9000);
UdpReceiveResult datagram = await udp.ReceiveAsync();
await udp.SendAsync(datagram.Buffer, datagram.RemoteEndPoint);
```

Uma aplicação que usa injeção de dependência pode, em vez disso, registrar o handler com
`services.AddHttpClient("tailnet").ConfigurePrimaryHttpMessageHandler(() => server.CreateHttpHandler())`,
desde que o servidor viva mais que o cliente.

## ASP.NET Core

O pacote `Lyrascale.AspNetCore` serve um aplicativo ASP.NET Core na tailnet:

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

// O endereço da tailnet de quem chama identifica o nó e o usuário por trás dele
app.MapGet("/", async (HttpContext context, TailscaleServer tailnet) =>
    (await tailnet.WhoIsAsync(context.Connection.RemoteIpAddress!))?.LoginName);

await app.RunAsync();
```

`UseTailnet` também registra o nó como serviço singleton, e o aplicativo inicia o nó sem esperar o login. Como qualquer endpoint configurado no código, ele substitui as URLs de `ASPNETCORE_URLS`, `--urls` e `launchSettings.json`. Para escutar também em outro lugar, adicione endpoints com `ConfigureKestrel`, como `kestrel.ListenLocalhost(5000)`; as solicitações que chegam por eles não têm identidade da tailnet, e `WhoIsAsync` retorna `null`. O endpoint da tailnet serve HTTP sem TLS: o WireGuard já criptografa o tráfego da tailnet.

WebSocket e SignalR funcionam normalmente. Em um hub, `Context.GetHttpContext()!.Connection.RemoteIpAddress` é o endereço da tailnet de quem chama. Uma página servida por `https://` não consegue abrir o endpoint `ws://`. Um cliente .NET que acessa o aplicativo pelo próprio nó `server` passa o handler do nó:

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

## O que você precisa saber

- **O nome do host** é obrigatório: letras, dígitos e hifens, no máximo 63 caracteres, sem começar
  nem terminar com hífen. É o nome do dispositivo na tailnet.
- **O diretório de estado** guarda a chave privada do nó; proteja-o. Sem `StateDirectory`, um nó
  `Ephemeral` recebe um diretório temporário que só o usuário atual pode ler, excluído quando o nó é
  fechado (se o processo falhar, o diretório fica para trás). Os outros nós usam `lyrascale/<hostname>`
  em minúsculas dentro do diretório de dados locais de aplicativos do usuário (`%LocalAppData%`,
  `$XDG_DATA_HOME` ou `~/.local/share`, `~/Library/Application Support`), então aplicativos do mesmo
  usuário precisam de nomes de host diferentes. Cada nó no mesmo processo precisa do seu próprio
  diretório.
- **Login.** Sem `AuthKey` e sem estado salvo, `UpAsync` aguarda um login interativo; a URL de login
  é escrita em `Log`.
- **Logs.** Os nós não enviam seus logs para log.tailscale.com, a menos que `UploadLogs` seja `true`.
  O tsnet só consegue desativar o envio para o processo inteiro: assim que qualquer nó do processo
  inicia com `UploadLogs` desativado, nenhum nó envia logs. Uma tailnet que exige logs de fluxo de rede
  interrompe os nós que não enviam logs.
- **CET no Windows.** O runtime do Go não oferece suporte à proteção de pilha imposta por hardware
  (shadow stacks do CET), que o .NET ativa por padrão em executáveis; o processo falharia
  ocasionalmente. Por isso, o pacote define `CetCompat` como `false` nos projetos que o referenciam, o
  que desativa essa proteção no executável. Outros hosts também não devem ativá-la.
- **Proxies no Windows.** A detecção de proxy ignora a URL de PAC definida nas configurações de proxy
  do sistema, com ou sem um manifesto de aplicativo; ela só tenta a descoberta automática (WPAD). Se a
  rede exigir esse proxy, defina a variável de ambiente `HTTPS_PROXY` antes de iniciar o processo.
- **Proxy do HttpClient.** Os handlers de `CreateHttpHandler` ignoram os proxies do sistema e do
  ambiente. Para passar por um proxy na tailnet, defina o `Proxy` do handler e defina `UseProxy` como
  `true`.
- **Destinos fora da tailnet.** Os handlers de `CreateHttpHandler` não limitam as requisições à
  tailnet. Os nomes são resolvidos com a configuração de DNS da tailnet (MagicDNS, domínios de
  pesquisa, split DNS e resolvedores globais), e um nome que a configuração não cobre passa para o
  resolvedor do host. Uma conexão com um endereço que a tailnet não roteia, isto é, que não é um peer
  nem está dentro de uma rota de sub-rede aceita pelo nó, sai diretamente pela rede do host (o tsnet
  aceita rotas de sub-rede por padrão apenas no Windows). Como o handler ignora os proxies do sistema e
  do ambiente, essa requisição também ignora qualquer proxy que a rede local exija. Um nome que não é
  resolvido falha com `HttpRequestException`, cuja exceção interna é uma `TailscaleException`. Use um
  `HttpClient` comum para sites comuns.
- **Sinais no Linux.** A Microsoft não oferece suporte à hospedagem do runtime do Go em um processo
  .NET (<https://learn.microsoft.com/dotnet/standard/native-interop/abi-support#golang>). O runtime do
  Go interfere nos sinais que o .NET usa para a coleta de lixo e para exceções de hardware; a
  biblioteca nativa contorna isso em x64 e arm64 (glibc). NativeAOT e um netcoredbg anexado são
  testados; outros depuradores não. Um caso não é coberto: `SIGCHLD`, que chega quando um processo
  filho termina, ainda pode ser tratado na pilha pequena de uma goroutine e fazer o processo falhar.
  Os testes de estresse encontram isso raramente em arm64 e nunca em x64. À parte disso, em máquinas
  x64 com AVX-512, o próprio .NET pode falhar com `SIGSEGV` quando um sinal chega enquanto uma thread
  está tratando uma `NullReferenceException`, com ou sem este pacote
  (<https://github.com/dotnet/runtime/issues/138394>).
- **Um runtime do Go por processo.** Não carregue outra biblioteca compartilhada compilada em Go no
  mesmo processo. A biblioteca nativa não pode ser descarregada, portanto não carregue este pacote em
  um `AssemblyLoadContext` coletável: a biblioteca nativa continua fazendo callbacks para ele.
- **TCP.** `ConnectAsync` e `Listen` iniciam o nó se necessário. `ConnectAsync` espera até que o login
  seja concluído ou que ele seja cancelado; `Listen` não espera. Chame `UpAsync` primeiro.
- **WhoIs.** `WhoIsAsync` procura o endereço no mapa de rede atual do nó e retorna `null` para um
  endereço que nenhum nó possui. Assim como `ConnectAsync`, ele inicia o nó se necessário. Ele não
  retorna as capabilities concedidas por grants de ACL.
- **UDP.** `BindUdp` recebe um dos endereços do próprio nó, então chame `UpAsync` primeiro e faça o
  bind de IPv4 e IPv6 separadamente. Os peers são endereçados pelo IP da tailnet, não pelo nome
  MagicDNS. A entrega e a ordem não são garantidas. Só um `ReceiveAsync` pode estar pendente por vez;
  cancelá-lo não perde nenhum datagrama. `UdpClient` e HTTP/3 usam sockets do sistema operacional e
  não podem usá-lo. Mantenha os datagramas IPv6 em até 1232 bytes: os maiores são fragmentados, e os
  fragmentos são descartados por nós tsnet (até pelo menos a 1.106.4) e por clientes Tailscale
  anteriores à 1.102. Através de um relay DERP, rajadas de mais de cerca de 32 pacotes perdem parte
  deles, e datagramas acima de cerca de 40 KB (mais de 32 fragmentos) raramente chegam.
- **Versões.** A versão do pacote é a versão do Tailscale incorporado mais uma quarta parte: cada
  versão do Tailscale começa em .1 (como 1.104.7.1), e as versões posteriores que alteram apenas este
  pacote contam a partir daí (1.104.7.2). Ela não segue o SemVer: qualquer versão pode conter
  alterações de API que quebram a compatibilidade, então fixe uma versão exata. Só a versão mais
  recente fica listada no nuget.org: publicar uma versão remove da listagem as mais antigas, que ainda
  são restauradas quando referenciadas pela versão exata.
- **Nós efêmeros.** Defina `Ephemeral` e use uma chave de autenticação efêmera; assim, o dispositivo
  é removido quando o nó é fechado. Com uma chave comum, o dispositivo continua listado, mas a chave do
  nó dele expirou.
- **Descarte.** `Dispose` bloqueia até o nó ser fechado, o que pode levar alguns segundos. Prefira
  `await using`, especialmente em uma thread de UI.
- **Streams.** Uma leitura de comprimento zero retorna 0 imediatamente. Cancelar `ReadAsync` mantém a
  conexão utilizável; cancelar `WriteAsync` a fecha, porque parte dos dados pode já ter sido enviada.

## Desenvolvimento

Pré-requisitos: SDK do .NET 10, Go 1.27, um compilador C (Windows: `scoop install mingw-winlibs`;
macOS: Xcode Command Line Tools; Linux: gcc).

```
dotnet test Lyrascale.slnx
```

Os testes de integração compilam uma biblioteca nativa exclusiva para testes (`-tags testcontrol`)
para a plataforma atual e executam dois nós contra um servidor de controle no próprio processo; eles
nunca acessam uma tailnet real.

## Licença

BSD-3-Clause. Os binários nativos contêm `tailscale.com` e outros módulos Go; veja
`THIRD_PARTY_NOTICES.md` e a pasta `licenses/` no pacote.

O ícone é [lyra](https://thenounproject.com/icon/lyra-3977270/) de Ahmad Arzaha, do
[Noun Project](https://thenounproject.com/)
([CC BY 3.0](https://creativecommons.org/licenses/by/3.0/)), recortado, redimensionado e colocado
sobre um fundo branco arredondado.