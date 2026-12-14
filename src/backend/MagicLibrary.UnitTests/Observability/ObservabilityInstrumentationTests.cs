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
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace MagicLibrary.UnitTests.Observability;

public sealed class ObservabilityInstrumentationTests
{
    [Fact]
    public async Task ChatRequest_Completed_RecordsOutcomeOnServerSpanAndDuration()
    {
        var conversationId = Guid.NewGuid();
        var orchestrator = new Mock<ILibraryConversationOrchestrator>();
        orchestrator
            .Setup(service => service.StreamAsync(
                It.IsAny<LibraryChatCommand>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(ErrorOrFactory.From(GetEvents()));
        using var telemetry = new TelemetryListenerFixture();
        using var serverActivity = new Activity("test-http-request").Start();
        using var responseBody = new MemoryStream();
        var controller = new LibraryChatController(orchestrator.Object)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            }
        };
        controller.Response.Body = responseBody;

        var result = await controller.Post(new LibraryChatRequest(conversationId, "Question"));

        Assert.IsType<EmptyResult>(result);
        Assert.Equal(
            MagicLibraryTelemetry.CompletedOutcome,
            serverActivity.GetTagItem(MagicLibraryTelemetry.OutcomeTag));
        Assert.Equal(ActivityStatusCode.Ok, serverActivity.Status);
        Assert.DoesNotContain(
            telemetry.Activities,
            activity => activity.ParentSpanId == serverActivity.SpanId);
        Assert.Contains(
            telemetry.Measurements,
            measurement =>
                measurement.InstrumentName == MagicLibraryTelemetry.RequestDuration.Name &&
                measurement.Value is double duration &&
                duration > 0 &&
                Equals(
                    measurement.Tags[MagicLibraryTelemetry.OperationTag],
                    MagicLibraryTelemetry.ChatOperation) &&
                Equals(
                    measurement.Tags[MagicLibraryTelemetry.OutcomeTag],
                    MagicLibraryTelemetry.CompletedOutcome));

        async IAsyncEnumerable<ChatStreamEvent> GetEvents()
        {
            yield return new ChatStreamEvent.Status(conversationId);
            await Task.Yield();
            yield return new ChatStreamEvent.Completed();
        }
    }

