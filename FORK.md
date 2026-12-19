# Fork maintenance guide

This fork tracks `V1ck3s/octo-fiesta@dev`. Its own behavior lives in files that do not exist upstream; an upstream
file only carries one-line hooks into them, so upstream changes merge without overlapping edits. Read this before
resolving a sync, and keep it current when a hook moves.

## Rules

1. Fork code goes in a fork-owned file: a `*.Fork.cs` partial next to the upstream class, or a fork-only directory.
2. An upstream file gets at most a one-line hook into that code, ending in `// fork` where the reason is not obvious.
   Never rewrite or delete upstream lines: put the hook before them and return early (`if (await ForkX() is { } r)
   return r;`), so upstream's code below stays byte for byte.
3. To add a parameter to an upstream method, add an overload or a trailing optional parameter; changing its
   signature breaks upstream's new callers silently.
4. Fork services are registered in `Services/ForkFeatures.cs`. A controller reaches one through
   `HttpContext.RequestServices` instead of a new constructor parameter (upstream edits that constructor often).
5. Fork tests go in fork-owned files (`*Fork*.cs`, or a `*.Fork.cs` partial of an upstream test class). An upstream test
   file gets at most `partial`; a test that contradicts a deliberate fork behavior is skipped with a one-line reason.

## Fork-owned files

- `Services/Composite/`, `Services/GDStudio/`, `Services/Remote/`, `Models/Remote/`, `Controllers/RemoteController.cs`:
  provider lists (which also add upstream's Apple Music provider next to a single one when alacarte is configured),
  GD Studio, nori's remote and jams. `Services/AppleMusic/` is upstream's now.
- `*.Fork.cs` and `SubSonicController.Playback.cs`: partials of upstream classes.
- `Services/ForkFeatures.cs`: registration of every fork service.
- Under `Services/Subsonic/`: `BadgedCoverArtService` (external covers with the remote badge, sized to the request),
  `CoverArtTransformer`, `CoverArtCache`, `ExternalAlbumMerge`, `NavidromeUploadService`,
  `SubsonicModelMapper.SearchDeduplication`, `SubsonicResponseBuilder.Providers`.
- Under `Services/Common/`: `DownloadFileStore`, `ProviderNames`, `StringNormalizer.SongTitles`.
- `.github/workflows/sync-upstream.yml`, `.github/sync-upstream.sh`, `docs/fork-providers.md`, this file.

## Hooks in upstream files

| File | Hook | Leads to |
| --- | --- | --- |
| `Program.cs` | `AddForkFeatures`; `ProviderFeature.TryRegister` before the provider chain | fork services, provider lists, Apple Music next to a single provider |
| `Program.cs` | `UseCors()` before authentication | a browser's preflight is answered (candidate for upstream) |
| `SubSonicController.cs` | search3 return passes `GetSearchMappingsAsync()` | drops songs already downloaded |
| `SubSonicController.cs` | `ForkGetArtistResponseAsync` before upstream's owned-album merge | owned albums keep every field the library sent, the library artist's star |
| `SubSonicController.cs` | `FindOwnedAlbumIdAsync` in getAlbum | an album downloaded by now is served as the library's |
| `SubSonicController.cs` | `ForkFindExternalAlbumAsync` in place of upstream's provider album search | cached lookup, needs shared tracks; **replaces upstream lines**, the likeliest conflict |
| `SubSonicController.cs` | `ForkGetCoverArtAsync`, `MarkExternalAlbumDownloadStartedAsync` | badged covers, badge removed once the album downloads |
| `SubSonicController.cs` | `IsSubsonicDataNotFound` in getLyricsBySongId | Feishin crashes on error 70 |
| `BaseDownloadService.cs` | `ForkProbeUnmappedAsync`, `ForkTakeBitrateCandidate`, `ForkSaveDownloadAsync` (skipped for upstream's quality upgrade, `if (...) ...; else` before its `try`), `ForkRegisterProbedTrackAsync`, the upload id at registration | reuse files already on disk, bitrate upgrades, Navidrome upload API |
| `TidalDownloadService.cs` | `ForkStatesDurationAsync` before the result | a hifi-api instance's YouTube songs stream while they download |
| `PlaylistCurator.cs` | `ProviderNames.Renamed` arm in `SourceLabel` | `PROVIDER_NAME_<PROVIDER>` |
| `SubsonicResponseBuilder.cs` | `ForkLabelledFormat`, `ForkStreamFormat` | optional provider label as the suffix |
| `LocalLibraryService.cs`, `ILocalLibraryService.cs` | `partial` | mappings with the Navidrome id, metadata match |
| `AppleMusicProviderTests.cs`, `BaseDownloadServiceAlbumUpgradeTests.cs` | the upload id argument on `RegisterDownloadedSongAsync` | the fork's overload |
| others | `partial`, small fixes | see `git diff upstream/dev -- octo-fiesta` |

Small fixes in upstream files that upstream would likely take: CORS before authentication, the Qobuz user id
being optional (`QobuzStartupValidator`, `QobuzDownloadService`), artist albums filtered by artist on Qobuz, the
Deezer release type. Each one sent upstream is one less hook here.

## Deliberate differences from upstream

- A file already at a track's path is treated as that track and kept (`DownloadFileStore`), so upstream's
  `TwoTracksOnTheSamePath_KeepBothFiles` is skipped.
- getAlbum merges a provider album whose title only adds an edition suffix ("Visions (Deluxe Edition)"), where
  upstream keeps another edition apart (`IsSameAlbumWithEditionSuffix` in `SubSonicController.Fork.cs`).
- A blank `MUSIC_SERVICE` means upstream's default provider (YouTube Music) in provider lists too.

## Automatic sync

`.github/workflows/sync-upstream.yml` runs `.github/sync-upstream.sh` daily: it merges upstream and pushes only when
the build and tests pass, then starts the Docker build. A conflict or a failing check goes to Claude Code with this
guide (when the `CLAUDE_CODE_OAUTH_TOKEN` or `ANTHROPIC_API_KEY` secret is set); when its result passes the checks it
is pushed, otherwise a `sync/upstream-*` pull request is left with the details. The `SYNC_TOKEN` secret (contents,
pull requests and workflows write) lets it push upstream changes to workflow files.
