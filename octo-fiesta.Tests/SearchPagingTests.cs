using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using octo_fiesta.Models.Domain;
using octo_fiesta.Models.Search;
using octo_fiesta.Models.Subsonic;
using octo_fiesta.Services;
using octo_fiesta.Services.Common;
using octo_fiesta.Services.Composite;
using octo_fiesta.Services.Local;

namespace octo_fiesta.Tests;

/// <summary>
/// search3's songOffset, albumOffset and artistOffset reach the provider: one that pages answers the page
/// asked, and one that cannot ends after its first page instead of repeating it.
/// </summary>
public class SearchPagingTests
{
    private static Song Track(string provider, string id) => new() { Title = id, ExternalProvider = provider, ExternalId = id };

    private static SearchResult Found(string provider = "deezer") => new()
    {
        Songs = [Track(provider, "s")],
        Albums = [new Album { Id = $"ext-{provider}-album-1", Title = "a", ExternalProvider = provider, ExternalId = "1" }],
        Artists = [new Artist { Id = $"ext-{provider}-artist-1", Name = "r", ExternalProvider = provider, ExternalId = "1" }]
    };

    [Fact]
    public async Task DefaultPage_AtTheStartIsTheProvidersSearch()
    {
        var provider = new Mock<IMusicMetadataService> { CallBase = true };
        provider.Setup(p => p.SearchAllAsync("q", 20, 10, 5)).ReturnsAsync(Found());

        var page = await provider.Object.SearchPageAsync("q", new SearchPage(20), new SearchPage(10), new SearchPage(5));

        Assert.Equal((1, 1, 1), (page.Songs.Count, page.Albums.Count, page.Artists.Count));
    }

    [Fact]
    public async Task DefaultPage_PastTheStartIsEmpty()
    {
        var provider = new Mock<IMusicMetadataService> { CallBase = true };
        provider.Setup(p => p.SearchAllAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<int>())).ReturnsAsync(() => Found());

        var later = await provider.Object.SearchPageAsync("q", new SearchPage(20, 20), new SearchPage(10, 10), new SearchPage(5, 5));
        var mixed = await provider.Object.SearchPageAsync("q", new SearchPage(20, 20), new SearchPage(10), new SearchPage(0));

