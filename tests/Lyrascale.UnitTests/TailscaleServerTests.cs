namespace Lyrascale.UnitTests;

public sealed class TailscaleServerTests
{
    [Fact]
    public void Constructor_WhenOptionsNull_ThrowsArgumentNullException()
    {
        // Arrange
        var options = default(TailscaleServerOptions)!;

        // Act
        var exception = Record.Exception(delegate
        {
            using var server = new TailscaleServer(options);
        });

        // Assert
        Assert.IsType<ArgumentNullException>(exception);
    }

    [Fact]
    public void Constructor_WhenHostnameBlank_ThrowsBeforeLoadingNativeLibrary()
    {
        // Arrange
        var options = new TailscaleServerOptions { Hostname = " " };

        // Act
        var exception = Record.Exception(delegate
        {
            using var server = new TailscaleServer(options);
        });

        // Assert
        Assert.IsType<ArgumentException>(exception);
    }
}