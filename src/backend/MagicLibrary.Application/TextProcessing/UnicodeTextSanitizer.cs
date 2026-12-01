using System.Text;

namespace MagicLibrary.Application.TextProcessing;

public static class UnicodeTextSanitizer
{
    public static string Sanitize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var sanitized = new StringBuilder(text.Length);
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (character == '\0')
            {
                sanitized.Append(' ');
            }
            else if (char.IsHighSurrogate(character))
            {
                if (index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
                {
                    sanitized.Append(character);
                    sanitized.Append(text[++index]);
                }
                else
                {
                    sanitized.Append('\uFFFD');
                }
            }
            else if (char.IsLowSurrogate(character))
            {
                sanitized.Append('\uFFFD');
            }
            else
            {
                sanitized.Append(character);
            }
        }

        return sanitized.ToString();
    }
}
