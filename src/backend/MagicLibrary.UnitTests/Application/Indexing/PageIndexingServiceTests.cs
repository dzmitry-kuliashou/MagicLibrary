using MagicLibrary.Application.ConfigurationOptions;
using MagicLibrary.Application.EmbeddingGeneration;
using MagicLibrary.Application.Indexing;
using MagicLibrary.Application.KeywordExtraction;
using MagicLibrary.Application.Observability;
using MagicLibrary.Application.PdfProcessing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace MagicLibrary.UnitTests.Application.Indexing;

public sealed class PageIndexingServiceTests
{
    [Fact]
    public async Task IndexPageAsync_EmbeddingFailure_LogsExceptionOnceAsWarning()
    {
        const string embeddingFailure = "Embedding provider failed.";
        var embeddingGenerator = new Mock<IEmbeddingGenerator>();
        embeddingGenerator
            .Setup(generator => generator.GenerateAsync(
                It.IsAny<string>(),
                MagicLibraryTelemetry.IndexingOperation,
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(embeddingFailure));
        var keywordExtractor = new Mock<IKeywordExtractor>();
        keywordExtractor
            .Setup(extractor => extractor.ExtractAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<string>)[]);
        var logger = new RecordingLogger();
        var service = CreateService(embeddingGenerator.Object, keywordExtractor.Object, logger);

        var result = await service.IndexPageAsync(
            new PdfTextExtractionPage(1, "Page text."),
            null,
            null,
            CancellationToken.None);

        Assert.Single(result.Errors);
        var loggedFailure = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Equal(embeddingFailure, loggedFailure.Exception?.Message);
    }

    [Fact]
    public async Task IndexPageAsync_KeywordFailure_LogsExceptionOnceAsWarning()
    {
        const string keywordFailure = "Keyword provider failed.";
        var embeddingGenerator = new Mock<IEmbeddingGenerator>();
        embeddingGenerator
            .Setup(generator => generator.GenerateAsync(
                It.IsAny<string>(),
                MagicLibraryTelemetry.IndexingOperation,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<float>)[1f, 2f]);
        var keywordExtractor = new Mock<IKeywordExtractor>();
        keywordExtractor
            .Setup(extractor => extractor.ExtractAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(keywordFailure));
        var logger = new RecordingLogger();
        var service = CreateService(embeddingGenerator.Object, keywordExtractor.Object, logger);

        var result = await service.IndexPageAsync(
            new PdfTextExtractionPage(1, "Page text."),
            null,
            null,
            CancellationToken.None);

        Assert.Empty(result.Keywords);
        var loggedFailure = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Equal(keywordFailure, loggedFailure.Exception?.Message);
    }

    private static PageIndexingService CreateService(
        IEmbeddingGenerator embeddingGenerator,
        IKeywordExtractor keywordExtractor,
        ILogger<PageIndexingService> logger) =>
        new(
            Options.Create(new TextChunkingOptions { OverlapCharacters = 0 }),
            embeddingGenerator,
            keywordExtractor,
            logger);

    private sealed class RecordingLogger : ILogger<PageIndexingService>
    {
        public List<(LogLevel Level, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add((logLevel, exception));
        }
    }
}
