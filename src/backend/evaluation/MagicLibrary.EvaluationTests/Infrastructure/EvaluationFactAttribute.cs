using Xunit;

namespace MagicLibrary.EvaluationTests.Infrastructure;

public sealed class EvaluationFactAttribute : FactAttribute
{
    public const string EnvironmentVariableName = "MAGICLIBRARY_RUN_EVALUATIONS";

    public EvaluationFactAttribute()
    {
        if (Environment.GetEnvironmentVariable(EnvironmentVariableName) != "1")
        {
            Skip = $"Set {EnvironmentVariableName}=1 to run";
        }
    }
}
