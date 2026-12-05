namespace Lyrascale.UnitTests;

public sealed class TailscaleServerOptionsTests
{
    [Fact]
    public void Validate_WhenOnlyHostnameSet_DoesNotThrow()
    {
        // Arrange
        var options = new TailscaleServerOptions { Hostname = "my-app" };

        // Act
        var exception = Record.Exception(options.Validate);

        // Assert
        Assert.Null(exception);
    }

    [Fact]
    public void Validate_WhenHostnameBlank_ThrowsArgumentException()
    {
        // Arrange
        var options = new TailscaleServerOptions { Hostname = "  " };

        // Act
        var exception = Record.Exception(options.Validate);

        // Assert
        var argument = Assert.IsType<ArgumentException>(exception);
        Assert.Equal(nameof(TailscaleServerOptions.Hostname), argument.ParamName);
    }

    [Theory]
    [InlineData("my app")]
    [InlineData("-app")]
    [InlineData("app-")]
    [InlineData("app.example")]
    [InlineData("../app")]
    [InlineData("1234567890123456789012345678901234567890123456789012345678901234")]
    public void Validate_WhenHostnameNotDnsLabel_ThrowsArgumentException(string hostname)
    {
        // Arrange
        var options = new TailscaleServerOptions { Hostname = hostname };

        // Act
        var exception = Record.Exception(options.Validate);

        // Assert
        var argument = Assert.IsType<ArgumentException>(exception);
        Assert.Equal(nameof(TailscaleServerOptions.Hostname), argument.ParamName);
    }

    [Theory]
    [InlineData("A")]
    [InlineData("MyApp-2")]
    [InlineData("123456789012345678901234567890123456789012345678901234567890123")]
    public void Validate_WhenHostnameDnsLabel_DoesNotThrow(string hostname)
    {
        // Arrange
        var options = new TailscaleServerOptions { Hostname = hostname };

        // Act
        var exception = Record.Exception(options.Validate);

        // Assert
        Assert.Null(exception);
    }

    [Fact]
    public void Validate_WhenStateDirectoryEmpty_ThrowsArgumentException()
    {
        // Arrange
        var options = new TailscaleServerOptions { Hostname = "my-app", StateDirectory = string.Empty };

        // Act
        var exception = Record.Exception(options.Validate);

        // Assert
        var argument = Assert.IsType<ArgumentException>(exception);
        Assert.Equal(nameof(TailscaleServerOptions.StateDirectory), argument.ParamName);
    }

    [Fact]
    public void Validate_WhenControlUrlRelative_ThrowsArgumentException()
    {
        // Arrange
        var options = new TailscaleServerOptions
        {
            Hostname = "my-app",
            ControlUrl = new Uri("/control", UriKind.Relative),
        };

        // Act
        var exception = Record.Exception(options.Validate);

        // Assert
        var argument = Assert.IsType<ArgumentException>(exception);
        Assert.Equal(nameof(TailscaleServerOptions.ControlUrl), argument.ParamName);
    }

    [Fact]
    public void UploadLogs_WhenNotSet_IsFalse()
    {
        // Arrange

        // Act
        var options = new TailscaleServerOptions { Hostname = "my-app" };

        // Assert
        Assert.False(options.UploadLogs);
    }

    [Fact]
    public void ResolveStateDirectory_WhenSet_ReturnsIt()
    {
        // Arrange
        var options = new TailscaleServerOptions { Hostname = "my-app", StateDirectory = "state" };

        // Act
        var directory = options.ResolveStateDirectory();

        // Assert
        Assert.Equal("state", directory);
    }

    [Fact]
    public void ResolveStateDirectory_WhenEphemeralWithoutDirectory_ReturnsNull()
    {
        // Arrange
        var options = new TailscaleServerOptions { Hostname = "my-app", Ephemeral = true };

        // Act
        var directory = options.ResolveStateDirectory();

        // Assert
        Assert.Null(directory);
    }

    [Fact]
    public void ResolveStateDirectory_WhenPersistentWithoutDirectory_UsesLocalApplicationData()
    {
        // Arrange
        var options = new TailscaleServerOptions { Hostname = "My-App" };
        var root = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify);

        // Act
        var directory = options.ResolveStateDirectory();

        // Assert
        Assert.NotEmpty(root);
        Assert.Equal(Path.Combine(root, "lyrascale", "my-app"), directory);
    }
}