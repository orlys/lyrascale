namespace Lyrascale.IntegrationTests;

/// <summary>A test that runs only on the specified operating system</summary>
public sealed class PlatformFactAttribute : FactAttribute
{
    public PlatformFactAttribute(string platform)
    {
        if (!OperatingSystem.IsOSPlatform(platform))
        {
            Skip = $"Runs only on {platform}";
        }
    }
}