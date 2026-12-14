using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace MagicLibrary.Application.Observability;

public static class AiStageTelemetry
{
    // Records magiclibrary.ai.tokens, the per-operation and per-component token metric. The OpenTelemetry
    // chat-client middleware reports gen_ai.client.token.usage without those dimensions, and does not see
    // stages that bypass it (System One), so callers record provider-reported usage here as well.
    public static void RecordTokenUsage(
        string operation,
        string component,
        long? inputTokenCount,
        long? outputTokenCount,
        string? model)
    {
        RecordTokenCount(operation, component, MagicLibraryTelemetry.InputTokenType, inputTokenCount, model);
        RecordTokenCount(operation, component, MagicLibraryTelemetry.OutputTokenType, outputTokenCount, model);
    }

    // Sets gen_ai.* attributes on the current stage span for stages that bypass the OpenTelemetry
    // chat-client middleware and so have no model-call span. Call it inside the TrackAsync delegate,
    // where Activity.Current is the stage span. It does not touch metrics; pair it with RecordTokenUsage.
    public static void SetModelUsage(string? model, long? inputTokenCount, long? outputTokenCount)
    {
        var activity = Activity.Current;
        if (activity is null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(model))
        {
            activity.SetTag(MagicLibraryTelemetry.RequestModelTag, model);
        }

        if (inputTokenCount is { } input && input >= 0)
        {
            activity.SetTag(MagicLibraryTelemetry.UsageInputTokensTag, input);
        }

        if (outputTokenCount is { } output && output >= 0)
        {
            activity.SetTag(MagicLibraryTelemetry.UsageOutputTokensTag, output);
        }
    }

    private static void RecordTokenCount(
        string operation,
        string component,
        string tokenType,
        long? tokenCount,
        string? model)
    {
        if (tokenCount is not { } count || count < 0)
        {
            return;
        }

        var tags = new TagList
        {
            { MagicLibraryTelemetry.OperationTag, operation },
            { MagicLibraryTelemetry.ComponentTag, component },
            { MagicLibraryTelemetry.TokenTypeTag, tokenType }
        };
        if (!string.IsNullOrWhiteSpace(model))
        {
            tags.Add(MagicLibraryTelemetry.RequestModelTag, model);
        }

        MagicLibraryTelemetry.Tokens.Add(count, tags);
    }

    /// <summary>
    /// Tracks an AI stage that produces a result.
    /// </summary>
    public static async Task<T> TrackAsync<T>(
        string operation,
        string component,
        string stage,
        CancellationToken cancellationToken,
        Func<Task<T>> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        using var telemetry = new StageScope(operation, component, stage);
        try
        {
            var result = await work();
            telemetry.Complete();
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            telemetry.Cancel();
            throw;
        }
        catch (Exception exception)
        {
            telemetry.Fail(exception);
            throw;
        }
    }

    /// <summary>
    /// Tracks an AI stage that completes without producing a result.
    /// </summary>
    public static async Task TrackAsync(
        string operation,
        string component,
        string stage,
        CancellationToken cancellationToken,
        Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        await TrackAsync(
            operation,
            component,
            stage,
            cancellationToken,
            async () =>
            {
                await work();
                return true;
            });
    }

