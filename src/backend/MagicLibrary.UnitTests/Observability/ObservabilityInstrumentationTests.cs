using System.Diagnostics;
using ErrorOr;
using MagicLibrary.Api.Controllers;
using MagicLibrary.Api.Observability;
using MagicLibrary.Application.Chat;
using MagicLibrary.Application.Commands;
using MagicLibrary.Application.ConfigurationOptions;
using MagicLibrary.Application.Conversations;
using MagicLibrary.Application.EmbeddingGeneration;
using MagicLibrary.Application.Errors;
using MagicLibrary.Application.Observability;
using MagicLibrary.Application.Queries;
using MagicLibrary.Contract.Requests;
using MagicLibrary.Core.Aggregates;
using MagicLibrary.Infrastructure.Chat;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace MagicLibrary.UnitTests.Observability;

public sealed class ObservabilityInstrumentationTests
{
    [Fact]
    public async Task ChatRequest_Completed_RecordsCountsDurationAndChildActivity()
    {
        var conversationId = Guid.NewGuid();
        var orchestrator = new Mock<ILibraryConversationOrchestrator>();
        orchestrator
            .Setup(service => service.StreamAsync(
                It.IsAny<LibraryChatCommand>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(ErrorOrFactory.From(GetEvents()));
        using var telemetry = new TelemetryListenerFixture();
        using var parentActivity = new Activity("test-http-request").Start();
        var parentSpanId = parentActivity.SpanId;
        using var responseBody = new MemoryStream();
        var controller = new LibraryChatController(
            orchestrator.Object,
            NullLogger<LibraryChatController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            }
        };
        controller.Response.Body = responseBody;

        var result = await controller.Post(new LibraryChatRequest(conversationId, "Question"));

        Assert.IsType<EmptyResult>(result);
        var requestActivity = Assert.Single(
            telemetry.Activities,
            activity =>
                activity.OperationName == AiRequestTelemetry.RequestActivityName &&
                activity.ParentSpanId == parentSpanId);
        Assert.Equal(
            MagicLibraryTelemetry.ChatOperation,
            requestActivity.GetTagItem(MagicLibraryTelemetry.OperationTag));
        Assert.Equal(
            MagicLibraryTelemetry.CompletedOutcome,
            requestActivity.GetTagItem(MagicLibraryTelemetry.OutcomeTag));
        Assert.Contains(
            telemetry.Measurements,
            measurement =>
                measurement.InstrumentName == MagicLibraryTelemetry.Requests.Name &&
                measurement.Value.Equals(1L) &&
                Equals(
                    measurement.Tags[MagicLibraryTelemetry.OperationTag],
                    MagicLibraryTelemetry.ChatOperation));
        Assert.Contains(
            telemetry.Measurements,
            measurement =>
                measurement.InstrumentName == MagicLibraryTelemetry.RequestsCompleted.Name &&
                measurement.Value.Equals(1L) &&
                Equals(
                    measurement.Tags[MagicLibraryTelemetry.OperationTag],
                    MagicLibraryTelemetry.ChatOperation));
        Assert.Contains(
            telemetry.Measurements,
            measurement =>
                measurement.InstrumentName == MagicLibraryTelemetry.RequestDuration.Name &&
                measurement.Value is double duration &&
                duration > 0 &&
                Equals(
                    measurement.Tags[MagicLibraryTelemetry.OperationTag],
                    MagicLibraryTelemetry.ChatOperation));

        async IAsyncEnumerable<ChatStreamEvent> GetEvents()
        {
            yield return new ChatStreamEvent.Status(conversationId);
            await Task.Yield();
            yield return new ChatStreamEvent.Completed();
        }
    }

    [Fact]
    public async Task ChatRequest_Failed_RecordsFailureAndErrorStatus()
    {
        using var telemetry = new TelemetryListenerFixture();
        var failureConversationId = Guid.NewGuid();
        var failureOrchestrator = new Mock<ILibraryConversationOrchestrator>();
        failureOrchestrator
            .Setup(service => service.StreamAsync(
                It.IsAny<LibraryChatCommand>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(ErrorOrFactory.From(GetFailureEvents()));
        ActivitySpanId failureParentSpanId;
        using (var failureParentActivity = new Activity("test-http-request").Start())
        {
            failureParentSpanId = failureParentActivity.SpanId;
            var failureController = CreateController(failureOrchestrator.Object, CancellationToken.None);

            var result = await failureController.Post(
                new LibraryChatRequest(failureConversationId, "Question"));

            Assert.IsType<EmptyResult>(result);
        }

        var failedActivity = Assert.Single(
            telemetry.Activities,
            activity => activity.ParentSpanId == failureParentSpanId);
        Assert.Equal(ActivityStatusCode.Error, failedActivity.Status);
        Assert.Equal(
            MagicLibraryTelemetry.FailedOutcome,
            failedActivity.GetTagItem(MagicLibraryTelemetry.OutcomeTag));
        Assert.Equal(
            "StreamError",
            failedActivity.GetTagItem(MagicLibraryTelemetry.ErrorTypeTag));
        Assert.Contains(
            telemetry.Measurements,
            measurement =>
                measurement.InstrumentName == MagicLibraryTelemetry.RequestsFailed.Name &&
                measurement.Value.Equals(1L) &&
                Equals(
                    measurement.Tags[MagicLibraryTelemetry.OperationTag],
                    MagicLibraryTelemetry.ChatOperation));

        using var cancellationSource = new CancellationTokenSource();
        cancellationSource.Cancel();
        var cancellationConversationId = Guid.NewGuid();
        var cancellationOrchestrator = new Mock<ILibraryConversationOrchestrator>();
        cancellationOrchestrator
            .Setup(service => service.StreamAsync(
                It.IsAny<LibraryChatCommand>(),
                cancellationSource.Token))
            .ReturnsAsync(ErrorOrFactory.From(GetCancelledEvents()));
        ActivitySpanId cancellationParentSpanId;
        using (var cancellationParentActivity = new Activity("test-http-request").Start())
        {
            cancellationParentSpanId = cancellationParentActivity.SpanId;
            var cancellationController = CreateController(
                cancellationOrchestrator.Object,
                cancellationSource.Token);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                async () => await cancellationController.Post(
                    new LibraryChatRequest(cancellationConversationId, "Question")));
        }

        var cancelledActivity = Assert.Single(
            telemetry.Activities,
            activity => activity.ParentSpanId == cancellationParentSpanId);
        Assert.Equal(
            MagicLibraryTelemetry.CancelledOutcome,
            cancelledActivity.GetTagItem(MagicLibraryTelemetry.OutcomeTag));
        Assert.NotEqual(ActivityStatusCode.Error, cancelledActivity.Status);
        Assert.Null(cancelledActivity.GetTagItem(MagicLibraryTelemetry.ErrorTypeTag));

        static LibraryChatController CreateController(
            ILibraryConversationOrchestrator orchestrator,
            CancellationToken requestAborted)
        {
            var httpContext = new DefaultHttpContext();
            httpContext.RequestAborted = requestAborted;
            httpContext.Response.Body = Stream.Null;
            return new LibraryChatController(
                orchestrator,
                NullLogger<LibraryChatController>.Instance)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = httpContext
                }
            };
        }

        async IAsyncEnumerable<ChatStreamEvent> GetFailureEvents()
        {
            yield return new ChatStreamEvent.Error("Provider details must not be logged.");
            await Task.Yield();
        }

        async IAsyncEnumerable<ChatStreamEvent> GetCancelledEvents()
        {
            await Task.Yield();
            if (cancellationSource.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationSource.Token);
            }

            yield break;
        }
    }

    [Fact]
    public async Task StageFailure_RecordsStageFailureAndSafeException()
    {
        const string exceptionMessage = "Provider details must not be recorded.";
        using var telemetry = new TelemetryListenerFixture();
        using var parentActivity = new Activity("test-ai-request").Start();
        var parentSpanId = parentActivity.SpanId;

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => AiStageTelemetry.TrackAsync(
                NullLogger.Instance,
                MagicLibraryTelemetry.IndexingOperation,
                MagicLibraryTelemetry.KeywordExtractionComponent,
                MagicLibraryTelemetry.ExtractKeywordsStage,
                null,
                CancellationToken.None,
                () => Task.FromException(new InvalidOperationException(exceptionMessage))));

        Assert.Equal(exceptionMessage, exception.Message);
        var failedActivity = Assert.Single(
            telemetry.Activities,
            activity =>
                activity.OperationName == MagicLibraryTelemetry.ExtractKeywordsStage &&
                activity.ParentSpanId == parentSpanId);
        Assert.Equal(ActivityStatusCode.Error, failedActivity.Status);
        Assert.Equal(
            MagicLibraryTelemetry.FailedOutcome,
            failedActivity.GetTagItem(MagicLibraryTelemetry.OutcomeTag));
        Assert.Equal(
            nameof(InvalidOperationException),
            failedActivity.GetTagItem(MagicLibraryTelemetry.ErrorTypeTag));
        var exceptionEvent = Assert.Single(failedActivity.Events);
        Assert.Equal("exception", exceptionEvent.Name);
        Assert.Equal(
            nameof(InvalidOperationException),
            exceptionEvent.Tags.Single().Value);
        Assert.Equal(
            MagicLibraryTelemetry.ExceptionTypeTag,
            exceptionEvent.Tags.Single().Key);
        Assert.Contains(
            telemetry.Measurements,
            measurement =>
                measurement.InstrumentName == MagicLibraryTelemetry.StageFailures.Name &&
                measurement.Value.Equals(1L) &&
                Equals(
                    measurement.Tags[MagicLibraryTelemetry.OperationTag],
                    MagicLibraryTelemetry.IndexingOperation) &&
                Equals(
                    measurement.Tags[MagicLibraryTelemetry.ComponentTag],
                    MagicLibraryTelemetry.KeywordExtractionComponent) &&
                Equals(
                    measurement.Tags[MagicLibraryTelemetry.StageTag],
                    MagicLibraryTelemetry.ExtractKeywordsStage));
    }

    [Fact]
    public async Task Metrics_UseOnlyFixedLowCardinalityDimensions()
    {
        var sensitiveValues = new[]
        {
            "Private prompt text.",
            "Private answer text.",
            "Private document text.",
            Guid.NewGuid().ToString()
        };
        var workResult = string.Join(" ", sensitiveValues);
        var logger = new RecordingLogger<LibraryChatController>();
        using var telemetry = new TelemetryListenerFixture();

        using (var request = AiRequestTelemetry.StartRequest(logger, AiRequestOperation.Chat))
        {
            var result = await AiStageTelemetry.TrackAsync(
                logger,
                MagicLibraryTelemetry.ChatOperation,
                MagicLibraryTelemetry.RagComponent,
                MagicLibraryTelemetry.GenerateRagResponseStage,
                "test-model",
                CancellationToken.None,
                () => Task.FromResult(workResult));
            Assert.Equal(workResult, result);
            request.Complete();
        }

        var allowedMetricTags = new[]
        {
            MagicLibraryTelemetry.OperationTag,
            MagicLibraryTelemetry.ComponentTag,
            MagicLibraryTelemetry.StageTag
        };
        Assert.NotEmpty(telemetry.Measurements);
        Assert.All(
            telemetry.Measurements,
            measurement => Assert.All(
                measurement.Tags.Keys,
                tag => Assert.Contains(tag, allowedMetricTags)));
        Assert.DoesNotContain(
            telemetry.Measurements.SelectMany(measurement => measurement.Tags.Values).OfType<string>(),
            value => sensitiveValues.Any(
                sensitiveValue => value.Contains(sensitiveValue, StringComparison.Ordinal)));
        Assert.DoesNotContain(
            logger.LogEntries
                .SelectMany(entry => entry)
                .Select(property => property.Value)
                .OfType<string>(),
            value => sensitiveValues.Any(
                sensitiveValue => value.Contains(sensitiveValue, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task SemanticSearch_RecordsDistinctBooksNotChunkCount()
    {
        const string query = "Find relevant passages.";
        var bookId = Guid.NewGuid();
        var embedding = new[] { 0.1f, 0.2f, 0.3f };
        IReadOnlyList<DocumentChunk> chunks =
        [
            DocumentChunk.Create(bookId, 1, 1, "First passage.", embedding, "test-provider", "test-model"),
            DocumentChunk.Create(bookId, 2, 1, "Second passage.", embedding, "test-provider", "test-model")
        ];
        var sender = new Mock<ISender>();
        sender
            .Setup(service => service.Send(
                It.IsAny<SearchDocumentChunksQuery>(),
                CancellationToken.None))
            .ReturnsAsync(chunks);
        sender
            .Setup(service => service.Send(
                It.Is<GetBookByIdQuery>(request => request.Id == bookId),
                CancellationToken.None))
            .ReturnsAsync((ErrorOr<Book>)BookErrors.BookNotFound(bookId));
        var embeddingGenerator = new Mock<IEmbeddingGenerator>();
        embeddingGenerator
            .Setup(generator => generator.GenerateAsync(query, CancellationToken.None))
            .ReturnsAsync(embedding);
        var search = new LibraryChatSearch(
            sender.Object,
            embeddingGenerator.Object,
            Options.Create(new VectorSearchOptions()),
            new Mock<IBookSearchTermExtractor>().Object,
            NullLogger<LibraryChatSearch>.Instance);
        using var telemetry = new TelemetryListenerFixture();

        var result = await search.SearchChunksAsync(query, null, CancellationToken.None);

        Assert.Equal(2, result.Count);
        Assert.Contains(
            telemetry.Measurements,
            measurement =>
                measurement.InstrumentName == MagicLibraryTelemetry.BooksRetrieved.Name &&
                measurement.Value.Equals(1L) &&
                Equals(
                    measurement.Tags[MagicLibraryTelemetry.OperationTag],
                    MagicLibraryTelemetry.ChatOperation) &&
                Equals(
                    measurement.Tags[MagicLibraryTelemetry.ComponentTag],
                    MagicLibraryTelemetry.SemanticSearchComponent) &&
                Equals(
                    measurement.Tags[MagicLibraryTelemetry.StageTag],
                    MagicLibraryTelemetry.SemanticSearchStage));
    }

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        private readonly List<KeyValuePair<string, object?>[]> logEntries = [];

        public IReadOnlyList<KeyValuePair<string, object?>[]> LogEntries => logEntries;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return true;
        }

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (state is IEnumerable<KeyValuePair<string, object?>> properties)
            {
                logEntries.Add(properties.ToArray());
            }
        }
    }
}
