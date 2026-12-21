using UIAMovie.Application.AI;

namespace UIAMovie.Tests;

public class AiSimilarSuggestionTests
{
    [Test]
    public void Similar_title_request_is_parsed_as_a_catalog_suggestion()
    {
        var hints = AiQueryParser.Parse("Phim tương tự Cuộc Chiến Trong Chúng Ta");

        Assert.That(hints.SimilarTo, Is.EqualTo("cuoc chien trong chung ta"));
    }

    [Test]
    public void Similar_suggestions_exclude_the_anchor_and_titles_without_shared_genres()
    {
        var anchor = new AiCatalogItem
        {
            Id = Guid.NewGuid(),
            Kind = "tv",
            Title = "Cuộc Chiến Trong Chúng Ta",
            Genres = new[] { "Phim Chính Kịch" },
            Country = "KR",
            Rating = 9.2
        };
        var matching = new AiCatalogItem
        {
            Id = Guid.NewGuid(),
            Kind = "tv",
            Title = "Series cùng thể loại",
            Genres = new[] { "Drama" },
            Country = "KR",
            Rating = 8.8
        };
        var unrelated = new AiCatalogItem
        {
            Id = Guid.NewGuid(),
            Kind = "tv",
            Title = "Phim hoạt hình",
            Genres = new[] { "Animation" },
            Rating = 9.9
        };

        var result = AiCompareSuggester.SuggestFor(anchor, new[] { anchor, matching, unrelated });

        Assert.That(result.Select(item => item.Id), Is.EqualTo(new[] { matching.Id }));
    }
}
