namespace MagicLibrary.EvaluationTests.Infrastructure;

public static class AnswerText
{
    private const string ThinkingEndMarker = "</think>";

    public static string Strip(string answer)
    {
        var markerIndex = answer.IndexOf(ThinkingEndMarker, StringComparison.OrdinalIgnoreCase);
        return markerIndex < 0
            ? answer
            : answer[(markerIndex + ThinkingEndMarker.Length)..].Trim();
    }
}
