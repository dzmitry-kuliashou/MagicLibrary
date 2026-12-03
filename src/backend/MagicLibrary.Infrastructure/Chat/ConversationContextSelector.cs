using MagicLibrary.Application.Chat;
using MagicLibrary.Core.ValueObjects;

namespace MagicLibrary.Infrastructure.Chat;

public sealed class ConversationContextSelector(HttpClient httpClient, string model)
    : SystemOneClassifierBase(httpClient, model), IConversationContextSelector
{
    private const double RelevantMessageProbabilityThreshold = 0.5;
    private const string MessageQuestionPrefix = "message_";

    public async Task<ConversationContextSelection> SelectAsync(
        IReadOnlyList<Message> messages,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(messages);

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

        var selectableMessages = messages
            .Select((message, index) => new { Message = message, Index = index })
            .Where(item => item.Message.Role != MessageRole.System)
            .ToArray();
        var questions = new Dictionary<string, SystemOneQuestion>(StringComparer.Ordinal);
        foreach (var item in selectableMessages)
        {
            questions.Add(
                GetMessageQuestionKey(item.Index),
                new SystemOneQuestion(
                    "noul",
                    $"Is the message at original index {item.Index} relevant to understanding or retrieving information for the latest user request? " +
                    "Answer yes when it provides necessary context or identifies relevant books, and no when it is unrelated."));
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
            return CreateFallbackSelection();
        }

        var selectedIndices = new List<int>();
        foreach (var item in selectableMessages)
        {
            if (!TryGetProbability(
                    selection,
                    GetMessageQuestionKey(item.Index),
                    out var relevanceProbability))
            {
                return CreateFallbackSelection();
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
            return CreateFallbackSelection();
        }

        var priorSourceReferences = orderedIndices
            .Where(index => index < latestUserMessageIndex)
            .SelectMany(index => messages[index].SourceReferences)
            .Distinct()
            .ToArray();

        return new ConversationContextSelection(
            conversationMessages,
            retrievalQuery,
            priorSourceReferences);
    }

    private static string GetMessageQuestionKey(int index) =>
        $"{MessageQuestionPrefix}{index}";
}
