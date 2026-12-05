namespace Lyrascale.IntegrationTests;

/// <summary>只在指定環境變數都有值時執行的測試</summary>
/// <remarks>缺少任何一個時回報為略過</remarks>
public sealed class EnvironmentFactAttribute : FactAttribute
{
    public EnvironmentFactAttribute(params string[] variables)
    {
        foreach (var variable in variables)
        {
            if (Environment.GetEnvironmentVariable(variable) is not { Length: > 0 })
            {
                // 缺少環境變數：略過測試，訊息列出要設定的變數
                Skip = $"Set {string.Join(", ", variables)} to run this live test.";
                return;
            }
        }
    }
}