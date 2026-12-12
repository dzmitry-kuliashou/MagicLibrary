using MagicLibrary.EvaluationTests.Infrastructure;
using MagicLibrary.EvaluationTests.Scenarios;
using MagicLibrary.Infrastructure.Chat;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;

namespace MagicLibrary.EvaluationTests.Fakes;

internal static class ScenarioAgentFactory
{
    public static LibraryChatAgent Create(IChatClient answerClient, EvaluationScenario scenario) =>
        new(
            answerClient,
            new ScenarioLibraryChatSearch(scenario),
            new ScenarioContextSelector(scenario),
            new ScenarioRelevanceEvaluator(scenario),
            EvaluationSettings.ChatModel,
            NullLogger<LibraryChatAgent>.Instance);
}
