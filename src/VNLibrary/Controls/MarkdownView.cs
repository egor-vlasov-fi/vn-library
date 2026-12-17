using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace VNLibrary.Controls;

/// <summary>
/// v1.61.2 a small Markdown renderer for release notes (What's New): # / ## / ### headings, paragraphs, - * + and 1. lists,
/// **bold**, *italic* / _italic_, `code` and [links](https://…). Everything else is shown as plain text, never as raw markup symbols
/// for the supported forms. Links call <see cref="LinkClicked"/> (the owner opens them; https only).
/// </summary>
public sealed class MarkdownView : StackPanel
{
    public event Action<string>? LinkClicked;
    public double BaseSize { get; set; } = 22;
    public Brush? TextBrush { get; set; }
    public Brush? HeadingBrush { get; set; }
    public Brush? LinkBrush { get; set; }

    private static readonly Regex Inline = new(@"\*\*(?<b>.+?)\*\*|__(?<b2>.+?)__|(?<!\*)\*(?<i>[^*\s][^*]*?)\*(?!\*)|(?<![\w])_(?<i2>[^_\s][^_]*?)_(?![\w])|`(?<c>[^`]+)`|\[(?<lt>[^\]]+)\]\((?<lu>[^)\s]+)\)", RegexOptions.Compiled);

    public void Render(string markdown)
    {
        Children.Clear();
        var lines = (markdown ?? "").Replace("\r\n", "\n").Split('\n');
        var para = new List<string>();
        void Flush()
        {
            if (para.Count == 0) return;
            Children.Add(Block(string.Join(" ", para.Select(p => p.Trim())), BaseSize, FontWeights.Normal, new Thickness(0, 0, 0, BaseSize * 0.7)));
            para.Clear();
        }
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();
            if (line.Trim().Length == 0) { Flush(); continue; }
            var h = Regex.Match(line, @"^(#{1,6})\s+(.*)$");
            if (h.Success)
            {
                Flush();
                int level = h.Groups[1].Value.Length;
                double size = level == 1 ? BaseSize * 1.55 : level == 2 ? BaseSize * 1.25 : BaseSize * 1.08;
                var tb = Block(h.Groups[2].Value.Trim(), size, FontWeights.SemiBold, new Thickness(0, Children.Count == 0 ? 0 : BaseSize * 0.5, 0, BaseSize * 0.35));
                tb.Foreground = HeadingBrush ?? tb.Foreground;
                System.Windows.Automation.AutomationProperties.SetHeadingLevel(tb, level switch { 1 => System.Windows.Automation.AutomationHeadingLevel.Level1, 2 => System.Windows.Automation.AutomationHeadingLevel.Level2, _ => System.Windows.Automation.AutomationHeadingLevel.Level3 });
                Children.Add(tb);
                continue;
            }
            var li = Regex.Match(line, @"^(\s*)([-*+]|\d+[.)])\s+(.*)$");
            if (li.Success)
            {
                Flush();
                int indent = li.Groups[1].Value.Replace("\t", "  ").Length / 2;
                bool ordered = char.IsDigit(li.Groups[2].Value[0]);
                var row = new Grid { Margin = new Thickness(BaseSize * 0.4 + indent * BaseSize * 1.2, 0, 0, BaseSize * 0.3) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(BaseSize * (ordered ? 1.6 : 1.1)) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var bullet = new TextBlock { Text = ordered ? li.Groups[2].Value : "•", FontSize = BaseSize, Foreground = TextBrush };
                var body = Block(li.Groups[3].Value, BaseSize, FontWeights.Normal, new Thickness(0));
                Grid.SetColumn(body, 1);
                row.Children.Add(bullet); row.Children.Add(body);
                Children.Add(row);
                continue;
            }
            para.Add(line);
        }
        Flush();
        if (Children.Count > 0 && Children[^1] is FrameworkElement last) last.Margin = new Thickness(last.Margin.Left, last.Margin.Top, last.Margin.Right, 0);
    }

    private TextBlock Block(string text, double size, FontWeight weight, Thickness margin)
    {
        var tb = new TextBlock { FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.Wrap, Margin = margin, LineHeight = Math.Round(size * 1.38), LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
        if (TextBrush is not null) tb.Foreground = TextBrush;
        AddInlines(tb.Inlines, text);
        return tb;
    }

    private void AddInlines(InlineCollection into, string text)
    {
        int at = 0;
        foreach (Match m in Inline.Matches(text))
        {
            if (m.Index > at) into.Add(new Run(text[at..m.Index]));
            if (m.Groups["b"].Success || m.Groups["b2"].Success) { var b = new Bold(); AddInlines(b.Inlines, m.Groups["b"].Success ? m.Groups["b"].Value : m.Groups["b2"].Value); into.Add(b); }
            else if (m.Groups["i"].Success || m.Groups["i2"].Success) { var i = new Italic(); AddInlines(i.Inlines, m.Groups["i"].Success ? m.Groups["i"].Value : m.Groups["i2"].Value); into.Add(i); }
            else if (m.Groups["c"].Success) into.Add(new Run(m.Groups["c"].Value) { FontFamily = new FontFamily("Consolas") });
            else
            {
                string url = m.Groups["lu"].Value;
                if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https")
                {
                    var link = new Hyperlink(new Run(m.Groups["lt"].Value)) { Foreground = LinkBrush ?? TextBrush, Focusable = false };
                    link.Click += (_, _) => LinkClicked?.Invoke(u.AbsoluteUri);
                    into.Add(link);
                }
                else into.Add(new Run(m.Groups["lt"].Value));
            }
            at = m.Index + m.Length;
        }
        if (at < text.Length) into.Add(new Run(text[at..]));
    }
}
