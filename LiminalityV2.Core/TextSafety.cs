namespace LiminalityV2.Core;

public static class TextSafety
{
    // Characters that flip the reading direction and can be used to disguise text
    public static bool IsDirectionControl(char c) => c is '\u200E' or '\u200F' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069');
}