    [Fact]
    public async Task ChatRequest_Failed_RecordsFailureOnServerSpanAndDuration()
    {
        using var telemetry = new TelemetryListenerFixture();
        var failureConversationId = Guid.NewGuid();
        var failureOrchestrator = new Mock<ILibraryConversationOrchestrator>();
        failureOrchestrator
            .Setup(service => service.StreamAsync(
                It.IsAny<LibraryChatCommand>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(ErrorOrFactory.From(GetFailureEvents()));
        using var failureServerActivity = new Activity("test-http-request").Start();
        var failureController = CreateController(failureOrchestrator.Object, CancellationToken.None);

        var result = await failureController.Post(
            new LibraryChatRequest(failureConversationId, "Question"));

        Assert.IsType<EmptyResult>(result);
        Assert.Equal(ActivityStatusCode.Error, failureServerActivity.Status);
        Assert.Equal(
            MagicLibraryTelemetry.FailedOutcome,
            failureServerActivity.GetTagItem(MagicLibraryTelemetry.OutcomeTag));
        Assert.Equal(
            MagicLibraryTelemetry.StreamErrorType,
            failureServerActivity.GetTagItem(MagicLibraryTelemetry.ErrorTypeTag));
        Assert.Contains(
            telemetry.Measurements,
            measurement =>
                measurement.InstrumentName == MagicLibraryTelemetry.RequestDuration.Name &&
                Equals(
                    measurement.Tags[MagicLibraryTelemetry.OperationTag],
                    MagicLibraryTelemetry.ChatOperation) &&
                Equals(
                    measurement.Tags[MagicLibraryTelemetry.OutcomeTag],
                    MagicLibraryTelemetry.FailedOutcome) &&
                Equals(
                    measurement.Tags[MagicLibraryTelemetry.ErrorTypeTag],
                    MagicLibraryTelemetry.StreamErrorType));

        using var cancellationSource = new CancellationTokenSource();
        cancellationSource.Cancel();
        var cancellationConversationId = Guid.NewGuid();
        var cancellationOrchestrator = new Mock<ILibraryConversationOrchestrator>();
        cancellationOrchestrator
            .Setup(service => service.StreamAsync(
                It.IsAny<LibraryChatCommand>(),
                cancellationSource.Token))
            .ReturnsAsync(ErrorOrFactory.From(GetCancelledEvents()));
        using var cancellationServerActivity = new Activity("test-http-request").Start();
        var cancellationController = CreateController(
            cancellationOrchestrator.Object,
            cancellationSource.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await cancellationController.Post(
                new LibraryChatRequest(cancellationConversationId, "Question")));

        Assert.Equal(
            MagicLibraryTelemetry.CancelledOutcome,
            cancellationServerActivity.GetTagItem(MagicLibraryTelemetry.OutcomeTag));
        Assert.NotEqual(ActivityStatusCode.Error, cancellationServerActivity.Status);
        Assert.Null(cancellationServerActivity.GetTagItem(MagicLibraryTelemetry.ErrorTypeTag));
        Assert.Contains(
            telemetry.Measurements,
            measurement =>
                measurement.InstrumentName == MagicLibraryTelemetry.RequestDuration.Name &&
                Equals(
                    measurement.Tags[MagicLibraryTelemetry.OutcomeTag],
                    MagicLibraryTelemetry.CancelledOutcome) &&
                !measurement.Tags.ContainsKey(MagicLibraryTelemetry.ErrorTypeTag));

        static LibraryChatController CreateController(
            ILibraryConversationOrchestrator orchestrator,
            CancellationToken requestAborted)
        {
            var httpContext = new DefaultHttpContext();
            httpContext.RequestAborted = requestAborted;
            httpContext.Response.Body = Stream.Null;
            return new LibraryChatController(orchestrator)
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
    public void RequestWithoutTerminalEvent_RecordsIncompleteOutcome()
    {
        using var telemetry = new TelemetryListenerFixture();
        using var serverActivity = new Activity("test-http-request").Start();

        using (AiRequestTelemetry.StartRequest(new DefaultHttpContext(), AiRequestOperation.Chat))
        {
        }

        Assert.Equal(
            MagicLibraryTelemetry.IncompleteOutcome,
            serverActivity.GetTagItem(MagicLibraryTelemetry.OutcomeTag));
        Assert.Contains(
            telemetry.Measurements,
            measurement =>
                measurement.InstrumentName == MagicLibraryTelemetry.RequestDuration.Name &&
                Equals(
                    measurement.Tags[MagicLibraryTelemetry.OutcomeTag],
                    MagicLibraryTelemetry.IncompleteOutcome));
    }

    [Fact]
    public async Task StageFailure_RecordsFailedOutcomeAndSafeException()
    {
        const string exceptionMessage = "Provider details must not be recorded.";
        using var telemetry = new TelemetryListenerFixture();
        using var parentActivity = new Activity("test-ai-request").Start();
        var parentSpanId = parentActivity.SpanId;

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => AiStageTelemetry.TrackAsync(
                MagicLibraryTelemetry.IndexingOperation,
                MagicLibraryTelemetry.KeywordExtractionComponent,
                MagicLibraryTelemetry.ExtractKeywordsStage,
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
            typeof(InvalidOperationException).FullName,
            failedActivity.GetTagItem(MagicLibraryTelemetry.ErrorTypeTag));
        var exceptionEvent = Assert.Single(failedActivity.Events);
        Assert.Equal(MagicLibraryTelemetry.ExceptionEventName, exceptionEvent.Name);
        Assert.Equal(
            typeof(InvalidOperationException).FullName,
            exceptionEvent.Tags.Single(tag => tag.Key == MagicLibraryTelemetry.ExceptionTypeTag).Value);
        Assert.DoesNotContain(exceptionEvent.Tags, tag => tag.Key == "exception.message");
        Assert.Contains(
            telemetry.Measurements,
            measurement =>
                measurement.InstrumentName == MagicLibraryTelemetry.StageDuration.Name &&
                Equals(
                    measurement.Tags[MagicLibraryTelemetry.OutcomeTag],
                    MagicLibraryTelemetry.FailedOutcome) &&
                Equals(
                    measurement.Tags[MagicLibraryTelemetry.ErrorTypeTag],
                    typeof(InvalidOperationException).FullName) &&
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
    public async Task StageDuration_RecordsOutcomeAndErrorTypeOnlyOnFailure()
    {
        using var telemetry = new TelemetryListenerFixture();
        using var cancellationSource = new CancellationTokenSource();
        cancellationSource.Cancel();

        await AiStageTelemetry.TrackAsync(
            MagicLibraryTelemetry.ChatOperation,
            MagicLibraryTelemetry.RagComponent,
            MagicLibraryTelemetry.GenerateRagResponseStage,
            CancellationToken.None,
            () => Task.CompletedTask);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => AiStageTelemetry.TrackAsync(
                MagicLibraryTelemetry.ChatOperation,
                MagicLibraryTelemetry.RagComponent,
                MagicLibraryTelemetry.GenerateRagResponseStage,
                cancellationSource.Token,
                () => Task.FromException(new OperationCanceledException(cancellationSource.Token))));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => AiStageTelemetry.TrackAsync(
                MagicLibraryTelemetry.ChatOperation,
                MagicLibraryTelemetry.RagComponent,
                MagicLibraryTelemetry.GenerateRagResponseStage,
                CancellationToken.None,
                () => Task.FromException(new InvalidOperationException("Private failure."))));

        var stageMeasurements = telemetry.Measurements
            .Where(measurement => measurement.InstrumentName == MagicLibraryTelemetry.StageDuration.Name)
            .ToList();
        Assert.Equal(3, stageMeasurements.Count);
        var completed = Assert.Single(
            stageMeasurements,
            measurement => Equals(measurement.Tags[MagicLibraryTelemetry.OutcomeTag], MagicLibraryTelemetry.CompletedOutcome));
        Assert.False(completed.Tags.ContainsKey(MagicLibraryTelemetry.ErrorTypeTag));
        var cancelled = Assert.Single(
            stageMeasurements,
            measurement => Equals(measurement.Tags[MagicLibraryTelemetry.OutcomeTag], MagicLibraryTelemetry.CancelledOutcome));
        Assert.False(cancelled.Tags.ContainsKey(MagicLibraryTelemetry.ErrorTypeTag));
        var failed = Assert.Single(
            stageMeasurements,
            measurement => Equals(measurement.Tags[MagicLibraryTelemetry.OutcomeTag], MagicLibraryTelemetry.FailedOutcome));
        Assert.Equal(typeof(InvalidOperationException).FullName, failed.Tags[MagicLibraryTelemetry.ErrorTypeTag]);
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
        using var telemetry = new TelemetryListenerFixture();

        using (var request = AiRequestTelemetry.StartRequest(new DefaultHttpContext(), AiRequestOperation.Chat))
        {
            var result = await AiStageTelemetry.TrackAsync(
                MagicLibraryTelemetry.ChatOperation,
                MagicLibraryTelemetry.RagComponent,
                MagicLibraryTelemetry.GenerateRagResponseStage,
                CancellationToken.None,
                () => Task.FromResult(workResult));
            Assert.Equal(workResult, result);
            request.Complete();
        }

        var allowedMetricTags = new[]
        {
            MagicLibraryTelemetry.OperationTag,
            MagicLibraryTelemetry.ComponentTag,
            MagicLibraryTelemetry.StageTag,
            MagicLibraryTelemetry.OutcomeTag,
            MagicLibraryTelemetry.ErrorTypeTag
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
            .Setup(generator => generator.GenerateAsync(query, MagicLibraryTelemetry.ChatOperation, CancellationToken.None))
            .ReturnsAsync(embedding);
        var search = new LibraryChatSearch(
            sender.Object,
            embeddingGenerator.Object,
            Options.Create(new VectorSearchOptions()),
            new Mock<IBookSearchTermExtractor>().Object);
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
}
