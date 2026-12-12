using MagicLibrary.EvaluationTests.Infrastructure;
using Xunit;

namespace MagicLibrary.EvaluationTests;

[Trait("Category", "Evaluation")]
public sealed class EvaluationGateTests
{
    [EvaluationFact]
    public void GateIsOpenWhenEnvironmentVariableIsOne()
    {
        Assert.Equal("1", Environment.GetEnvironmentVariable(EvaluationFactAttribute.EnvironmentVariableName));
    }
}
