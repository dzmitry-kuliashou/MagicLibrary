using MagicLibrary.Core.ValueObjects;

namespace MagicLibrary.Application.Chat;

public interface IUserMessageRelevanceEvaluator
{
    Task<UserMessageEvaluation> EvaluateAsync(
        Message latestUserMessage,
        CancellationToken cancellationToken);
}

public sealed record UserMessageEvaluation(
    bool RequiresBookRetrieval);
