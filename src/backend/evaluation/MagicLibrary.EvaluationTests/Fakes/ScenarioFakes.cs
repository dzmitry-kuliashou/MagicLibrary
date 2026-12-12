using MagicLibrary.Application.Chat;
using MagicLibrary.Core.ValueObjects;
using MagicLibrary.EvaluationTests.Scenarios;

namespace MagicLibrary.EvaluationTests.Fakes;

internal static class ScenarioMapping
{
    public static SourceReference ToSourceReference(ScenarioChunk chunk) =>
        SourceReference.Create(Guid.Parse(chunk.BookId), chunk.Title, chunk.Page, Guid.Parse(chunk.ChunkId));

    public static RetrievedLibraryChunk ToRetrievedChunk(ScenarioChunk chunk) =>
        new(chunk.Content, ToSourceReference(chunk));

    public static IReadOnlyList<Message> ToMessages(EvaluationScenario scenario)
    {
        var messages = scenario.Turns
            .Select(turn => Message.Create(
                turn.Role,
                turn.Content,
                turn.SourceReferences.Select(ToSourceReference).ToArray()))
            .ToList();
        messages.Add(Message.Create(MessageRole.User, scenario.Question, []));
        return messages;
    }

    public static IReadOnlyList<SourceReference> ToPriorSourceReferences(EvaluationScenario scenario) =>
        scenario.Turns
            .SelectMany(turn => turn.SourceReferences)
            .Select(ToSourceReference)
            .Distinct()
            .ToArray();
}

internal sealed class ScenarioLibraryChatSearch(EvaluationScenario scenario) : ILibraryChatSearch
{
    public Task<IReadOnlyList<Guid>> SearchBooksAsync(
        string latestUserMessage,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Guid>>([]);

    public Task<IReadOnlyList<RetrievedLibraryChunk>> SearchChunksAsync(
        string query,
        IReadOnlyCollection<Guid>? bookIds,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<RetrievedLibraryChunk>>(
            scenario.Chunks.Select(ScenarioMapping.ToRetrievedChunk).ToArray());
}

internal sealed class ScenarioContextSelector(EvaluationScenario scenario) : IConversationContextSelector
{
    public Task<ConversationContextSelection> SelectAsync(
        IReadOnlyList<Message> messages,
        CancellationToken cancellationToken) =>
        Task.FromResult(new ConversationContextSelection(
            ScenarioMapping.ToMessages(scenario),
            scenario.Question,
            ScenarioMapping.ToPriorSourceReferences(scenario)));
}

internal sealed class ScenarioRelevanceEvaluator(EvaluationScenario scenario) : IUserMessageRelevanceEvaluator
{
    public Task<UserMessageEvaluation> EvaluateAsync(
        Message latestUserMessage,
        CancellationToken cancellationToken) =>
        Task.FromResult(new UserMessageEvaluation(scenario.RequiresBookRetrieval));
}
