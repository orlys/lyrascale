namespace Lyrascale.UnitTests;

public sealed class PackageVersionTests
{
    // 每個 tailscale 版本的第一版是 x.y.z.1；版本號沒有第四碼時，組件版本的第四碼是 0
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