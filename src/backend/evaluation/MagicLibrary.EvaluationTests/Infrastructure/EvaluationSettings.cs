namespace MagicLibrary.EvaluationTests.Infrastructure;

public static class EvaluationSettings
{
    public const string PromptVersion = "prompt-v1";

    private const string DefaultChatModel = "qwen3:4b";
    private const string DefaultChatBaseUrl = "http://localhost:11435";
    private const string DefaultJudgeModel = "qwen2.5:3b";
    private const string DefaultResultsPath = "artifacts/evaluation";

    public static string ChatModel { get; } = ReadOrDefault("Chat__Model", DefaultChatModel);

    public static string ChatBaseUrl { get; } = ReadOrDefault("Chat__BaseUrl", DefaultChatBaseUrl);

    public static string JudgeModel { get; } = ReadOrDefault("MAGICLIBRARY_EVALUATION_JUDGE_MODEL", DefaultJudgeModel);

    public static string ResultsPath { get; } =
        ResolveRepositoryRelative(ReadOrDefault("MAGICLIBRARY_EVALUATION_RESULTS_PATH", DefaultResultsPath));

    private static string ReadOrDefault(string name, string fallback)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    private static string ResolveRepositoryRelative(string path)
    {
        return Path.IsPathRooted(path) ? path : Path.Combine(FindRepositoryRoot(), path);
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "MagicLibrary.sln")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("MagicLibrary.sln was not found above the test output directory.");
    }
}
