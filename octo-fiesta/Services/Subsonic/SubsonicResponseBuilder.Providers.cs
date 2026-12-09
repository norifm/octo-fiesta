using Microsoft.Extensions.Options;
using octo_fiesta.Models.Domain;
using octo_fiesta.Models.Settings;

namespace octo_fiesta.Services.Subsonic;

public partial class SubsonicResponseBuilder
{
    private readonly bool _showExternalProviderInSuffix;

    public SubsonicResponseBuilder(IOptions<SubsonicSettings>? settings = null)
        => _showExternalProviderInSuffix = settings?.Value.ShowExternalProviderInSuffix ?? false;

    /// <summary>The provider label in place of the suffix; bit rate 0 marks it as a label.</summary>
    private (string suffix, string contentType, int bitRate) ForkLabelledFormat(Song song)
        => (GetExternalSuffix(song), (song.ExpectedFormat ?? AudioFormat.Mp3_128).ContentType, 0);

    /// <summary>What a labelled, not yet downloaded track really streams as.</summary>
    private static (string container, string codec, int bitRate) ForkStreamFormat(Song song)
    {
        var format = song.ExpectedFormat ?? AudioFormat.Mp3_128;
        return (format.Suffix, format.Codec, format.BitRate);
    }

    private string GetExternalSuffix(Song song)
    {
        var origin = Enum.TryParse<MusicService>(song.ExternalProvider, true, out var service)
            ? service.ToString() : song.ExternalProvider ?? "Remote";
        if (song.ExternalProvider == "gdstudio" && song.ExternalId is { } id && id.IndexOf('~') is > 0 and var tilde)
            origin += "-" + char.ToUpperInvariant(id[0]) + id[1..tilde];
        return origin;
    }
}
