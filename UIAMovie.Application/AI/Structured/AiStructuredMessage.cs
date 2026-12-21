using System.Text.Json;

namespace UIAMovie.Application.AI.Structured;

public static class AiStructuredMessage
{
    public static string? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                root.EnumerateObject().Any(p => p.Name != "message") ||
                !root.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.String)
                return null;

            var value = message.GetString()?.Trim();
            return string.IsNullOrWhiteSpace(value) || value.Length > 2000 ? null : value;
        }
        catch (JsonException) { return null; }
    }
}