    /// <summary>
    /// Tracks an AI stage for the lifetime of a streamed response, including enumeration and disposal.
    /// </summary>
    public static async IAsyncEnumerable<T> TrackAsync<T>(
        string operation,
        string component,
        string stage,
        [EnumeratorCancellation] CancellationToken cancellationToken,
        Func<CancellationToken, IAsyncEnumerable<T>> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        using var telemetry = new StageScope(operation, component, stage);
        IAsyncEnumerator<T>? enumerator = null;
        try
        {
            var responseEnumerator = await ObserveAsync(
                telemetry,
                cancellationToken,
                () => ValueTask.FromResult(work(cancellationToken).GetAsyncEnumerator(cancellationToken)));
            enumerator = responseEnumerator;

            while (await ObserveAsync(telemetry, cancellationToken, () => responseEnumerator.MoveNextAsync()))
            {
                yield return responseEnumerator.Current;
            }

            enumerator = null;
            await ObserveAsync(
                telemetry,
                cancellationToken,
                async () =>
                {
                    await responseEnumerator.DisposeAsync();
                    return true;
                });
            telemetry.Complete();
        }
        finally
        {
            if (enumerator is not null)
            {
                var remainingEnumerator = enumerator;
                await ObserveAsync(
                    telemetry,
                    cancellationToken,
                    async () =>
                    {
                        await remainingEnumerator.DisposeAsync();
                        return true;
                    });
            }
        }
    }

    private static async ValueTask<TResult> ObserveAsync<TResult>(
        StageScope telemetry,
        CancellationToken cancellationToken,
        Func<ValueTask<TResult>> action)
    {
        try
        {
            return await action();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            telemetry.Cancel();
            throw;
        }
        catch (Exception exception)
        {
            telemetry.Fail(exception);
            throw;
        }
    }

    private sealed class StageScope : IDisposable
    {
        private readonly string _operation;
        private readonly string _component;
        private readonly string _stage;
        private readonly Activity? _activity;
        private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
        private string? _outcome;
        private string? _errorType;
        private bool _disposed;

        public StageScope(
            string operation,
            string component,
            string stage)
        {
            _operation = operation;
            _component = component;
            _stage = stage;

            _activity = MagicLibraryTelemetry.ActivitySource.StartActivity(stage, ActivityKind.Internal);
            _activity?.SetTag(MagicLibraryTelemetry.OperationTag, operation);
            _activity?.SetTag(MagicLibraryTelemetry.ComponentTag, component);
            _activity?.SetTag(MagicLibraryTelemetry.StageTag, stage);
        }

        private bool HasTerminalOutcome => _outcome is not null;

        public void Complete()
        {
            if (HasTerminalOutcome)
            {
                return;
            }

            _outcome = MagicLibraryTelemetry.CompletedOutcome;
            _activity?.SetTag(MagicLibraryTelemetry.OutcomeTag, _outcome);
            _activity?.SetStatus(ActivityStatusCode.Ok);
        }

        public void Cancel()
        {
            if (HasTerminalOutcome)
            {
                return;
            }

            _outcome = MagicLibraryTelemetry.CancelledOutcome;
            _activity?.SetTag(MagicLibraryTelemetry.OutcomeTag, _outcome);
        }

        public void Fail(Exception exception)
        {
            if (HasTerminalOutcome)
            {
                return;
            }

            _outcome = MagicLibraryTelemetry.FailedOutcome;
            var exceptionType = exception.GetType();
            _errorType = exceptionType.FullName ?? exceptionType.Name;
            _activity?.SetTag(MagicLibraryTelemetry.OutcomeTag, _outcome);
            _activity?.SetTag(MagicLibraryTelemetry.ErrorTypeTag, _errorType);

            MagicLibraryTelemetry.AddExceptionEvent(_activity, _errorType, exception);
            _activity?.SetStatus(ActivityStatusCode.Error);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Cancel();
            _stopwatch.Stop();

            var tags = new TagList
            {
                { MagicLibraryTelemetry.OperationTag, _operation },
                { MagicLibraryTelemetry.ComponentTag, _component },
                { MagicLibraryTelemetry.StageTag, _stage },
                { MagicLibraryTelemetry.OutcomeTag, _outcome }
            };
            if (_errorType is not null)
            {
                tags.Add(MagicLibraryTelemetry.ErrorTypeTag, _errorType);
            }

            try
            {
                MagicLibraryTelemetry.StageDuration.Record(_stopwatch.Elapsed.TotalSeconds, tags);
            }
            finally
            {
                _activity?.Dispose();
            }
        }
    }
}
