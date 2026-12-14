using System.Runtime.CompilerServices;
using System.Text;
using ErrorOr;
using MagicLibrary.Core.Aggregates;
using Microsoft.Extensions.Logging;

namespace MagicLibrary.Application.Conversations;

public abstract partial class StreamedAiConversation(ILogger logger)
{
    private const string ThinkingEndMarker = "</think>";

    protected async IAsyncEnumerable<ChatStreamEvent> StreamAsync(
        Guid conversationId,
        IAsyncEnumerable<string> deltas,
        Func<string, CancellationToken, Task<ErrorOr<Conversation>>> onSuccess,
        Func<Exception, CancellationToken, Task<ErrorOr<Conversation>>> onFailed,
        Func<CancellationToken, Task<ErrorOr<Conversation>>> onInterrupted,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var responseContent = new StringBuilder();
        var pendingThinkingContent = new StringBuilder();
        var isThinking = true;
        var aiAgentTerminalStatusPersisted = false;
        Exception? generationError = null;
        var generationWasCancelled = false;

        try
        {
            yield return new ChatStreamEvent.Status(conversationId);

            IAsyncEnumerator<string>? enumerator = null;
            try
            {
                enumerator = deltas.GetAsyncEnumerator(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                generationWasCancelled = true;
            }
            catch (Exception exception)
            {
                generationError = exception;
            }

            if (enumerator is not null)
            {
                try
                {
                    while (true)
                    {
                        bool hasNext;
                        string delta;
                        try
                        {
                            hasNext = await enumerator.MoveNextAsync();
                            delta = hasNext ? enumerator.Current : string.Empty;
                        }
                        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                        {
                            generationWasCancelled = true;
                            break;
                        }
                        catch (Exception exception)
                        {
                            generationError = exception;
                            break;
                        }

                        if (!hasNext)
                        {
                            break;
                        }

                        responseContent.Append(delta);
                        if (!isThinking)
                        {
                            yield return new ChatStreamEvent.Text(delta);
                            continue;
                        }

                        pendingThinkingContent.Append(delta);
                        var bufferedContent = pendingThinkingContent.ToString();
                        var markerIndex = bufferedContent.IndexOf(ThinkingEndMarker, StringComparison.Ordinal);
                        if (markerIndex >= 0)
                        {
                            if (markerIndex > 0)
                            {
                                yield return new ChatStreamEvent.Thinking(bufferedContent[..markerIndex]);
                            }

                            pendingThinkingContent.Clear();
                            isThinking = false;
                            var textContent = bufferedContent[(markerIndex + ThinkingEndMarker.Length)..];
                            if (textContent.Length > 0)
                            {
                                yield return new ChatStreamEvent.Text(textContent);
                            }

                            continue;
                        }

                        var safeThinkingLength = bufferedContent.Length - GetPotentialMarkerSuffixLength(bufferedContent);
                        if (safeThinkingLength > 0)
                        {
                            yield return new ChatStreamEvent.Thinking(bufferedContent[..safeThinkingLength]);
                            pendingThinkingContent.Remove(0, safeThinkingLength);
                        }
                    }
                }
                finally
                {
                    try
                    {
                        await enumerator.DisposeAsync();
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        generationWasCancelled = true;
                    }
                    catch (Exception exception)
                    {
                        generationError ??= exception;
                    }
                }
            }

            if (generationWasCancelled)
            {
                yield break;
            }

            if (generationError is not null)
            {
                LogGenerationFailed(generationError);
                var failureResult = await onFailed(generationError, CancellationToken.None);
                aiAgentTerminalStatusPersisted = !failureResult.IsError;
                var errorMessage = generationError.Message;
                if (failureResult.IsError)
                {
                    errorMessage = $"{errorMessage}{Environment.NewLine}{FormatErrors(failureResult.Errors)}";
                }

                yield return new ChatStreamEvent.Error(errorMessage);
                yield break;
            }

            if (isThinking && pendingThinkingContent.Length > 0)
            {
                yield return new ChatStreamEvent.Thinking(pendingThinkingContent.ToString());
            }

            ErrorOr<Conversation> successResult;
            Exception? completionError = null;
            try
            {
                successResult = await onSuccess(responseContent.ToString(), cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                generationWasCancelled = true;
                successResult = default;
            }
            catch (Exception exception)
            {
                completionError = exception;
                successResult = default;
            }

            if (generationWasCancelled)
            {
                yield break;
            }

            if (completionError is not null || successResult.IsError)
            {
                if (completionError is not null)
                {
                    LogCompletionFailed(completionError);
                }

                var errorMessage = completionError?.Message ?? FormatErrors(successResult.Errors);
                var failureResult = await onFailed(
                    completionError ?? new InvalidOperationException(errorMessage),
                    CancellationToken.None);
                aiAgentTerminalStatusPersisted = !failureResult.IsError;
                if (failureResult.IsError)
                {
                    errorMessage = $"{errorMessage}{Environment.NewLine}{FormatErrors(failureResult.Errors)}";
                }

                yield return new ChatStreamEvent.Error(errorMessage);
                yield break;
            }

            aiAgentTerminalStatusPersisted = true;
            yield return new ChatStreamEvent.Completed();
        }
        finally
        {
            if (!aiAgentTerminalStatusPersisted && cancellationToken.IsCancellationRequested)
            {
                var interruptionResult = await onInterrupted(CancellationToken.None);
                if (interruptionResult.IsError)
                {
                    throw new InvalidOperationException(FormatErrors(interruptionResult.Errors));
                }
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Conversation response generation failed.")]
    private partial void LogGenerationFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Conversation response completion failed.")]
    private partial void LogCompletionFailed(Exception exception);

    private static string FormatErrors(IEnumerable<Error> errors) =>
        string.Join(Environment.NewLine, errors.Select(error => error.Description));

    private static int GetPotentialMarkerSuffixLength(string content)
    {
        var maxLength = Math.Min(content.Length, ThinkingEndMarker.Length - 1);
        for (var length = maxLength; length > 0; length--)
        {
            if (content.EndsWith(ThinkingEndMarker[..length], StringComparison.Ordinal))
            {
                return length;
            }
        }

        return 0;
    }
}
