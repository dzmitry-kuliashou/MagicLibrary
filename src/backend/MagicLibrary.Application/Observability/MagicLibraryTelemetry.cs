using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace MagicLibrary.Application.Observability;

public static class MagicLibraryTelemetry
{
    public const string ActivitySourceName = "MagicLibrary.AI";
    public const string MeterName = "MagicLibrary.AI";

    public const string AiClientSourceName = "MagicLibrary.AI.Client";

    public const string OperationTag = "magiclibrary.operation";
    public const string ComponentTag = "magiclibrary.component";
    public const string StageTag = "magiclibrary.stage";
    public const string OutcomeTag = "magiclibrary.outcome";
    public const string ErrorTypeTag = "error.type";
    public const string TokenTypeTag = "gen_ai.token.type";
    public const string RequestModelTag = "gen_ai.request.model";
    public const string UsageInputTokensTag = "gen_ai.usage.input_tokens";
    public const string UsageOutputTokensTag = "gen_ai.usage.output_tokens";

    public const string ChatOperation = "chat";
    public const string IndexingOperation = "indexing";
    
    public const string SystemOneClassifierComponent = "system_one_classifier";
    public const string ConversationContextComponent = "conversation_context";
    public const string SearchTermExtractionComponent = "search_term_extraction";
    public const string BookSearchComponent = "book_search";
    public const string PageIndexingComponent = "page_indexing";
    public const string KeywordExtractionComponent = "keyword_extraction";
    public const string EmbeddingComponent = "embedding";
    public const string SemanticSearchComponent = "semantic_search";
    public const string RagComponent = "rag";

    public const string ClassifyQueryStage = "ClassifyQuery";
    public const string SelectConversationContextStage = "SelectConversationContext";
    public const string ExtractKeywordsStage = "ExtractKeywords";
    public const string SearchBooksStage = "SearchBooks";
    public const string GenerateEmbeddingStage = "GenerateEmbedding";
    public const string SemanticSearchStage = "SemanticSearch";
    public const string IndexPageStage = "IndexPage";
    public const string GenerateRagResponseStage = "GenerateRagResponse";

    public const string CompletedOutcome = "completed";
    public const string FailedOutcome = "failed";
    public const string CancelledOutcome = "cancelled";
    public const string IncompleteOutcome = "incomplete";
    public const string InputTokenType = "input";
    public const string OutputTokenType = "output";

    public const string StreamErrorType = "StreamError";

    public const string ExceptionEventName = "exception";
    public const string ExceptionTypeTag = "exception.type";
    public const string ExceptionStackTraceTag = "exception.stacktrace";

    private static readonly double[] RequestDurationBuckets =
    [
        0.1, 0.25, 0.5, 1, 2.5, 5, 10, 20, 30, 60, 90, 120, 180, 240, 300, 420, 600, 900, 1200, 1800,
    ];

    private static readonly double[] StageDurationBuckets =
    [
        0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10, 30, 60, 90, 120, 180, 300, 600, 900,
    ];

    private static readonly long[] BooksRetrievedBuckets =
    [
        0, 1, 2, 3, 4, 5, 10, 20, 50,
    ];

    public static readonly ActivitySource ActivitySource = new(ActivitySourceName);

    public static readonly Meter Meter = new(MeterName);

    public static readonly Histogram<double> RequestDuration = Meter.CreateHistogram<double>(
        "magiclibrary.ai.request.duration",
        "s",
        "Duration of AI chat requests.",
        tags: null,
        advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = RequestDurationBuckets });

    public static readonly Histogram<double> StageDuration = Meter.CreateHistogram<double>(
        "magiclibrary.ai.stage.duration",
        "s",
        "Duration of AI stages.",
        tags: null,
        advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = StageDurationBuckets });

    public static readonly Histogram<long> BooksRetrieved = Meter.CreateHistogram<long>(
        "magiclibrary.ai.books.retrieved",
        "{book}",
        "Distinct books represented in semantic-search results.",
        tags: null,
        advice: new InstrumentAdvice<long> { HistogramBucketBoundaries = BooksRetrievedBuckets });

    internal static readonly Counter<long> Tokens = Meter.CreateCounter<long>(
        "magiclibrary.ai.tokens",
        "{token}",
        "Provider-reported AI input and output tokens.");

    // Records the exception type and stack trace only; the message may carry user or document data.
    public static void AddExceptionEvent(Activity? activity, string errorType, Exception exception)
    {
        if (activity is null)
        {
            return;
        }

        var tags = new ActivityTagsCollection
        {
            { ExceptionTypeTag, errorType }
        };
        if (exception.StackTrace is { } stackTrace)
        {
            tags.Add(ExceptionStackTraceTag, stackTrace);
        }

        activity.AddEvent(new ActivityEvent(ExceptionEventName, tags: tags));
    }
}
