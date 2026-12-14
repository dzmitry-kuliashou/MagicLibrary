using System.Diagnostics;
using MagicLibrary.Application.Observability;
using Microsoft.AspNetCore.Http.Features;

namespace MagicLibrary.Api.Observability;

public enum AiRequestOperation
{
    Chat
}

public static class AiRequestTelemetry
{
    public static AiRequestTelemetryScope StartRequest(
        HttpContext httpContext,
        AiRequestOperation operation)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        var operationName = operation switch
        {
            AiRequestOperation.Chat => MagicLibraryTelemetry.ChatOperation,
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, null)
        };

        return new AiRequestTelemetryScope(httpContext, operationName);
    }
}

public sealed class AiRequestTelemetryScope : IDisposable
{
    private readonly Activity? _serverActivity;
    private readonly string _operation;
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
    private string? _outcome;
    private string? _errorType;
    private bool _disposed;

    internal AiRequestTelemetryScope(HttpContext httpContext, string operation)
    {
        _operation = operation;
        _serverActivity = httpContext.Features.Get<IHttpActivityFeature>()?.Activity ?? Activity.Current;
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

    public void Fail(Exception? exception = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _outcome = MagicLibraryTelemetry.FailedOutcome;
        _errorType = exception is null
            ? MagicLibraryTelemetry.StreamErrorType
            : exception.GetType().FullName ?? exception.GetType().Name;

        if (exception is not null)
        {
            MagicLibraryTelemetry.AddExceptionEvent(_serverActivity, _errorType, exception);
        }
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
        _outcome ??= MagicLibraryTelemetry.IncompleteOutcome;

        var tags = new TagList
        {
            { MagicLibraryTelemetry.OperationTag, _operation },
            { MagicLibraryTelemetry.OutcomeTag, _outcome }
        };
        if (_errorType is not null)
        {
            tags.Add(MagicLibraryTelemetry.ErrorTypeTag, _errorType);
        }

        MagicLibraryTelemetry.RequestDuration.Record(_stopwatch.Elapsed.TotalSeconds, tags);

        if (_serverActivity is null)
        {
            return;
        }

        _serverActivity.SetTag(MagicLibraryTelemetry.OutcomeTag, _outcome);
        if (_errorType is not null)
        {
            _serverActivity.SetTag(MagicLibraryTelemetry.ErrorTypeTag, _errorType);
            _serverActivity.SetStatus(ActivityStatusCode.Error);
        }
        else if (_outcome == MagicLibraryTelemetry.CompletedOutcome)
        {
            _serverActivity.SetStatus(ActivityStatusCode.Ok);
        }
    }
}
