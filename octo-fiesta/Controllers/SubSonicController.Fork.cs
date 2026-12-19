using System.Text.Json;
using System.Xml.Linq;
using Microsoft.AspNetCore.Mvc;
using octo_fiesta.Models.Domain;
using octo_fiesta.Services.Common;
using octo_fiesta.Services.Subsonic;

namespace octo_fiesta.Controllers;

// Fork additions to the album and cover art endpoints, kept out of SubSonicController.cs so syncing
// with upstream touches only one-line hooks there.
public partial class SubsonicController
{
    /// <summary>
    /// The library album holding a downloaded track of this provider album, or null. Only our
    /// own mappings are read, and the library album must carry the provider album's title,
    /// so a track shared with another release does not pull in that release's album.
    /// </summary>
    private async Task<string?> FindOwnedAlbumIdAsync(Album album, Dictionary<string, string> parameters)
    {
        var mapped = new List<string>();
        foreach (var song in album.Songs.Where(s => s.ExternalProvider != null && s.ExternalId != null))
        {
            var mapping = await _localLibraryService.GetMappingForExternalSongAsync(song.ExternalProvider!, song.ExternalId!);
            if (!string.IsNullOrEmpty(mapping?.LocalSubsonicId))
            {
                mapped.Add(mapping.LocalSubsonicId);
            }
        }

        var albumKey = StringNormalizer.CreateComparisonKey(album.Title);
        foreach (var localSongId in mapped.Take(3))
        {
            var lookup = new Dictionary<string, string>(parameters) { ["id"] = localSongId, ["f"] = "json" };
            var result = await _proxyService.RelaySafeAsync("rest/getSong", lookup);
            if (!result.Success || result.Body == null)
            {
                continue;
            }

            using var doc = JsonDocument.Parse(result.Body);
            if (doc.RootElement.TryGetProperty("subsonic-response", out var response)
                && response.TryGetProperty("song", out var song)
                && song.TryGetProperty("albumId", out var albumId)
                && song.TryGetProperty("album", out var albumName)
                && !string.IsNullOrEmpty(albumId.GetString())
                && (StringNormalizer.CreateComparisonKey(albumName.GetString()) == albumKey
                    || IsSameAlbumWithEditionSuffix(albumName.GetString(), album.Title)))
            {
                return albumId.GetString();
            }
        }

        return null;
    }

    // How long an album page waits for a provider the first time it is asked about; after
    // that the answer is cached and the page never waits.
    private static readonly TimeSpan FirstLookupBudget = TimeSpan.FromSeconds(2);

    private async Task<Album?> FindExternalAlbumAsync(string artistName, string albumName, IReadOnlyCollection<string> localReleaseTypes, List<string> localTitles)
    {
        Task<Album?> Resolve() => ResolveExternalAlbumAsync(artistName, albumName, localReleaseTypes, localTitles);

        var albumMergeCache = HttpContext?.RequestServices?.GetService<ExternalAlbumMergeCache>();
        if (albumMergeCache == null)
        {
            return await Resolve();
        }

        var key = $"{StringNormalizer.CreateComparisonKey(artistName)}|{StringNormalizer.CreateComparisonKey(albumName)}|{localTitles.Count}";
        if (albumMergeCache.TryGet(key, out var cached, out var stale))
        {
            if (stale)
            {
                ObserveBackground(albumMergeCache.ResolveAsync(key, Resolve));
            }
            return cached;
        }

        var lookup = albumMergeCache.ResolveAsync(key, Resolve);
        ObserveBackground(lookup);
        var first = await Task.WhenAny(lookup, Task.Delay(FirstLookupBudget));
        return first == lookup && lookup.IsCompletedSuccessfully ? lookup.Result : null;
    }

    private void ObserveBackground(Task task) =>
        task.ContinueWith(
            t => _logger.LogWarning(t.Exception?.GetBaseException(), "Album merge lookup failed"),
            TaskContinuationOptions.OnlyOnFaulted);

