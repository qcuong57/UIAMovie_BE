using UIAMovie.Application.AI.Models;
using UIAMovie.Application.AI.Structured;

namespace UIAMovie.Tests;

public class AiCompareAnalysisTests
{
    [Test]
    public void Parse_accepts_complete_analysis_schema()
    {
        const string json = """{"summary":"So sánh catalog.","criteria":[{"name":"Điểm","valueA":"8.0","valueB":"7.0"}],"strengthsA":["Điểm cao hơn."],"weaknessesA":["Thiếu dữ liệu."],"strengthsB":["Có dữ liệu."],"weaknessesB":["Điểm thấp hơn."],"verdict":"Chọn theo sở thích.","insights":["Điểm A cao hơn B một điểm."]}""";

        Assert.That(AiCompareAnalysis.Parse(json), Is.Not.Null);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("not-json")]
    [TestCase("{\"summary\":\"Có kết quả\",\"criteria\":[],\"strengthsA\":[],\"weaknessesA\":[],\"strengthsB\":[],\"weaknessesB\":[],\"verdict\":\"Chọn A\"}")]
    public void Parse_rejects_empty_or_incomplete_analysis(string? json)
        => Assert.That(AiCompareAnalysis.Parse(json), Is.Null);

    [Test]
    public void Catalog_fallback_uses_only_catalog_facts_and_labels_missing_information()
    {
        var a = new AiComparableMedia { Title = "Show", MediaType = "tv", Rating = 9.0m, Description = "Show" };
        var b = new AiComparableMedia { Title = "Movie", MediaType = "movie", Rating = 7.0m, Genres = new[] { "Horror" }, Description = "Overview" };

        var result = AiCompareAnalysis.FromCatalog(a, b);

        Assert.That(result.StrengthsA, Does.Contain("Điểm catalog cao hơn tác phẩm còn lại."));
        Assert.That(result.WeaknessesA, Does.Contain("Catalog chưa có phần giới thiệu nội dung."));
        Assert.That(result.Criteria.Any(x => x.ValueA == "Chưa có dữ liệu"), Is.True);
        Assert.That(result.Insights, Is.Not.Empty);
        Assert.That(AiCompareAnalysis.Parse(result.ToJson()), Is.Not.Null);
    }
}
