using MagicLibrary.Application.PdfProcessing;
using Xunit;

namespace MagicLibrary.UnitTests.Application.PdfProcessing;

public sealed class PdfTextExtractionPageTests
{
    [Fact]
    public void Constructor_SanitizesNullAndUnpairedSurrogateCharacters()
    {
        var page = new PdfTextExtractionPage(
            1,
            "Before\0after\U00010000\uD800X\uDC00");

        Assert.Equal("Before after\U00010000\uFFFDX\uFFFD", page.Text);
    }
}
