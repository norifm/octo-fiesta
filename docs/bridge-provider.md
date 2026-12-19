# Bridge provider

The Bridge provider plugs any self-hosted catalog into octo-fiesta through one small HTTP API. A
bridge is a server you run that searches a catalog and serves its songs, such as
[octo-ytmusic](https://github.com/norifm/octo-ytmusic) for YouTube Music. octo-fiesta treats it like
any other provider: search, album, artist and playlist pages, downloads that play while they download,
and search results a client can page through.

## Use a bridge

Run the bridge, then give octo-fiesta its address:

```sh
MUSIC_SERVICE=Bridge
BRIDGE_URL=http://octo-ytmusic:8090
# Only if the bridge asks for one:
BRIDGE_TOKEN=
```

Without octo-fiesta's Compose file, the same settings are `Subsonic__MusicService=Bridge`,
`Bridge__Url` and `Bridge__Token`. `Bridge__DownloadPath` saves this provider's songs in a folder of
their own, as for every provider.

At startup octo-fiesta checks the bridge. Its log shows:

```
Bridge
  URL: http://octo-ytmusic:8090
  Bridge: REACHABLE
    -> octo-ytmusic, API version 1, audio as audio/mp4
```

`NOT CONFIGURED` means `BRIDGE_URL` is missing, `REFUSED` that the bridge rejected the token, and an
HTTP status that something else answers at that address. Once it is reachable, a search in your music
app lists the bridge's songs, and playing one downloads it into your library.

`MUSIC_SERVICE=Bridge` works in a list of providers too, such as `Deezer,Bridge`.

## Write a bridge

A bridge answers JSON over `GET`. Everything it names has an id of its own: an opaque string that
octo-fiesta sends back in paths, escaped, so any characters work. octo-fiesta stores these ids in its
mappings, so keep them stable. Durations are whole seconds. Covers are plain image URLs that
octo-fiesta can fetch; it resizes them itself.

When `BRIDGE_TOKEN` is set, every request carries `Authorization: Bearer <token>`. Answer 401 to a
wrong one.

An unknown id, and an optional endpoint the bridge does not serve, answer 404, which octo-fiesta
takes as nothing found. Any other error status is logged and also shows as nothing found.

### Endpoints

| Request | Answer |
|---|---|
| `GET /` | `{ "name": "my-bridge", "version": "1", "audio": { "contentType": "audio/mp4", "bitRate": 128 } }`. `audio` is optional. |
| `GET /search?q=&songs=&songOffset=&albums=&albumOffset=&artists=&artistOffset=&playlists=&playlistOffset=` | `{ "songs": [Song], "albums": [Album], "artists": [Artist], "playlists": [Playlist] }` |
| `GET /songs/{id}` | Song |
| `GET /albums/{id}` | Album with its `songs` |
| `GET /artists/{id}` | Artist with its `albums` |
| `GET /playlists/{id}` | Playlist with its `songs` |
| `GET /songs/{id}/audio` | The song's audio file |
| `GET /songs/{id}/radio?count=` | `[Song]`: songs to play after it. Optional. |
| `GET /artists/{id}/similar?count=` | `[Artist]`: artists like it. Optional. |

`/` is the startup check. Its `audio` names the format `/songs/{id}/audio` serves (`audio/mp4` for
AAC, `audio/mpeg` for MP3, `audio/flac`) and its bit rate in kbps; clients are shown that format before
a song is downloaded. Without it they are told MP3.

A search's counts are the most to return of each kind, and a count of 0 skips that kind. Each offset
says how many of that kind the earlier pages held. Return fewer than asked only when the kind has no
more: a client takes a short page as the last one. A page past the end is an empty list.

The audio answer is the whole file, playable as it is (an MP4 that states its duration in its header,
for example). Its `Content-Type` names the format, as `/` does. Send `Content-Length` when you know it:
octo-fiesta then plays the song while it downloads. Answer `Range` requests when you can.

### Objects

Fields marked `?` are optional; leave them out or send `null` when unknown.

```jsonc
// Song
{ "id": "s1", "title": "One More Time", "artists": [{ "id": "a1", "name": "Daft Punk" }],
  "album": { "id": "al1", "title": "Discovery" }, // ?
  "track": 1, "disc": 1, "duration": 320, "year": 2001, // ?
  "cover": "https://bridge.example/covers/al1.jpg", // ?
  "isrc": "GBDUW0000053", "explicit": false } // ?

// Album
{ "id": "al1", "title": "Discovery", "artists": [{ "id": "a1", "name": "Daft Punk" }],
  "year": 2001, "cover": "https://…", "songCount": 14, // ?
  "type": "album", // ? album, single, ep or compilation
  "songs": [Song] } // ? only in /albums/{id}

// Artist
{ "id": "a1", "name": "Daft Punk", "picture": "https://…", // ?
  "albums": [Album] } // ? only in /artists/{id}; an album without artists is credited to this artist

// Playlist
{ "id": "p1", "title": "Workout", "owner": "Someone", "cover": "https://…", "songCount": 50, // ?
  "songs": [Song] } // ? only in /playlists/{id}
```

What octo-fiesta does with them:

- A song's first artist is its artist; all of them are credited. Its album's artists are the album
  artist when the song comes with `/albums/{id}`.
- `explicit: true` hides the song when `EXPLICIT_FILTER=CleanOnly`.
- `isrc` lets `MUSICBRAINZ_LOOKUP` find the recording, and is written into the file.
- `cover` is shown while browsing and embedded in the downloaded file; a song without one uses its
  album's when it comes with `/albums/{id}`.
- Playlists are listed with search results as albums, on a search's first page only, as for every
  provider.

### Try it

With the bridge running, these show what octo-fiesta will get:

```sh
curl -s http://localhost:8090/ | jq
curl -s 'http://localhost:8090/search?q=daft+punk&songs=2&albums=1&artists=1&playlists=0' | jq
curl -s 'http://localhost:8090/search?q=daft+punk&songs=2&songOffset=2&albums=0&artists=0&playlists=0' | jq
curl -sI http://localhost:8090/songs/<id>/audio
```
