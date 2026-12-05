namespace Lyrascale.IntegrationTests;

using System.Globalization;
using System.Net;
using System.Net.Sockets;

/// <summary>An in-process control server plus two online ephemeral nodes</summary>
public sealed class TailnetFixture : IAsyncLifetime
{
    public string Root { get; } = Path.Combine(
        path1: Path.GetTempPath(),
        path2: "lyrascale-tests",
        path3: Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));

    public Uri ControlUrl { get; private set; } = default!;

    public TailscaleServer First { get; private set; } = default!;

    public TailscaleServer Second { get; private set; } = default!;

    public IPAddress FirstAddress { get; private set; } = IPAddress.None;

    public async Task InitializeAsync()
    {
        ControlUrl = TestControl.Start();
        First = CreateServer("first");
        Second = CreateServer("second");
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await Task.WhenAll(First.UpAsync(timeout.Token), Second.UpAsync(timeout.Token));
        FirstAddress = First.GetIPAddresses().First(IsIPv4);
    }

    public TailscaleServer CreateServer(string hostname, Uri? controlUrl = null, Action<string>? log = null)
    {
        return new TailscaleServer(new TailscaleServerOptions
        {
            StateDirectory = Path.Combine(Root, hostname),
            Hostname = hostname,
            ControlUrl = controlUrl ?? ControlUrl,
            Ephemeral = true,
            Log = log,
        });
    }

    // xunit v2 disposes fixtures only through IAsyncLifetime, so this type does not implement IAsyncDisposable
    public Task DisposeAsync()
    {
        First.Dispose();
        Second.Dispose();
        TestControl.Stop();
        var counts = TestControl.HandleCounts();
        DeleteDirectory(Root);
        if (counts is not { Servers: 0, Listeners: 0, Connections: 0, UdpSockets: 0, Operations: 0 })
        {
            // Some native handles were not released: a test did not dispose a node, listener, or connection it created
            throw new InvalidOperationException($"Not all native handles were released: {counts}");
        }
        return Task.CompletedTask;
    }

    private static bool IsIPv4(IPAddress address)
    {
        return address.AddressFamily == AddressFamily.InterNetwork;
    }

    /// <summary>Deletes a state directory on a best-effort basis</summary>
    public static void DeleteDirectory(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
            // On Windows, tsnet may not have released its files yet; leaving the temporary directory behind
            // does not affect the results
        }
        catch (UnauthorizedAccessException)
        {
            // Same as above
        }
    }
}