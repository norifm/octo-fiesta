using System.Text.Json;
using System.Xml.Linq;
using Microsoft.AspNetCore.Mvc;
using octo_fiesta.Models.Domain;

namespace octo_fiesta.Services.Subsonic;

public partial class SubsonicResponseBuilder
{
    /// <summary>
    /// An artist with the library's albums, as the backing server sent them, before the provider's.
    /// </summary>
    /// <param name="ownedAlbums">The library's albums as the backing server sent them (JSON), listed first.</param>
    public IActionResult CreateArtistResponse(string format, Artist artist, IReadOnlyList<JsonElement> ownedAlbums, List<Album> albums)
    {
        if (format == "json")
        {
            var artistJson = new Dictionary<string, object?>
            {
                ["id"] = artist.Id,
                ["name"] = artist.Name,
                ["coverArt"] = artist.Id,
                ["albumCount"] = ownedAlbums.Count + albums.Count,
                ["artistImageUrl"] = artist.ImageUrl,
                ["album"] = ownedAlbums.Select(a => ConvertSubsonicJsonElement(a, true))
                    .Concat(albums.Select(a => ConvertAlbumToJson(a)))
                    .ToList()
            };
            if (artist.Starred != null)
            {
                artistJson["starred"] = artist.Starred;
            }

            return CreateJsonResponse(new
            {
                status = "ok",
                version = SubsonicVersion,
                artist = artistJson
            });
        }
        
        var ns = XNamespace.Get(SubsonicNamespace);
        var doc = new XDocument(
            new XElement(ns + "subsonic-response",
                new XAttribute("status", "ok"),
                new XAttribute("version", SubsonicVersion),
                new XElement(ns + "artist",
                    new XAttribute("id", artist.Id),
                    new XAttribute("name", artist.Name),
                    new XAttribute("coverArt", artist.Id),
                    new XAttribute("albumCount", ownedAlbums.Count + albums.Count),
                    artist.Starred == null ? null : new XAttribute("starred", artist.Starred),
                    ownedAlbums.Select(a => ConvertJsonAlbumToXml(a, ns)),
                    albums.Select(a => ConvertAlbumToXml(a, ns))
                )
            )
        );
        return new ContentResult { Content = doc.ToString(), ContentType = "application/xml; charset=utf-8" };
    }

    /// <summary>
    /// Converts a library album relayed as JSON to an XML album, its scalar fields as attributes.
    /// </summary>
    private static XElement ConvertJsonAlbumToXml(JsonElement album, XNamespace ns)
    {
        var element = new XElement(ns + "album");
        foreach (var prop in album.EnumerateObject())
        {
            if (prop.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
            {
                element.SetAttributeValue(prop.Name, prop.Value.ValueKind == JsonValueKind.String ? prop.Value.GetString() : prop.Value.GetRawText());
            }
        }
        element.SetAttributeValue("isExternal", "false");
        return element;
    }
}
