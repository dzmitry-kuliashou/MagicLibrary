using MagicLibrary.EvaluationTests.Infrastructure;
using Microsoft.Extensions.AI;
using Xunit;

namespace MagicLibrary.EvaluationTests;

[Trait("Category", "Evaluation")]
public sealed class ChatClientFactoryTests
{
    [EvaluationFact]
    public void AnswerOptionsMatchProductionAnswerGeneration()
    {
        var options = new ChatOptions();

        ChatClientFactory.ConfigureAnswer(options);

        Assert.Equal(2048, options.MaxOutputTokens);
        Assert.Equal(ReasoningEffort.None, options.Reasoning?.Effort);
    }

    [EvaluationFact]
    public void JudgeOptionsUseZeroTemperatureAndLeaveReasoningSeparate()
    {
        var options = new ChatOptions();

        ChatClientFactory.ConfigureJudge(options);

        Assert.Equal(0f, options.Temperature);
        Assert.Null(options.Reasoning);
    }
}
