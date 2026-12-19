namespace octo_fiesta.Services.Common;

/// <summary>
/// Human-readable provider names for places that show the provider to users
/// (e.g. the "🎵 Provider Curator" artist line of provider playlists).
/// PROVIDER_NAME_&lt;PROVIDER&gt; renames one, e.g. PROVIDER_NAME_TIDAL="YouTube Music"
/// for a hifi-api instance that serves YouTube Music.
/// </summary>
public static class ProviderNames
{
    public static string Display(string provider) => Renamed(provider) ?? Default(provider);

    /// <summary>The name PROVIDER_NAME_&lt;PROVIDER&gt; gives the provider, if any.</summary>
    public static string? Renamed(string provider) =>
        Environment.GetEnvironmentVariable($"PROVIDER_NAME_{provider.ToUpperInvariant()}") is { Length: > 0 } named
            ? named
            : null;

    private static string Default(string provider) => provider.ToLowerInvariant() switch
    {
        "applemusic" => "Apple Music",
        "youtubemusic" => "YouTube Music",
        _ when provider.Length > 0 => char.ToUpper(provider[0]) + provider[1..],
        _ => provider,
    };
}
