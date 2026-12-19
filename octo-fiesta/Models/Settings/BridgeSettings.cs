namespace octo_fiesta.Models.Settings;

/// <summary>
/// Configuration for the Bridge provider: a self-hosted catalog that serves the Bridge API
/// described in docs/bridge-provider.md.
/// </summary>
public class BridgeSettings
{
    /// <summary>
    /// Address of the bridge, e.g. http://octo-ytmusic:8090
    /// Environment variable: BRIDGE_URL
    /// </summary>
    public string? Url { get; set; }

    /// <summary>
    /// Optional token, sent to the bridge as "Authorization: Bearer &lt;token&gt;"
    /// Environment variable: BRIDGE_TOKEN
    /// </summary>
    public string? Token { get; set; }
}
