using Microsoft.Extensions.Logging;
using Moq;
using octo_fiesta.Models.Domain;
using octo_fiesta.Models.Search;
using octo_fiesta.Services;
using octo_fiesta.Services.Local;
using octo_fiesta.Services.Subsonic;

namespace octo_fiesta.Tests;

/// <summary>
/// The fork's search dedupe on a later search page: a song or artist whose library copy an earlier page
/// listed stays hidden.
/// </summary>
public class SearchPagingForkTests
{
    [Fact]
    public void DropExternalDuplicates_UsesTheEarlierPagesLibraryResults()
    {
        var mapper = new SubsonicModelMapper(new SubsonicResponseBuilder(), Mock.Of<ILogger<SubsonicModelMapper>>());
        var external = new SearchResult
        {
            Songs =
            [
                new Song { Title = "Mi Mujer", Artist = "Nicolas Jaar", ExternalProvider = "bridge", ExternalId = "a" },
                new Song { Title = "Colomb", Artist = "Nicolas Jaar", ExternalProvider = "bridge", ExternalId = "b" },
                new Song { Title = "Renamed", Artist = "Someone", ExternalProvider = "bridge", ExternalId = "c" }
            ],
            Artists = [new Artist { Name = "Nicolas Jaar" }, new Artist { Name = "Darkside" }]
        };
        var earlierSongs = new List<object>
        {
            new Dictionary<string, object> { ["id"] = "local-1", ["title"] = "Mi Mujer", ["artist"] = "Nicolas Jaar" },
            new Dictionary<string, object> { ["id"] = "local-2", ["title"] = "Other title", ["artist"] = "Other" }
        };
        var earlierArtists = new List<object> { new Dictionary<string, object> { ["id"] = "ar-1", ["name"] = "Nicolas Jaar" } };
        var mappings = new Dictionary<string, LocalSongMapping>
        {
            ["bridge:c"] = new LocalSongMapping { LocalSubsonicId = "local-2" }
        };

        var kept = mapper.DropExternalDuplicates(external, earlierSongs, earlierArtists, mappings);

        Assert.Equal(new[] { "b" }, kept.Songs.Select(s => s.ExternalId));
        Assert.Equal(new[] { "Darkside" }, kept.Artists.Select(a => a.Name));
    }

    [Fact]
    public async Task Search3_LaterPageAsksTheLibraryForTheEarlierOnes()
    {
        var metadata = new Mock<IMusicMetadataService>();
        metadata.Setup(m => m.SearchPageAsync(It.IsAny<string>(), It.IsAny<SearchPage>(), It.IsAny<SearchPage>(), It.IsAny<SearchPage>()))
            .ReturnsAsync(new SearchResult { Songs = [new Song { Title = "t", Artist = "a", ExternalProvider = "bridge", ExternalId = "x" }] });
        var controller = SubsonicControllerBarcodeSearchTests.CreateController(new Mock<ILocalLibraryService>(), metadata,
            "?query=x&f=json&songCount=20&songOffset=20&albumCount=0&artistCount=0", out var relayed);

        await controller.Search3();

        Assert.Contains(relayed, url => url.Contains("songOffset=0") && url.Contains("songCount=20") && url.Contains("artistCount=0"));
    }
}
