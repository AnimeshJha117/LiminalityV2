using System.Text;

namespace LiminalityV2.App;

public static class NotificationPreview
{
    public const int DefaultMaxLength = 50;

    // One line of plain text that is safe to show in a popup: whitespace collapsed,
    // control and text-direction characters removed, cut at maxLength with "...".
    public static string Of(string text, int maxLength = DefaultMaxLength)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, 1);

        var sb = new StringBuilder();
        var pendingSpace = false;

        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch)) { pendingSpace = sb.Length > 0; continue; }
            if (char.IsControl(ch) || IsDirectionControl(ch)) continue;

            if (pendingSpace) { sb.Append(' '); pendingSpace = false; }
            sb.Append(ch);

            if (sb.Length > maxLength) break; // ignore the rest of a huge message
        }

        if (sb.Length <= maxLength) return sb.ToString();

        var cut = maxLength;
        if (char.IsHighSurrogate(sb[cut - 1])) cut--; // never split an emoji in half
        return sb.ToString(0, cut).TrimEnd() + "...";
    }

    // Characters that flip the reading direction and can be used to disguise text.
    private static bool IsDirectionControl(char c) => c is '\u200E' or '\u200F' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069');
}