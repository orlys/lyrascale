namespace Lyrascale.IntegrationTests;

using System.Globalization;
using System.Net;

/// <summary>連上真實 tailnet 的測試</summary>
/// <remarks>只建立一個 ephemeral 節點，不連任何其他節點</remarks>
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
            // 只查自己的位址：WhoIs 查的是本機的網路地圖，不連其他節點
            self = await server.WhoIsAsync(addresses[0], timeout.Token);
        }
        finally
        {
            // 目錄裡有節點的私密金鑰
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