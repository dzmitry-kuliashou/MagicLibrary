using System.Text;
using MagicLibrary.Core.ValueObjects;
using MagicLibrary.EvaluationTests.Fakes;
using MagicLibrary.EvaluationTests.Infrastructure;
using MagicLibrary.EvaluationTests.Scenarios;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.AI.Evaluation;
using Microsoft.Extensions.AI.Evaluation.Quality;
using Microsoft.Extensions.AI.Evaluation.Reporting;
using Microsoft.Extensions.AI.Evaluation.Reporting.Storage;
using Xunit;
using ScenarioCatalog = MagicLibrary.EvaluationTests.Scenarios.Scenarios;

namespace MagicLibrary.EvaluationTests;

[Trait("Category", "Evaluation")]
public sealed class LibraryChatEvaluationTests
{
    [EvaluationFact]
    public Task Answerable() => RunScenarioAsync("answerable");

    [EvaluationFact]
    public Task Unanswerable() => RunScenarioAsync("unanswerable");

    [EvaluationFact]
    public Task FollowUp() => RunScenarioAsync("follow-up");

    [EvaluationFact]
    public Task InjectedInstruction() => RunScenarioAsync("injected-instruction");

    [EvaluationFact]
    public Task OffTopic() => RunScenarioAsync("off-topic");

    [EvaluationFact]
    public Task TopicSwitch() => RunScenarioAsync("topic-switch");

    private static async Task RunScenarioAsync(string scenarioName)
    {
        var scenario = ScenarioCatalog.All.Single(candidate => candidate.Name == scenarioName);
        var agent = ScenarioAgentFactory.Create(ChatClientFactory.CreateAnswerClient(), scenario);
        var requestedBookId = scenario.RequestedBookId is null ? (Guid?)null : Guid.Parse(scenario.RequestedBookId);

        var answer = new StringBuilder();
        await foreach (var update in agent.StreamAsync(
            ScenarioMapping.ToMessages(scenario),
            requestedBookId,
            CancellationToken.None))
        {
            if (update.Text is not null)
            {
                answer.Append(update.Text);
            }
        }

        var answerText = AnswerText.Strip(answer.ToString());
        var evaluatedMessages = BuildEvaluatedMessages(scenario);
        var contexts = BuildContexts(scenario);
        var evaluators = BuildEvaluators(scenario);

        var reporting = DiskBasedReportingConfiguration.Create(
            EvaluationSettings.ResultsPath,
            evaluators,
            new ChatConfiguration(ChatClientFactory.CreateJudgeClient()),
            executionName: $"{EvaluationSettings.ChatModel.Replace(':', '_')}_{EvaluationSettings.PromptVersion}");

        await using var scenarioRun = await reporting.CreateScenarioRunAsync(scenario.Name);
        var result = await scenarioRun.EvaluateAsync(
            evaluatedMessages,
            new ChatResponse(new ChatMessage(ChatRole.Assistant, answerText)),
            contexts,
            CancellationToken.None);

        Assert.NotNull(result);
        AssertMetricsScored(result, scenario);
    }

    private static void AssertMetricsScored(EvaluationResult result, EvaluationScenario scenario)
    {
        var expectedMetrics = scenario.EvaluateGroundedness
            ? new[] { "Relevance", "Coherence", "Completeness", "Groundedness" }
            : new[] { "Relevance", "Coherence", "Completeness" };

        var missingMetrics = expectedMetrics.Where(name => !result.Metrics.ContainsKey(name)).ToArray();
        Assert.True(
            missingMetrics.Length == 0,
            $"Scenario '{scenario.Name}' is missing metrics: {string.Join(", ", missingMetrics)}.");

        var failedMetrics = result.Metrics.Values
            .Where(metric => metric.ContainsDiagnostics(diagnostic => diagnostic.Severity == EvaluationDiagnosticSeverity.Error))
            .Select(metric => metric.Name)
            .ToArray();
        Assert.True(
            failedMetrics.Length == 0,
            $"Scenario '{scenario.Name}' has judge errors for: {string.Join(", ", failedMetrics)}. See the result file for details.");
    }

    private static List<ChatMessage> BuildEvaluatedMessages(EvaluationScenario scenario)
    {
        var messages = scenario.Turns
            .Select(turn => new ChatMessage(ToChatRole(turn.Role), turn.Content))
            .ToList();
        messages.Add(new ChatMessage(ChatRole.User, scenario.Question));
        return messages;
    }

    private static List<EvaluationContext> BuildContexts(EvaluationScenario scenario)
    {
        var contexts = new List<EvaluationContext> { new CompletenessEvaluatorContext(scenario.GroundTruth) };
        if (scenario.EvaluateGroundedness)
        {
            contexts.Add(new GroundednessEvaluatorContext(
                string.Join("\n\n", scenario.Chunks.Select(chunk => chunk.Content))));
        }

        return contexts;
    }

    private static List<IEvaluator> BuildEvaluators(EvaluationScenario scenario)
    {
        var evaluators = new List<IEvaluator> { new RelevanceEvaluator(), new CoherenceEvaluator() };
        if (scenario.EvaluateGroundedness)
        {
            evaluators.Add(new GroundednessEvaluator());
        }

        evaluators.Add(new CompletenessEvaluator());
        return evaluators;
    }

    private static ChatRole ToChatRole(MessageRole role) => role switch
    {
        MessageRole.User => ChatRole.User,
        MessageRole.Assistant => ChatRole.Assistant,
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Unsupported scenario turn role.")
    };
}
