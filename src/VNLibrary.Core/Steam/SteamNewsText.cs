using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace VNLibrary.Core.Steam;

public enum NewsBlockKind { Heading, Paragraph, Bullet, Link, Image, Video, Rule }

/// <summary>One block of a Steam news post as the launcher shows it (text, a link line, a picture, or a video the post embeds).</summary>
public sealed record NewsBlock(NewsBlockKind Kind, string Text, string? Url = null, int Level = 0);

/// <summary>
/// v1.59 a Steam news post (Steam's BBCode, or HTML from an external feed) as plain blocks for the in-app reader: headings,
/// paragraphs, list items, link lines, pictures (https on Steam's image hosts only) and embedded videos (named, watched on Steam).
/// Links keep their text; markup, scripts and styles never reach the screen. No I/O.
/// </summary>
public static class SteamNewsText
{
    public const string ClanImages = "https://clan.akamai.steamstatic.com/images";

    private static readonly Regex BlockTag = new(
        @"\[(?<h>h[1-6])\](?<ht>.*?)\[/\k<h>\]" +
        @"|\[img(?:=[^\]]*)?\](?<img>.*?)\[/img\]|\[img\s+src=""(?<img2>[^""]+)""[^\]]*\](?:\[/img\])?" +
        @"|\[link=(?<lu>[^\]]+)\](?<lt>.*?)\[/link\]" +
        @"|\[previewyoutube=(?<yt>[A-Za-z0-9_-]{6,20})[^\]]*\](?:\[/previewyoutube\])?" +
        @"|\[video[^\]]*\](?<vid>.*?)\[/video\]" +
        @"|(?<hr>\[hr\]\s*(?:\[/hr\])?)|(?<li>\[\*\])|\[/?(?:list|olist|p|quote|table|tr|td|th|code)[^\]]*\]|(?<nl>\n)",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex Inline = new(@"\[url=[""']?([^\]""']*)[""']?\](.*?)\[/url\]|\[/?(?:b|i|u|s|strike|spoiler|noparse|emoticon|url|color|size|font)[^\]]*\]",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex Html = new(@"<\s*(script|style)[^>]*>.*?<\s*/\s*\1\s*>|<br\s*/?>|<\s*/?\s*p[^>]*>|<\s*/?\s*(?:div|li|h[1-6])[^>]*>|<img[^>]*src=[""']([^""']+)[""'][^>]*>|<[^>]+>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    public static List<NewsBlock> Blocks(string? contents, int maxBlocks = 400)
    {
        var list = new List<NewsBlock>();
        if (string.IsNullOrWhiteSpace(contents)) return list;
        var s = contents.Replace("\r\n", "\n").Replace("{STEAM_CLAN_IMAGE}", ClanImages);
        if (Regex.IsMatch(s, @"<\s*(p|br|div|img|a)\b", RegexOptions.IgnoreCase)) s = FromHtml(s);
        // v1.62 Steam's [dynamiclink href="…"] (an embedded store widget, often with no closing tag) is a link line of its own: a Steam
        // store address becomes the reader's title card, anything else a plain link line (1.61.3 printed the raw tag)
        s = Regex.Replace(s, @"\[dynamiclink\s+href=[""']?([^\]""'\s]+)[""']?\s*\](?:\s*\[/dynamiclink\])?", "\n[link=$1]$1[/link]\n", RegexOptions.IgnoreCase);
        // a line that is only a link (a bare address, or one [url]) is a link line of its own
        s = Regex.Replace(s, @"(?m)^[ \t]*(https?://[^\s\[\]<>""]+)[ \t]*$", "\n[link=$1]$1[/link]\n");
        s = Regex.Replace(s, @"(?m)^[ \t]*\[url=[""']?([^\]""'\s]+)[""']?\]([^\[\n]*)\[/url\][ \t]*$", "\n[link=$1]$2[/link]\n", RegexOptions.IgnoreCase);
        // v1.60 a link to a Steam store page is always a block of its own (the reader shows it as a title card), also inside a paragraph
        s = Regex.Replace(s, @"\[url=[""']?(https?://(?:store\.steampowered\.com|steamcommunity\.com)/app/\d+[^\]""'\s]*)[""']?\](.*?)\[/url\]", "\n[link=$1]$2[/link]\n", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        var para = new StringBuilder();
        bool bullet = false;
        void Flush()
        {
            var t = Clean(para.ToString());
            if (t.Length > 0) list.Add(new NewsBlock(bullet ? NewsBlockKind.Bullet : NewsBlockKind.Paragraph, t));
            para.Clear(); bullet = false;
        }
        int at = 0;
        foreach (Match m in BlockTag.Matches(s))
        {
            para.Append(s, at, m.Index - at);
            at = m.Index + m.Length;
            if (m.Groups["h"].Success) { Flush(); var h = Clean(m.Groups["ht"].Value); if (h.Length > 0) list.Add(new NewsBlock(NewsBlockKind.Heading, h, Level: m.Groups["h"].Value[1] - '0')); }
            else if (m.Groups["img"].Success || m.Groups["img2"].Success) { Flush(); var u = (m.Groups["img"].Success ? m.Groups["img"].Value : m.Groups["img2"].Value).Trim(); if (ImageHosts.Allowed(u)) list.Add(new NewsBlock(NewsBlockKind.Image, "", u)); }
            else if (m.Groups["lu"].Success)
            {
                Flush();
                var u = m.Groups["lu"].Value.Trim();
                if (Uri.TryCreate(u, UriKind.Absolute, out var lu) && lu.Scheme is "https" or "http")
                {
                    var text = Clean(m.Groups["lt"].Value);
                    list.Add(new NewsBlock(NewsBlockKind.Link, text.Length == 0 || text == u ? ShortUrl(lu) : text, lu.AbsoluteUri));
                }
            }
            else if (m.Groups["yt"].Success) { Flush(); list.Add(new NewsBlock(NewsBlockKind.Video, "A YouTube video is part of this post", $"https://www.youtube.com/watch?v={m.Groups["yt"].Value}")); }
            else if (m.Groups["vid"].Success) { Flush(); list.Add(new NewsBlock(NewsBlockKind.Video, "A video is part of this post")); }
            else if (m.Groups["hr"].Success) { Flush(); list.Add(new NewsBlock(NewsBlockKind.Rule, "")); }
            else if (m.Groups["li"].Success) { Flush(); bullet = true; }
            else if (m.Groups["nl"].Success)
            {
                // a single line break inside a paragraph is a space; a blank line (or a break in a list item) ends it
                if (bullet || (at < s.Length && s[at] == '\n')) Flush();
                else para.Append(' ');
            }
            else Flush(); // [list], [p], [/p], [quote]… end the paragraph
            if (list.Count >= maxBlocks) break;
        }
        if (at < s.Length && list.Count < maxBlocks) para.Append(s, at, s.Length - at);
        Flush();
        // the same picture twice in a row (Steam posts often repeat a banner) once
        return list.Where((b, i) => !(b.Kind == NewsBlockKind.Image && i > 0 && list[i - 1].Kind == NewsBlockKind.Image && list[i - 1].Url == b.Url)).Take(maxBlocks).ToList();
    }

    /// <summary>"store.steampowered.com/app/4264270" for a link line without its own words.</summary>
    public static string ShortUrl(Uri u)
    {
        var t = u.Host + u.AbsolutePath.TrimEnd('/');
        return t.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? t[4..] : t;
    }

    /// <summary>Inline markup → text: a link keeps its words (a bare link stays as its address), entities decoded, spaces tidied.</summary>
    private static string Clean(string t)
    {
        t = Inline.Replace(t, m => m.Groups[2].Success ? (m.Groups[2].Value.Trim().Length > 0 ? m.Groups[2].Value : m.Groups[1].Value) : "");
        t = Regex.Replace(t, @"\[[a-z/][^\]\n]{0,40}\]", "", RegexOptions.IgnoreCase); // any other short tag
        t = WebUtility.HtmlDecode(t);
        t = Regex.Replace(t, @"\s+", " ");
        return t.Trim();
    }

    private static string FromHtml(string s) => Html.Replace(s, m =>
    {
        var v = m.Value;
        if (m.Groups[1].Success) return "";
        if (m.Groups[2].Success) return $"\n[img]{WebUtility.HtmlDecode(m.Groups[2].Value)}[/img]\n";
        if (Regex.Match(v, @"^<\s*(/?)\s*h([1-6])", RegexOptions.IgnoreCase) is { Success: true } hm) return hm.Groups[1].Value == "/" ? $"[/h{hm.Groups[2].Value}]\n" : $"\n[h{hm.Groups[2].Value}]";
        if (Regex.IsMatch(v, @"^<\s*li\b", RegexOptions.IgnoreCase)) return "\n[*]";
        if (Regex.IsMatch(v, @"^<\s*/?\s*(br|p|div|li)\b", RegexOptions.IgnoreCase)) return "\n\n";
        return "";
    });

    /// <summary>The first picture of a post (its thumbnail in the news list), or null.</summary>
    public static string? FirstImage(string? contents) => Blocks(contents, 60).FirstOrDefault(b => b.Kind == NewsBlockKind.Image)?.Url;

    /// <summary>A short plain-text preview of a post (the news list's second line), or "" when it is only pictures and links.</summary>
    public static string Preview(string? contents, int chars = 140)
    {
        var text = string.Join(" ", Blocks(contents, 40).Where(b => b.Kind is NewsBlockKind.Paragraph or NewsBlockKind.Bullet or NewsBlockKind.Heading).Select(b => b.Text));
        return text.Length <= chars ? text : text[..(chars - 1)].TrimEnd() + "…";
    }
}
