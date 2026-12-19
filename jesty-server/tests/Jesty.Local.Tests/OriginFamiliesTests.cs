using Jesty.Music.Api.Services;

namespace Jesty.Local.Tests;

public sealed class OriginFamiliesTests
{
    [Theory]
    [InlineData("Romanian trap", "romanian")]
    [InlineData("Trap românesc", "romanian")]
    [InlineData("Trap romanesc", "romanian")]
    [InlineData("Manele", "romanian")]
    [InlineData("Latin Pop", "latin")]
    [InlineData("Reggaeton", "latin")]
    [InlineData("Música latina", "latin")]
    public void Recognises_origin_cues(string genre, string origin) =>
        Assert.Equal(origin, OriginFamilies.Of(genre));

    [Theory]
    [InlineData("Pop")]
    [InlineData("Rock")]
    [InlineData("Hip Hop")]
    [InlineData("Music")]
    [InlineData(null)]
    public void Leaves_untagged_genres_alone(string? genre) =>
        Assert.Null(OriginFamilies.Of(genre));

    [Theory]
    [InlineData("RO", "romanian")]
    [InlineData("ro", "romanian")]
    [InlineData("MD", "romanian")]
    [InlineData("ES", "latin")]
    [InlineData("AR", "latin")]
    [InlineData("MX", "latin")]
    [InlineData("BR", "portuguese")]
    [InlineData("PT", "portuguese")]
    [InlineData("US", "english")]
    [InlineData("GB", "english")]
    [InlineData("JM", "jm")]
    public void Groups_countries_by_language_and_scene(string country, string group) =>
        Assert.Equal(group, OriginFamilies.GroupForCountry(country));

    [Theory]
    [InlineData("RO", "Pop", "romanian")]
    [InlineData("US", "Pop", "english")]
    [InlineData(null, "Trap românesc", "romanian")]
    [InlineData("US", "Manele", "romanian")]
    [InlineData("ES", "Reggaeton", "latin")]
    [InlineData(null, "Pop", null)]
    public void Effective_group_prefers_a_genre_cue_then_the_country(
        string? country,
        string? genre,
        string? group) =>
        Assert.Equal(group, OriginFamilies.EffectiveGroup(country, genre));

    [Theory]
    [InlineData("RO", "romanian")]
    [InlineData("MD", "romanian")]
    [InlineData("ES", "latin")]
    [InlineData("Latin", "latin")]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    public void Normalises_origin_filter_values(string? value, string? expected) =>
        Assert.Equal(expected, OriginFamilies.NormalizeFilter(value));
}
