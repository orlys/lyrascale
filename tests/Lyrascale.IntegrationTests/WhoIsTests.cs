namespace Lyrascale.IntegrationTests;

using System.Net;

[Collection(TailnetCollection.Name)]
public sealed class WhoIsTests
{
    private readonly TailnetFixture _fixture;

    public WhoIsTests(TailnetFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task WhoIsAsync_RemoteOfAcceptedConnection_IdentifiesConnectingNode()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var pair = await ConnectedPair.CreateAsync(_fixture, 9051, timeout.Token);
        var remote = pair.Server.RemoteEndPoint;
        Assert.NotNull(remote);

        // Act
        var identity = await _fixture.First.WhoIsAsync(remote.Address, timeout.Token);

        // Assert
        Assert.NotNull(identity);
        // The test control server provides only the host name; a real one provides the full MagicDNS name
        Assert.Equal("second", identity.NodeName.Split(".", StringSplitOptions.None)[0]);
        Assert.Matches(@"^user-\d+@", identity.LoginName);
        Assert.Matches(@"^User \d+$", identity.DisplayName);
        Assert.Empty(identity.Tags);
    }

    [Fact]
    public async Task WhoIsAsync_OwnAddress_IdentifiesSelf()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        // Act
        var identity = await _fixture.First.WhoIsAsync(_fixture.FirstAddress, timeout.Token);

        // Assert
        Assert.NotNull(identity);
        Assert.Equal("first", identity.NodeName.Split(".", StringSplitOptions.None)[0]);
    }

    [Fact]
    public async Task WhoIsAsync_AddressOutsideTailnet_ReturnsNull()
    {
        // Arrange
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        // Act
        var identity = await _fixture.First.WhoIsAsync(IPAddress.Parse("192.0.2.1"), timeout.Token);

        // Assert
        Assert.Null(identity);
    }

    [Fact]
    public async Task WhoIsAsync_WhenCanceled_ThrowsOperationCanceledException()
    {
        // Arrange
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        // Act
        var exception = await Record.ExceptionAsync(async delegate
        {
            await _fixture.First.WhoIsAsync(_fixture.FirstAddress, cancel.Token);
        });

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(exception);
    }

    [Fact]
    public async Task WhoIsAsync_NullAddress_ThrowsArgumentNullException()
    {
        // Act
        var exception = await Record.ExceptionAsync(async delegate
        {
            await _fixture.First.WhoIsAsync(null!);
        });

        // Assert
        Assert.IsType<ArgumentNullException>(exception);
    }
}