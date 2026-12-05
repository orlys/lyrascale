using Lyrascale;
using Lyrascale.IntegrationTests.Host;

// Arguments: the state directory, the control server URL, and a URL to fetch through the tailnet. Prints the
// fetched content. Alternatively: signals and the state directory; see Signals.cs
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