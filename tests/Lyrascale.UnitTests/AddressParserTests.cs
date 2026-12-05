namespace Lyrascale.UnitTests;

using Lyrascale.Interop;

using System.Net;

public sealed class AddressParserTests
{
    [Fact]
    public void ParseIPAddresses_WhenEmpty_ReturnsEmpty()
    {
        // Arrange
        var text = string.Empty;

        // Act
        var addresses = AddressParser.ParseIPAddresses(text);

        // Assert
        Assert.Empty(addresses);
    }

    [Fact]
    public void ParseIPAddresses_WhenOnlyIPv4_ReturnsSingleAddress()
    {
        // Arrange
        var text = "100.64.0.1";

        // Act
        var addresses = AddressParser.ParseIPAddresses(text);

        // Assert
        Assert.Equal([IPAddress.Parse("100.64.0.1")], addresses);
    }

    [Fact]
    public void ParseIPAddresses_WhenIPv4AndIPv6_ReturnsBothInOrder()
    {
        // Arrange
        var text = "100.64.0.1,fd7a:115c:a1e0::1";

        // Act
        var addresses = AddressParser.ParseIPAddresses(text);

        // Assert
        Assert.Equal(
            expected: [
                IPAddress.Parse("100.64.0.1"),
                IPAddress.Parse("fd7a:115c:a1e0::1")
            ],
            actual: addresses);
    }

    [Theory]
    [InlineData("100.64.0.1:443", "100.64.0.1", 443)]
    [InlineData("[fd7a:115c:a1e0::1]:80", "fd7a:115c:a1e0::1", 80)]
    public void ParseEndPoint_WhenWellFormed_ReturnsEndPoint(string text, string address, int port)
    {
        // Arrange
        var expected = new IPEndPoint(IPAddress.Parse(address), port);

        // Act
        var endPoint = AddressParser.ParseEndPoint(text);

        // Assert
        Assert.Equal(expected, endPoint);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not an address")]
    public void ParseEndPoint_WhenMalformed_ReturnsNull(string? text)
    {
        // Arrange

        // Act
        var endPoint = AddressParser.ParseEndPoint(text);

        // Assert
        Assert.Null(endPoint);
    }

    [Theory]
    [InlineData("100.64.0.1", 80, "100.64.0.1:80")]
    [InlineData("fd7a:115c:a1e0::1", 443, "[fd7a:115c:a1e0::1]:443")]
    [InlineData("[fd7a:115c:a1e0::1]", 443, "[fd7a:115c:a1e0::1]:443")]
    [InlineData("peer", 22, "peer:22")]
    public void FormatHostPort_ForHost_BracketsOnlyBareIPv6(string host, int port, string expected)
    {
        // Arrange

        // Act
        var address = AddressParser.FormatHostPort(host, port);

        // Assert
        Assert.Equal(expected, address);
    }
}