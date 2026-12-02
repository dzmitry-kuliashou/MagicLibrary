using MagicLibrary.Application.ConfigurationOptions;
using MagicLibrary.Application.EmbeddingGeneration;
using MagicLibrary.Application.KeywordExtraction;
using MagicLibrary.Application.PdfProcessing;
using MagicLibrary.Application.TextProcessing;
using Microsoft.Extensions.Options;

namespace MagicLibrary.Application.Indexing;

public sealed class PageIndexingService(
    IOptions<TextChunkingOptions> textChunkingOptions,
    IEmbeddingGenerator embeddingGenerator,
    IKeywordExtractor keywordExtractor)
{
    public async Task<PageIndexingResult> IndexPageAsync(
        PdfTextExtractionPage page,
        string? previousPageText,
        string? nextPageText,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        cancellationToken.ThrowIfCancellationRequested();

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
                errors.Add($"Page {page.PageNumber}, chunk {index + 1}: {exception.Message}");
            }
        }

        return new PageIndexingResult(
            chunks,
            await keywordsTask,
            errors);
    }

    private async Task<IReadOnlyList<string>> ExtractKeywordsAsync(
        string pageText,
        CancellationToken cancellationToken)
    {
        try
        {
            return await keywordExtractor.ExtractAsync(pageText, cancellationToken);
        }
        catch (Exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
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
