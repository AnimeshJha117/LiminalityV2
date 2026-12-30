using System.Text;
using LiminalityV2.Core;

namespace LiminalityV2.App;

public static class NotificationPreview
{
    public const int DefaultMaxLength = 50;

    // One line of plain text that is safe to show in a popup: whitespace collapsed,
    // control and text-direction characters removed, cut at maxLength with "...".
    public static string Of(string text, int maxLength = DefaultMaxLength)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, 1);
        text = HideSpoilers(text);

        var sb = new StringBuilder();
        var pendingSpace = false;

        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch)) { pendingSpace = sb.Length > 0; continue; }
            if (char.IsControl(ch) || TextSafety.IsDirectionControl(ch)) continue;

            if (pendingSpace) { sb.Append(' '); pendingSpace = false; }
            sb.Append(ch);

            if (sb.Length > maxLength) break; // ignore the rest of a huge message
        }

        if (sb.Length <= maxLength) return sb.ToString();

        var cut = maxLength;
        if (char.IsHighSurrogate(sb[cut - 1])) cut--; // never split an emoji in half
        return sb.ToString(0, cut).TrimEnd() + "...";
    }
    
    // Plain-text snippet centered around the first matching search term.
    // Reuses HideSpoilers + whitespace/control cleanup; never leaks spoiler content.
    public static string Around(string text, string query, int maxLength = 80)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, 1);

        var clean = CleanLine(HideSpoilers(text));
        if (clean.Length <= maxLength) return clean;

        var matchIndex = -1;
        var matchLength = 0;
        foreach (var term in SearchText.SplitTerms(query))
        {
            var idx = clean.IndexOf(term, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                matchIndex = idx;
                matchLength = term.Length;
                break;
            }
        }

        var start = matchIndex >= 0 ? Math.Max(0, matchIndex - Math.Max(0, maxLength - matchLength) / 2) : 0;
        var end = Math.Min(clean.Length, start + maxLength);
        if (end == clean.Length)
            start = Math.Max(0, end - maxLength);

        // Never split a UTF-16 surrogate pair (emoji) at either boundary.
        if (start > 0 && char.IsLowSurrogate(clean[start])) start--;
        if (end < clean.Length && char.IsHighSurrogate(clean[end - 1])) end--;

        var slice = clean[start..end].Trim();
        var prefix = start > 0 ? "..." : "";
        var suffix = end < clean.Length ? "..." : "";
        return prefix + slice + suffix;
    }

    private static string CleanLine(string text)
    {
        var sb = new StringBuilder(Math.Min(text.Length, 256));
        var pendingSpace = false;

        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch)) { pendingSpace = sb.Length > 0; continue; }
            if (char.IsControl(ch) || TextSafety.IsDirectionControl(ch)) continue;

            if (pendingSpace) { sb.Append(' '); pendingSpace = false; }
            sb.Append(ch);
        }

        return sb.ToString();
    }
    
    private static string HideSpoilers(string text)
    {
        var result = new StringBuilder(text.Length);

        for (var i = 0; i < text.Length;)
        {
            // Match the formatter's backslash escape for a literal pipe.
            if (text[i] == '\\' && i + 1 < text.Length && text[i + 1] == '|')
            {
                result.Append('|');
                i += 2;
                continue;
            }

            if (i + 1 < text.Length && text[i] == '|' && text[i + 1] == '|')
            {
                var closeAt = FindSpoilerEnd(text, i + 2);
                if (closeAt >= 0)
                {
                    result.Append("[spoiler]");
                    i = closeAt + 2;
                    continue;
                }
            }

            result.Append(text[i]);
            i++;
        }

        return result.ToString();
    }

    private static int FindSpoilerEnd(string text, int start)
    {
        for (var i = start; i < text.Length - 1; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length && text[i + 1] == '|')
            {
                i++;
                continue;
            }

            if (text[i] == '|' && text[i + 1] == '|')
                return i;
        }

        return -1;
    }
}