using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using MagicLibrary.Application.Chat;
using MagicLibrary.Core.ValueObjects;

namespace MagicLibrary.Infrastructure.Chat;

public sealed class ConversationContextSelector(HttpClient httpClient, string model)
    : IConversationContextSelector
{
    private const double MaximumRetrievalNeededProbabilityToSkip = 0.2;
    private const double RelevantMessageProbabilityThreshold = 0.5;
    private const string RetrievalQuestionKey = "requiresBookRetrieval";
    private const string MessageQuestionPrefix = "message_";

    private static readonly JsonSerializerOptions SerializerOptions =
        new(JsonSerializerDefaults.Web);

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
            new(conversationMessages, latestUserMessage.Content, [], true);

        var selectableMessages = messages
            .Select((message, index) => new { Message = message, Index = index })
            .Where(item => item.Message.Role != MessageRole.System)
            .ToArray();
        var questions = new Dictionary<string, SystemOneQuestion>(StringComparer.Ordinal)
        {
            [RetrievalQuestionKey] = new(
                "noul",
                "Does the latest user request need or possibly benefit from evidence from books in the library? " +
                "Answer yes for book-related requests and whenever uncertain. Answer no only when the request is clearly unrelated to books.")
        };
        foreach (var item in selectableMessages)
        {
            questions.Add(
                GetMessageQuestionKey(item.Index),
                new SystemOneQuestion(
                    "noul",
                    $"Is the message at original index {item.Index} relevant to understanding or retrieving information for the latest user request? " +
                    "Answer yes when it provides necessary context or identifies relevant books, and no when it is unrelated."));
        }

        var request = new SystemOneRequest(
            model,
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
            questions);

        using var response = await httpClient.PostAsJsonAsync(
            "v1/systemone",
            request,
            SerializerOptions,
            cancellationToken);
        response.EnsureSuccessStatusCode();

        SystemOneResponse? selection;
        try
        {
            selection = await response.Content.ReadFromJsonAsync<SystemOneResponse>(
                SerializerOptions,
                cancellationToken);
        }
        catch (JsonException)
        {
            return CreateFallbackSelection();
        }

        if (!TryGetProbability(selection, RetrievalQuestionKey, out var retrievalNeededProbability))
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
            priorSourceReferences,
            retrievalNeededProbability > MaximumRetrievalNeededProbabilityToSkip);
    }

    private static string GetMessageQuestionKey(int index) =>
        $"{MessageQuestionPrefix}{index}";

    private static bool TryGetProbability(
        SystemOneResponse? response,
        string questionKey,
        out double probability)
    {
        if (response?.Answers is { } answers &&
            answers.TryGetValue(questionKey, out var answer) &&
            string.Equals(answer.Type, "noul", StringComparison.Ordinal) &&
            answer.Noul is { } value &&
            double.IsFinite(value) &&
            value is >= 0 and <= 1)
        {
            probability = value;
            return true;
        }

        probability = default;
        return false;
    }

    private sealed record SystemOneRequest(
        [property: JsonPropertyName("model")]
        string Model,
        [property: JsonPropertyName("state")]
        object State,
        [property: JsonPropertyName("questions")]
        IReadOnlyDictionary<string, SystemOneQuestion> Questions);

    private sealed record SystemOneQuestion(
        [property: JsonPropertyName("type")]
        string Type,
        [property: JsonPropertyName("instructions")]
        string Instructions);

    private sealed record SystemOneResponse(
        [property: JsonPropertyName("answers")]
        Dictionary<string, SystemOneAnswer>? Answers);

    private sealed record SystemOneAnswer(
        [property: JsonPropertyName("type")]
        string? Type,
        [property: JsonPropertyName("noul")]
        double? Noul);
}
