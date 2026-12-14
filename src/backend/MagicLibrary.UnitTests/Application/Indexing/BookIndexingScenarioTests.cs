using MagicLibrary.Application.Observability;
using ErrorOr;
using MagicLibrary.Application.Commands;
using MagicLibrary.Application.ConfigurationOptions;
using MagicLibrary.Application.EmbeddingGeneration;
using MagicLibrary.Application.Errors;
using MagicLibrary.Application.Indexing;
using MagicLibrary.Application.KeywordExtraction;
using MagicLibrary.Application.PdfProcessing;
using MagicLibrary.Core.Aggregates;
using MagicLibrary.Core.Repositories.Documents;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace MagicLibrary.UnitTests.Application.Indexing;

public sealed class BookIndexingScenarioTests
{
    [Fact]
    public async Task Execute_BookDoesNotExist_ReturnsNotFound()
    {
        using var fixture = new ScenarioFixture();
        var bookId = Guid.NewGuid();
        var scenario = fixture.CreateScenario();

        var result = await scenario.ExecuteAsync(
            IndexingJob.Create(bookId),
            CancellationToken.None);

        var error = Assert.Single(result.Errors);
        Assert.Equal(ErrorType.NotFound, error.Type);
        Assert.Equal(BookErrors.BookNotFound(bookId).Code, error.Code);
        fixture.BookReadRepository.Verify(
            repository => repository.GetByIdAsync(bookId, CancellationToken.None),
            Times.Once);
        fixture.PdfTextExtractor.Verify(
            extractor => extractor.ExtractAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        fixture.Sender.Verify(
            sender => sender.Send(
                It.IsAny<ResetBookIndexingCommand>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        fixture.Sender.Verify(
            sender => sender.Send(
                It.IsAny<MarkBookIndexingStartedCommand>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Execute_PdfDoesNotExist_ReturnsFailureWithoutResetting()
    {
        using var fixture = new ScenarioFixture();
        var book = Book.Create(
            "book.pdf",
            "Title",
            "Author",
            "content-hash",
            new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        var indexedAt = new DateTimeOffset(2026, 2, 3, 4, 5, 6, TimeSpan.Zero);
        book.MarkIndexingStarted();
        book.MarkIndexed(indexedAt);
        book.AddKeywords(["semantic", "search"]);
        fixture.ConfigureSuccessfulCommands(book);
        var scenario = fixture.CreateScenario();

        var result = await scenario.ExecuteAsync(
            IndexingJob.Create(book.Id),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(BookIndexingStatus.Indexed, book.IndexingStatus);
        Assert.Equal(indexedAt, book.IndexedAt);
        Assert.Equal(2, book.Keywords.Count);
        Assert.Contains("semantic", book.Keywords);
        Assert.Contains("search", book.Keywords);
        fixture.BookReadRepository.Verify(
            repository => repository.GetByIdAsync(book.Id, CancellationToken.None),
            Times.Once);
        fixture.PdfTextExtractor.Verify(
            extractor => extractor.ExtractAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        fixture.Sender.Verify(
            sender => sender.Send(
                It.IsAny<ResetBookIndexingCommand>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        fixture.Sender.Verify(
            sender => sender.Send(
                It.IsAny<MarkBookIndexingStartedCommand>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Execute_ChunkEmbeddingCancellation_PropagatesAndDoesNotMarkBookFailed()
    {
        using var fixture = new ScenarioFixture();
        using var cancellationTokenSource = new CancellationTokenSource();
        var book = Book.Create(
            "book.pdf",
            "Title",
            "Author",
            "content-hash",
            new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        fixture.ConfigureSuccessfulCommands(book);
        var filePath = Path.Combine(fixture.Storage.Path, book.SourceFileName);
        await File.WriteAllTextAsync(filePath, "PDF fixture");
        fixture.ConfigureExtraction(
            filePath,
            new PdfTextExtractionResult(
                [new PdfTextExtractionPage(1, "abcdefgh")],
                "Title",
                "Author"));
        fixture.EmbeddingGenerator
            .Setup(generator => generator.GenerateAsync("abcd", MagicLibraryTelemetry.IndexingOperation, cancellationTokenSource.Token))
            .Returns((string _, string _, CancellationToken token) =>
            {
                cancellationTokenSource.Cancel();
                return Task.FromCanceled<IReadOnlyList<float>>(token);
            });
        var scenario = fixture.CreateScenario(new TextChunkingOptions
        {
            MaxChunkCharacters = 4,
            OverlapCharacters = 0
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await scenario.ExecuteAsync(
                IndexingJob.Create(book.Id),
                cancellationTokenSource.Token));

        Assert.Equal(BookIndexingStatus.InProgress, book.IndexingStatus);
        fixture.EmbeddingGenerator.Verify(
            generator => generator.GenerateAsync("abcd", MagicLibraryTelemetry.IndexingOperation, cancellationTokenSource.Token),
            Times.Once);
        fixture.EmbeddingGenerator.Verify(
            generator => generator.GenerateAsync("efgh", MagicLibraryTelemetry.IndexingOperation, cancellationTokenSource.Token),
            Times.Never);
        fixture.Sender.Verify(
            sender => sender.Send(
                It.IsAny<MarkBookIndexingFailedCommand>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        fixture.Sender.Verify(
            sender => sender.Send(
                It.IsAny<MarkBookIndexedCommand>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Execute_PdfExtractionFails_ReturnsFailureWithoutResetting(bool cancellationRequested)
    {
        using var fixture = new ScenarioFixture();
        using var cancellationTokenSource = new CancellationTokenSource();
        var book = Book.Create(
            "book.pdf",
            "Title",
            "Author",
            "content-hash",
            new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        var indexedAt = new DateTimeOffset(2026, 2, 3, 4, 5, 6, TimeSpan.Zero);
        book.MarkIndexingStarted();
        book.MarkIndexed(indexedAt);
        book.AddKeywords(["semantic", "search"]);
        fixture.ConfigureSuccessfulCommands(book);
        var filePath = Path.Combine(fixture.Storage.Path, book.SourceFileName);
        await File.WriteAllTextAsync(filePath, "Invalid PDF fixture");
        fixture.PdfTextExtractor
            .Setup(extractor => extractor.ExtractAsync(
                filePath,
                It.IsAny<CancellationToken>()))
            .Returns((string _, CancellationToken token) =>
            {
                if (cancellationRequested)
                {
                    cancellationTokenSource.Cancel();
                    return Task.FromCanceled<PdfTextExtractionResult>(token);
                }

                return Task.FromException<PdfTextExtractionResult>(
                    new InvalidDataException("Invalid PDF."));
            });
        var scenario = fixture.CreateScenario();

        if (cancellationRequested)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                await scenario.ExecuteAsync(
                    IndexingJob.Create(book.Id),
                    cancellationTokenSource.Token));
        }
        else
        {
            var result = await scenario.ExecuteAsync(
                IndexingJob.Create(book.Id),
                cancellationTokenSource.Token);
            Assert.True(result.IsError);
        }

        Assert.Equal(BookIndexingStatus.Indexed, book.IndexingStatus);
        Assert.Equal(indexedAt, book.IndexedAt);
        Assert.Equal(2, book.Keywords.Count);
        Assert.Contains("semantic", book.Keywords);
        Assert.Contains("search", book.Keywords);
        fixture.BookReadRepository.Verify(
            repository => repository.GetByIdAsync(book.Id, It.IsAny<CancellationToken>()),
            Times.Once);
        fixture.PdfTextExtractor.Verify(
            extractor => extractor.ExtractAsync(filePath, It.IsAny<CancellationToken>()),
            Times.Once);
        fixture.Sender.Verify(
            sender => sender.Send(
                It.IsAny<ResetBookIndexingCommand>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        fixture.Sender.Verify(
            sender => sender.Send(
                It.IsAny<MarkBookIndexingStartedCommand>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Execute_MultipleUsablePages_IndexesOnlyRequestedBookAndUpdatesPageProgress()
    {
        using var fixture = new ScenarioFixture();
        const string fileName = "multi-page-book.pdf";
        const string firstPageText = "First usable page";
        const string lastPageText = "Last usable page";
        var filePath = Path.Combine(fixture.Storage.Path, fileName);
        await File.WriteAllTextAsync(filePath, "PDF fixture");
        var extraction = new PdfTextExtractionResult(
            [
                new PdfTextExtractionPage(2, firstPageText),
                new PdfTextExtractionPage(5, "  "),
                new PdfTextExtractionPage(9, lastPageText)
            ],
            "Title",
            "Author");
        fixture.ConfigureExtraction(filePath, extraction);
        var book = Book.Create(
            fileName,
            "Title",
            "Author",
            "content-hash",
            new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        fixture.ConfigureSuccessfulCommands(book);
        fixture.EmbeddingGenerator
            .Setup(generator => generator.GenerateAsync(firstPageText, MagicLibraryTelemetry.IndexingOperation, CancellationToken.None))
            .ReturnsAsync((IReadOnlyList<float>)[1f, 2f]);
        fixture.EmbeddingGenerator
            .Setup(generator => generator.GenerateAsync(lastPageText, MagicLibraryTelemetry.IndexingOperation, CancellationToken.None))
            .ReturnsAsync((IReadOnlyList<float>)[3f, 4f]);
        fixture.KeywordExtractor
            .Setup(extractor => extractor.ExtractAsync(firstPageText, CancellationToken.None))
            .ReturnsAsync((IReadOnlyList<string>)["first"]);
        fixture.KeywordExtractor
            .Setup(extractor => extractor.ExtractAsync(lastPageText, CancellationToken.None))
            .ReturnsAsync((IReadOnlyList<string>)["last"]);
        ReplaceDocumentChunksCommand? replacedChunks = null;
        fixture.Sender
            .Setup(sender => sender.Send(
                It.IsAny<ReplaceDocumentChunksCommand>(),
                It.IsAny<CancellationToken>()))
            .Returns((ReplaceDocumentChunksCommand command, CancellationToken _) =>
            {
                replacedChunks = command;
                return Task.FromResult<ErrorOr<Success>>(Result.Success);
            });
        var scenario = fixture.CreateScenario();

        var result = await scenario.ExecuteAsync(
            IndexingJob.Create(book.Id),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(BookIndexingStatus.Indexed, book.IndexingStatus);
        Assert.Equal(new[] { "first", "last" }, book.Keywords.OrderBy(keyword => keyword));
        Assert.NotNull(replacedChunks);
        Assert.Equal(book.Id, replacedChunks.BookId);
        Assert.Collection(
            replacedChunks.Chunks,
            chunk =>
            {
                Assert.Equal(0, chunk.ChunkIndex);
                Assert.Equal(2, chunk.PageNumber);
                Assert.Equal(firstPageText, chunk.Content);
                Assert.Equal(new[] { 1f, 2f }, chunk.Embedding);
            },
            chunk =>
            {
                Assert.Equal(1, chunk.ChunkIndex);
                Assert.Equal(9, chunk.PageNumber);
                Assert.Equal(lastPageText, chunk.Content);
                Assert.Equal(new[] { 3f, 4f }, chunk.Embedding);
            });
        fixture.EmbeddingGenerator.Verify(
            generator => generator.GenerateAsync(firstPageText, MagicLibraryTelemetry.IndexingOperation, CancellationToken.None),
            Times.Once);
        fixture.EmbeddingGenerator.Verify(
            generator => generator.GenerateAsync(lastPageText, MagicLibraryTelemetry.IndexingOperation, CancellationToken.None),
            Times.Once);
        fixture.EmbeddingGenerator.Verify(
            generator => generator.GenerateAsync(
                It.Is<string>(text => string.IsNullOrWhiteSpace(text)),
                MagicLibraryTelemetry.IndexingOperation, CancellationToken.None),
            Times.Never);
        fixture.KeywordExtractor.Verify(
            extractor => extractor.ExtractAsync(firstPageText, CancellationToken.None),
            Times.Once);
        fixture.KeywordExtractor.Verify(
            extractor => extractor.ExtractAsync(lastPageText, CancellationToken.None),
            Times.Once);
        fixture.KeywordExtractor.Verify(
            extractor => extractor.ExtractAsync(
                It.Is<string>(text => string.IsNullOrWhiteSpace(text)),
                CancellationToken.None),
            Times.Never);
        fixture.Sender.Verify(
            sender => sender.Send(
                It.Is<AddBookKeywordsCommand>(command =>
                    command.BookId == book.Id
                    && command.Keywords.SequenceEqual(new[] { "first", "last" })),
                CancellationToken.None),
            Times.Once);
        var progress = fixture.Sender.Invocations
            .Select(invocation => invocation.Arguments[0])
            .OfType<UpdateIndexingJobProgressCommand>()
            .Select(command => command.Progress);
        Assert.Equal(
            new[] { "1 of 2 pages processed", "2 of 2 pages processed" },
            progress);
        fixture.BookReadRepository.Verify(
            repository => repository.GetByIdAsync(book.Id, CancellationToken.None),
            Times.Once);
    }

    [Fact]
    public async Task Execute_LongPage_CreatesChunksWithPageNumbersAndSequentialIndexes()
    {
        using var fixture = new ScenarioFixture();
        const string fileName = "long-page-book.pdf";
        const string firstPageText = "first";
        const string longPageText = "abcdefghijklmnop";
        const string lastPageText = "next";
        var filePath = Path.Combine(fixture.Storage.Path, fileName);
        await File.WriteAllTextAsync(filePath, "PDF fixture");
        fixture.ConfigureExtraction(
            filePath,
            new PdfTextExtractionResult(
                [
                    new PdfTextExtractionPage(1, firstPageText),
                    new PdfTextExtractionPage(2, longPageText),
                    new PdfTextExtractionPage(3, lastPageText)
                ],
                "Title",
                "Author"));
        var book = Book.Create(
            fileName,
            "Title",
            "Author",
            "content-hash",
            new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        fixture.ConfigureSuccessfulCommands(book);
        ReplaceDocumentChunksCommand? replacedChunks = null;
        fixture.Sender
            .Setup(sender => sender.Send(
                It.IsAny<ReplaceDocumentChunksCommand>(),
                It.IsAny<CancellationToken>()))
            .Returns((ReplaceDocumentChunksCommand command, CancellationToken _) =>
            {
                replacedChunks = command;
                return Task.FromResult<ErrorOr<Success>>(Result.Success);
            });
        var scenario = fixture.CreateScenario(
            new TextChunkingOptions
            {
                MaxChunkCharacters = 10,
                OverlapCharacters = 2
            });

        var result = await scenario.ExecuteAsync(
            IndexingJob.Create(book.Id),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.NotNull(replacedChunks);
        Assert.Equal(book.Id, replacedChunks.BookId);
        Assert.Equal(
            new[] { "firstab", "stabcdefgh", "ghijklmnop", "opne", "opnext" },
            replacedChunks.Chunks.Select(chunk => chunk.Content));
        Assert.Equal(
            new[] { 1, 2, 2, 2, 3 },
            replacedChunks.Chunks.Select(chunk => chunk.PageNumber));
        Assert.Equal(
            new[] { 0, 1, 2, 3, 4 },
            replacedChunks.Chunks.Select(chunk => chunk.ChunkIndex));
        Assert.All(
            replacedChunks.Chunks,
            chunk => Assert.Equal(new[] { 1f, 2f }, chunk.Embedding));
        Assert.Equal(
            new[] { "firstab", "stabcdefgh", "ghijklmnop", "opne", "opnext" },
            fixture.EmbeddingGenerator.Invocations
                .Select(invocation => invocation.Arguments[0])
                .OfType<string>());
        fixture.KeywordExtractor.Verify(
            extractor => extractor.ExtractAsync(firstPageText, CancellationToken.None),
            Times.Once);
        fixture.KeywordExtractor.Verify(
            extractor => extractor.ExtractAsync(longPageText, CancellationToken.None),
            Times.Once);
        fixture.KeywordExtractor.Verify(
            extractor => extractor.ExtractAsync(lastPageText, CancellationToken.None),
            Times.Once);
    }

    [Fact]
    public async Task Execute_NoUsablePages_ReplacesWithEmptyChunksAndMarksIndexed()
    {
        using var fixture = new ScenarioFixture();
        const string fileName = "empty-book.pdf";
        var filePath = Path.Combine(fixture.Storage.Path, fileName);
        await File.WriteAllTextAsync(filePath, "PDF fixture");
        fixture.ConfigureExtraction(
            filePath,
            new PdfTextExtractionResult(
                [
                    new PdfTextExtractionPage(1, ""),
                    new PdfTextExtractionPage(2, "  ")
                ],
                "Title",
                "Author"));
        var book = Book.Create(
            fileName,
            "Title",
            "Author",
            "content-hash",
            new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        fixture.ConfigureSuccessfulCommands(book);
        ReplaceDocumentChunksCommand? replacedChunks = null;
        fixture.Sender
            .Setup(sender => sender.Send(
                It.IsAny<ReplaceDocumentChunksCommand>(),
                It.IsAny<CancellationToken>()))
            .Returns((ReplaceDocumentChunksCommand command, CancellationToken _) =>
            {
                replacedChunks = command;
                return Task.FromResult<ErrorOr<Success>>(Result.Success);
            });
        var scenario = fixture.CreateScenario();

        var result = await scenario.ExecuteAsync(
            IndexingJob.Create(book.Id),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(BookIndexingStatus.Indexed, book.IndexingStatus);
        Assert.Empty(book.Keywords);
        Assert.NotNull(replacedChunks);
        Assert.Equal(book.Id, replacedChunks.BookId);
        Assert.Empty(replacedChunks.Chunks);
        fixture.EmbeddingGenerator.Verify(
            generator => generator.GenerateAsync(
                It.IsAny<string>(),
                MagicLibraryTelemetry.IndexingOperation,
                It.IsAny<CancellationToken>()),
            Times.Never);
        fixture.KeywordExtractor.Verify(
            extractor => extractor.ExtractAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        Assert.DoesNotContain(
            fixture.Sender.Invocations.Select(invocation => invocation.Arguments[0]),
            command => command is UpdateIndexingJobProgressCommand);
        fixture.Sender.Verify(
            sender => sender.Send(
                It.Is<AddBookKeywordsCommand>(command =>
                    command.BookId == book.Id && !command.Keywords.Any()),
                CancellationToken.None),
            Times.Once);
        fixture.Sender.Verify(
            sender => sender.Send(
                It.Is<MarkBookIndexedCommand>(command => command.BookId == book.Id),
                CancellationToken.None),
            Times.Once);
    }

    [Fact]
    public async Task Execute_EmbeddingFails_MarksBookFailedWithoutReplacingOldChunks()
    {
        using var fixture = new ScenarioFixture();
        const string fileName = "book.pdf";
        const string failingPage = "Page with failed embedding";
        var filePath = Path.Combine(fixture.Storage.Path, fileName);
        await File.WriteAllTextAsync(filePath, "PDF fixture");
        fixture.ConfigureExtraction(
            filePath,
            new PdfTextExtractionResult(
                [
                    new PdfTextExtractionPage(1, "First page"),
                    new PdfTextExtractionPage(2, failingPage)
                ],
                "Title",
                "Author"));
        var book = Book.Create(
            fileName,
            "Title",
            "Author",
            "content-hash",
            new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        book.MarkIndexingStarted();
        book.MarkIndexed(new DateTimeOffset(2026, 2, 3, 4, 5, 6, TimeSpan.Zero));
        book.AddKeywords(["old-keyword"]);
        fixture.ConfigureSuccessfulCommands(book);
        fixture.EmbeddingGenerator
            .Setup(generator => generator.GenerateAsync(failingPage, MagicLibraryTelemetry.IndexingOperation, CancellationToken.None))
            .Returns(Task.FromException<IReadOnlyList<float>>(
                new InvalidOperationException("embedding failed")));
        var scenario = fixture.CreateScenario();
        var indexingJob = IndexingJob.Create(book.Id);

        var result = await scenario.ExecuteAsync(indexingJob, CancellationToken.None);

        var error = Assert.Single(result.Errors);
        Assert.Equal("IndexingJob.BookIndexingFailed", error.Code);
        Assert.Equal(BookIndexingStatus.Failed, book.IndexingStatus);
        Assert.Null(book.IndexedAt);
        Assert.Empty(book.Keywords);
        fixture.Sender.Verify(
            sender => sender.Send(
                It.Is<MarkBookIndexingFailedCommand>(command => command.BookId == book.Id),
                CancellationToken.None),
            Times.Once);
        fixture.Sender.Verify(
            sender => sender.Send(
                It.Is<AddIndexingJobFileErrorCommand>(command =>
                    command.IndexingJobId == indexingJob.Id
                    && command.FileName == fileName
                    && command.Message.Contains("embedding failed")),
                CancellationToken.None),
            Times.Once);
        fixture.Sender.Verify(
            sender => sender.Send(
                It.IsAny<ReplaceDocumentChunksCommand>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        fixture.Sender.Verify(
            sender => sender.Send(
                It.IsAny<AddBookKeywordsCommand>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        fixture.Sender.Verify(
            sender => sender.Send(
                It.IsAny<MarkBookIndexedCommand>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData(1, BookIndexingStatus.Indexed)]
    [InlineData(2, BookIndexingStatus.Failed)]
    public async Task Execute_PageProcessingFailures_FailsOnlyWhenMoreThanTenPercentFail(
        int failedPageCount,
        BookIndexingStatus expectedStatus)
    {
        using var fixture = new ScenarioFixture();
        const string fileName = "partially-failed-book.pdf";
        const string failingPage = "Failing page";
        var filePath = Path.Combine(fixture.Storage.Path, fileName);
        await File.WriteAllTextAsync(filePath, "PDF fixture");
        fixture.ConfigureExtraction(
            filePath,
            new PdfTextExtractionResult(
                Enumerable.Range(1, 10)
                    .Select(pageNumber => new PdfTextExtractionPage(
                        pageNumber,
                        pageNumber <= failedPageCount
                            ? failingPage
                            : $"Successful page {pageNumber}"))
                    .ToArray(),
                "Title",
                "Author"));
        var book = Book.Create(
            fileName,
            "Title",
            "Author",
            "content-hash",
            new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        fixture.ConfigureSuccessfulCommands(book);
        fixture.EmbeddingGenerator
            .Setup(generator => generator.GenerateAsync(failingPage, MagicLibraryTelemetry.IndexingOperation, CancellationToken.None))
            .Returns(Task.FromException<IReadOnlyList<float>>(
                new InvalidOperationException("embedding failed")));
        ReplaceDocumentChunksCommand? replacedChunks = null;
        fixture.Sender
            .Setup(sender => sender.Send(
                It.IsAny<ReplaceDocumentChunksCommand>(),
                It.IsAny<CancellationToken>()))
            .Returns((ReplaceDocumentChunksCommand command, CancellationToken _) =>
            {
                replacedChunks = command;
                return Task.FromResult<ErrorOr<Success>>(Result.Success);
            });
        var indexingJob = IndexingJob.Create(book.Id);
        var scenario = fixture.CreateScenario();

        var result = await scenario.ExecuteAsync(indexingJob, CancellationToken.None);

        Assert.Equal(expectedStatus, book.IndexingStatus);
        fixture.Sender.Verify(
            sender => sender.Send(
                It.IsAny<UpdateIndexingJobProgressCommand>(),
                CancellationToken.None),
            Times.Exactly(expectedStatus == BookIndexingStatus.Failed ? failedPageCount : 10));
        fixture.Sender.Verify(
            sender => sender.Send(
                It.Is<AddIndexingJobFileErrorCommand>(command =>
                    command.IndexingJobId == indexingJob.Id
                    && command.FileName == fileName
                    && command.Message.Contains("Page 1, chunk 1: embedding failed")
                    && (expectedStatus != BookIndexingStatus.Failed
                        || command.Message.Contains("Page 2, chunk 1: embedding failed"))),
                CancellationToken.None),
            Times.Once);

        if (expectedStatus == BookIndexingStatus.Failed)
        {
            Assert.Equal(
                "IndexingJob.BookIndexingFailed",
                Assert.Single(result.Errors).Code);
            Assert.Null(replacedChunks);
        }
        else
        {
            Assert.False(result.IsError);
            Assert.NotNull(replacedChunks);
            Assert.Equal(10 - failedPageCount, replacedChunks.Chunks.Count);
            fixture.Sender.Verify(
                sender => sender.Send(
                    It.IsAny<MarkBookIndexingFailedCommand>(),
                    It.IsAny<CancellationToken>()),
                Times.Never);
        }
    }

    [Fact]
    public async Task Execute_ChunkEmbeddingFails_RetainsSuccessfulChunksAndReportsEachFailure()
    {
        using var fixture = new ScenarioFixture();
        const string fileName = "partially-failed-chunks.pdf";
        const string firstPageText = "abcdefghij";
        var filePath = Path.Combine(fixture.Storage.Path, fileName);
        await File.WriteAllTextAsync(filePath, "PDF fixture");
        fixture.ConfigureExtraction(
            filePath,
            new PdfTextExtractionResult(
                new[]
                {
                    new PdfTextExtractionPage(1, firstPageText)
                }.Concat(Enumerable.Range(2, 9)
                    .Select(pageNumber => new PdfTextExtractionPage(pageNumber, $"p{pageNumber}")))
                    .ToArray(),
                "Title",
                "Author"));
        var book = Book.Create(
            fileName,
            "Title",
            "Author",
            "content-hash",
            new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        fixture.ConfigureSuccessfulCommands(book);
        fixture.EmbeddingGenerator
            .Setup(generator => generator.GenerateAsync("abcd", MagicLibraryTelemetry.IndexingOperation, CancellationToken.None))
            .Returns(Task.FromException<IReadOnlyList<float>>(
                new InvalidOperationException("first chunk failed")));
        fixture.EmbeddingGenerator
            .Setup(generator => generator.GenerateAsync("ij", MagicLibraryTelemetry.IndexingOperation, CancellationToken.None))
            .Returns(Task.FromException<IReadOnlyList<float>>(
                new InvalidOperationException("last chunk failed")));
        ReplaceDocumentChunksCommand? replacedChunks = null;
        fixture.Sender
            .Setup(sender => sender.Send(
                It.IsAny<ReplaceDocumentChunksCommand>(),
                It.IsAny<CancellationToken>()))
            .Returns((ReplaceDocumentChunksCommand command, CancellationToken _) =>
            {
                replacedChunks = command;
                return Task.FromResult<ErrorOr<Success>>(Result.Success);
            });
        var scenario = fixture.CreateScenario(
            new TextChunkingOptions
            {
                MaxChunkCharacters = 4,
                OverlapCharacters = 0
            });
        var indexingJob = IndexingJob.Create(book.Id);

        var result = await scenario.ExecuteAsync(indexingJob, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(BookIndexingStatus.Indexed, book.IndexingStatus);
        Assert.NotNull(replacedChunks);
        Assert.Equal(
            new[] { "efgh", "p2", "p3", "p4", "p5", "p6", "p7", "p8", "p9", "p10" },
            replacedChunks.Chunks.Select(chunk => chunk.Content));
        Assert.Equal(
            Enumerable.Range(0, 10),
            replacedChunks.Chunks.Select(chunk => chunk.ChunkIndex));
        var fileError = Assert.Single(fixture.Sender.Invocations
            .Select(invocation => invocation.Arguments[0])
            .OfType<AddIndexingJobFileErrorCommand>());
        Assert.Contains("Page 1, chunk 1: first chunk failed", fileError.Message);
        Assert.Contains("Page 1, chunk 3: last chunk failed", fileError.Message);
        Assert.DoesNotContain("Page 2,", fileError.Message);
    }

    [Fact]
    public async Task Execute_ProgressUpdateFails_ContinuesIndexing()
    {
        using var fixture = new ScenarioFixture();
        const string fileName = "book.pdf";
        var filePath = Path.Combine(fixture.Storage.Path, fileName);
        await File.WriteAllTextAsync(filePath, "PDF fixture");
        fixture.ConfigureExtraction(
            filePath,
            new PdfTextExtractionResult(
                [
                    new PdfTextExtractionPage(1, "First page"),
                    new PdfTextExtractionPage(3, "Last page")
                ],
                "Title",
                "Author"));
        var book = Book.Create(
            fileName,
            "Title",
            "Author",
            "content-hash",
            new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        fixture.ConfigureSuccessfulCommands(book);
        var progressError = Error.Failure(
            "IndexingJob.ProgressUpdateFailed",
            "Progress persistence failed.");
        fixture.Sender
            .Setup(sender => sender.Send(
                It.IsAny<UpdateIndexingJobProgressCommand>(),
                It.IsAny<CancellationToken>()))
            .Returns((UpdateIndexingJobProgressCommand _, CancellationToken _) =>
                Task.FromResult<ErrorOr<IndexingJob>>(progressError));
        var scenario = fixture.CreateScenario();

        var result = await scenario.ExecuteAsync(
            IndexingJob.Create(book.Id),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(BookIndexingStatus.Indexed, book.IndexingStatus);
        Assert.Contains("keyword", book.Keywords);
        fixture.EmbeddingGenerator.Verify(
            generator => generator.GenerateAsync(
                It.IsAny<string>(),
                MagicLibraryTelemetry.IndexingOperation,
                CancellationToken.None),
            Times.Exactly(2));
        fixture.Sender.Verify(
            sender => sender.Send(
                It.IsAny<ReplaceDocumentChunksCommand>(),
                CancellationToken.None),
            Times.Once);
        fixture.Sender.Verify(
            sender => sender.Send(
                It.Is<MarkBookIndexedCommand>(command => command.BookId == book.Id),
                CancellationToken.None),
            Times.Once);
        fixture.Sender.Verify(
            sender => sender.Send(
                It.IsAny<MarkBookIndexingFailedCommand>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        var progress = fixture.Sender.Invocations
            .Select(invocation => invocation.Arguments[0])
            .OfType<UpdateIndexingJobProgressCommand>()
            .Select(command => command.Progress);
        Assert.Equal(
            new[] { "1 of 2 pages processed", "2 of 2 pages processed" },
            progress);
    }

    private sealed class ScenarioFixture : IDisposable
    {
        public ScenarioFixture()
        {
            Storage = new TemporaryDirectory();
            EmbeddingGenerator
                .Setup(generator => generator.GenerateAsync(
                    It.IsAny<string>(),
                    MagicLibraryTelemetry.IndexingOperation,
                It.IsAny<CancellationToken>()))
                .ReturnsAsync((IReadOnlyList<float>)[1f, 2f]);
            KeywordExtractor
                .Setup(extractor => extractor.ExtractAsync(
                    It.IsAny<string>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync((IReadOnlyList<string>)["keyword"]);
        }

        public TemporaryDirectory Storage { get; }

        public Mock<IBookReadRepository> BookReadRepository { get; } = new();

        public Mock<IPdfTextExtractor> PdfTextExtractor { get; } = new();

        public Mock<IEmbeddingGenerator> EmbeddingGenerator { get; } = new();

        public Mock<IKeywordExtractor> KeywordExtractor { get; } = new();

        public Mock<ISender> Sender { get; } = new();

        public BookIndexingScenario CreateScenario(TextChunkingOptions? options = null) =>
            new(
                Options.Create(new BookStorageOptions { RootDirectory = Storage.Path }),
                PdfTextExtractor.Object,
                BookReadRepository.Object,
                new PageIndexingService(
                    Options.Create(options ?? new TextChunkingOptions { OverlapCharacters = 0 }),
                    EmbeddingGenerator.Object,
                    KeywordExtractor.Object,
                    NullLogger<PageIndexingService>.Instance),
                Sender.Object);

        public void ConfigureExtraction(string filePath, PdfTextExtractionResult extraction)
        {
            PdfTextExtractor
                .Setup(extractor => extractor.ExtractAsync(
                    filePath,
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(extraction);
        }

        public void ConfigureSuccessfulCommands(Book book)
        {
            BookReadRepository
                .Setup(repository => repository.GetByIdAsync(
                    book.Id,
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(book);
            Sender
                .Setup(sender => sender.Send(
                    It.IsAny<ResetBookIndexingCommand>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync((ResetBookIndexingCommand _, CancellationToken _) =>
                {
                    book.ResetIndexing();
                    return book;
                });
            Sender
                .Setup(sender => sender.Send(
                    It.IsAny<MarkBookIndexingStartedCommand>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync((MarkBookIndexingStartedCommand _, CancellationToken _) =>
                {
                    book.MarkIndexingStarted();
                    return book;
                });
            Sender
                .Setup(sender => sender.Send(
                    It.IsAny<AddBookKeywordsCommand>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync((AddBookKeywordsCommand command, CancellationToken _) =>
                {
                    book.AddKeywords(command.Keywords);
                    return book;
                });
            Sender
                .Setup(sender => sender.Send(
                    It.IsAny<ReplaceDocumentChunksCommand>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(Result.Success);
            Sender
                .Setup(sender => sender.Send(
                    It.IsAny<MarkBookIndexedCommand>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync((MarkBookIndexedCommand command, CancellationToken _) =>
                {
                    book.MarkIndexed(command.IndexedAt);
                    return book;
                });
            Sender
                .Setup(sender => sender.Send(
                    It.IsAny<MarkBookIndexingFailedCommand>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync((MarkBookIndexingFailedCommand _, CancellationToken _) =>
                {
                    book.MarkIndexingFailed();
                    return book;
                });
            Sender
                .Setup(sender => sender.Send(
                    It.IsAny<AddIndexingJobFileErrorCommand>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync((AddIndexingJobFileErrorCommand _, CancellationToken _) =>
                    IndexingJob.Create(null));
            Sender
                .Setup(sender => sender.Send(
                    It.IsAny<UpdateIndexingJobProgressCommand>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync((UpdateIndexingJobProgressCommand _, CancellationToken _) =>
                    IndexingJob.Create(null));
        }

        public void Dispose() => Storage.Dispose();
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                $"MagicLibrary-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
    }
}
