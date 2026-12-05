namespace Lyrascale.IntegrationTests;

/// <summary>A test that runs only when all the specified environment variables have values</summary>
/// <remarks>Reported as skipped when any of them is missing</remarks>
public sealed class EnvironmentFactAttribute : FactAttribute
{
    public EnvironmentFactAttribute(params string[] variables)
    {
        foreach (var variable in variables)
        {
            if (Environment.GetEnvironmentVariable(variable) is not { Length: > 0 })
            {
                // An environment variable is missing: skip the test, with a message that lists the variables to set
                Skip = $"Set {string.Join(", ", variables)} to run this live test.";
                return;
            }
        }
    }
}