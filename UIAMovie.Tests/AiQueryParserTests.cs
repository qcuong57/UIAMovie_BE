using UIAMovie.Application.AI;
using UIAMovie.Application.DTOs;

namespace UIAMovie.Tests;

public class AiQueryParserTests
{
    [TestCase("Gợi ý vài phim hay")]
    [TestCase("Có phim nào đáng xem không?")]
    [TestCase("Dạo này có phim gì hot?")]
    public void Recognizes_general_recommendation_requests(string message)
    {
        var hints = AiQueryParser.Parse(message);

        Assert.That(hints.Recommendation || hints.Trending, Is.True);
    }

    [Test]
    public void Recommendation_request_does_not_become_a_title_search_filter()
    {
        var hints = AiQueryParser.Parse("Gợi ý vài phim hay");

        Assert.That(hints.Recommendation, Is.True);
        Assert.That(hints.HasCatalogFilters, Is.False);
    }

    [Test]
    public void Parses_exact_year_as_a_strict_catalog_filter()
    {
        var hints = AiQueryParser.Parse("Gợi ý phim năm 2020");

        Assert.That(hints.FromYear, Is.EqualTo(2020));
        Assert.That(hints.ToYear, Is.EqualTo(2020));
        Assert.That(hints.HasExplicitYear, Is.True);
        Assert.That(hints.HasCatalogFilters, Is.True);
    }

    [Test]
    public void Applies_exact_year_without_leaking_other_years()
    {
        var hints = AiQueryParser.Parse("Phim bom tấn năm 2020");
        var catalog = new[]
        {
            new AiCatalogItem { Id = Guid.NewGuid(), Title = "Phim 2020", Year = 2020, Rating = 8.0 },
            new AiCatalogItem { Id = Guid.NewGuid(), Title = "Phim 2026", Year = 2026, Rating = 9.5 },
        };

        var result = hints.Apply(catalog, take: 25);

        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result[0].Year, Is.EqualTo(2020));
    }

    [Test]
    public void Treats_a_kind_only_request_as_browse_not_title_search()
    {
        var hints = AiQueryParser.Parse("phim lẻ");

        Assert.That(hints.HasOnlyKindFilter, Is.True);
    }

    [Test]
    public void Nonexistent_title_does_not_select_any_catalog_entity()
    {
        var catalog = new[]
        {
            new AiCatalogItem { Id = Guid.NewGuid(), Title = "Inception" }
        };

        var result = AiCatalogSelection.SelectMentioned("UIAMovie chưa có Interstellar", catalog);

        Assert.That(result, Is.Empty);
    }

    [Test]
    public void Empty_filter_result_stays_empty()
    {
        var hints = AiQueryParser.Parse("phim năm 1990");
        var catalog = new[]
        {
            new AiCatalogItem { Id = Guid.NewGuid(), Title = "New movie", Year = 2024 }
        };

        Assert.That(hints.Apply(catalog), Is.Empty);
    }

    [Test]
    public void AI_response_without_catalog_title_selects_no_movie_card()
    {
        var catalog = new[]
        {
            new AiCatalogItem { Id = Guid.NewGuid(), Title = "Inception" }
        };

        Assert.That(AiCatalogSelection.SelectMentioned("Mình chưa tìm thấy phim phù hợp.", catalog), Is.Empty);
    }

    [Test]
    public void AI_entity_outside_catalog_is_rejected()
    {
        var catalog = new[]
        {
            new AiCatalogItem { Id = Guid.NewGuid(), Title = "Inception" }
        };

        var result = AiCatalogSelection.SelectMentioned("Gợi ý Interstellar", catalog);

        Assert.That(result, Is.Empty);
    }

    [Test]
    public void Compare_requires_two_distinct_catalog_titles()
    {
        var title = new AiCatalogItem { Id = Guid.NewGuid(), Title = "Inception" };

        Assert.That(AiCompareSelection.HasEnoughTitles(new[] { title }), Is.False);
        Assert.That(AiCompareSelection.HasEnoughTitles(new[]
        {
            title,
            new AiCatalogItem { Id = Guid.NewGuid(), Title = "Interstellar" }
        }), Is.True);
    }

    [Test]
    public void Catalog_mapping_preserves_poster_and_trailer_separately()
    {
        var movie = new MovieDTO
        {
            Id = Guid.NewGuid(),
            Title = "Inception",
            PosterUrl = "https://cdn.example/poster.jpg",
            TrailerKey = "trailer-key"
        };

        var item = AiCatalogItem.From(movie);

        Assert.That(item.PosterUrl, Is.EqualTo(movie.PosterUrl));
        Assert.That(item.TrailerUrl, Is.EqualTo("https://www.youtube.com/watch?v=trailer-key"));
        Assert.That(item.PosterUrl, Is.Not.EqualTo(item.TrailerUrl));
    }

}
