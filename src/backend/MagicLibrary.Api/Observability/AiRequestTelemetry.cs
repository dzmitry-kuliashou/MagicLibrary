using System.Diagnostics;
using MagicLibrary.Application.Observability;

namespace MagicLibrary.Api.Observability;

public enum AiRequestOperation
{
    Chat
}

public static class AiRequestTelemetry
{
    public const string RequestActivityName = "AI request";

    public static AiRequestTelemetryScope StartRequest(
        ILogger logger,
        AiRequestOperation operation)
    {
        ArgumentNullException.ThrowIfNull(logger);

        var operationName = operation switch
        {
            AiRequestOperation.Chat => MagicLibraryTelemetry.ChatOperation,
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, null)
        };

        return new AiRequestTelemetryScope(logger, operationName);
    }
}

public sealed class AiRequestTelemetryScope : IDisposable
{
    private const string IncompleteOutcome = "incomplete";

    private readonly Activity? _activity;
    private readonly ILogger _logger;
    private readonly string _operation;
    private readonly KeyValuePair<string, object?>[] _operationTags;
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
    private string? _outcome;
    private string? _errorType;
    private bool _disposed;

    internal AiRequestTelemetryScope(ILogger logger, string operation)
    {
        _logger = logger;
        _operation = operation;
        _operationTags =
        [
            new KeyValuePair<string, object?>(MagicLibraryTelemetry.OperationTag, operation)
        ];

        _activity = MagicLibraryTelemetry.ActivitySource.StartActivity(
            AiRequestTelemetry.RequestActivityName,
            ActivityKind.Internal,
            parentContext: default);
        _activity?.SetTag(MagicLibraryTelemetry.OperationTag, operation);
        MagicLibraryTelemetry.Requests.Add(1, _operationTags);
        logger.LogInformation("AI request started for {Operation}", operation);
    }

    public void Complete()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_outcome != MagicLibraryTelemetry.FailedOutcome &&
            _outcome != MagicLibraryTelemetry.CancelledOutcome)
        {
            _outcome = MagicLibraryTelemetry.CompletedOutcome;
        }
    }

    public void Fail(Type? exceptionType = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _outcome = MagicLibraryTelemetry.FailedOutcome;
        _errorType = exceptionType?.Name ?? "StreamError";
    }

    public void Cancel()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_outcome != MagicLibraryTelemetry.FailedOutcome)
        {
            _outcome = MagicLibraryTelemetry.CancelledOutcome;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stopwatch.Stop();
        _outcome ??= IncompleteOutcome;
        _activity?.SetTag(MagicLibraryTelemetry.OutcomeTag, _outcome);
        MagicLibraryTelemetry.RequestDuration.Record(_stopwatch.Elapsed.TotalSeconds, _operationTags);

        try
        {
            switch (_outcome)
            {
                case MagicLibraryTelemetry.CompletedOutcome:
                    MagicLibraryTelemetry.RequestsCompleted.Add(1, _operationTags);
                    _activity?.SetStatus(ActivityStatusCode.Ok);
                    _logger.LogInformation("AI request completed for {Operation}", _operation);
                    break;
                case MagicLibraryTelemetry.FailedOutcome:
                    MagicLibraryTelemetry.RequestsFailed.Add(1, _operationTags);
                    _activity?.SetTag(MagicLibraryTelemetry.ErrorTypeTag, _errorType);
                    _activity?.SetStatus(ActivityStatusCode.Error);
                    _logger.LogError(
                        "AI request failed for {Operation} with error type {ErrorType}",
                        _operation,
                        _errorType);
                    break;
                case MagicLibraryTelemetry.CancelledOutcome:
                    _logger.LogInformation("AI request cancelled by the client for {Operation}", _operation);
                    break;
                default:
                    _logger.LogWarning(
                        "AI request ended without a terminal event for {Operation}",
                        _operation);
                    break;
            }
        }
        finally
        {
            _activity?.Dispose();
        }
    }
}
