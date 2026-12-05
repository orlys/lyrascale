using Lyrascale;
using Lyrascale.IntegrationTests.Host;

// 參數：狀態目錄、control server 網址、要經由 tailnet 取得的網址。印出取得的內容
// 或是 signals 與狀態目錄，見 Signals.cs
if ((args[0] is "signals") && OperatingSystem.IsLinux())
{
    Signals.Run(args[1]);
    return;
}

using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
await using var server = new TailscaleServer(new TailscaleServerOptions
{
    StateDirectory = args[0],
    Hostname = "host",
    ControlUrl = new Uri(args[1]),
    Ephemeral = true,
});
await server.UpAsync(timeout.Token);
using var http = new HttpClient(server.CreateHttpHandler());
Console.Write(await http.GetStringAsync(new Uri(args[2]), timeout.Token));