namespace MagicLibrary.Application.ConfigurationOptions;

public sealed class TextChunkingOptions
{
    public const string SectionName = "TextChunking";

    public int MaxChunkCharacters { get; set; } = 1_000;

    public int OverlapCharacters { get; set; } = 100;
}
