using Jesty.Music.Api.Services;

namespace Jesty.Local.Tests;

public sealed class GenreFamiliesTests
{
    [Theory]
    [InlineData("Alternative Rock", "alternative")]
    [InlineData("Shoegaze", "alternative")]
    [InlineData("Post-Rock", "alternative")]
    [InlineData("Emo", "alternative")]
    [InlineData("Hip Hop", "hiphop")]
    [InlineData("Trap", "hiphop")]
    [InlineData("K-Pop", "pop")]
    [InlineData("Synthpop", "pop")]
    [InlineData("Ska Punk", "reggae")]
    [InlineData("Drum and Bass", "electronic")]
    public void Groups_known_genres(string genre, string family) =>
        Assert.Equal(family, GenreFamilies.Of(genre));

    [Theory]
    [InlineData("Demo")]
    [InlineData("Therapy")]
    [InlineData("Edmonton")]
    [InlineData("Unknown")]
    public void A_token_inside_a_longer_word_does_not_match(string genre) =>
        Assert.Null(GenreFamilies.Of(genre));
}
