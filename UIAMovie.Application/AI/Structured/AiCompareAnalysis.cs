using System.Text.Json;
using UIAMovie.Application.AI.Models;

namespace UIAMovie.Application.AI.Structured;

public sealed record AiCompareCriterion(string Name, string ValueA, string ValueB);

public sealed record AiCompareAnalysis(
    string Summary,
    IReadOnlyList<AiCompareCriterion> Criteria,
    IReadOnlyList<string> StrengthsA,
    IReadOnlyList<string> WeaknessesA,
    IReadOnlyList<string> StrengthsB,
    IReadOnlyList<string> WeaknessesB,
    string Verdict,
    IReadOnlyList<string> Insights)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static AiCompareAnalysis? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            var allowed = new HashSet<string>(StringComparer.Ordinal)
            {
                "summary", "criteria", "strengthsA", "weaknessesA", "strengthsB", "weaknessesB", "verdict", "insights"
            };
            if (root.EnumerateObject().Any(p => !allowed.Contains(p.Name))) return null;

            var summary = ReadText(root, "summary", 1000);
            var verdict = ReadText(root, "verdict", 1000);
            var insights = ReadTextArray(root, "insights");
            var criteria = ReadCriteria(root);
            var strengthsA = ReadTextArray(root, "strengthsA");
            var weaknessesA = ReadTextArray(root, "weaknessesA");
            var strengthsB = ReadTextArray(root, "strengthsB");
            var weaknessesB = ReadTextArray(root, "weaknessesB");
            if (string.IsNullOrWhiteSpace(summary) || string.IsNullOrWhiteSpace(verdict) || criteria is null || criteria.Count == 0 ||
                strengthsA is null || weaknessesA is null || strengthsB is null || weaknessesB is null || insights is null)
                return null;

            return new(summary, criteria, strengthsA, weaknessesA, strengthsB, weaknessesB, verdict, insights);
        }
        catch (JsonException) { return null; }
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static AiCompareAnalysis FromCatalog(AiComparableMedia a, AiComparableMedia b)
    {
        static string Unknown<T>(T? value) where T : struct => value?.ToString() ?? "Chưa có dữ liệu";
        static string Rating(decimal? value) => value?.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "/10" ?? "Chưa có dữ liệu";
        static string Genres(AiComparableMedia value) => value.Genres.Count == 0 ? "Chưa có dữ liệu" : string.Join(", ", value.Genres);
        static int? Year(AiComparableMedia value) => value.ReleaseDate?.Year ?? value.FirstAirDate?.Year;
        static string Duration(AiComparableMedia value) => value.Duration is { } d ? $"{d} phút" : value.EpisodeRuntime is { } e ? $"{e} phút/tập" : "Chưa có dữ liệu";

        var criteria = new List<AiCompareCriterion>
        {
            new("Loại tác phẩm", a.MediaType, b.MediaType),
            new("Năm phát hành", Unknown(Year(a)), Unknown(Year(b))),
            new("Điểm catalog", Rating(a.Rating), Rating(b.Rating)),
            new("Thể loại", Genres(a), Genres(b)),
            new("Thời lượng", Duration(a), Duration(b))
        };
        if (a.MediaType == "tv" || b.MediaType == "tv")
            criteria.Add(new("Số mùa / tập", a.NumberOfSeasons is null && a.NumberOfEpisodes is null ? "Chưa có dữ liệu" : $"{a.NumberOfSeasons ?? 0} mùa / {a.NumberOfEpisodes ?? 0} tập",
                b.NumberOfSeasons is null && b.NumberOfEpisodes is null ? "Chưa có dữ liệu" : $"{b.NumberOfSeasons ?? 0} mùa / {b.NumberOfEpisodes ?? 0} tập"));

        var strengthsA = new List<string>();
        var weaknessesA = new List<string>();
        var strengthsB = new List<string>();
        var weaknessesB = new List<string>();
        if (a.Rating.HasValue && b.Rating.HasValue && a.Rating != b.Rating)
        {
            (a.Rating > b.Rating ? strengthsA : strengthsB).Add("Điểm catalog cao hơn tác phẩm còn lại.");
            (a.Rating > b.Rating ? weaknessesB : weaknessesA).Add("Điểm catalog thấp hơn tác phẩm còn lại.");
        }
        if (a.Genres.Count == 0) weaknessesA.Add("Catalog chưa có dữ liệu thể loại.");
        if (b.Genres.Count == 0) weaknessesB.Add("Catalog chưa có dữ liệu thể loại.");
        if (string.IsNullOrWhiteSpace(a.Description) || a.Description == a.Title) weaknessesA.Add("Catalog chưa có phần giới thiệu nội dung.");
        if (string.IsNullOrWhiteSpace(b.Description) || b.Description == b.Title) weaknessesB.Add("Catalog chưa có phần giới thiệu nội dung.");
        if (strengthsA.Count == 0) strengthsA.Add("Chưa đủ dữ liệu catalog để xác định điểm mạnh.");
        if (strengthsB.Count == 0) strengthsB.Add("Chưa đủ dữ liệu catalog để xác định điểm mạnh.");
        if (weaknessesA.Count == 0) weaknessesA.Add("Chưa đủ dữ liệu catalog để xác định điểm yếu.");
        if (weaknessesB.Count == 0) weaknessesB.Add("Chưa đủ dữ liệu catalog để xác định điểm yếu.");

        var summary = $"{a.Title}: {Rating(a.Rating)}; {b.Title}: {Rating(b.Rating)}. So sánh dựa trên dữ liệu catalog hiện có.";
        var verdict = "Hãy chọn theo thể loại và loại tác phẩm bạn muốn xem; catalog chưa đủ dữ liệu để kết luận tác phẩm nào tốt hơn về nội dung.";
        var insights = new[]
        {
            $"Điểm catalog là tín hiệu định lượng hiện có; {a.Title}: {Rating(a.Rating)}, {b.Title}: {Rating(b.Rating)}.",
            a.Genres.Count > 0 && b.Genres.Count > 0
                ? $"Thể loại: {a.Title} ({Genres(a)}); {b.Title} ({Genres(b)})."
                : "Thiếu dữ liệu thể loại để phân tích khác biệt về gu xem."
        };
        return new(summary, criteria, strengthsA, weaknessesA, strengthsB, weaknessesB, verdict, insights);
    }

    private static string? ReadText(JsonElement root, string name, int maxLength)
        => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString()?.Length <= maxLength
            ? value.GetString()?.Trim() : null;

    private static List<AiCompareCriterion>? ReadCriteria(JsonElement root)
    {
        if (!root.TryGetProperty("criteria", out var value) || value.ValueKind != JsonValueKind.Array || value.GetArrayLength() is < 1 or > 8) return null;
        var result = new List<AiCompareCriterion>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) return null;
            var name = ReadText(item, "name", 100);
            var a = ReadText(item, "valueA", 300);
            var b = ReadText(item, "valueB", 300);
            if (name is null || a is null || b is null) return null;
            result.Add(new(name, a, b));
        }
        return result;
    }

    private static List<string>? ReadTextArray(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array || value.GetArrayLength() is < 1 or > 4) return null;
        var result = new List<string>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(item.GetString()) || item.GetString()!.Length > 300) return null;
            result.Add(item.GetString()!.Trim());
        }
        return result;
    }
}