    /// <summary>
    /// The provider album this library album is, or null: the same artist, the same title
    /// (or the title plus an edition suffix), the same release type when both know it, and tracks
    /// in common with the library album.
    /// </summary>
    private async Task<Album?> ResolveExternalAlbumAsync(string artistName, string albumName, IReadOnlyCollection<string> localReleaseTypes, List<string> localTitles)
    {
        var externalAlbumsSearch = await _metadataService.SearchAlbumsAsync($"{artistName} {albumName}", 5);

        // Only a candidate credited to the same artist can be merged, otherwise a homonym
        // such as "Gary Grimes" pours its tracks into an album by "Grimes".
        var sameArtistCandidates = externalAlbumsSearch
            .Where(c => IsSameArtistOrCollaboration(c.Artist, artistName))
            .ToList();

        var exact = sameArtistCandidates.Where(c => IsSameRelease(c, albumName, localReleaseTypes)).ToList();
        var editions = sameArtistCandidates.Except(exact).Where(c => IsSameAlbumWithEditionSuffix(c.Title, albumName));

        foreach (var candidate in exact.Concat(editions).Take(3))
        {
            var album = await _metadataService.GetAlbumAsync(candidate.ExternalProvider!, candidate.ExternalId!);
            if (album != null && ExternalAlbumMatcher.SharesTracks(localTitles, album.Songs))
            {
                return album;
            }
        }

        return null;
    }

    /// <summary>
    /// The provider album to merge into a library album, and the library's song title keys (comparison,
    /// dedupe and track keys) so tracks the library already holds are not listed twice.
    /// </summary>
    private async Task<(Album? ExternalAlbum, HashSet<string> LocalSongTitles)> ForkFindExternalAlbumAsync(
        string artistName, string albumName, IReadOnlyCollection<string> localReleaseTypes, List<object> localSongs, XElement? albumXml)
    {
        var localSongTitles = new HashSet<string>();
        var localTitles = new List<string>();
        foreach (var song in localSongs)
        {
            if (song is Dictionary<string, object> dict && dict.TryGetValue("title", out var titleObj))
            {
                var title = titleObj?.ToString() ?? "";
                localTitles.Add(title);
                localSongTitles.Add(StringNormalizer.CreateComparisonKey(title));
                localSongTitles.Add(StringNormalizer.CreateSongTitleDedupeKey(title));
                localSongTitles.Add(TrackMatcher.CreateTrackKey(title));
            }
        }
        foreach (var song in ChildElements(albumXml, "song"))
        {
            var title = song.Attribute("title")?.Value;
            localTitles.Add(title ?? "");
            localSongTitles.Add(StringNormalizer.CreateComparisonKey(title));
            localSongTitles.Add(StringNormalizer.CreateSongTitleDedupeKey(title));
            localSongTitles.Add(TrackMatcher.CreateTrackKey(title));
        }

        return (await FindExternalAlbumAsync(artistName, albumName, localReleaseTypes, localTitles), localSongTitles);
    }

    /// <summary>
    /// An external artist the library also holds: its owned albums as the backing server sent
    /// them (release types, play counts), then the provider's albums the library lacks.
    /// </summary>
    private async Task<IActionResult?> ForkGetArtistResponseAsync(string format, Artist artist, List<Album> albums, Dictionary<string, string> parameters)
    {
        var (ownedAlbums, starred) = await GetLocalArtistAlbumJsonAsync(artist.Name, parameters);
        artist.Starred = starred;
        var ownedTitles = ownedAlbums
            .Select(a => StringNormalizer.CreateComparisonKey(a.GetProperty("name").GetString()))
            .ToHashSet();
        var providerAlbums = albums
            .Where(a => !ownedTitles.Contains(StringNormalizer.CreateComparisonKey(a.Title)))
            .ToList();
        return _responseBuilder.CreateArtistResponse(format, artist, ownedAlbums, providerAlbums);
    }

