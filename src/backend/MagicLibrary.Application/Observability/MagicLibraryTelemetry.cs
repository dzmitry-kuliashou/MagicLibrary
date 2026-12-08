using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace MagicLibrary.Application.Observability;

public static class MagicLibraryTelemetry
{
    public const string ActivitySourceName = "MagicLibrary.AI";
    public const string MeterName = "MagicLibrary.AI";

    public const string OperationTag = "operation";
    public const string ComponentTag = "component";
    public const string StageTag = "stage";
    public const string OutcomeTag = "outcome";
    public const string DirectionTag = "direction";
    public const string ErrorTypeTag = "error.type";
    public const string ExceptionTypeTag = "exception.type";

    public const string ChatOperation = "chat";
    public const string IndexingOperation = "indexing";

    public const string ApiComponent = "api";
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
    public const string InputDirection = "input";
    public const string OutputDirection = "output";

    private static readonly double[] RequestDurationBuckets =
    [
        0.1, 0.25, 0.5, 1, 2.5, 5, 10, 20, 30, 60, 90, 120, 180, 240, 300, 420, 600, 900, 1200, 1800,
    ];

    private static readonly double[] StageDurationBuckets =
    [
        0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10, 30, 60, 90, 120, 180, 300, 600, 900,
    ];

    private static readonly double[] BooksRetrievedBuckets =
    [
        0, 1, 2, 3, 4, 5, 10, 20, 50,
    ];

    public static IReadOnlyList<double> RequestDurationHistogramBoundariesSeconds { get; } =
        Array.AsReadOnly(RequestDurationBuckets);

    public static IReadOnlyList<double> StageDurationHistogramBoundariesSeconds { get; } =
        Array.AsReadOnly(StageDurationBuckets);

    public static IReadOnlyList<double> BooksRetrievedHistogramBoundaries { get; } =
        Array.AsReadOnly(BooksRetrievedBuckets);

    public static readonly ActivitySource ActivitySource = new(ActivitySourceName);

    public static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> Requests = Meter.CreateCounter<long>(
        "magiclibrary.ai.requests",
        "{request}",
        "Total AI chat requests started.");

    public static readonly Counter<long> RequestsCompleted = Meter.CreateCounter<long>(
        "magiclibrary.ai.requests.completed",
        "{request}",
        "AI chat requests completed successfully.");

    public static readonly Counter<long> RequestsFailed = Meter.CreateCounter<long>(
        "magiclibrary.ai.requests.failed",
        "{request}",
        "AI chat requests that failed.");

    public static readonly Counter<long> StageFailures = Meter.CreateCounter<long>(
        "magiclibrary.ai.stage.failures",
        "{failure}",
        "AI stage failures.");

    public static readonly Histogram<double> RequestDuration = Meter.CreateHistogram<double>(
        "magiclibrary.ai.request.duration",
        "s",
        "Duration of AI chat requests.");

    public static readonly Histogram<double> StageDuration = Meter.CreateHistogram<double>(
        "magiclibrary.ai.stage.duration",
        "s",
        "Duration of AI stages.");

    public static readonly Histogram<long> BooksRetrieved = Meter.CreateHistogram<long>(
        "magiclibrary.ai.books.retrieved",
        "{book}",
        "Distinct books represented in semantic-search results.");

    internal static readonly Counter<long> Tokens = Meter.CreateCounter<long>(
        "magiclibrary.ai.tokens",
        "{token}",
        "Provider-reported AI input and output tokens.");
}
