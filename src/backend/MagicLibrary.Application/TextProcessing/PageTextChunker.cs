using MagicLibrary.Application.ConfigurationOptions;

namespace MagicLibrary.Application.TextProcessing;

public static class PageTextChunker
{
    public static IReadOnlyList<string> Split(string text, TextChunkingOptions options)
    {
        ArgumentNullException.ThrowIfNull(text);
        ValidateOptions(options);

        if (text.Length == 0)
        {
            return [];
        }

        var chunks = new List<string>();
        var chunkStart = 0;
        while (chunkStart < text.Length)
        {
            var chunkLimit = chunkStart + Math.Min(options.MaxChunkCharacters, text.Length - chunkStart);
            var chunkEnd = chunkLimit == text.Length
                ? text.Length
                : FindPreferredBoundary(text, chunkStart, chunkLimit, options.OverlapCharacters);

            chunks.Add(text[chunkStart..chunkEnd]);
            if (chunkEnd == text.Length)
            {
                break;
            }

            chunkStart = chunkEnd - options.OverlapCharacters;
        }

        return chunks;
    }

    public static IReadOnlyList<string> SplitPage(
        string pageText,
        string? previousPageText,
        string? nextPageText,
        TextChunkingOptions options)
    {
        ArgumentNullException.ThrowIfNull(pageText);
        ValidateOptions(options);

        if (pageText.Length == 0)
        {
            return [];
        }

        var previousLength = previousPageText?.Length ?? 0;
        var nextLength = nextPageText?.Length ?? 0;
        var previousContextLength = Math.Min(previousLength, options.OverlapCharacters);
        var nextContextLength = Math.Min(nextLength, options.OverlapCharacters);

        var previousContext = previousPageText is null
            ? string.Empty
            : previousPageText[^previousContextLength..];
        var nextContext = nextPageText is null
            ? string.Empty
            : nextPageText[..nextContextLength];

        return Split(string.Concat(previousContext, pageText, nextContext), options);
    }

    private static void ValidateOptions(TextChunkingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.MaxChunkCharacters <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                "MaxChunkCharacters must be greater than zero.");
        }

        if (options.OverlapCharacters < 0 ||
            options.OverlapCharacters >= options.MaxChunkCharacters)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                "OverlapCharacters must be greater than or equal to zero and less than MaxChunkCharacters.");
        }
    }

    private static int FindPreferredBoundary(string text, int chunkStart, int chunkLimit, int overlap)
    {
        var minimumEnd = chunkStart + overlap + 1;
        for (var end = chunkLimit; end >= minimumEnd; end--)
        {
            if (IsParagraphBoundary(text, end))
            {
                return end;
            }
        }

        for (var end = chunkLimit; end >= minimumEnd; end--)
        {
            var lastNonWhitespace = end - 1;
            while (lastNonWhitespace >= chunkStart && char.IsWhiteSpace(text[lastNonWhitespace]))
            {
                lastNonWhitespace--;
            }

            if (lastNonWhitespace >= chunkStart && IsSentenceTerminator(text[lastNonWhitespace]))
            {
                return end;
            }
        }

        for (var end = chunkLimit; end >= minimumEnd; end--)
        {
            if (char.IsWhiteSpace(text[end - 1]))
            {
                return end;
            }
        }

        return chunkLimit;
    }

    private static bool IsParagraphBoundary(string text, int end) =>
        (end >= 2 && text[end - 2] == '\n' && text[end - 1] == '\n') ||
        (end >= 4 &&
            text[end - 4] == '\r' &&
            text[end - 3] == '\n' &&
            text[end - 2] == '\r' &&
            text[end - 1] == '\n');

    private static bool IsSentenceTerminator(char character) =>
        character is '.' or '!' or '?' or '\u3002' or '\uFF01' or '\uFF1F';
}