        Assert.Empty(later.Songs);
        Assert.Empty(later.Albums);
        Assert.Empty(later.Artists);
        Assert.Empty(mixed.Songs);
        Assert.Single(mixed.Albums);
        // Asked only for the kind still on its first page
        provider.Verify(p => p.SearchAllAsync("q", 0, 10, 0), Times.Once);
        provider.Verify(p => p.SearchAllAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<int>()), Times.Once);
    }

    [Fact]
    public async Task Search3_PassesEachOffsetToTheProvider()
    {
        var metadata = new Mock<IMusicMetadataService>();
        metadata.Setup(m => m.SearchPageAsync(It.IsAny<string>(), It.IsAny<SearchPage>(), It.IsAny<SearchPage>(), It.IsAny<SearchPage>()))
            .ReturnsAsync(new SearchResult());
        var controller = SubsonicControllerBarcodeSearchTests.CreateController(new Mock<ILocalLibraryService>(), metadata,
            "?query=nicolas%20jaar&f=json&songCount=10&songOffset=20&albumCount=5&albumOffset=5&artistCount=0", out var relayed);

        Assert.IsType<JsonResult>(await controller.Search3());

        metadata.Verify(m => m.SearchPageAsync("nicolas jaar", new SearchPage(10, 20), new SearchPage(5, 5), new SearchPage(0, 0)), Times.Once);
        // Playlists come with the albums' first page only
        metadata.Verify(m => m.SearchPlaylistsAsync(It.IsAny<string>(), It.IsAny<int>()), Times.Never);
        Assert.Contains(relayed, url => url.Contains("songOffset=20"));
    }

    [Fact]
    public async Task Search3_FirstPageAlsoSearchesPlaylists()
    {
        var metadata = new Mock<IMusicMetadataService>();
        metadata.Setup(m => m.SearchPageAsync(It.IsAny<string>(), It.IsAny<SearchPage>(), It.IsAny<SearchPage>(), It.IsAny<SearchPage>()))
            .ReturnsAsync(new SearchResult());
        metadata.Setup(m => m.SearchPlaylistsAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(new List<ExternalPlaylist>());
        var controller = SubsonicControllerBarcodeSearchTests.CreateController(new Mock<ILocalLibraryService>(), metadata,
            "?query=x&f=json&songOffset=-3&albumOffset=nope", out _);

        await controller.Search3();

        metadata.Verify(m => m.SearchPageAsync("x", new SearchPage(20, 0), new SearchPage(20, 0), new SearchPage(20, 0)), Times.Once);
        metadata.Verify(m => m.SearchPlaylistsAsync("x", 5), Times.Once);
    }

    [Fact]
    public async Task Search3_ProviderThatCannotPage_EndsAfterTheFirstPage()
    {
        var metadata = new Mock<IMusicMetadataService> { CallBase = true };
        metadata.Setup(m => m.SearchAllAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<int>())).ReturnsAsync(() => Found());
        var first = SubsonicControllerBarcodeSearchTests.CreateController(new Mock<ILocalLibraryService>(), metadata,
            "?query=x&f=json&albumCount=0&artistCount=0", out _);
        var second = SubsonicControllerBarcodeSearchTests.CreateController(new Mock<ILocalLibraryService>(), metadata,
            "?query=x&f=json&songOffset=20&albumCount=0&artistCount=0", out _);

        Assert.Equal(1, Songs(await first.Search3()));
        Assert.Equal(0, Songs(await second.Search3()));
    }

    private static int Songs(IActionResult result)
    {
        var json = JsonDocument.Parse(JsonSerializer.Serialize(Assert.IsType<JsonResult>(result).Value));
        return json.RootElement.GetProperty("subsonic-response").GetProperty("searchResult3")
            .TryGetProperty("song", out var songs) ? songs.GetArrayLength() : 0;
    }

    [Fact]
    public async Task Composite_PagesThroughTheInterleavedList()
    {
        Mock<IMusicMetadataService> Provider(string key)
        {
            var provider = new Mock<IMusicMetadataService>();
            provider.Setup(p => p.SearchPageAsync("q", It.IsAny<SearchPage>(), It.IsAny<SearchPage>(), It.IsAny<SearchPage>()))
                .ReturnsAsync((string _, SearchPage songs, SearchPage _, SearchPage _) => new SearchResult
                {
                    Songs = Enumerable.Range(1, songs.Limit).Select(i => Track(key, $"{key}{i}")).ToList()
                });
            return provider;
        }
        var deezer = Provider("d");
        var bridge = Provider("b");
        var composite = new CompositeMetadataService([("deezer", deezer.Object), ("bridge", bridge.Object)],
            NullLogger<CompositeMetadataService>.Instance);

        var first = await composite.SearchPageAsync("q", new SearchPage(3), new SearchPage(0), new SearchPage(0));
        var second = await composite.SearchPageAsync("q", new SearchPage(3, 3), new SearchPage(0), new SearchPage(0));

        Assert.Equal(new[] { "d1", "b1", "d2" }, first.Songs.Select(s => s.ExternalId));
        Assert.Equal(new[] { "b2", "d3", "b3" }, second.Songs.Select(s => s.ExternalId));
        // Each provider is asked from the start up to the page's end
        bridge.Verify(p => p.SearchPageAsync("q", new SearchPage(6, 0), new SearchPage(0, 0), new SearchPage(0, 0)), Times.Once);
    }

    [Fact]
    public async Task Cache_KeepsEachPageApart()
    {
        var provider = new Mock<IMusicMetadataService>();
        provider.Setup(p => p.SearchPageAsync("q", It.IsAny<SearchPage>(), It.IsAny<SearchPage>(), It.IsAny<SearchPage>()))
            .ReturnsAsync((string _, SearchPage songs, SearchPage _, SearchPage _) => new SearchResult { Songs = [Track("deezer", $"s{songs.Offset}")] });
        var cache = new CachedMetadataService(provider.Object, TimeSpan.FromMinutes(10));

        var first = await cache.SearchPageAsync("q", new SearchPage(20), new SearchPage(0), new SearchPage(0));
        var second = await cache.SearchPageAsync("q", new SearchPage(20, 20), new SearchPage(0), new SearchPage(0));
        await cache.SearchPageAsync("q", new SearchPage(20, 20), new SearchPage(0), new SearchPage(0));

        Assert.Equal("s0", Assert.Single(first.Songs).ExternalId);
        Assert.Equal("s20", Assert.Single(second.Songs).ExternalId);
        provider.Verify(p => p.SearchPageAsync("q", It.IsAny<SearchPage>(), It.IsAny<SearchPage>(), It.IsAny<SearchPage>()), Times.Exactly(2));
    }
}
