using MagicLibrary.Application.ConfigurationOptions;
using MagicLibrary.Application.TextProcessing;
using Xunit;

namespace MagicLibrary.UnitTests.Application.Indexing;

public sealed class PageTextChunkerTests
{
    [Fact]
    public void Split_ShortText_ReturnsOriginalText()
    {
        const string text = "short text";
        var options = new TextChunkingOptions
        {
            MaxChunkCharacters = 20,
            OverlapCharacters = 5
        };

        var chunks = PageTextChunker.Split(text, options);

        Assert.Equal([text], chunks);
    }

    [Fact]
    public void Split_LongText_RespectsMaximumAndPreferredBoundaries()
    {
        const string paragraphText = "A sentence. More text.\n\nNext paragraph.";
        var paragraphChunks = PageTextChunker.Split(
            paragraphText,
            new TextChunkingOptions
            {
                MaxChunkCharacters = 26,
                OverlapCharacters = 3
            });
        var paragraphEnd = paragraphText.IndexOf("\n\n", StringComparison.Ordinal) + 2;

        Assert.Equal(paragraphText[..paragraphEnd], paragraphChunks[0]);
        Assert.All(paragraphChunks, chunk => Assert.InRange(chunk.Length, 1, 26));

        const string sentenceText = "First sentence. Second has many words";
        var sentenceChunks = PageTextChunker.Split(
            sentenceText,
            new TextChunkingOptions
            {
                MaxChunkCharacters = 22,
                OverlapCharacters = 3
            });
        var sentenceEnd = sentenceText.IndexOf(". ", StringComparison.Ordinal) + 2;

        Assert.Equal(sentenceText[..sentenceEnd], sentenceChunks[0]);
        Assert.All(sentenceChunks, chunk => Assert.InRange(chunk.Length, 1, 22));

        const string wordText = "alpha beta gamma delta epsilon";
        var wordChunks = PageTextChunker.Split(
            wordText,
            new TextChunkingOptions
            {
                MaxChunkCharacters = 11,
                OverlapCharacters = 3
            });

        Assert.Equal("alpha beta ", wordChunks[0]);
        Assert.All(wordChunks, chunk => Assert.InRange(chunk.Length, 1, 11));
    }

    [Fact]
    public void Split_LongText_PreservesConfiguredOverlapAndSourceText()
    {
        const int overlap = 4;
        const string text = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMN";
        var chunks = PageTextChunker.Split(
            text,
            new TextChunkingOptions
            {
                MaxChunkCharacters = 15,
                OverlapCharacters = overlap
            });

        Assert.All(chunks, chunk => Assert.InRange(chunk.Length, 1, 15));
        for (var index = 1; index < chunks.Count; index++)
        {
            Assert.Equal(chunks[index - 1][^overlap..], chunks[index][..overlap]);
        }

        var reconstructedText = string.Concat(
            chunks.Select((chunk, index) => index == 0 ? chunk : chunk[overlap..]));
        Assert.Equal(text, reconstructedText);
    }

    [Fact]
    public void Split_NoPreferredBoundaryFits_HardSplitsAtMaximum()
    {
        const string text = "abcdefghijklmnopqrstuvwxyz";
        const int maximum = 10;
        const int overlap = 3;
        var chunks = PageTextChunker.Split(
            text,
            new TextChunkingOptions
            {
                MaxChunkCharacters = maximum,
                OverlapCharacters = overlap
            });

        Assert.Equal(text[..maximum], chunks[0]);
        Assert.All(chunks, chunk => Assert.InRange(chunk.Length, 1, maximum));

        var reconstructedText = string.Concat(
            chunks.Select((chunk, index) => index == 0 ? chunk : chunk[overlap..]));
        Assert.Equal(text, reconstructedText);
    }

    [Fact]
    public void SplitPage_NeighboringPages_AddsBoundedContext()
    {
        const string previousPage = "prev0000";
        const string nextPage = "NEXT000";
        const int overlap = 4;
        var shortPageChunks = PageTextChunker.SplitPage(
            "main",
            previousPage,
            nextPage,
            new TextChunkingOptions
            {
                MaxChunkCharacters = 20,
                OverlapCharacters = overlap
            });

        Assert.Equal(["0000mainNEXT"], shortPageChunks);

        const string pageText = "abcdefghijklmnopqrstuvwxyz";
        const int maximum = 15;
        var longPageChunks = PageTextChunker.SplitPage(
            pageText,
            previousPage,
            nextPage,
            new TextChunkingOptions
            {
                MaxChunkCharacters = maximum,
                OverlapCharacters = overlap
            });

        Assert.StartsWith("0000", longPageChunks[0]);
        Assert.EndsWith("NEXT", longPageChunks[^1]);
        Assert.All(longPageChunks, chunk => Assert.InRange(chunk.Length, 1, maximum));

        var reconstructedText = string.Concat(
            longPageChunks.Select((chunk, index) => index == 0 ? chunk : chunk[overlap..]));
        Assert.Equal($"0000{pageText}NEXT", reconstructedText);
    }
}
