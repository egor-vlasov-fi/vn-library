using VNLibrary.Core.Vndb;
using Xunit;

namespace VNLibrary.Tests;

/// <summary>v1.67 the VNDB search suggested for a local executable (install folder first) and work ids / links in the search box.</summary>
public class V167Tests
{
    [Theory]
    [InlineData(@"D:\VN\Tsui no Sora\bin\game.exe", "Tsui no Sora")]
    [InlineData(@"D:\VN\Tsui no Sora\game.exe", "Tsui no Sora")]
    [InlineData(@"D:\Games\Sakura no Uta\x64\Release\SakuraNoUta.exe", "Sakura no Uta")]
    [InlineData(@"E:\Visual Novels\Muv-Luv Alternative\Win64\Binaries\game.exe", "Muv-Luv Alternative")]
    [InlineData(@"C:\Program Files (x86)\Subahibi [English] (v1.02)\Subahibi.exe", "Subahibi")]
    [InlineData(@"D:\VN\Tsui_no_Sora\game\BGI.exe", "Tsui no Sora")]
    [InlineData(@"D:\VN\Hoshimemo v1.1\data\game.exe", "Hoshimemo")]
    public void Folder_names_the_game(string exe, string expected) => Assert.Equal(expected, LocalTitleGuess.FolderQuery(exe));

    [Theory]
    [InlineData(@"D:\Games\game.exe")]
    [InlineData(@"D:\game.exe")]
    [InlineData(@"C:\Program Files\bin\x64\game.exe")]
    [InlineData(@"D:\Games\bin\game.exe")]
    [InlineData(@"D:\VN\2004\game.exe")]
    [InlineData("")]
    public void Generic_roots_and_technical_folders_are_never_a_title(string exe) => Assert.Null(LocalTitleGuess.FolderQuery(exe));

    [Fact]
    public void Guess_prefers_the_folder_then_a_non_engine_product_then_a_non_generic_exe()
    {
        Assert.Equal("Tsui no Sora", LocalTitleGuess.Guess(@"D:\VN\Tsui no Sora\bin\game.exe", "SiglusEngine"));
        Assert.Equal("Katawa Shoujo", LocalTitleGuess.Guess(@"D:\Games\game.exe", "Katawa Shoujo"));
        Assert.Null(LocalTitleGuess.Guess(@"D:\Games\game.exe", "Ren'Py"));
        Assert.Equal("Narcissu", LocalTitleGuess.Guess(@"D:\Games\Narcissu.exe", ""));
        Assert.Null(LocalTitleGuess.Guess(@"D:\Games\bin\SiglusEngine.exe"));
    }

    [Theory]
    [InlineData("v88", "v88")]
    [InlineData("V88", "v88")]
    [InlineData(" https://vndb.org/v88 ", "v88")]
    [InlineData("https://vndb.org/v88/chars#main", "v88")]
    [InlineData("vndb.org/v17", "v17")]
    [InlineData("http://www.vndb.org/v2002", "v2002")]
    public void Work_ids_and_links_parse(string input, string id) => Assert.Equal(id, VndbLink.ParseWorkId(input));

    [Theory]
    [InlineData("Tsui no Sora")]
    [InlineData("https://vndb.org/r88")]
    [InlineData("https://example.org/v88")]
    [InlineData("v88 Tsui")]
    public void Titles_are_not_ids(string input) => Assert.Null(VndbLink.ParseWorkId(input));
}
