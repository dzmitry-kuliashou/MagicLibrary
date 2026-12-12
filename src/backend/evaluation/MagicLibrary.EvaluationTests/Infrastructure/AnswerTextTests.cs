using MagicLibrary.EvaluationTests.Infrastructure;
using Xunit;

namespace MagicLibrary.EvaluationTests;

[Trait("Category", "Evaluation")]
public sealed class AnswerTextTests
{
    [EvaluationFact]
    public void StripRemovesThinkBlockAndTrimsAnswer()
    {
        Assert.Equal("The answer.", AnswerText.Strip("Reasoning about the chunks.</think>\n\n The answer. "));
    }

    [EvaluationFact]
    public void StripReturnsInputUnchangedWhenNoThinkBlock()
    {
        Assert.Equal("  No think block.  ", AnswerText.Strip("  No think block.  "));
    }
}
