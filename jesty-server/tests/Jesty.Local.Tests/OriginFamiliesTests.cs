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
}
