using Jesty.Music.Api.Services;

namespace Jesty.Local.Tests;

public sealed class GenreTagsTests
{
    [Theory]
    [InlineData("Music")]
    [InlineData(" music ")]
    [InlineData("Unknown")]
    [InlineData("Unknown Genre")]
    [InlineData("Other")]
    [InlineData("misc")]
    [InlineData("n/a")]
    public void PlaceholderGenresCarryNoInformation(string genre)
    {
        Assert.True(GenreTags.IsPlaceholder(genre));
        Assert.Null(GenreTags.Pick([genre]));
    }

    [Fact]
    public void PickSkipsPlaceholdersAndKeepsTheFirstRealGenre()
    {
        Assert.Equal("Rock", GenreTags.Pick(["Music", "Rock", "Pop"]));
        Assert.Equal("Trap românesc", GenreTags.Pick(["Trap românesc"]));
        Assert.Null(GenreTags.Pick(null));
        Assert.Null(GenreTags.Pick([]));
        Assert.Null(GenreTags.Pick(["", "  "]));
    }

    [Theory]
    [InlineData("Rock", false)]
    [InlineData("Romanian trap", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void RealAndMissingGenresAreNotPlaceholders(string? genre, bool expected)
    {
        Assert.Equal(expected, GenreTags.IsPlaceholder(genre));
    }
}
