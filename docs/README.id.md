<p align="center"><img src="../assets/icon.png" alt="Lyrascale" width="128" /></p>

# Lyrascale

[![NuGet](https://img.shields.io/nuget/v/Lyrascale)](https://www.nuget.org/packages/Lyrascale)

[English](../README.md) · [中文](README.zh-TW.md) · [हिन्दी](README.hi.md) · [Español](README.es.md) · [العربية](README.ar.md) · [Français](README.fr.md) · [বাংলা](README.bn.md) · [Português](README.pt-BR.md) · [Русский](README.ru.md) · **Bahasa Indonesia**

*Halaman ini adalah terjemahan dari [README berbahasa Inggris](../README.md). Jika keduanya berbeda, yang berlaku adalah versi bahasa Inggris.*

> **Tidak resmi.** Binding .NET yang menyematkan node Tailscale (tsnet) di dalam proses. Tidak
> berafiliasi dengan maupun didukung oleh Tailscale Inc. "Tailscale" adalah merek dagang terdaftar
> milik Tailscale Inc.

Jalankan node Tailscale userspace di dalam proses .NET Anda: bergabung ke tailnet tanpa memasang
klien Tailscale, terhubung ke mesin lain, atau menyediakan layanan di tailnet.

## Persyaratan

- .NET 10, proses 64-bit
- win-x64, linux-x64, linux-arm64, osx-arm64; Linux memerlukan glibc 2.28 atau yang lebih baru

## Instalasi

```
dotnet add package Lyrascale
```

## Penggunaan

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

// Menyediakan layanan di tailnet
using TailscaleListener listener = server.Listen(8080);
await using TailscaleConnection incoming = await listener.AcceptAsync();

// Siapa yang terhubung: node dan pengguna di balik alamat tailnet
TailscaleIdentity? peer = await server.WhoIsAsync(incoming.RemoteEndPoint!.Address);
Console.WriteLine($"{peer?.LoginName} on {peer?.NodeName}");

// Terhubung ke mesin lain (nama MagicDNS atau IP tailnet)
await using TailscaleConnection outgoing = await server.ConnectAsync("other-machine", 22);

// HTTP melalui tailnet
using HttpClient http = new(server.CreateHttpHandler());
string body = await http.GetStringAsync("http://other-machine:8080/");

// UDP di salah satu alamat milik node ini
using TailscaleUdpSocket udp = server.BindUdp(server.GetIPAddresses()[0], 9000);
UdpReceiveResult datagram = await udp.ReceiveAsync();
await udp.SendAsync(datagram.Buffer, datagram.RemoteEndPoint);
```

Aplikasi yang menggunakan dependency injection dapat mendaftarkan handler tersebut dengan
`services.AddHttpClient("tailnet").ConfigurePrimaryHttpMessageHandler(() => server.CreateHttpHandler())`
sebagai gantinya, selama masa hidup server lebih panjang daripada klien.

## ASP.NET Core

Paket `Lyrascale.AspNetCore` menyajikan aplikasi ASP.NET Core di tailnet:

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

// Alamat tailnet pemanggil menunjukkan node dan pengguna di baliknya
app.MapGet("/", async (HttpContext context, TailscaleServer tailnet) =>
    (await tailnet.WhoIsAsync(context.Connection.RemoteIpAddress!))?.LoginName);

await app.RunAsync();
```

`UseTailnet` juga mendaftarkan node sebagai layanan singleton, dan aplikasi memulai node tanpa menunggu login. Seperti endpoint lain yang diatur di kode, ini menggantikan URL dari `ASPNETCORE_URLS`, `--urls`, dan `launchSettings.json`. Untuk mendengarkan di tempat lain juga, tambahkan endpoint dengan `ConfigureKestrel`, misalnya `kestrel.ListenLocalhost(5000)`; permintaan yang masuk melalui endpoint tersebut tidak memiliki identitas tailnet, dan `WhoIsAsync` mengembalikan `null`. Endpoint tailnet menyajikan HTTP biasa: WireGuard sudah mengenkripsi lalu lintas tailnet.

WebSocket dan SignalR berfungsi seperti biasa. Di dalam hub, `Context.GetHttpContext()!.Connection.RemoteIpAddress` adalah alamat tailnet pemanggil. Halaman yang disajikan melalui `https://` tidak dapat membuka endpoint `ws://`. Klien .NET yang menjangkau aplikasi melalui node miliknya sendiri, `server`, meneruskan handler node tersebut:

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

## Hal yang perlu diketahui

- **Nama host** wajib diisi: huruf, angka, dan tanda hubung, paling banyak 63 karakter, tidak
  diawali atau diakhiri dengan tanda hubung. Ini adalah nama perangkat di tailnet.
- **Direktori state** menyimpan kunci privat node; lindungi direktori ini. Tanpa `StateDirectory`,
  node `Ephemeral` mendapat direktori sementara yang hanya dapat dibaca oleh pengguna saat ini, dan
  direktori itu dihapus setelah node ditutup (proses yang crash akan meninggalkannya). Node lain
  menggunakan `lyrascale/<hostname>` dalam huruf kecil di bawah direktori data aplikasi lokal milik
  pengguna (`%LocalAppData%`, `$XDG_DATA_HOME` atau `~/.local/share`, `~/Library/Application Support`),
  sehingga aplikasi-aplikasi milik pengguna yang sama memerlukan nama host yang berbeda. Setiap node
  dalam proses yang sama memerlukan direktorinya sendiri.
- **Login.** Tanpa `AuthKey` dan tanpa state yang tersimpan, `UpAsync` menunggu login interaktif;
  URL login ditulis ke `Log`.
- **Log.** Node tidak mengunggah log-nya ke log.tailscale.com kecuali `UploadLogs` bernilai `true`.
  tsnet hanya dapat mematikan unggahan untuk seluruh proses: begitu ada satu node dalam proses yang
  dimulai dengan `UploadLogs` dimatikan, tidak ada node yang mengunggah. Tailnet yang mewajibkan
  network flow logs akan menghentikan node yang tidak mengunggah.
- **CET di Windows.** Runtime Go tidak mendukung proteksi stack yang ditegakkan oleh perangkat keras
  (CET shadow stacks), yang secara default diaktifkan .NET untuk executable; proses akan sesekali
  crash. Karena itu, paket ini menetapkan `CetCompat` ke `false` di proyek yang mereferensikannya,
  sehingga proteksi ini dimatikan untuk executable tersebut. Host lain juga tidak boleh
  mengaktifkannya.
- **Proxy di Windows.** Deteksi proxy mengabaikan URL PAC yang dikonfigurasi di pengaturan proxy
  sistem, dengan atau tanpa manifes aplikasi; deteksi hanya mencoba penemuan otomatis (WPAD). Jika
  jaringan mewajibkan proxy tersebut, tetapkan variabel lingkungan `HTTPS_PROXY` sebelum memulai
  proses.
- **Proxy HttpClient.** Handler dari `CreateHttpHandler` mengabaikan proxy sistem maupun proxy dari
  variabel lingkungan. Agar melalui proxy di tailnet, tetapkan `Proxy` milik handler dan tetapkan
  `UseProxy` ke `true`.
- **Tujuan di luar tailnet.** Handler dari `CreateHttpHandler` tidak membatasi permintaan hanya ke
  tailnet. Nama di-resolve dengan konfigurasi DNS tailnet (MagicDNS, search domain, split DNS, dan
  resolver global), dan nama yang tidak tercakup oleh konfigurasi tersebut beralih ke resolver milik
  host. Koneksi ke alamat yang tidak dirutekan oleh tailnet, yaitu bukan peer dan tidak berada di
  dalam subnet route yang diterima node, keluar langsung melalui jaringan host (tsnet menerima subnet
  route secara default hanya di Windows). Karena handler mengabaikan proxy sistem maupun proxy dari
  variabel lingkungan, permintaan seperti itu juga tidak melalui proxy apa pun yang diwajibkan oleh
  jaringan lokal. Nama yang tidak dapat di-resolve gagal dengan `HttpRequestException`, yang inner
  exception-nya adalah `TailscaleException`. Gunakan `HttpClient` biasa untuk situs web pada umumnya.
- **Sinyal di Linux.** Microsoft tidak mendukung menjalankan runtime Go di dalam proses .NET
  (<https://learn.microsoft.com/dotnet/standard/native-interop/abi-support#golang>). Runtime Go
  mengganggu sinyal yang digunakan .NET untuk garbage collection dan exception perangkat keras;
  pustaka native menyiasati hal itu di x64 dan arm64 (glibc). NativeAOT dan netcoredbg yang di-attach
  sudah diuji; debugger lain belum. Ada satu kasus yang tidak tertangani: `SIGCHLD`, yang tiba saat
  proses anak keluar, masih dapat ditangani di stack kecil milik goroutine dan membuat proses crash.
  Uji stres jarang mengalami hal ini di arm64 dan tidak pernah di x64. Terpisah dari itu, di mesin
  x64 dengan AVX-512, .NET sendiri dapat crash dengan `SIGSEGV` ketika sebuah sinyal tiba saat suatu
  thread sedang menangani `NullReferenceException`, dengan atau tanpa paket ini
  (<https://github.com/dotnet/runtime/issues/138394>).
- **Satu runtime Go per proses.** Jangan memuat shared library lain yang dibangun dengan Go ke dalam
  proses yang sama. Pustaka native tidak dapat di-unload, jadi jangan memuat paket ini di
  `AssemblyLoadContext` yang collectible: pustaka native terus melakukan callback ke dalamnya.
- **TCP.** `ConnectAsync` dan `Listen` memulai node jika diperlukan. `ConnectAsync` menunggu hingga
  login selesai atau dibatalkan; `Listen` tidak menunggu. Panggil `UpAsync` terlebih dahulu.
- **WhoIs.** `WhoIsAsync` mencari alamat tersebut di network map node yang berlaku saat ini, dan
  mengembalikan `null` untuk alamat yang tidak dimiliki node mana pun. Seperti `ConnectAsync`, metode
  ini memulai node jika diperlukan. Metode ini tidak mengembalikan capability yang diberikan oleh ACL
  grants.
- **UDP.** `BindUdp` menerima salah satu alamat milik node itu sendiri, jadi panggil `UpAsync`
  terlebih dahulu dan lakukan bind untuk IPv4 dan IPv6 secara terpisah. Peer dialamatkan dengan IP
  tailnet, bukan dengan nama MagicDNS. Keterkiriman dan urutan tidak dijamin. Hanya satu
  `ReceiveAsync` yang boleh tertunda pada satu waktu; membatalkannya tidak menghilangkan datagram.
  `UdpClient` dan HTTP/3 menggunakan socket sistem operasi dan tidak dapat menggunakannya.
  Jaga agar datagram IPv6 tidak lebih dari 1232 byte: datagram yang lebih besar akan difragmentasi,
  dan fragmennya dibuang oleh node tsnet (hingga setidaknya 1.106.4) serta oleh klien Tailscale yang
  lebih lama dari 1.102. Melalui relay DERP, burst lebih dari sekitar 32 paket akan kehilangan
  sebagian paketnya, dan datagram di atas sekitar 40 KB (lebih dari 32 fragmen) jarang sampai.
- **Versi.** Versi paket adalah versi Tailscale yang disematkan ditambah bagian keempat: setiap versi
  Tailscale dimulai dari .1 (misalnya 1.104.7.1), dan rilis berikutnya yang hanya mengubah paket ini
  naik dari situ (1.104.7.2). Versi ini tidak mengikuti SemVer: rilis mana pun dapat berisi
  perubahan API yang breaking, jadi kunci ke versi yang persis. Hanya versi terbaru yang tetap
  tercantum (listed) di nuget.org: menerbitkan sebuah versi akan meng-unlist versi-versi yang lebih
  lama, yang tetap dapat di-restore jika direferensikan dengan versi persisnya.
- **Node ephemeral.** Tetapkan `Ephemeral` dan gunakan auth key ephemeral; perangkat kemudian dihapus
  saat node ditutup. Dengan key biasa, perangkat tetap tercantum, tetapi node key-nya sudah
  kedaluwarsa.
- **Dispose.** `Dispose` memblokir hingga node selesai ditutup, yang dapat memakan waktu beberapa
  detik. Utamakan `await using`, terutama di thread UI.
- **Stream.** Pembacaan dengan panjang nol langsung mengembalikan 0. Membatalkan `ReadAsync` membuat
  koneksi tetap dapat digunakan; membatalkan `WriteAsync` menutup koneksi, karena sebagian data
  mungkin sudah terkirim.

## Pengembangan

Prasyarat: .NET 10 SDK, Go 1.27, kompiler C (Windows: `scoop install mingw-winlibs`;
macOS: Xcode Command Line Tools; Linux: gcc).

```
dotnet test Lyrascale.slnx
```

Tes integrasi membangun pustaka native khusus pengujian (`-tags testcontrol`) untuk platform saat ini
dan menjalankan dua node terhadap server kontrol di dalam proses; tes ini tidak pernah menyentuh
tailnet sungguhan.

## Lisensi

BSD-3-Clause. Biner native berisi `tailscale.com` dan modul Go lainnya; lihat
`THIRD_PARTY_NOTICES.md` dan folder `licenses/` di dalam paket.

Ikon ini adalah [lyra](https://thenounproject.com/icon/lyra-3977270/) karya Ahmad Arzaha dari
[Noun Project](https://thenounproject.com/)
([CC BY 3.0](https://creativecommons.org/licenses/by/3.0/)), yang dipotong, diubah ukurannya, dan
ditempatkan di atas latar belakang putih bersudut bulat.