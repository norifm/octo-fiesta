using System.Buffers.Binary;
using System.Net;
using System.Text;

namespace octo_fiesta.Tests;

// A hifi-api instance such as octo-ytmusic serves YouTube songs as single MP4 files that state
// their own length: they need no duration patch, so they stream while they download.
public partial class TidalDownloadServiceTests
{
    private const string SingleMp4Manifest = """
        {
          "mimeType": "audio/mp4",
          "codecs": "mp4a.40.2",
          "encryptionType": "NONE",
          "keyId": null,
          "urls": ["https://cdn.example/track.m4a"]
        }
        """;

    [Theory]
    [InlineData(9_000u, false)] // states 9 s: kept, streams while it downloads
    [InlineData(0u, true)]      // says 0, as Tidal's fMP4 does: patched afterwards
    public async Task DownloadTrackAsync_ASingleMp4_IsPatchedOnlyWhenItStatesNoLength(uint duration, bool patched)
    {
        var file = Mp4(duration);
        var handler = new TidalStubHandler()
            .Respond("playbackinfopostpaywall", PlaybackInfo(SingleMp4Manifest, "application/vnd.tidal.bts", "HIGH"))
            .Respond("cdn.example/track.m4a", _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(file) });

        var result = await DownloadTrackAsync(CreateService(handler, "HIGH"));

        Assert.Equal(".m4a", result.Extension);
        Assert.Equal(patched, result.Mp4DurationSeconds != null);
        Assert.Equal(file.Length, result.ContentLength);
        // Reading the head to find out loses none of the file
        using var copy = new MemoryStream();
        await result.DownloadStream.CopyToAsync(copy);
        Assert.Equal(file, copy.ToArray());
    }

    private static byte[] Mp4(uint duration)
    {
        var mvhd = new byte[8 + 100];
        BinaryPrimitives.WriteUInt32BigEndian(mvhd, (uint)mvhd.Length);
        Encoding.ASCII.GetBytes("mvhd").CopyTo(mvhd, 4);
        BinaryPrimitives.WriteUInt32BigEndian(mvhd.AsSpan(8 + 12), 1000);     // timescale
        BinaryPrimitives.WriteUInt32BigEndian(mvhd.AsSpan(8 + 16), duration); // duration
        return [.. Box("ftyp", Encoding.ASCII.GetBytes("M4A ")), .. Box("moov", mvhd), .. Box("mdat", new byte[10_000])];
    }

    private static byte[] Box(string type, byte[] content)
    {
        var box = new byte[8 + content.Length];
        BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
        Encoding.ASCII.GetBytes(type).CopyTo(box, 4);
        content.CopyTo(box, 8);
        return box;
    }
}
