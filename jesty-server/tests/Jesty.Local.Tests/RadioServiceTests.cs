using Jesty.Music.Api.Services;

namespace Jesty.Local.Tests;

/// <summary>
/// The radio page depends on the directory payload being cleaned before it reaches
/// the client: dead entries and mirror duplicates must not show up as stations.
/// </summary>
public sealed class RadioServiceTests
{
    [Fact]
    public void ParseStationsDropsDeadAndDuplicateStreams()
    {
        const string json = """
        [
          {"stationuuid":"a","name":"Rock FM","url_resolved":"https://example.com/rock","favicon":"https://example.com/rock.png","tags":"rock","country":"Romania","countrycode":"ro","language":"romanian","bitrate":128,"codec":"MP3","hls":false},
          {"stationuuid":"b","name":"Dead","url_resolved":"","country":"Romania"},
          {"stationuuid":"c","name":"Duplicate","url_resolved":"https://example.com/rock","country":"Romania"},
          {"stationuuid":"d","name":"No icon","url_resolved":"http://example.com/jazz","favicon":"","codec":"AAC"}
        ]
        """;

        var stations = RadioService.ParseStations(json, 10);

        Assert.Equal(2, stations.Count);
        Assert.Equal("Rock FM", stations[0].Name);
        Assert.Equal("https://example.com/rock", stations[0].StreamUrl);
        Assert.Equal("RO", stations[0].CountryCode);
        Assert.Equal(128, stations[0].Bitrate);
        Assert.Equal("http://example.com/jazz", stations[1].StreamUrl);
        Assert.Null(stations[1].Favicon);
    }

    [Fact]
    public void ParseStationsRespectsTheLimitAndSurvivesBadJson()
    {
        const string json = """
        [
          {"stationuuid":"a","name":"A","url_resolved":"https://a.example/stream"},
          {"stationuuid":"b","name":"B","url_resolved":"https://b.example/stream"}
        ]
        """;

        Assert.Single(RadioService.ParseStations(json, 1));
        Assert.Empty(RadioService.ParseStations("not json", 10));
    }

    [Fact]
    public void ParseStationsReadsTheNumericHlsFlag()
    {
        const string json = """
        [
          {"stationuuid":"a","name":"Hls","url_resolved":"https://a.example/hls","hls":1},
          {"stationuuid":"b","name":"Plain","url_resolved":"https://b.example/mp3","hls":0}
        ]
        """;

        var stations = RadioService.ParseStations(json, 5);

        Assert.True(stations[0].Hls);
        Assert.False(stations[1].Hls);
    }

    [Fact]
    public void ParseCountriesSortsByStationCount()
    {
        const string json = """
        [
          {"name":"Small","iso_3166_1":"sm","stationcount":2},
          {"name":"Big","iso_3166_1":"bg","stationcount":50},
          {"name":"","iso_3166_1":"xx","stationcount":1}
        ]
        """;

        var countries = RadioService.ParseCountries(json);

        Assert.Equal(2, countries.Count);
        Assert.Equal("BG", countries[0].Code);
        Assert.Equal("Big", countries[0].Name);
        Assert.Equal(50, countries[0].StationCount);
    }
}
