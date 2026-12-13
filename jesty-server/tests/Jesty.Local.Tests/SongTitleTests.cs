using Jesty.Music.Api.Services;

namespace Jesty.Local.Tests;

public sealed class SongTitleTests
{
    [Theory]
    [InlineData("Metro Boomin - \"No Complaints\"", "Metro Boomin", "No Complaints")]
    [InlineData("Metro Boomin & Future - Superhero (Official Music Video)", "Metro Boomin", "Superhero")]
    [InlineData("Lil Baby - Freestyle (Official Video)", "Lil Baby Official", "Freestyle")]
    [InlineData("Drake – Hotline Bling [HD]", "Drake", "Hotline Bling")]
    [InlineData("Artist | Song (Audio)", "Artist", "Song")]
    [InlineData("Song (Prod. by Metro Boomin)", "Artist", "Song")]
    [InlineData("Song (Lyrics)", "Artist", "Song")]
    public void CleanTitleRemovesTheArtistAndUploadMarkers(string title, string artist, string expected)
    {
        Assert.Equal(expected, SongTitle.CleanTitle(title, artist));
    }

    [Theory]
    [InlineData("Superhero (Heroes & Villains)", "Metro Boomin")]
    // "Queen of the Night" only starts with the artist's name, it is not a prefix.
    [InlineData("Queen of the Night - Radio Edit", "Queen")]
    [InlineData("Solomon - Orasul Incriminarii", null)]
    public void CleanTitleKeepsTitlesThatAreNotPrefixedByTheArtist(string title, string? artist)
    {
        Assert.Equal(title, SongTitle.CleanTitle(title, artist));
    }

    [Theory]
    [InlineData("Lil Baby Official", "Lil Baby")]
    [InlineData("Metro Boomin - Topic", "Metro Boomin")]
    [InlineData("NirvanaVEVO", "Nirvana")]
    [InlineData("Lil Baby Official Music", "Lil Baby")]
    [InlineData("Lil Baby", "Lil Baby")]
    public void CleanArtistDropsChannelSuffixes(string artist, string expected)
    {
        Assert.Equal(expected, SongTitle.CleanArtist(artist));
    }

    [Fact]
    public void CleaningIsIdempotent()
    {
        var title = SongTitle.CleanTitle("Metro Boomin & Future - \"Superhero\" (Official Video)", "Metro Boomin Official");
        var artist = SongTitle.CleanArtist("Metro Boomin Official");

        Assert.Equal(title, SongTitle.CleanTitle(title, artist));
        Assert.Equal(artist, SongTitle.CleanArtist(artist));
    }

    [Theory]
    [InlineData("Chief Keef - Love Sosa", "Chief Keef", "Love Sosa")]
    [InlineData("AC/DC – Back in Black", "AC/DC", "Back in Black")]
    public void SplitArtistPrefixSeparatesTheUploadPrefix(
        string title,
        string expectedArtist,
        string expectedRest)
    {
        var (artist, rest) = SongTitle.SplitArtistPrefix(title);

        Assert.Equal(expectedArtist, artist);
        Assert.Equal(expectedRest, rest);
    }

    [Fact]
    public void SplitArtistPrefixKeepsTitlesWithoutASeparator()
    {
        var (artist, rest) = SongTitle.SplitArtistPrefix("Love Sosa");

        Assert.Null(artist);
        Assert.Equal("Love Sosa", rest);
    }
}
