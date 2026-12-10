using System.Text.RegularExpressions;

namespace VNLibrary.Tests;

/// <summary>v1.45: the Series action menu shipped without icons because its glyph literals were empty strings.</summary>
public class V145SeriesTests
{
    private static string SourceDir()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "VNLibrary.slnx"))) d = d.Parent;
        Assert.NotNull(d);
        return Path.Combine(d!.FullName, "src", "VNLibrary");
    }

    [Fact]
    public void No_menu_row_or_icon_has_an_empty_glyph()
    {
        var bad = new List<string>();
        foreach (var f in Directory.EnumerateFiles(SourceDir(), "*.cs", SearchOption.TopDirectoryOnly))
        {
            var lines = File.ReadAllLines(f);
            for (int i = 0; i < lines.Length; i++)
            {
                var l = lines[i];
                if (Regex.IsMatch(l, "Glyph = \"\"") || Regex.IsMatch(l, "FindResource\\(\"Icon\"\\), Text = \"\"[^?]"))
                    bad.Add($"{Path.GetFileName(f)}:{i + 1}");
            }
        }
        Assert.Empty(bad);
    }

    [Fact]
    public void Series_menu_uses_the_shared_glyphs()
    {
        var s = File.ReadAllText(Path.Combine(SourceDir(), "MainWindow.Series.cs"));
        foreach (var g in new[] { "MenuGlyphs.Details", "MenuGlyphs.Play", "MenuGlyphs.Save", "MenuGlyphs.Remove", "MenuGlyphs.LinkLocal", "MenuGlyphs.Series" })
            Assert.Contains(g, s);
    }
}
