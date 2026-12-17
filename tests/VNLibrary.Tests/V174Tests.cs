using System.Text.Json;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;
using VNLibrary.Core.Vndb;
using Xunit;

namespace VNLibrary.Tests;

/// <summary>v1.74 synopsis source credits, Want to read card metadata.</summary>
public class V174Tests
{
    private const string Steins = "Steins;Gate follows a rag-tag band of tech-savvy young students... from a dystopian future.\n\n[From Steam]";

    [Fact]
    public void Credit_is_split_from_the_story_text()
    {
        var (body, credit) = SynopsisCredit.Split(Steins);
        Assert.EndsWith("dystopian future.", body);
        Assert.Equal("[From Steam]", credit);
    }

    [Theory]
    [InlineData("Text.\n\n[Translated from the official website.]", "[Translated from the official website.]")]
    [InlineData("Text.\n \n[Edited from Hau~ Omochikaeri!]", "[Edited from Hau~ Omochikaeri!]")]
    [InlineData("Text.\n\n[From Official website]", "[From Official website]")]
    [InlineData("Text.\n[Edited from Neechin and Random Curiosity]", "[Edited from Neechin and Random Curiosity]")]
    public void Known_credit_lines_are_recognised(string text, string credit) => Assert.Equal(credit, SynopsisCredit.Split(text).Credit);

    [Theory]
    [InlineData("for better or worse...")]                                        // a genuine ellipsis stays
    [InlineData("Part one.\n\n[Spoiler] the second half is different.")]          // brackets inside story text
    [InlineData("[From Steam]")]                                                   // a credit alone is the whole text
    [InlineData("The description of The Shell Part III: Paradiso].")]
    public void Story_text_without_a_trailing_credit_is_unchanged(string text)
    {
        var (body, credit) = SynopsisCredit.Split(text);
        Assert.Null(credit);
        Assert.Equal(text.Trim(), body);
    }

    [Fact]
    public void Card_meta_uses_the_panel_length_category_when_there_are_no_minutes()
    {
        Assert.Equal(WantFacts.Length(null, 4), WantFacts.CardMeta(false, false, null, 4));
        Assert.Equal("Steam · ~55 h", WantFacts.CardMeta(false, true, 3300, 4));
        Assert.Equal("In library · Steam · ~55 h", WantFacts.CardMeta(true, true, 3300, null));
        Assert.Equal("", WantFacts.CardMeta(false, false, null, null));
    }

    [Fact]
    public void Card_metadata_is_off_by_default_and_round_trips()
    {
        Assert.False(JsonSerializer.Deserialize<AppSettings>("{\"tiltEnabled\":true}", JsonFile.Options)!.TvWantCardMeta);
        var json = JsonSerializer.Serialize(new AppSettings { TvWantCardMeta = true }, JsonFile.Options);
        Assert.Contains("\"tvWantCardMeta\": true", json);
        Assert.True(JsonSerializer.Deserialize<AppSettings>(json, JsonFile.Options)!.TvWantCardMeta);
    }
}
