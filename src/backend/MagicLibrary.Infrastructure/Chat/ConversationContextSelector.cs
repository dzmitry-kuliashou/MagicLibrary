using MagicLibrary.Application.Chat;
using MagicLibrary.Application.Observability;
using MagicLibrary.Core.ValueObjects;

namespace MagicLibrary.Infrastructure.Chat;

public sealed class ConversationContextSelector(
    HttpClient httpClient,
    string model)
    : SystemOneClassifierBase(httpClient, model), IConversationContextSelector
{
    private const double RelevantMessageProbabilityThreshold = 0.5;
    private const int MaxPriorUserMessages = 2;
    private const string MessageQuestionPrefix = "message_";

    public async Task<ConversationContextSelection> SelectAsync(
        IReadOnlyList<Message> messages,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(messages);

        var (selection, usage) = await AiStageTelemetry.TrackAsync(
            MagicLibraryTelemetry.ChatOperation,
            MagicLibraryTelemetry.ConversationContextComponent,
            MagicLibraryTelemetry.SelectConversationContextStage,
            cancellationToken,
            async () =>
            {
                var result = await SelectCoreAsync(messages, cancellationToken);
                // Span attributes only; the token metric is recorded after the stage completes.
                AiStageTelemetry.SetModelUsage(ModelName, result.Usage?.InputTokens, result.Usage?.OutputTokens);
                return result;
            });
        AiStageTelemetry.RecordTokenUsage(
            MagicLibraryTelemetry.ChatOperation,
            MagicLibraryTelemetry.ConversationContextComponent,
            usage?.InputTokens,
            usage?.OutputTokens,
            ModelName);
        return selection;
    }

    private async Task<(ConversationContextSelection Selection, SystemOneUsage? Usage)> SelectCoreAsync(
        IReadOnlyList<Message> messages,
        CancellationToken cancellationToken)
    {
        var latestUserMessageIndex = Enumerable.Range(0, messages.Count)
            .LastOrDefault(index => messages[index].Role == MessageRole.User, -1);
        if (latestUserMessageIndex < 0)
        {
            throw new ArgumentException("At least one user message is required.", nameof(messages));
        }

        var latestUserMessage = messages[latestUserMessageIndex];
        var conversationMessages = messages
            .Where(message => message.Role != MessageRole.System)
            .ToArray();

        ConversationContextSelection CreateFallbackSelection() =>
            new(conversationMessages, latestUserMessage.Content, []);

        var recentUserMessageIndices = messages
            .Select((message, index) => new { Message = message, Index = index })
            .Where(item => item.Message.Role == MessageRole.User)
            .TakeLast(MaxPriorUserMessages + 1)
            .Select(item => item.Index)
            .ToHashSet();
        var latestAssistantMessageIndex = messages
            .Select((message, index) => new { Message = message, Index = index })
            .LastOrDefault(item =>
                item.Index < latestUserMessageIndex &&
                item.Message.Role == MessageRole.Assistant)
            ?.Index;
        var selectableMessages = messages
            .Select((message, index) => new { Message = message, Index = index })
            .Where(item =>
                recentUserMessageIndices.Contains(item.Index) ||
                item.Index == latestAssistantMessageIndex)
            .ToArray();
        var questions = new Dictionary<string, SystemOneQuestion>(StringComparer.Ordinal);
        foreach (var item in selectableMessages)
        {
            var instructions = item.Message.Role == MessageRole.Assistant
                ? "Does this assistant response add information needed to form a useful book-retrieval query for embedding? " +
                  "Answer yes only when it provides a missing subject, reference, title, author, or other search detail absent " +
                  "from the user messages. Do not include it merely as conversation history for answer generation."
                : "Is this user message useful for forming a book-retrieval query to embed for the latest request? " +
                  "Answer yes when it provides necessary search context, and no when it is unrelated. " +
                  "Do not judge whether it is needed as conversation history for answer generation.";
            questions.Add(
                GetMessageQuestionKey(item.Index),
                new SystemOneQuestion(
                    "noul",
                    instructions));
        }

        var selection = await SendAsync(
            new
            {
                latestUserMessageIndex,
                messages = selectableMessages.Select(item => new
                {
                    item.Index,
                    Role = item.Message.Role.ToString().ToLowerInvariant(),
                    item.Message.Content,
                    item.Message.SourceReferences
                }).ToArray()
            },
            questions,
            cancellationToken);
        if (selection is null)
        {
            return (CreateFallbackSelection(), null);
        }

        var selectedIndices = new List<int>();
        foreach (var item in selectableMessages)
        {
            if (!TryGetProbability(
                    selection,
                    GetMessageQuestionKey(item.Index),
                    out var relevanceProbability))
            {
                return (CreateFallbackSelection(), selection.Usage);
            }

            if (item.Index == latestUserMessageIndex ||
                relevanceProbability >= RelevantMessageProbabilityThreshold)
            {
                selectedIndices.Add(item.Index);
            }
        }

        var orderedIndices = selectedIndices.Distinct().Order().ToArray();
        var retrievalQuery = string.Join(
            Environment.NewLine,
            orderedIndices.Select(index => messages[index].Content));
        if (string.IsNullOrWhiteSpace(retrievalQuery))
        {
            return (CreateFallbackSelection(), selection.Usage);
        }

        var priorSourceReferences = orderedIndices
            .Where(index => index < latestUserMessageIndex)
            .SelectMany(index => messages[index].SourceReferences)
            .Distinct()
            .ToArray();

        return (
            new ConversationContextSelection(
                conversationMessages,
                retrievalQuery,
                priorSourceReferences),
            selection.Usage);
    }

    private static string GetMessageQuestionKey(int index) =>
        $"{MessageQuestionPrefix}{index}";
}
