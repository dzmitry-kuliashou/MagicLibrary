using MagicLibrary.Core.ValueObjects;

namespace MagicLibrary.EvaluationTests.Scenarios;

public sealed record EvaluationScenario(
    string Name,
    IReadOnlyList<ScenarioTurn> Turns,
    string Question,
    IReadOnlyList<ScenarioChunk> Chunks,
    string GroundTruth,
    bool RequiresBookRetrieval,
    bool EvaluateGroundedness,
    string? RequestedBookId = null);

public sealed record ScenarioTurn(
    MessageRole Role,
    string Content,
    IReadOnlyList<ScenarioChunk> SourceReferences);

public sealed record ScenarioChunk(
    string Content,
    string BookId,
    string Title,
    int Page,
    string ChunkId);
