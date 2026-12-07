using MagicLibrary.Application.ConfigurationOptions;
using MagicLibrary.Application.EmbeddingGeneration;
using MagicLibrary.Application.KeywordExtraction;
using MagicLibrary.Application.Observability;
using MagicLibrary.Application.PdfProcessing;
using MagicLibrary.Application.TextProcessing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MagicLibrary.Application.Indexing;

public sealed class PageIndexingService(
    IOptions<TextChunkingOptions> textChunkingOptions,
    IEmbeddingGenerator embeddingGenerator,
    IKeywordExtractor keywordExtractor,
    ILogger<PageIndexingService> logger)
{
    public async Task<PageIndexingResult> IndexPageAsync(
        PdfTextExtractionPage page,
        string? previousPageText,
        string? nextPageText,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        cancellationToken.ThrowIfCancellationRequested();

        return await AiStageTelemetry.TrackAsync(
            logger,
            MagicLibraryTelemetry.IndexingOperation,
            MagicLibraryTelemetry.PageIndexingComponent,
            MagicLibraryTelemetry.IndexPageStage,
            null,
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
                            cancellationToken);
                        chunks.Add(new PageIndexingChunk(chunkText, embedding));
                    }
                    catch (Exception exception) when (
                        exception is not OperationCanceledException ||
                        !cancellationToken.IsCancellationRequested)
                    {
                        logger.LogWarning(
                            "AI stage {Stage} failed for {Operation} in component {Component} with exception type {ExceptionType}; continuing indexing.",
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
            logger.LogWarning(
                "AI stage {Stage} failed for {Operation} in component {Component} with exception type {ExceptionType}; continuing without page keywords.",
                MagicLibraryTelemetry.ExtractKeywordsStage,
                MagicLibraryTelemetry.IndexingOperation,
                MagicLibraryTelemetry.KeywordExtractionComponent,
                exception.GetType().Name);
            return [];
        }
    }
}

public sealed record PageIndexingChunk(
    string Text,
    IReadOnlyList<float> Embedding);

public sealed record PageIndexingResult(
    IReadOnlyList<PageIndexingChunk> Chunks,
    IReadOnlyList<string> Keywords,
    IReadOnlyList<string> Errors);
