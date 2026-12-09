using System.Net;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Moq.Protected;
using octo_fiesta.Controllers;
using octo_fiesta.Models.Domain;
using octo_fiesta.Models.Settings;
using octo_fiesta.Services;
using octo_fiesta.Services.Local;
using octo_fiesta.Services.Subsonic;

namespace octo_fiesta.Tests;

// Fork: owned albums keep every field the library sent (release types, play counts).
public partial class SubsonicControllerGetArtistTests
{
    private const string ForkNavidromeArtistJson =
        "{\"subsonic-response\":{\"status\":\"ok\",\"artist\":{\"id\":\"local-artist-id\",\"name\":\"Genesis\",\"albumCount\":1," +
        "\"album\":[{\"id\":\"local-album-1\",\"name\":\"We Can't Dance\",\"releaseTypes\":[\"single\"],\"isCompilation\":false,\"playCount\":3}]}}}";

    [Fact]
    public async Task GetArtist_WhenExternalArtistExistsLocally_KeepsOwnedAlbumsAsTheLibrarySentThem()
    {
        var metadataServiceMock = new Mock<IMusicMetadataService>();
        metadataServiceMock
            .Setup(x => x.GetArtistAsync("deezer", "42"))
            .ReturnsAsync(new Artist { Id = "ext-deezer-artist-42", Name = "Genesis" });
        metadataServiceMock
            .Setup(x => x.GetArtistAlbumsAsync("deezer", "42"))
            .ReturnsAsync(new List<Album> { new Album { Id = "ext-deezer-album-21", Title = "We Can't Dance", ReleaseType = "single" } });

        var controller = CreateForkController(
            metadataServiceMock,
            "ext-deezer-artist-42",
            (true, "deezer", "42"),
            NavidromeSearchArtistJson);

        var result = await controller.GetArtist();

        // A downloaded single stays a single: clients shelve releases by their type
        var owned = GetMergedAlbumElements(result).Single();
        Assert.Equal("local-album-1", owned.GetProperty("id").GetString());
        Assert.Equal(new[] { "single" }, owned.GetProperty("releaseTypes").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal(3, owned.GetProperty("playCount").GetInt32());
        Assert.False(owned.GetProperty("isExternal").GetBoolean());
    }

    [Fact]
    public async Task GetArtist_WhenExternalArtistExistsLocallyAndClientAsksXml_KeepsOwnedAlbumAttributes()
    {
        var metadataServiceMock = new Mock<IMusicMetadataService>();
        metadataServiceMock
            .Setup(x => x.GetArtistAsync("deezer", "42"))
            .ReturnsAsync(new Artist { Id = "ext-deezer-artist-42", Name = "Genesis" });
        metadataServiceMock
            .Setup(x => x.GetArtistAlbumsAsync("deezer", "42"))
            .ReturnsAsync(new List<Album> { new Album { Id = "ext-deezer-album-22", Title = "Invisible Touch" } });

        var controller = CreateForkController(
            metadataServiceMock,
            "ext-deezer-artist-42",
            (true, "deezer", "42"),
            NavidromeSearchArtistJson,
            navidromeXml: true);

        var result = await controller.GetArtist();

        var content = Assert.IsType<ContentResult>(result);
        var albums = XDocument.Parse(content.Content!).Descendants()
            .Where(e => e.Name.LocalName == "album").ToList();
        Assert.Equal(new[] { "local-album-1", "ext-deezer-album-22" }, albums.Select(a => a.Attribute("id")?.Value));
        Assert.Equal("3", albums[0].Attribute("playCount")?.Value);
        Assert.Equal("false", albums[0].Attribute("isExternal")?.Value);
    }

    private static List<JsonElement> GetMergedAlbumElements(IActionResult result)
    {
        var jsonResult = Assert.IsType<JsonResult>(result);
        var json = JsonSerializer.Serialize(jsonResult.Value);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement
            .GetProperty("subsonic-response")
            .GetProperty("artist")
            .GetProperty("album")
            .EnumerateArray()
            .Select(a => a.Clone())
            .ToList();
    }

    private static SubsonicController CreateForkController(
        Mock<IMusicMetadataService> metadataServiceMock,
        string requestedId = "local-artist-id",
        (bool IsExternal, string? Provider, string? ExternalId) parsedId = default,
        string? navidromeSearchJson = null,
        bool navidromeXml = false)
    {
        var requestParser = new SubsonicRequestParser();
        var responseBuilder = new SubsonicResponseBuilder();
        var modelMapper = new SubsonicModelMapper(
            responseBuilder,
            new Mock<ILogger<SubsonicModelMapper>>().Object);

        var settings = Options.Create(new SubsonicSettings { Url = "http://localhost:4533" });

        var mockHttpHandler = new Mock<HttpMessageHandler>();
        mockHttpHandler
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync((HttpRequestMessage request, CancellationToken _) =>
            {
                var isSearch = request.RequestUri!.AbsolutePath.Contains("search3");
                var isXml = navidromeXml && !isSearch && !request.RequestUri.Query.Contains("f=json");
                var body = isSearch
                    ? navidromeSearchJson ?? EmptyNavidromeSearchJson
                    : isXml ? NavidromeArtistXml : ForkNavidromeArtistJson;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, System.Text.Encoding.UTF8, isXml ? "application/xml" : "application/json")
                };
            });

        var httpClient = new HttpClient(mockHttpHandler.Object);
        var mockHttpClientFactory = new Mock<IHttpClientFactory>();
        mockHttpClientFactory.Setup(x => x.CreateClient(It.IsAny<string>())).Returns(httpClient);

        var proxyService = new SubsonicProxyService(
            mockHttpClientFactory.Object,
            settings,
            new HttpContextAccessor { HttpContext = new DefaultHttpContext() });

        var localLibraryServiceMock = new Mock<ILocalLibraryService>();
        localLibraryServiceMock
            .Setup(x => x.ParseSongId(It.IsAny<string>()))
            .Returns(parsedId);

        var controller = new SubsonicController(
            settings,
            metadataServiceMock.Object,
            localLibraryServiceMock.Object,
            new Mock<IDownloadService>().Object,
            requestParser,
            responseBuilder,
            modelMapper,
            proxyService,
            new Mock<IHostApplicationLifetime>().Object,
            new Mock<ILogger<SubsonicController>>().Object);

        var httpContext = new DefaultHttpContext();
        httpContext.Request.QueryString = navidromeXml
            ? new QueryString($"?id={requestedId}")
            : new QueryString($"?id={requestedId}&f=json");
        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };

        return controller;
    }
}
