using Microsoft.Extensions.AI;
using OllamaSharp;

namespace MagicLibrary.EvaluationTests.Infrastructure;

public static class ChatClientFactory
{
    private const int AnswerMaxOutputTokens = 2048;
    private const int JudgeMaxOutputTokens = 2048;
    private static readonly TimeSpan AnswerRequestTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan JudgeRequestTimeout = TimeSpan.FromMinutes(20);

    public static IChatClient CreateAnswerClient() =>
        CreateClient(EvaluationSettings.ChatModel, ConfigureAnswer, AnswerRequestTimeout);

    public static IChatClient CreateJudgeClient() =>
        CreateClient(EvaluationSettings.JudgeModel, ConfigureJudge, JudgeRequestTimeout);

    public static void ConfigureAnswer(ChatOptions options)
    {
        options.MaxOutputTokens = AnswerMaxOutputTokens;
        options.Reasoning = new ReasoningOptions { Effort = ReasoningEffort.None };
    }

    public static void ConfigureJudge(ChatOptions options)
    {
        options.Temperature = 0;
        options.MaxOutputTokens = JudgeMaxOutputTokens;
    }

    private static IChatClient CreateClient(string model, Action<ChatOptions> configure, TimeSpan timeout)
    {
        var httpClient = new HttpClient
        {
            BaseAddress = new Uri(EvaluationSettings.ChatBaseUrl),
            Timeout = timeout
        };
        IChatClient client = new OllamaApiClient(httpClient) { SelectedModel = model };
        return client.AsBuilder().ConfigureOptions(configure).Build();
    }
}
