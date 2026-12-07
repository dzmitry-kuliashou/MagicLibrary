using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;

namespace MagicLibrary.Application.Observability;

public static class AiStageTelemetry
{
    public static void RecordTokenUsage(
        string operation,
        string component,
        long? inputTokenCount,
        long? outputTokenCount)
    {
        RecordTokenCount(operation, component, MagicLibraryTelemetry.InputDirection, inputTokenCount);
        RecordTokenCount(operation, component, MagicLibraryTelemetry.OutputDirection, outputTokenCount);
    }

    private static void RecordTokenCount(
        string operation,
        string component,
        string direction,
        long? tokenCount)
    {
        if (tokenCount is not { } count || count < 0)
        {
            return;
        }

        MagicLibraryTelemetry.Tokens.Add(
            count,
            [
                new KeyValuePair<string, object?>(MagicLibraryTelemetry.OperationTag, operation),
                new KeyValuePair<string, object?>(MagicLibraryTelemetry.ComponentTag, component),
                new KeyValuePair<string, object?>(MagicLibraryTelemetry.DirectionTag, direction)
            ]);
    }

    /// <summary>
    /// Tracks an AI stage that produces a result.
    /// </summary>
    public static async Task<T> TrackAsync<T>(
        ILogger logger,
        string operation,
        string component,
        string stage,
        string? model,
        CancellationToken cancellationToken,
        Func<Task<T>> work)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(work);

        using var telemetry = new StageScope(logger, operation, component, stage, model);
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
        ILogger logger,
        string operation,
        string component,
        string stage,
        string? model,
        CancellationToken cancellationToken,
        Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        await TrackAsync(
            logger,
            operation,
            component,
            stage,
            model,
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
        ILogger logger,
        string operation,
        string component,
        string stage,
        string? model,
        [EnumeratorCancellation] CancellationToken cancellationToken,
        Func<CancellationToken, IAsyncEnumerable<T>> work)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(work);

        using var telemetry = new StageScope(logger, operation, component, stage, model);
        IAsyncEnumerator<T>? enumerator = null;

        try
        {
            IAsyncEnumerable<T> responseStream;
            try
            {
                responseStream = work(cancellationToken);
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

            IAsyncEnumerator<T> responseEnumerator;
            try
            {
                responseEnumerator = responseStream.GetAsyncEnumerator(cancellationToken);
                enumerator = responseEnumerator;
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

            while (true)
            {
                bool hasUpdate;
                try
                {
                    hasUpdate = await responseEnumerator.MoveNextAsync();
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

                if (!hasUpdate)
                {
                    break;
                }

                T update;
                try
                {
                    update = responseEnumerator.Current;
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

                yield return update;
            }

            enumerator = null;
            await DisposeEnumeratorAsync(responseEnumerator, cancellationToken, telemetry);
            telemetry.Complete();
        }
        finally
        {
            if (enumerator is not null)
            {
                var remainingEnumerator = enumerator;
                await DisposeEnumeratorAsync(remainingEnumerator, cancellationToken, telemetry);
            }

            if (!telemetry.HasTerminalOutcome)
            {
                telemetry.Cancel();
            }
        }
    }

    private static async Task DisposeEnumeratorAsync<T>(
        IAsyncEnumerator<T> enumerator,
        CancellationToken cancellationToken,
        StageScope telemetry)
    {
        try
        {
            await enumerator.DisposeAsync();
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
        private readonly ILogger _logger;
        private readonly string _operation;
        private readonly string _component;
        private readonly string _stage;
        private readonly string? _model;
        private readonly Activity? _activity;
        private readonly KeyValuePair<string, object?>[] _stageTags;
        private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
        private bool _disposed;

        public StageScope(
            ILogger logger,
            string operation,
            string component,
            string stage,
            string? model)
        {
            _logger = logger;
            _operation = operation;
            _component = component;
            _stage = stage;
            _model = model;
            _stageTags =
            [
                new KeyValuePair<string, object?>(MagicLibraryTelemetry.OperationTag, operation),
                new KeyValuePair<string, object?>(MagicLibraryTelemetry.ComponentTag, component),
                new KeyValuePair<string, object?>(MagicLibraryTelemetry.StageTag, stage)
            ];

            _activity = MagicLibraryTelemetry.ActivitySource.StartActivity(stage, ActivityKind.Internal);
            _activity?.SetTag(MagicLibraryTelemetry.OperationTag, operation);
            _activity?.SetTag(MagicLibraryTelemetry.ComponentTag, component);
            _activity?.SetTag(MagicLibraryTelemetry.StageTag, stage);
            if (!string.IsNullOrWhiteSpace(model))
            {
                _activity?.SetTag("model", model);
            }

            logger.LogInformation(
                "AI stage {Stage} started for {Operation} in component {Component} using model {Model}",
                stage,
                operation,
                component,
                model);
        }

        public bool HasTerminalOutcome { get; private set; }

        public void Complete()
        {
            if (HasTerminalOutcome)
            {
                return;
            }

            HasTerminalOutcome = true;
            _activity?.SetTag(MagicLibraryTelemetry.OutcomeTag, MagicLibraryTelemetry.CompletedOutcome);
            _activity?.SetStatus(ActivityStatusCode.Ok);
            _logger.LogInformation(
                "AI stage {Stage} completed for {Operation} in component {Component} using model {Model}",
                _stage,
                _operation,
                _component,
                _model);
        }

        public void Cancel()
        {
            if (HasTerminalOutcome)
            {
                return;
            }

            HasTerminalOutcome = true;
            _activity?.SetTag(MagicLibraryTelemetry.OutcomeTag, MagicLibraryTelemetry.CancelledOutcome);
            _logger.LogInformation(
                "AI stage {Stage} cancelled for {Operation} in component {Component}",
                _stage,
                _operation,
                _component);
        }

        public void Fail(Exception exception)
        {
            if (HasTerminalOutcome)
            {
                return;
            }

            HasTerminalOutcome = true;
            var exceptionType = exception.GetType().Name;
            MagicLibraryTelemetry.StageFailures.Add(1, _stageTags);
            _activity?.SetTag(MagicLibraryTelemetry.OutcomeTag, MagicLibraryTelemetry.FailedOutcome);
            _activity?.SetTag(MagicLibraryTelemetry.ErrorTypeTag, exceptionType);
            _activity?.AddEvent(new ActivityEvent(
                "exception",
                tags: new ActivityTagsCollection
                {
                    { MagicLibraryTelemetry.ExceptionTypeTag, exceptionType }
                }));
            _activity?.SetStatus(ActivityStatusCode.Error);
            _logger.LogError(
                "AI stage {Stage} failed for {Operation} in component {Component} using model {Model} with exception type {ExceptionType}",
                _stage,
                _operation,
                _component,
                _model,
                exceptionType);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _stopwatch.Stop();
            try
            {
                MagicLibraryTelemetry.StageDuration.Record(_stopwatch.Elapsed.TotalSeconds, _stageTags);
            }
            finally
            {
                _activity?.Dispose();
            }
        }
    }
}
