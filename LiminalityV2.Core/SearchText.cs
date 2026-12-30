using System.Globalization;
using System.Text;

namespace LiminalityV2.Core;

public enum MessageKind
{
    Text = 0,
    File = 1
}

public static class SearchText
{
    // Shared normalization for both indexed text and search queries:
    // FormD + remove diacritics, collapse/trim whitespace (before stripping
    // control chars so \n and \t become spaces), strip control/direction chars,
    // then lowercase with ToLowerInvariant().
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";

        var decomposed = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        var pendingSpace = false;

        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
                continue;

            if (char.IsWhiteSpace(ch))
            {
                pendingSpace = sb.Length > 0;
                continue;
            }

            if (char.IsControl(ch) || TextSafety.IsDirectionControl(ch))
                continue;

            if (pendingSpace)
            {
                sb.Append(' ');
                pendingSpace = false;
            }

            sb.Append(ch);
        }

        return sb.ToString().ToLowerInvariant();
    }
    
    public const int MinQueryLength = 2;
    public const int MaxQueryLength = 100;
    public const int MaxTerms = 10;

    // Normalizes first so length checks reflect meaningful characters (e.g. " a " is rejected).
    public static string[] SplitTerms(string? query)
    {
        var normalized = Normalize(query);
        if (normalized.Length < MinQueryLength || normalized.Length > MaxQueryLength)
            return Array.Empty<string>();

        return normalized
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal)
            .Take(MaxTerms)
            .ToArray();
    }

    // Backslash must be escaped first so escaped wildcards aren't double-escaped.
    public static string EscapeLike(string term) =>
        term.Replace("\\", "\\\\")
            .Replace("%", "\\%")
            .Replace("_", "\\_");
}