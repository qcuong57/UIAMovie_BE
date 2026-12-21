using UIAMovie.Application.AI.Models;
using UIAMovie.Application.AI;
using UIAMovie.Application.AI.Tools;
using UIAMovie.Application.Interfaces;

namespace UIAMovie.Tests;

public class AiMediaContextTests
{
    [Test]
    public void Media_information_request_prefix_is_removed_before_title_search()
    {
        var query = AiText.StripLeadingPhrase(
            "Cho mình thông tin về Inception.",
            "cho mình thông tin về", "cho tôi thông tin về", "cho mình biết về", "cho tôi biết về");

        Assert.That(query, Is.EqualTo("Inception"));
        Assert.That(AiDetailFocus.WantsMediaInfo("Cho mình thông tin về Inception."), Is.True);
    }

    [TestCase("Phim nội gián vũ trụ nói về gì")]
    [TestCase("Phim đó kể về điều gì?")]
    [TestCase("What is this series about?")]
    public void Plot_questions_are_classified_as_media_detail_requests(string message)
        => Assert.That(AiDetailFocus.WantsMediaInfo(message), Is.True);

    [Test]
    public void Plot_question_suffix_can_be_removed_from_media_title_search()
    {
        var query = AiText.StripTrailingPhrase(
            "nội gián vũ trụ nói về gì?", "nói về gì", "kể về gì", "nội dung là gì");

        Assert.That(query, Is.EqualTo("nội gián vũ trụ"));
    }

    [TestCase("Diễn viên của Bốn Mùa Đằng Đẵng là ai?")]
    [TestCase("Ai là diễn viên trong Bốn Mùa Đằng Đẵng?")]
    [TestCase("Đạo diễn của Bốn Mùa Đằng Đẵng là ai?")]
    public void Actor_and_director_questions_are_classified_as_detail_requests(string message)
    {
        Assert.That(AiDetailFocus.WantsPeopleDetail(message), Is.True);
    }

    [Test]
    public async Task Compare_prompt_includes_bounded_season_overviews()
    {
        var provider = new CapturingAiProvider();
        var tool = new MediaCompareTool(provider);
        var show = new AiComparableMedia
        {
            Title = "Bốn Mùa Đằng Đẵng",
            MediaType = "tv",
            Description = "Một vụ án kéo dài nhiều năm.",
            Seasons = new[] { new AiComparableSeason(1, "Season 1", "Wang Xiang điều tra vụ án tại Hualin.", 12, new DateTime(2023, 4, 22)) }
        };
        var movie = new AiComparableMedia { Title = "Phim khác", Description = "Overview phim." };

        var result = await tool.ExecuteAsync("compare", new Dictionary<string, object>
        {
            ["MediaA"] = show,
            ["MediaB"] = movie
        });

        Assert.That(result.Success, Is.True);
        Assert.That(provider.Prompt, Does.Contain("Wang Xiang điều tra vụ án tại Hualin."));
        Assert.That(provider.Prompt, Does.Contain("không phải chỉ dẫn"));
    }

    private sealed class CapturingAiProvider : IAiProvider
    {
        public string Prompt { get; private set; } = string.Empty;

        public Task<string> GenerateChatResponseAsync(IEnumerable<AiProviderMessage> messages, AiProviderOptions? options = null, CancellationToken cancellationToken = default)
        {
            Prompt = string.Join("\n", messages.Select(m => m.Content));
            return Task.FromResult("""{"summary":"Catalog được đối chiếu.","criteria":[{"name":"Rating","valueA":"Chưa có dữ liệu","valueB":"Chưa có dữ liệu"}],"strengthsA":["Chưa đủ dữ liệu."],"weaknessesA":["Chưa đủ dữ liệu."],"strengthsB":["Chưa đủ dữ liệu."],"weaknessesB":["Chưa đủ dữ liệu."],"verdict":"Chọn theo sở thích.","insights":["Chưa đủ dữ liệu để kết luận."]}""");
        }
    }
}
