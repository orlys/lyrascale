<p align="center"><img src="../assets/icon.png" alt="Lyrascale" width="128" /></p>

# Lyrascale

[![NuGet](https://img.shields.io/nuget/v/Lyrascale)](https://www.nuget.org/packages/Lyrascale)

[English](../README.md) · [中文](README.zh-TW.md) · [हिन्दी](README.hi.md) · [Español](README.es.md) · [العربية](README.ar.md) · **Français** · [বাংলা](README.bn.md) · [Português](README.pt-BR.md) · [Русский](README.ru.md) · [Bahasa Indonesia](README.id.md)

*Cette page est une traduction du [README anglais](../README.md). En cas de divergence, la version anglaise fait foi.*

> **Non officiel.** Bindings .NET qui intègrent un nœud Tailscale (tsnet) dans le processus. Ni affilié à
> Tailscale Inc., ni approuvé par celle-ci. « Tailscale » est une marque déposée de Tailscale Inc.

Exécutez un nœud Tailscale en espace utilisateur dans votre processus .NET : rejoignez un tailnet sans
installer le client Tailscale, connectez-vous à d'autres machines ou proposez des services sur le tailnet.

## Prérequis

- .NET 10, processus 64 bits
- win-x64, linux-x64, linux-arm64, osx-arm64 ; Linux nécessite glibc 2.28 ou une version ultérieure

## Installation

```
dotnet add package Lyrascale
```

## Utilisation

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

// Proposer des services sur le tailnet
using TailscaleListener listener = server.Listen(8080);
await using TailscaleConnection incoming = await listener.AcceptAsync();

// Qui s'est connecté : le nœud et l'utilisateur derrière une adresse du tailnet
TailscaleIdentity? peer = await server.WhoIsAsync(incoming.RemoteEndPoint!.Address);
Console.WriteLine($"{peer?.LoginName} on {peer?.NodeName}");

// Se connecter à une autre machine (nom MagicDNS ou IP du tailnet)
await using TailscaleConnection outgoing = await server.ConnectAsync("other-machine", 22);

// HTTP via le tailnet
using HttpClient http = new(server.CreateHttpHandler());
string body = await http.GetStringAsync("http://other-machine:8080/");

// UDP sur l'une des adresses de ce nœud
using TailscaleUdpSocket udp = server.BindUdp(server.GetIPAddresses()[0], 9000);
UdpReceiveResult datagram = await udp.ReceiveAsync();
await udp.SendAsync(datagram.Buffer, datagram.RemoteEndPoint);
```

Une application qui utilise l'injection de dépendances peut plutôt enregistrer le gestionnaire avec
`services.AddHttpClient("tailnet").ConfigurePrimaryHttpMessageHandler(() => server.CreateHttpHandler())`,
à condition que le serveur vive plus longtemps que le client.

## ASP.NET Core

Le paquet `Lyrascale.AspNetCore` sert une application ASP.NET Core sur le tailnet :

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

// L'adresse du tailnet de l'appelant identifie le nœud et l'utilisateur derrière elle
app.MapGet("/", async (HttpContext context, TailscaleServer tailnet) =>
    (await tailnet.WhoIsAsync(context.Connection.RemoteIpAddress!))?.LoginName);

await app.RunAsync();
```

`UseTailnet` enregistre aussi le nœud comme service singleton, et l'application démarre le nœud sans attendre la connexion. Comme tout point de terminaison configuré dans le code, il remplace les URL de `ASPNETCORE_URLS`, `--urls` et `launchSettings.json`. Pour écouter aussi ailleurs, ajoutez des points de terminaison avec `ConfigureKestrel`, par exemple `kestrel.ListenLocalhost(5000)` ; les requêtes qui y arrivent n'ont pas d'identité tailnet, et `WhoIsAsync` renvoie `null`. Le point de terminaison du tailnet sert du HTTP en clair : WireGuard chiffre déjà le trafic du tailnet.

WebSocket et SignalR fonctionnent comme d'habitude. Dans un hub, `Context.GetHttpContext()!.Connection.RemoteIpAddress` est l'adresse du tailnet de l'appelant. Une page servie en `https://` ne peut pas ouvrir le point de terminaison `ws://`. Un client .NET qui atteint l'application par son propre nœud `server` passe le gestionnaire du nœud :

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

## À savoir

- **Le nom d'hôte** est obligatoire : lettres, chiffres et traits d'union, 63 caractères au maximum, sans commencer ni finir par un trait d'union. C'est le nom de l'appareil sur le tailnet.
- **Le répertoire d'état** contient la clé privée du nœud ; protégez-le. Sans `StateDirectory`, un nœud `Ephemeral` reçoit un répertoire temporaire que seul l'utilisateur courant peut lire, supprimé une fois le nœud fermé (un processus qui plante le laisse en place). Les autres nœuds utilisent `lyrascale/<hostname>` en minuscules dans le répertoire des données d'application locales de l'utilisateur (`%LocalAppData%`, `$XDG_DATA_HOME` ou `~/.local/share`, `~/Library/Application Support`) : les applications d'un même utilisateur ont donc besoin de noms d'hôte différents. Chaque nœud d'un même processus a besoin de son propre répertoire.
- **Connexion.** Sans `AuthKey` et sans état enregistré, `UpAsync` attend une connexion interactive ; l'URL de connexion est écrite dans `Log`.
- **Journaux.** Les nœuds n'envoient pas leurs journaux à log.tailscale.com, sauf si `UploadLogs` vaut `true`. tsnet ne peut désactiver l'envoi que pour tout le processus : dès qu'un nœud du processus démarre avec `UploadLogs` désactivé, plus aucun nœud n'envoie ses journaux. Un tailnet qui exige les journaux de flux réseau arrête les nœuds qui n'envoient pas leurs journaux.
- **CET sous Windows.** Le runtime Go ne prend pas en charge la protection de pile appliquée par le matériel (piles fantômes CET), que .NET active par défaut pour les exécutables ; le processus planterait de temps en temps. Le package définit donc `CetCompat` à `false` dans les projets qui le référencent, ce qui désactive cette protection pour l'exécutable. Les autres hôtes ne doivent pas l'activer non plus.
- **Proxys sous Windows.** La détection du proxy ignore l'URL PAC configurée dans les paramètres de proxy du système, avec ou sans manifeste d'application ; elle tente seulement la découverte automatique (WPAD). Si le réseau impose ce proxy, définissez la variable d'environnement `HTTPS_PROXY` avant de démarrer le processus.
- **Proxy de HttpClient.** Les gestionnaires créés par `CreateHttpHandler` ignorent les proxys du système et de l'environnement. Pour passer par un proxy situé sur le tailnet, définissez le `Proxy` du gestionnaire et mettez `UseProxy` à `true`.
- **Destinations hors du tailnet.** Les gestionnaires créés par `CreateHttpHandler` ne limitent pas les requêtes au tailnet. Les noms sont résolus avec la configuration DNS du tailnet (MagicDNS, domaines de recherche, split DNS et résolveurs globaux), et un nom que cette configuration ne couvre pas est confié au résolveur de l'hôte. Une connexion vers une adresse que le tailnet ne route pas, c'est-à-dire qui n'est ni un pair ni dans une route de sous-réseau acceptée par le nœud, sort directement par le réseau de l'hôte (tsnet n'accepte les routes de sous-réseau par défaut que sous Windows). Comme le gestionnaire ignore les proxys du système et de l'environnement, une telle requête contourne aussi tout proxy exigé par le réseau local. Un nom qui ne se résout pas échoue avec `HttpRequestException`, dont l'exception interne est une `TailscaleException`. Utilisez un `HttpClient` ordinaire pour les sites web classiques.
- **Signaux sous Linux.** Microsoft ne prend pas en charge l'hébergement du runtime Go dans un processus .NET (<https://learn.microsoft.com/dotnet/standard/native-interop/abi-support#golang>). Le runtime Go interfère avec les signaux que .NET utilise pour le garbage collection et les exceptions matérielles ; la bibliothèque native contourne ce problème sur x64 et arm64 (glibc). NativeAOT et un netcoredbg attaché sont testés ; les autres débogueurs ne le sont pas. Un cas n'est pas couvert : `SIGCHLD`, qui arrive lorsqu'un processus enfant se termine, peut encore être traité sur la petite pile d'une goroutine et faire planter le processus. Les tests de stress le rencontrent rarement sur arm64 et jamais sur x64. Par ailleurs, sur les machines x64 dotées d'AVX-512, .NET lui-même peut planter avec `SIGSEGV` lorsqu'un signal arrive pendant qu'un thread traite une `NullReferenceException`, avec ou sans ce package (<https://github.com/dotnet/runtime/issues/138394>).
- **Un seul runtime Go par processus.** Ne chargez pas une autre bibliothèque partagée compilée avec Go dans le même processus. La bibliothèque native ne peut pas être déchargée ; ne chargez donc pas ce package dans un `AssemblyLoadContext` collectible : la bibliothèque native continue d'appeler son code en retour.
- **TCP.** `ConnectAsync` et `Listen` démarrent le nœud si nécessaire. `ConnectAsync` attend que la connexion (login) aboutisse ou que l'appel soit annulé ; `Listen` n'attend pas. Appelez d'abord `UpAsync`.
- **WhoIs.** `WhoIsAsync` recherche l'adresse dans la carte réseau actuelle du nœud et renvoie `null` pour une adresse qu'aucun nœud ne possède. Comme `ConnectAsync`, il démarre le nœud si nécessaire. Il ne renvoie pas les capacités accordées par les grants des ACL.
- **UDP.** `BindUdp` prend l'une des adresses propres du nœud : appelez donc d'abord `UpAsync` et liez IPv4 et IPv6 séparément. Les pairs sont désignés par leur IP tailnet, pas par leur nom MagicDNS. Ni la remise ni l'ordre ne sont garantis. Un seul `ReceiveAsync` peut être en attente à la fois ; l'annuler ne fait perdre aucun datagramme. `UdpClient` et HTTP/3 utilisent les sockets du système d'exploitation et ne peuvent pas s'en servir. Limitez les datagrammes IPv6 à 1232 octets : au-delà, ils sont fragmentés, et les fragments sont rejetés par les nœuds tsnet (jusqu'à 1.106.4 au moins) et par les clients Tailscale antérieurs à 1.102. Via un relais DERP, les rafales de plus d'environ 32 paquets en perdent une partie, et les datagrammes de plus d'environ 40 Ko (plus de 32 fragments) arrivent rarement.
- **Versions.** La version du package est celle du Tailscale intégré, suivie d'une quatrième partie : chaque version de Tailscale commence à .1 (par exemple 1.104.7.1), et les publications ultérieures qui ne modifient que ce package sont numérotées à partir de là (1.104.7.2). Elle ne suit pas SemVer : toute publication peut contenir des changements d'API cassants, donc fixez une version exacte. Seule la version la plus récente reste listée sur nuget.org : la publication d'une version retire de la liste les versions plus anciennes, qui se restaurent toujours lorsqu'elles sont référencées par leur version exacte.
- **Nœuds éphémères.** Définissez `Ephemeral` et utilisez une clé d'authentification éphémère ; l'appareil est alors supprimé à la fermeture du nœud. Avec une clé ordinaire, l'appareil reste dans la liste, mais sa clé de nœud a expiré.
- **Libération des ressources.** `Dispose` bloque jusqu'à la fermeture du nœud, ce qui peut prendre quelques secondes. Préférez `await using`, en particulier sur un thread d'interface utilisateur.
- **Flux.** Une lecture de longueur nulle renvoie 0 immédiatement. Annuler `ReadAsync` laisse la connexion utilisable ; annuler `WriteAsync` la ferme, car une partie des données a pu être envoyée.

## Développement

Prérequis : SDK .NET 10, Go 1.27, un compilateur C (Windows : `scoop install mingw-winlibs` ; macOS : Xcode
Command Line Tools ; Linux : gcc).

```
dotnet test Lyrascale.slnx
```

Les tests d'intégration compilent une bibliothèque native réservée aux tests (`-tags testcontrol`) pour la
plateforme courante et exécutent deux nœuds face à un serveur de contrôle intégré au processus ; ils ne
touchent jamais un vrai tailnet.

## Licence

BSD-3-Clause. Les binaires natifs contiennent `tailscale.com` et d'autres modules Go ; voir
`THIRD_PARTY_NOTICES.md` et le dossier `licenses/` du package.

L'icône est [lyra](https://thenounproject.com/icon/lyra-3977270/) d'Ahmad Arzaha, issue de
[Noun Project](https://thenounproject.com/)
([CC BY 3.0](https://creativecommons.org/licenses/by/3.0/)), recadrée, redimensionnée et placée sur un
fond blanc aux coins arrondis.