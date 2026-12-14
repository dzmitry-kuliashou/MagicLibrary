using MagicLibrary.Application.ConfigurationOptions;
using MagicLibrary.Application.EmbeddingGeneration;
using MagicLibrary.Application.KeywordExtraction;
using MagicLibrary.Application.Observability;
using MagicLibrary.Application.PdfProcessing;
using MagicLibrary.Application.TextProcessing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MagicLibrary.Application.Indexing;

public sealed partial class PageIndexingService(
    IOptions<TextChunkingOptions> textChunkingOptions,
    IEmbeddingGenerator embeddingGenerator,
    IKeywordExtractor keywordExtractor,
    ILogger<PageIndexingService> logger)
{
    private readonly ILogger _logger = logger;

    public async Task<PageIndexingResult> IndexPageAsync(
        PdfTextExtractionPage page,
        string? previousPageText,
        string? nextPageText,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        cancellationToken.ThrowIfCancellationRequested();

        return await AiStageTelemetry.TrackAsync(
            MagicLibraryTelemetry.IndexingOperation,
            MagicLibraryTelemetry.PageIndexingComponent,
            MagicLibraryTelemetry.IndexPageStage,
            cancellationToken,
            async () =>
            {
                var pageChunks = PageTextChunker.SplitPage(
                    page.Text,
                    previousPageText,
                    nextPageText,
                    textChunkingOptions.Value);
                var keywordsTask = ExtractKeywordsAsync(page.Text, cancellationToken);
                var chunks = new List<PageIndexingChunk>(pageChunks.Count);
                var errors = new List<string>();

                for (var index = 0; index < pageChunks.Count; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var chunkText = pageChunks[index];
                    try
                    {
                        var embedding = await embeddingGenerator.GenerateAsync(
                            chunkText,
                            MagicLibraryTelemetry.IndexingOperation,
                            cancellationToken);
                        chunks.Add(new PageIndexingChunk(chunkText, embedding));
                    }
                    catch (Exception exception) when (
                        exception is not OperationCanceledException ||
                        !cancellationToken.IsCancellationRequested)
                    {
                        LogEmbeddingStageFailed(
                            exception,
                            MagicLibraryTelemetry.GenerateEmbeddingStage,
                            MagicLibraryTelemetry.IndexingOperation,
                            MagicLibraryTelemetry.EmbeddingComponent,
                            exception.GetType().Name);
                        errors.Add($"Page {page.PageNumber}, chunk {index + 1}: {exception.Message}");
                    }
                }

                var result = new PageIndexingResult(
                    chunks,
                    await keywordsTask,
                    errors);
                return result;
            });
    }

    private async Task<IReadOnlyList<string>> ExtractKeywordsAsync(
        string pageText,
        CancellationToken cancellationToken)
    {
        try
        {
            return await keywordExtractor.ExtractAsync(pageText, cancellationToken);
        }
        catch (Exception exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LogKeywordStageFailed(
                exception,
                MagicLibraryTelemetry.ExtractKeywordsStage,
                MagicLibraryTelemetry.IndexingOperation,
                MagicLibraryTelemetry.KeywordExtractionComponent,
                exception.GetType().Name);
            return [];
        }
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "AI stage {Stage} failed for {Operation} in component {Component} with exception type {ExceptionType}; continuing indexing.")]
    private partial void LogEmbeddingStageFailed(
        Exception exception,
        string stage,
        string operation,
        string component,
        string exceptionType);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "AI stage {Stage} failed for {Operation} in component {Component} with exception type {ExceptionType}; continuing without page keywords.")]
    private partial void LogKeywordStageFailed(
        Exception exception,
        string stage,
        string operation,
        string component,
        string exceptionType);
}

public sealed record PageIndexingChunk(
    string Text,
    IReadOnlyList<float> Embedding);

public sealed record PageIndexingResult(
    IReadOnlyList<PageIndexingChunk> Chunks,
    IReadOnlyList<string> Keywords,
    IReadOnlyList<string> Errors);
