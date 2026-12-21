using System.Text.Json;
using UIAMovie.Application.AI.Models;

namespace UIAMovie.Application.AI.Structured;

public sealed record AiSelectedItem(Guid Id, string MediaType);

public sealed record AiStructuredSelection(string Message, IReadOnlyList<AiSelectedItem> SelectedItems)
{
    public const int MaxMessageLength = 2000;
    public const int MaxSelectedItems = 20;

    public static AiStructuredSelection? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            var allowedRootProperties = new HashSet<string>(StringComparer.Ordinal) { "message", "selectedItems" };
            if (root.EnumerateObject().Any(p => !allowedRootProperties.Contains(p.Name))) return null;
            if (!root.TryGetProperty("message", out var messageElement) || messageElement.ValueKind != JsonValueKind.String) return null;
            var message = messageElement.GetString();
            if (string.IsNullOrWhiteSpace(message) || message.Trim().Length > MaxMessageLength) return null;
            if (!root.TryGetProperty("selectedItems", out var selected) || selected.ValueKind != JsonValueKind.Array) return null;
            if (selected.GetArrayLength() > MaxSelectedItems) return null;
            var items = new List<AiSelectedItem>();
            foreach (var item in selected.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) return null;
                var allowedItemProperties = new HashSet<string>(StringComparer.Ordinal) { "id", "mediaType" };
                if (item.EnumerateObject().Any(p => !allowedItemProperties.Contains(p.Name))) return null;
                if (!item.TryGetProperty("id", out var idElement) || idElement.ValueKind != JsonValueKind.String ||
                    !Guid.TryParse(idElement.GetString(), out var id)) return null;
                if (!item.TryGetProperty("mediaType", out var typeElement) || typeElement.ValueKind != JsonValueKind.String) return null;
                var mediaType = typeElement.GetString();
                if (mediaType is not ("movie" or "tv")) return null;
                items.Add(new AiSelectedItem(id, mediaType));
            }
            return new AiStructuredSelection(message.Trim(), items.Distinct().ToList());
        }
        catch (JsonException) { return null; }
    }

    public IReadOnlyList<AiCatalogItem> ValidateAgainst(IReadOnlyList<AiCatalogItem> candidates)
    {
        var allowed = candidates
            .GroupBy(x => (x.Id, x.Kind))
            .ToDictionary(x => x.Key, x => x.First());
        return SelectedItems
            .Where(x => allowed.ContainsKey((x.Id, x.MediaType)))
            .Select(x => allowed[(x.Id, x.MediaType)])
            .DistinctBy(x => (x.Id, x.Kind))
            .ToList();
    }

    public string GetReplyForValidatedItems(IReadOnlyList<AiCatalogItem> candidates, string fallback)
        => ValidateAgainst(candidates).Count > 0 && !string.IsNullOrWhiteSpace(Message)
            ? Message
            : fallback;
}
