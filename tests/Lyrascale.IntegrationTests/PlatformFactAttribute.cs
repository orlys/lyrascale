namespace Lyrascale.IntegrationTests;

/// <summary>只在指定的作業系統執行的測試</summary>
public sealed class PlatformFactAttribute : FactAttribute
{
    public PlatformFactAttribute(string platform)
    {
        if (!OperatingSystem.IsOSPlatform(platform))
        {
            Skip = $"只在 {platform} 執行";
        }
    }
}