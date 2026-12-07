using MagicLibrary.Application.Chat;
using MagicLibrary.Application.Observability;
using MagicLibrary.Core.ValueObjects;
using Microsoft.Extensions.Logging;

namespace MagicLibrary.Infrastructure.Chat;

public sealed class UserMessageRelevanceEvaluator(
    HttpClient httpClient,
    string model,
    ILogger<UserMessageRelevanceEvaluator> logger)
    : SystemOneClassifierBase(httpClient, model), IUserMessageRelevanceEvaluator
{
    private const double MaximumRetrievalNeededProbabilityToSkip = 0.2;
    private const string RetrievalQuestionKey = "requiresBookRetrieval";

    public async Task<bool> IsRelevantAsync(
        Message latestUserMessage,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(latestUserMessage);

        var relevance = await AiStageTelemetry.TrackAsync(
            logger,
            MagicLibraryTelemetry.ChatOperation,
            MagicLibraryTelemetry.SystemOneClassifierComponent,
            MagicLibraryTelemetry.ClassifyQueryStage,
            ModelName,
            cancellationToken,
            () => SendAsync(
                new { message = latestUserMessage.Content },
                new Dictionary<string, SystemOneQuestion>(StringComparer.Ordinal)
                {
                    [RetrievalQuestionKey] = new(
                        "noul",
                        "Does the latest user request need or possibly benefit from evidence from books in the library? " +
                        "Answer yes for book-related requests and whenever uncertain. Answer no only when the request is clearly unrelated to books.")
                },
                cancellationToken));
        AiStageTelemetry.RecordTokenUsage(
            MagicLibraryTelemetry.ChatOperation,
            MagicLibraryTelemetry.SystemOneClassifierComponent,
            relevance?.Usage?.InputTokens,
            relevance?.Usage?.OutputTokens);
        return !TryGetProbability(relevance, RetrievalQuestionKey, out var probability) ||
               probability > MaximumRetrievalNeededProbabilityToSkip;
    }
}
