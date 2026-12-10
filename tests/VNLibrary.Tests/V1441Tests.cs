using VNLibrary.Core.Models;

namespace VNLibrary.Tests;

/// <summary>v1.44.1: My Profile's Google Images query and the collection tiles' subject crop.</summary>
public class V1441Tests
{
    [Theory]
    [InlineData("Subarashiki Hibi ~Furenzoku Sonzai~", "Subarashiki Hibi wallpaper")]
    [InlineData("Sakura no Uta -To Dance Over the Cherry Blossoms- Demo", "Sakura no Uta wallpaper")]
    [InlineData("Tsui no Sora Remake", "Tsui no Sora Remake wallpaper")]
    [InlineData("Steins;Gate 0", "Steins;Gate 0 wallpaper")]
    [InlineData("Fate/stay night: Realta Nua", "Fate/stay night wallpaper")]
    [InlineData("CLANNAD Trial", "CLANNAD wallpaper")]
    [InlineData("  ", "visual novel wallpaper")]
    [InlineData(null, "visual novel wallpaper")]
    public void Image_search_uses_the_short_title(string? title, string query) => Assert.Equal(query, ImageSearch.Query(title));

    [Fact]
    public void Image_search_url_is_a_google_image_search_with_the_query_encoded()
    {
        var url = ImageSearch.Url("Subarashiki Hibi ~Furenzoku Sonzai~");
        Assert.StartsWith("https://www.google.com/search?tbm=isch&q=", url);
        Assert.EndsWith("Subarashiki%20Hibi%20wallpaper", url);
        Assert.True(Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https");
    }

    [Fact]
    public void Short_names_are_not_cut_to_nothing()
    {
        Assert.Equal("Ever17", ImageSearch.ShortTitle("Ever17 -the out of infinity-"));
        Assert.Equal("AI: The Somnium Files", ImageSearch.ShortTitle("AI: The Somnium Files")); // a colon right after a 2-letter name stays
    }

    [Fact]
    public void Crop_box_keeps_the_frame_proportions_and_follows_the_subject()
    {
        // 16:9 picture in a 1.45 tile: full height, ~82 % of the width, around the subject (0.75), inside the picture
        var r = ArtFramingMath.CropBox(1920, 1080, 290, 200, 0.75, 0.4);
        Assert.Equal(0, r.Y, 6); Assert.Equal(1, r.Height, 6);
        Assert.Equal(290.0 / 200 / (1920.0 / 1080), r.Width, 6);
        Assert.Equal(1 - r.Width, r.X, 6); // clamped at the right edge
        Assert.Equal(290.0 / 200, r.Width * 1920 / (r.Height * 1080), 6); // shown part has the frame's aspect
        var c = ArtFramingMath.CropBox(1920, 1080, 290, 200, 0.5, 0.5);
        Assert.Equal((1 - c.Width) / 2, c.X, 6);
    }

    [Fact]
    public void Crop_box_of_a_cover_keeps_its_upper_part()
    {
        var r = ArtFramingMath.CropBox(600, 850, 290, 200, 0.5, 0.18);
        Assert.Equal(0, r.X, 6); Assert.Equal(1, r.Width, 6);
        Assert.Equal(0, r.Y, 6); // the top (faces), not the middle
        Assert.Equal(290.0 / 200, 600 / (r.Height * 850), 6);
        Assert.Equal(new FrameRect(0, 0, 1, 1), ArtFramingMath.CropBox(0, 0, 290, 200, 0.5, 0.5));
        var nan = ArtFramingMath.CropBox(1920, 1080, 290, 200, double.NaN, double.NaN);
        Assert.Equal((1 - nan.Width) / 2, nan.X, 6);
    }
}
