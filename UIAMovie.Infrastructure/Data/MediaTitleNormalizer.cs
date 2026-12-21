using System.Globalization;
using System.Text;

namespace UIAMovie.Infrastructure.Data;

public static class MediaTitleNormalizer
{
    public static string Normalize(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;

        var decomposed = value.Trim().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        var previousWasSpace = true;

        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
                continue;

            var normalized = character switch
            {
                'đ' or 'Đ' => 'd',
                _ when char.IsWhiteSpace(character) => ' ',
                _ => char.ToLowerInvariant(character)
            };

            if (normalized == ' ')
            {
                if (previousWasSpace) continue;
                previousWasSpace = true;
            }
            else
            {
                previousWasSpace = false;
            }

            builder.Append(normalized);
        }

        return builder.ToString().Trim().Normalize(NormalizationForm.FormC);
    }
}
