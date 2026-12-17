using VNLibrary.Core.Vndb;
using Xunit;

namespace VNLibrary.Tests;

/// <summary>v1.72 Want to read (TV): the panel's compact labels and the cover meta line show real values only.</summary>
public class V172Tests
{
    [Theory]
    [InlineData(900, null, "~15 h")]
    [InlineData(3273, 3, "~55 h")]
    [InlineData(90, null, "~2 h")]
    [InlineData(42, null, "~40 min")]
    [InlineData(null, 4, "Long")]
    [InlineData(0, 2, "Short")]
    public void Length_is_compact(int? minutes, int? category, string expected) => Assert.Equal(expected, WantFacts.Length(minutes, category));

    [Fact]
    public void No_length_data_gives_nothing() => Assert.Null(WantFacts.Length(null, null));

    [Fact]
    public void Languages_put_english_and_russian_first_and_count_the_rest()
    {
        Assert.Equal("EN · RU · AR +9", WantFacts.Languages(["ar", "de", "en", "es", "it", "ja", "ko", "pl", "ru", "th", "vi", "zh-Hans"]));
        Assert.Equal("JA", WantFacts.Languages(["ja"]));
        Assert.Null(WantFacts.Languages([]));
    }

    [Fact]
    public void Platforms_are_short_and_distinct()
    {
        Assert.Equal("Win · Android · iOS", WantFacts.Platforms(["win", "and", "ios", "win"]));
        Assert.Equal("Win · Mac · Linux +1", WantFacts.Platforms(["win", "mac", "lin", "swi"]));
        Assert.Null(WantFacts.Platforms(null));
    }

    [Fact]
    public void Released_uses_the_known_precision_only()
    {
        Assert.Equal("28 Jun 2013", WantFacts.Released("2013-06-28"));
        Assert.Equal("2013", WantFacts.Released("2013"));
        Assert.Null(WantFacts.Released("tba"));
    }

    [Fact]
    public void Card_meta_never_says_saved()
    {
        Assert.Equal("Steam · ~15 h", WantFacts.CardMeta(false, true, 900));
        Assert.Equal("~12 h", WantFacts.CardMeta(false, false, 720));
        Assert.Equal("", WantFacts.CardMeta(false, false, null));
        Assert.Equal("In library · Steam", WantFacts.CardMeta(true, true, null));
        Assert.DoesNotContain("Saved", WantFacts.CardMeta(false, false, 600));
    }

    [Fact]
    public void Count_is_the_real_number()
    {
        Assert.Equal("28 titles", WantFacts.Count(28, 28, false));
        Assert.Equal("1 title", WantFacts.Count(1, 1, false));
        Assert.Equal("5 of 28 titles", WantFacts.Count(5, 28, true));
    }
}
