namespace Lyrascale.IntegrationTests;

using System.Globalization;
using System.Net;

/// <summary>Tests that connect to a real tailnet</summary>
/// <remarks>Creates only one ephemeral node and does not connect to any other node</remarks>
[Collection(TailnetCollection.Name)]
public sealed class LiveTests
{
    private const string AUTH_KEY_VARIABLE = "TAILSCALE_AUTH_KEY";

    [EnvironmentFact(AUTH_KEY_VARIABLE)]
    public async Task UpAsync_WithAuthKey_JoinsRealTailnet()
    {
        // Arrange
        var directory = Path.Combine(
            path1: Path.GetTempPath(),
            path2: "lyrascale-live",
            path3: Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var hostname = string.Create(
            provider: CultureInfo.InvariantCulture,
            handler: $"lyrascale-live-{Environment.ProcessId}");
        var addresses = default(IReadOnlyList<IPAddress>);
        var state = default(TailscaleNodeState);
        var self = default(TailscaleIdentity);

        // Act
        try
        {
            await using var server = new TailscaleServer(new TailscaleServerOptions
            {
                StateDirectory = directory,
                Hostname = hostname,
                AuthKey = Environment.GetEnvironmentVariable(AUTH_KEY_VARIABLE),
                Ephemeral = true,
            });
            await server.UpAsync(timeout.Token);
            addresses = server.GetIPAddresses();
            state = await server.GetStateAsync(timeout.Token);
            // Look up only our own address: WhoIs queries the local network map and does not connect to other nodes
            self = await server.WhoIsAsync(addresses[0], timeout.Token);
        }
        finally
        {
            // The directory holds the node's private key
            TailnetFixture.DeleteDirectory(directory);
        }

        // Assert
        Assert.NotEmpty(addresses);
        Assert.Equal(TailscaleNodeState.Running, state);
        Assert.NotNull(self);
        Assert.StartsWith($"{hostname}.", self.NodeName, StringComparison.Ordinal);
        Assert.EndsWith(".", self.NodeName, StringComparison.Ordinal);
        Assert.NotEmpty(self.LoginName);
    }
}