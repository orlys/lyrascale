namespace Lyrascale.UnitTests;

public sealed class PackageVersionTests
{
    // The first release for each tailscale version is x.y.z.1; when the version has no fourth number, the
    // fourth number of the assembly version is 0
    [Fact]
    public void AssemblyVersion_Revision_StartsAtOne()
    {
        // Arrange
        var assembly = typeof(TailscaleServer).Assembly;

        // Act
        var version = assembly.GetName().Version;

        // Assert
        Assert.NotNull(version);
        Assert.InRange(version.Revision, 1, int.MaxValue);
    }
}