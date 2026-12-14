using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using MagicLibrary.Application.ConfigurationOptions;
using MagicLibrary.Application.Observability;
using MagicLibrary.Infrastructure.EmbeddingGeneration;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;
using AiEmbedding = Microsoft.Extensions.AI.Embedding<float>;
using AiEmbeddingGenerator = Microsoft.Extensions.AI.IEmbeddingGenerator<string, Microsoft.Extensions.AI.Embedding<float>>;

namespace MagicLibrary.UnitTests.EmbeddingGeneration;

public sealed class EmbeddingGeneratorTests
{
    [Fact]
    public async Task GenerateAsync_UsesRequestedIndexingOperation()
    {
        var (generator, _) = CreateGenerator(
            (_, _, _) => Task.FromResult(CreateEmbeddings([0.1f, 0.2f, 0.3f])));
        var expectedParentSpanId = default(ActivitySpanId);
        Activity? stoppedEmbeddingActivity = null;
        using var activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == MagicLibraryTelemetry.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity =>
            {
                if (activity.ParentSpanId == expectedParentSpanId &&
                    activity.OperationName == MagicLibraryTelemetry.GenerateEmbeddingStage)
                {
                    stoppedEmbeddingActivity = activity;
                }
            }
        };
        ActivitySource.AddActivityListener(activityListener);
        using var parentActivity = new Activity("test-index-page").Start();
        expectedParentSpanId = parentActivity.SpanId;

        await generator.GenerateAsync(
            "Text",
            MagicLibraryTelemetry.IndexingOperation,
            CancellationToken.None);

        var embeddingActivity = stoppedEmbeddingActivity
            ?? throw new InvalidOperationException("The embedding stage activity was not recorded.");
        Assert.Equal(
            MagicLibraryTelemetry.IndexingOperation,
            embeddingActivity.GetTagItem(MagicLibraryTelemetry.OperationTag));
    }

    [Fact]
    public async Task GenerateAsync_WithoutActivityListener_RecordsRequestedOperationOnTokens()
    {
        var operations = new List<object?>();
        using var meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Name == "magiclibrary.ai.tokens")
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            }
        };
        meterListener.SetMeasurementEventCallback<long>((instrument, _, tags, _) =>
        {
            foreach (var tag in tags)
            {
                if (tag.Key == MagicLibraryTelemetry.OperationTag)
                {
                    operations.Add(tag.Value);
                }
            }
        });
        meterListener.Start();
        var embeddings = CreateEmbeddings([0.1f, 0.2f, 0.3f]);
        embeddings.Usage = new UsageDetails { InputTokenCount = 3, OutputTokenCount = 0 };
        var (generator, _) = CreateGenerator(
            (_, _, _) => Task.FromResult(embeddings));

        await generator.GenerateAsync(
            "Text",
            MagicLibraryTelemetry.IndexingOperation,
            CancellationToken.None);

        Assert.Contains(MagicLibraryTelemetry.IndexingOperation, operations);
    }

    [Fact]
    public async Task GenerateAsync_ValidText_DoesNotOverrideClientModel()
    {
        const string text = "A page of source text.";
        var expectedVector = new[] { 0.1f, 0.2f, 0.3f };
        EmbeddingGenerationOptions? receivedOptions = null;
        var (generator, client) = CreateGenerator(
            (values, options, _) =>
            {
                Assert.Equal([text], values);
                receivedOptions = options;
                return Task.FromResult(CreateEmbeddings(expectedVector));
            });

        var result = await generator.GenerateAsync(
            text,
            MagicLibraryTelemetry.ChatOperation,
            CancellationToken.None);

        Assert.Equal(expectedVector, result);
        Assert.Null(receivedOptions?.ModelId);
        client.Verify(
            service => service.GenerateAsync(
                It.IsAny<IEnumerable<string>>(),
                It.IsAny<EmbeddingGenerationOptions?>(),
                CancellationToken.None),
            Times.Once);
    }

    [Fact]
    public async Task GenerateAsync_ClientFailure_PropagatesProviderFailure()
    {
        var (generator, _) = CreateGenerator(
            (_, _, _) => Task.FromException<GeneratedEmbeddings<AiEmbedding>>(
                new HttpRequestException("Provider failure.", null, HttpStatusCode.ServiceUnavailable)));

        var exception = await Assert.ThrowsAsync<HttpRequestException>(
            () => generator.GenerateAsync(
                "Text",
                MagicLibraryTelemetry.ChatOperation,
                CancellationToken.None));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, exception.StatusCode);
    }

    [Fact]
    public async Task GenerateAsync_DimensionMismatch_ReportsInvalidResponse()
    {
        var (generator, _) = CreateGenerator(
            (_, _, _) => Task.FromResult(CreateEmbeddings([0.1f, 0.2f])));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => generator.GenerateAsync(
                "Text",
                MagicLibraryTelemetry.ChatOperation,
                CancellationToken.None));

        Assert.Contains("2 dimensions", exception.Message, StringComparison.Ordinal);
        Assert.Contains("expected 3", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GenerateAsync_CancellationRequested_PropagatesCancellation()
    {
        using var cancellationSource = new CancellationTokenSource();
        var generationStarted = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var (generator, _) = CreateGenerator(
            async (_, _, cancellationToken) =>
            {
                generationStarted.TrySetResult(true);
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                return CreateEmbeddings([0.1f, 0.2f, 0.3f]);
            });

        var generationTask = generator.GenerateAsync(
            "Text",
            MagicLibraryTelemetry.ChatOperation,
            cancellationSource.Token);
        await generationStarted.Task;
        cancellationSource.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => generationTask);
    }

    private static EmbeddingOptions CreateOptions() =>
        new()
        {
            Dimensions = 3
        };

    private static (
        EmbeddingGenerator Generator,
        Mock<AiEmbeddingGenerator> Client) CreateGenerator(
        Func<IEnumerable<string>, EmbeddingGenerationOptions?, CancellationToken,
            Task<GeneratedEmbeddings<AiEmbedding>>> generateAsync,
        EmbeddingOptions? options = null)
    {
        var client = new Mock<AiEmbeddingGenerator>();
        client
            .Setup(service => service.GenerateAsync(
                It.IsAny<IEnumerable<string>>(),
                It.IsAny<EmbeddingGenerationOptions?>(),
                It.IsAny<CancellationToken>()))
            .Returns((IEnumerable<string> values, EmbeddingGenerationOptions? generationOptions,
                    CancellationToken cancellationToken) =>
                generateAsync(values, generationOptions, cancellationToken));

        return (
            new EmbeddingGenerator(
                client.Object,
                Options.Create(options ?? CreateOptions())),
            client);
    }

    private static GeneratedEmbeddings<AiEmbedding> CreateEmbeddings(float[] vector) =>
        new([new AiEmbedding(vector)]);
}
