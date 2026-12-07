using System.Diagnostics;
using MagicLibrary.Application.ConfigurationOptions;
using MagicLibrary.Application.Observability;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using AiEmbeddingGenerator = Microsoft.Extensions.AI.IEmbeddingGenerator<string, Microsoft.Extensions.AI.Embedding<float>>;

namespace MagicLibrary.Infrastructure.EmbeddingGeneration;

public sealed class EmbeddingGenerator(
    AiEmbeddingGenerator embeddingGenerator,
    IOptions<EmbeddingOptions> options,
    ILogger<EmbeddingGenerator> logger)
    : MagicLibrary.Application.EmbeddingGeneration.IEmbeddingGenerator
{
    public async Task<IReadOnlyList<float>> GenerateAsync(
        string text,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        var embeddingOptions = options.Value;
        var operation = Activity.Current?.GetTagItem(MagicLibraryTelemetry.OperationTag) as string;
        if (operation is not (MagicLibraryTelemetry.ChatOperation or MagicLibraryTelemetry.IndexingOperation))
        {
            operation = MagicLibraryTelemetry.ChatOperation;
        }

        var (vector, usage) = await AiStageTelemetry.TrackAsync(
            logger,
            operation,
            MagicLibraryTelemetry.EmbeddingComponent,
            MagicLibraryTelemetry.GenerateEmbeddingStage,
            embeddingOptions.Model,
            cancellationToken,
            () => GenerateCoreAsync(text, embeddingOptions.Dimensions, cancellationToken));
        AiStageTelemetry.RecordTokenUsage(
            operation,
            MagicLibraryTelemetry.EmbeddingComponent,
            usage?.InputTokenCount,
            usage?.OutputTokenCount);
        return vector;
    }

    private async Task<(IReadOnlyList<float> Vector, UsageDetails? Usage)> GenerateCoreAsync(
        string text,
        int dimensions,
        CancellationToken cancellationToken)
    {
        var embeddings = await embeddingGenerator.GenerateAsync(
            [text],
            cancellationToken: cancellationToken);
        var vector = embeddings.Single().Vector;
        if (vector.Length != dimensions)
        {
            throw new InvalidOperationException(
                $"The embedding provider returned a vector with {vector.Length} dimensions; " +
                $"expected {dimensions}.");
        }

        return (vector.ToArray(), embeddings.Usage);
    }
}
