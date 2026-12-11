using Microsoft.Extensions.Logging;
using Moq;
using octo_fiesta.Models.Domain;
using octo_fiesta.Models.Search;
using octo_fiesta.Models.Subsonic;
using octo_fiesta.Services.Common;
using octo_fiesta.Services.Subsonic;

namespace octo_fiesta.Tests;

public class SearchLabelsForkTests
{
    [Fact]
    public void A_SquidWTF_artist_found_in_a_search_has_no_album_count()
    {
        var mapper = new SubsonicModelMapper(new SubsonicResponseBuilder(), Mock.Of<ILogger<SubsonicModelMapper>>());
        var external = new SearchResult
        {
            Songs = new List<Song>(),
            Albums = new List<Album>(),
            Artists = new List<Artist>
            {
                new() { Id = "ext-squidwtf-artist-1", Name = "Bad Omens", AlbumCount = 2, ExternalProvider = "squidwtf" },
                new() { Id = "ext-deezer-artist-2", Name = "Sleep Token", AlbumCount = 7, ExternalProvider = "deezer" },
            },
        };

        var (_, _, artists) = mapper.MergeSearchResults(
            new List<object>(), new List<object>(), new List<object>(), external, new List<ExternalPlaylist>(), null, true);

        var counts = artists.Cast<Dictionary<string, object>>().Select(a => a["albumCount"]).ToList();
        Assert.Equal(new object[] { 0, 7 }, counts);
    }

    [Fact]
    public void A_provider_can_be_renamed()
    {
        Environment.SetEnvironmentVariable("PROVIDER_NAME_SQUIDWTF", "YouTube Music");
        try
        {
            Assert.Equal("YouTube Music", ProviderNames.Display("squidwtf"));
            Assert.Equal("Qobuz", ProviderNames.Display("qobuz"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("PROVIDER_NAME_SQUIDWTF", null);
        }
        Assert.Equal("Squidwtf", ProviderNames.Display("squidwtf"));
    }
}
