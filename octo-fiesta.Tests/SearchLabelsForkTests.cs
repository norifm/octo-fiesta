using octo_fiesta.Services.Common;
using octo_fiesta.Services.Subsonic;

namespace octo_fiesta.Tests;

public class SearchLabelsForkTests
{
    [Fact]
    public void A_provider_can_be_renamed()
    {
        // A hifi-api instance such as octo-ytmusic serves YouTube Music through the Tidal provider
        Environment.SetEnvironmentVariable("PROVIDER_NAME_TIDAL", "YouTube Music");
        try
        {
            Assert.Equal("YouTube Music", ProviderNames.Display("tidal"));
            Assert.Equal("🎵 YouTube Music", PlaylistCurator.NameFromId("curator-tidal-editors"));
            Assert.Equal("Qobuz", ProviderNames.Display("qobuz"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("PROVIDER_NAME_TIDAL", null);
        }
        Assert.Equal("Tidal", ProviderNames.Display("tidal"));
        Assert.Equal("🎵 Tidal", PlaylistCurator.NameFromId("curator-tidal-editors"));
    }
}
