using UIAMovie.Application.AI;
using UIAMovie.Application.AI.Structured;

public class AiStructuredSelectionTests
{
    private static readonly Guid MovieId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid TvId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Test]
    public void Detail_response_can_be_parsed_without_model_owned_catalog_selection()
    {
        Assert.That(AiStructuredMessage.Parse("{\"message\":\"Mùa 1 kể về vụ án tại Hualin.\"}"),
            Is.EqualTo("Mùa 1 kể về vụ án tại Hualin."));
        Assert.That(AiStructuredMessage.Parse("{\"message\":\"Nội dung\",\"selectedItems\":[]}"), Is.Null);
    }

    [Test]
    public void Parse_valid_response_and_deduplicates_items()
    {
        var result = AiStructuredSelection.Parse($"{{\"message\":\"Đây là kết quả\",\"selectedItems\":[{{\"id\":\"{MovieId}\",\"mediaType\":\"movie\"}},{{\"id\":\"{MovieId}\",\"mediaType\":\"movie\"}}]}}");
        Assert.That(result, Is.Not.Null);
        Assert.That(result!.SelectedItems, Has.Count.EqualTo(1));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("not-json")]
    public void Parse_invalid_json_returns_null(string? json)
        => Assert.That(AiStructuredSelection.Parse(json), Is.Null);

    [Test]
    public void Parse_rejects_missing_or_wrong_fields()
    {
        Assert.That(AiStructuredSelection.Parse("{\"message\":\"ok\"}"), Is.Null);
        Assert.That(AiStructuredSelection.Parse("{\"message\":null,\"selectedItems\":[]}"), Is.Null);
        Assert.That(AiStructuredSelection.Parse("{\"message\":\"ok\",\"selectedItems\":null}"), Is.Null);
        Assert.That(AiStructuredSelection.Parse("{\"message\":\"ok\",\"selectedItems\":[] ,\"extra\":1}"), Is.Null);
    }

    [Test]
    public void Parse_rejects_invalid_uuid_and_media_type()
    {
        Assert.That(AiStructuredSelection.Parse("{\"message\":\"ok\",\"selectedItems\":[{\"id\":\"bad\",\"mediaType\":\"movie\"}]}"), Is.Null);
        Assert.That(AiStructuredSelection.Parse($"{{\"message\":\"ok\",\"selectedItems\":[{{\"id\":\"{MovieId}\",\"mediaType\":\"episode\"}}]}}"), Is.Null);
    }

    [Test]
    public void ValidateAgainst_requires_matching_id_and_media_type()
    {
        var catalog = new List<AiCatalogItem>
        {
            new() { Id = MovieId, Kind = "movie", Title = "Movie" },
            new() { Id = TvId, Kind = "tv", Title = "Show" }
        };
        var selection = new AiStructuredSelection("ok", new[]
        {
            new AiSelectedItem(MovieId, "tv"),
            new AiSelectedItem(TvId, "tv"),
            new AiSelectedItem(Guid.NewGuid(), "movie")
        });
        var valid = selection.ValidateAgainst(catalog);
        Assert.That(valid, Has.Count.EqualTo(1));
        Assert.That(valid[0].Id, Is.EqualTo(TvId));
    }

    [Test]
    public void GetReplyForValidatedItems_preserves_model_reply_when_catalog_id_is_valid()
    {
        var catalog = new[] { new AiCatalogItem { Id = MovieId, Kind = "movie", Title = "Movie" } };
        var selection = new AiStructuredSelection("Phim này kể về một cuộc hành trình.",
            new[] { new AiSelectedItem(MovieId, "movie") });

        Assert.That(selection.GetReplyForValidatedItems(catalog, "fallback"),
            Is.EqualTo("Phim này kể về một cuộc hành trình."));
    }

    [Test]
    public void GetReplyForValidatedItems_uses_fallback_when_no_selected_id_is_in_catalog()
    {
        var catalog = new[] { new AiCatalogItem { Id = MovieId, Kind = "movie", Title = "Movie" } };
        var selection = new AiStructuredSelection("Phim không có trong catalog.",
            new[] { new AiSelectedItem(Guid.NewGuid(), "movie") });

        Assert.That(selection.GetReplyForValidatedItems(catalog, "Mình tìm được 6 tác phẩm có thể phù hợp với bạn:"),
            Is.EqualTo("Mình tìm được 6 tác phẩm có thể phù hợp với bạn:"));
    }

    [Test]
    public void Parse_rejects_excessively_long_message()
    {
        var message = new string('x', AiStructuredSelection.MaxMessageLength + 1);
        Assert.That(AiStructuredSelection.Parse($"{{\"message\":\"{message}\",\"selectedItems\":[]}}"), Is.Null);
    }
}
