namespace Lyrascale.UnitTests;

using System.Text.Json;

public sealed class TailscaleIdentityTests
{
    [Fact]
    public void FromJson_TaggedNode_ReadsAllFields()
    {
        // Arrange
        var json = """
            {
                "nodeName": "web.example.ts.net.",
                "tags": ["tag:web", "tag:prod"],
                "loginName": "tagged-devices",
                "displayName": "Tagged Devices"
            }
            """;

        // Act
        var identity = TailscaleIdentity.FromJson(json);

        // Assert
        Assert.Equal("web.example.ts.net.", identity.NodeName);
        Assert.Equal(["tag:web", "tag:prod"], identity.Tags);
        Assert.Equal("tagged-devices", identity.LoginName);
        Assert.Equal("Tagged Devices", identity.DisplayName);
    }

    [Fact]
    public void FromJson_WhenTagsNull_ReturnsEmptyTags()
    {
        // Arrange
        var json = """
            {
                "nodeName": "laptop.example.ts.net.",
                "tags": null,
                "loginName": "alice@example.com",
                "displayName": "Alice"
            }
            """;

        // Act
        var identity = TailscaleIdentity.FromJson(json);

        // Assert
        Assert.Empty(identity.Tags);
    }

    [Theory]
    [InlineData("""{"nodeName":null,"tags":[],"loginName":"a","displayName":"A"}""")]
    [InlineData("""{"nodeName":"n.","tags":[null],"loginName":"a","displayName":"A"}""")]
    [InlineData("""{"nodeName":"n.","tags":[],"loginName":null,"displayName":"A"}""")]
    [InlineData("""{"nodeName":"n.","tags":[],"loginName":"a","displayName":null}""")]
    public void FromJson_WhenStringIsNull_ThrowsJsonException(string json)
    {
        // Arrange

        // Act
        var exception = Record.Exception(delegate
        {
            TailscaleIdentity.FromJson(json);
        });

        // Assert
        Assert.IsType<JsonException>(exception);
    }
}