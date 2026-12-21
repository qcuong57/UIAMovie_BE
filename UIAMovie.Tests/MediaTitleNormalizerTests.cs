using UIAMovie.Infrastructure.Data;

namespace UIAMovie.Tests;

public class MediaTitleNormalizerTests
{
    [TestCase("Bầy Xác Sống", "bay xac song")]
    [TestCase("BAY XAC SONG", "bay xac song")]
    [TestCase("  Bầy   Xác Sống  ", "bay xac song")]
    [TestCase("Đường Đua", "duong dua")]
    public void Normalizes_titles_the_same_way_as_title_normalized_column(string input, string expected)
    {
        Assert.That(MediaTitleNormalizer.Normalize(input), Is.EqualTo(expected));
    }

    [Test]
    public void Empty_query_normalizes_to_empty_string()
    {
        Assert.That(MediaTitleNormalizer.Normalize("  "), Is.Empty);
    }
}
