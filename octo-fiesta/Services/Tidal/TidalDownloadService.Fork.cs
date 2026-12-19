using octo_fiesta.Services.Common;

namespace octo_fiesta.Services.Tidal;

public partial class TidalDownloadService
{
    /// <summary>Bytes read first from a single-file track for its moov/mvhd, which comes before its cover.</summary>
    private const int Mp4HeadBytes = 4096;

    /// <summary>
    /// Whether a single-file MP4 states its own length, as YouTube's do when a hifi-api instance such as
    /// octo-ytmusic serves them (Tidal's fMP4 says 0). Such a file needs no duration patch, which leaves it
    /// free to stream while it downloads. Encrypted or segmented streams are never peeked.
    /// </summary>
    private static async Task<bool> ForkStatesDurationAsync(Stream stream, CancellationToken cancellationToken) =>
        stream is HttpResponseStream single
        && Mp4DurationPatcher.StatesDuration(await single.PeekAsync(Mp4HeadBytes, cancellationToken));
}