    /// <summary>
    /// The albums the library owns for an artist, matched by name, as the backing Subsonic server
    /// sent them, and when the library artist is starred. Empty when it knows no artist under that name.
    /// </summary>
    private async Task<(List<JsonElement> Albums, string? Starred)> GetLocalArtistAlbumJsonAsync(string artistName, Dictionary<string, string> parameters)
    {
        if (string.IsNullOrWhiteSpace(artistName) || await FindLocalArtistIdAsync(artistName, parameters) is not { Length: > 0 } localArtistId)
        {
            return ([], null);
        }

        var artistParameters = BuildJsonRelayParameters(parameters);
        artistParameters["id"] = localArtistId;
        var result = await _proxyService.RelaySafeAsync("rest/getArtist", artistParameters);
        if (!result.Success || result.Body == null)
        {
            return ([], null);
        }

        try
        {
            using var doc = JsonDocument.Parse(result.Body);
            if (doc.RootElement.TryGetProperty("subsonic-response", out var response) &&
                response.TryGetProperty("artist", out var artistElement) &&
                artistElement.TryGetProperty("album", out var albumArray) &&
                albumArray.ValueKind == JsonValueKind.Array)
            {
                var starred = artistElement.TryGetProperty("starred", out var starredElement) ? starredElement.GetString() : null;
                return (albumArray.EnumerateArray()
                    .Where(a => !string.IsNullOrEmpty(StringProperty(a, "id")) && !string.IsNullOrEmpty(StringProperty(a, "name")))
                    .Select(a => a.Clone())
                    .ToList(), starred);
            }
        }
        catch (JsonException ex)
        {
            _logger.LogDebug(ex, "Could not parse local albums of artist {ArtistName}", artistName);
        }

        return ([], null);
    }

    private static string? StringProperty(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>
    /// Cover art through <see cref="IBadgedCoverArtService"/>: local covers are relayed to the Subsonic
    /// server, external and playlist covers are resolved (and resized to the requested size) by the service.
    /// </summary>
    private async Task<IActionResult> ForkGetCoverArtAsync(IBadgedCoverArtService externalCoverArtService, string id, Dictionary<string, string> parameters)
    {
        // Local (Subsonic) covers: relay through to upstream Subsonic (Navidrome).
        var isPlaylist = PlaylistIdHelper.IsExternalPlaylist(id);
        (bool isExternal, string? provider, string? type, string? externalId) parsedExternalId = default;
        if (!isPlaylist)
        {
            parsedExternalId = _localLibraryService.ParseExternalId(id);
            if (!parsedExternalId.isExternal)
            {
                try
                {
                    var result = await _proxyService.RelayAsync("rest/getCoverArt", parameters);
                    return File(result.Body, result.ContentType ?? "image/jpeg");
                }
                catch
                {
                    return NotFound();
                }
            }
        }

        // Honour Subsonic `size` parameter so e.g. album-list thumbnails fetch a much
        // smaller image from the upstream CDN. Qobuz CDN URLs are size-rewritable
        // (`{id}_600.jpg` -> `{id}_150.jpg`) without needing an extra API call.
        int? requestedSize = null;
        if (parameters.TryGetValue("size", out var sizeStr) && int.TryParse(sizeStr, out var s) && s > 0)
        {
            requestedSize = s;
        }

        var payload = await externalCoverArtService.ResolveAsync(
            id,
            parsedExternalId,
            requestedSize,
            HttpContext.RequestAborted);
        if (payload == null)
        {
            return NotFound();
        }

        return File(payload.Bytes, payload.ContentType);
    }

    /// <summary>
    /// True when one title is the other followed by an edition suffix, such as "Visions" and
    /// "Visions (Deluxe Edition)". The suffix has to open on punctuation, so a longer title
    /// that keeps naming things, like "The Best Of Dion &amp; The Belmonts", stays a distinct
    /// album, and so does a title that merely contains the other, like "Starhand Visions".
    /// </summary>
    private static bool IsSameAlbumWithEditionSuffix(string? candidateTitle, string albumName)
    {
        var candidateKey = StringNormalizer.CreateComparisonKey(candidateTitle);
        var albumKey = StringNormalizer.CreateComparisonKey(albumName);

        if (candidateKey.Length == 0 || albumKey.Length == 0)
        {
            return false;
        }

        return HasEditionSuffix(candidateKey, albumKey) || HasEditionSuffix(albumKey, candidateKey);
    }

    private static bool HasEditionSuffix(string longer, string shorter)
    {
        if (!ExtendsAtWordBoundary(longer, shorter))
        {
            return false;
        }

        var suffix = longer[shorter.Length..].TrimStart();
        return (suffix.StartsWith('(') || suffix.StartsWith('[') || suffix.StartsWith('-') || suffix.StartsWith(':')) && ExternalAlbumMatcher.IsEditionSuffix(suffix);
    }
}
