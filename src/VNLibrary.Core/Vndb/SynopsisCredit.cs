using System.Text.RegularExpressions;

namespace VNLibrary.Core.Vndb;

/// <summary>
/// v1.74 a synopsis' trailing source credit ("[From Steam]", "[Translated from the official website]", "[Edited from Getchu]"): VNDB keeps it as
/// the description's last line. It is attribution, not part of the story text, so a preview that shows the whole story text is complete even
/// when the credit doesn't fit (1.31–1.73 measured the credit too: STEINS;GATE's preview ended "future…" and offered Read more for the credit).
/// </summary>
public static partial class SynopsisCredit
{
    /// <summary>The story text and the credit line (null when the text has none). The body is trimmed; the credit keeps its brackets.</summary>
    public static (string Body, string? Credit) Split(string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) return ("", null);
        int nl = t.LastIndexOf('\n');
        string last = (nl < 0 ? t : t[(nl + 1)..]).Trim();
        if (nl < 0 || !CreditLine().IsMatch(last)) return (t, null);
        return (t[..nl].TrimEnd(), last);
    }

    // a whole bracketed line that starts with a source word: From / Translated / Edited / Taken / Adapted / Source / Based / Partly / Description
    [GeneratedRegex(@"^\[\s*(?:partly\s+|partially\s+|machine\s+)?(?:from|translated|edited|taken|adapted|source|based|description|summary|text)\b[^\[\]\n]{0,160}\]$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreditLine();
}
