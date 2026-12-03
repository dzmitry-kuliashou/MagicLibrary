using MagicLibrary.Core.ValueObjects;

namespace MagicLibrary.Application.Chat;

public interface IUserMessageRelevanceEvaluator
{
    Task<bool> IsRelevantAsync(
        Message latestUserMessage,
        CancellationToken cancellationToken);
}
