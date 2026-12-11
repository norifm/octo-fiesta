using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using octo_fiesta.Controllers;
using octo_fiesta.Models.Domain;
using octo_fiesta.Models.Settings;
using octo_fiesta.Services;
using octo_fiesta.Services.Local;
using octo_fiesta.Services.Subsonic;

namespace octo_fiesta.Tests;

public class SubsonicControllerStreamForkTests
{
    [Fact]
    public async Task Stream_WithExternalSong_MarksAlbumDownloadStarted()
    {
        var localLibraryServiceMock = new Mock<ILocalLibraryService>();
        localLibraryServiceMock
            .Setup(x => x.ParseSongId(It.IsAny<string>()))
            .Returns((true, "deezer", "123"));
        localLibraryServiceMock
            .Setup(x => x.ParseExternalId("ext-deezer-album-456"))
            .Returns((true, "deezer", "album", "456"));

        var metadataServiceMock = new Mock<IMusicMetadataService>();
        metadataServiceMock
            .Setup(x => x.GetSongAsync("deezer", "123"))
            .ReturnsAsync(new Song { AlbumId = "ext-deezer-album-456" });

        var downloadServiceMock = new Mock<IDownloadService>();
        downloadServiceMock
            .Setup(x => x.DownloadAndStreamAsync("deezer", "123", It.IsAny<CancellationToken>()))
            .ReturnsAsync(((Stream)new MemoryStream([1, 2, 3]), "song.mp3"));

        var coverArtServiceMock = new Mock<IBadgedCoverArtService>();
        var controller = CreateController(localLibraryServiceMock, metadataServiceMock, downloadServiceMock, coverArtServiceMock,
            new SubsonicSettings { Url = "http://localhost:4533" });

        await controller.Stream();

        coverArtServiceMock.Verify(
            x => x.MarkAlbumDownloadStartedAsync("deezer", "123"),
            Times.Once);
    }

    [Fact]
    public async Task Stream_OfASongStreamedWhileItDownloaded_KeepsServingThoseBytesOnceOwned()
    {
        var localLibraryServiceMock = new Mock<ILocalLibraryService>();
        localLibraryServiceMock
            .Setup(x => x.ParseSongId(It.IsAny<string>()))
            .Returns((true, "squidwtf", "123"));
        // The upload to Navidrome finished: the library owns a tagged copy
        localLibraryServiceMock
            .Setup(x => x.GetLocalIdForExternalSongAsync("squidwtf", "123"))
            .ReturnsAsync("nd-1");

        var downloadServiceMock = new Mock<IDownloadService>();
        downloadServiceMock
            .Setup(x => x.OpenStreamedCopy("squidwtf", "123"))
            .Returns(((Stream)new MemoryStream([1, 2, 3]), "song.m4a"));

        var controller = CreateController(localLibraryServiceMock, new Mock<IMusicMetadataService>(), downloadServiceMock,
            new Mock<IBadgedCoverArtService>(), new SubsonicSettings { Url = "http://localhost:4533", StreamWhileDownloading = true });

        var result = Assert.IsType<FileStreamResult>(await controller.Stream());

        using var served = new MemoryStream();
        await result.FileStream.CopyToAsync(served);
        Assert.Equal(new byte[] { 1, 2, 3 }, served.ToArray());
        Assert.True(result.EnableRangeProcessing);
    }

    private static SubsonicController CreateController(Mock<ILocalLibraryService> localLibrary, Mock<IMusicMetadataService> metadata,
        Mock<IDownloadService> downloads, Mock<IBadgedCoverArtService> coverArt, SubsonicSettings subsonicSettings)
    {
        var httpContext = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection()
                .AddSingleton(coverArt.Object)
                .BuildServiceProvider()
        };
        httpContext.Request.QueryString = new QueryString("?id=ext-song");

        var settings = Options.Create(subsonicSettings);
        var proxyService = new SubsonicProxyService(
            new Mock<IHttpClientFactory>().Object,
            settings,
            new HttpContextAccessor { HttpContext = httpContext });
        var responseBuilder = new SubsonicResponseBuilder();
        return new SubsonicController(
            settings,
            metadata.Object,
            localLibrary.Object,
            downloads.Object,
            new SubsonicRequestParser(),
            responseBuilder,
            new SubsonicModelMapper(responseBuilder, new Mock<ILogger<SubsonicModelMapper>>().Object),
            proxyService,
            new Mock<IHostApplicationLifetime>().Object,
            new Mock<ILogger<SubsonicController>>().Object)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext }
        };
    }
}
