using octo_fiesta.Services.Deezer;
using octo_fiesta.Models.Domain;
using octo_fiesta.Models.Settings;
using octo_fiesta.Models.Download;
using octo_fiesta.Models.Search;
using octo_fiesta.Models.Subsonic;
using Moq;
using Moq.Protected;
using Microsoft.Extensions.Options;
using System.Net;
using System.Text.Json;

namespace octo_fiesta.Tests;

public partial class DeezerMetadataServiceTests
{
    [Fact]
    public async Task GetSongAsync_TakesTheReleaseTypeFromItsAlbum()
    {
        // A track's own album object carries no record_type; the download tags the file from this song
        var track = new
        {
            id = 123456,
            title = "Doomed",
            artist = new { id = 789, name = "Maphra" },
            album = new { id = 456, title = "Doomed", type = "album" }
        };
        var album = new { id = 456, title = "Doomed", record_type = "single", nb_tracks = 1 };

        SetupSequentialHttpResponses(JsonSerializer.Serialize(track), JsonSerializer.Serialize(album));

        var result = await _service.GetSongAsync("deezer", "123456");

        Assert.Equal("single", result!.ReleaseType);
    }
}
