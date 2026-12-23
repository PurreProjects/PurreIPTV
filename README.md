# PurreIPTV

An IPTV player for Windows with two sides: films and series as rows of posters, and live TV as a channel list beside the picture. You give it an M3U playlist.

The app contains no channels, films or playlists. Use a playlist you have the right to watch.

## Get the app

1. Open **Releases** and download **PurreIPTV-windows.zip** from the newest one.
2. Unzip it into a folder of your own and start `PurreIPTV.exe`. Nothing else needs to be installed.

Windows may warn about an unknown publisher, because the app isn't signed. Windows 10 or 11, 64-bit, is required.

From version 0.5 the app looks for a newer release once a day and offers to install it. It can only see releases when this repository is public.

## What it does

- **Playlist:** loads an M3U from a link or a file, remembers it, and updates it in the background when it is more than 12 hours old. When the link has a login in it (`get.php?username=...`), it uses the provider's Xtream player interface. Many providers answer M3U downloads with error 884, and this is the way that works with them.
- **Languages:** shows Swedish, English and unmarked content to begin with, Swedish first. The button at the top right changes it. Every poster and search result says which language it is in. When that isn't marked, the app asks the provider for the language of the sound.
- **Films and series:** search, my list, continue watching, recently added, sorting, and choosing by group or genre. The page of a title has its rating, cast, trailer and every other version of it.
- **Live TV:** what is on now and next, a guide for several days, starting a programme over and watching earlier ones when the provider keeps recordings, favourites, and one entry for a channel that comes in several qualities. The picture beside the list is silent until you turn the sound on or go full screen.
- **Player:** speed, picture size, sound tracks, subtitles from the stream or a file, timing, and stream info for finding out why something plays badly. The controls float over the picture and go away by themselves. A click brings them up, a double-click is full screen, and the wheel is the volume.
- **Profiles:** each profile has its own playlist, My list, history and settings, like on the big streaming services. The cat at the top right switches profile, and with two or more the app asks who's watching when it starts.
- **Series:** a row of episodes with pictures and descriptions under the film, with every season. The next episode is offered when the credits start.
- **Windows:** a small one that stays on top, and up to four channels at once if your subscription allows it.
- **Your way:** hide and reorder groups, and choose a language for subtitles and sound in Settings.

Missing posters and descriptions can come from [TMDB](https://www.themoviedb.org). That needs a free key of your own, which you paste in Settings. This product uses the TMDB API but is not endorsed or certified by TMDB.

| Key | Does |
|---|---|
| F or F11 | Full screen |
| Esc | Leave full screen, or go back |
| Space | Play or pause a film |
| Left, Right | Jump 10 seconds |
| Up, Down | Volume |
| M | Sound on or off |
| , and . | Slower, faster |
| Home | From the beginning |
| E | Episodes |
| I | Stream info |
| Page Up, Page Down | Previous or next channel |

## Your data

Saved in `%LOCALAPPDATA%\PurreIPTV`. The playlist and its link usually contain a password, so both are encrypted with your Windows account. So are the TMDB key and your own guide link. Posters are cached there too, up to about 500 MB.

## Build it yourself

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```
dotnet run --project src/PurreIPTV.App
dotnet test tests/PurreIPTV.Core.Tests
```

| Folder | Holds |
|---|---|
| `src/PurreIPTV.Core` | Reading and sorting playlists, saved state. No Windows code. |
| `src/PurreIPTV.App` | The WPF app and the player |
| `tests/PurreIPTV.Core.Tests` | Tests for the playlist code |
| `tests/PurreIPTV.Smoke` | Starts the real app and uses it, with a pretend provider |

How languages are recognised is in `Languages.cs`. How M3U streams are sorted is in `LibraryBuilder.Classify`. The Xtream interface is in `Xtream.cs`, the guide in `Guide.cs`, and links to recordings in `Catchup.cs`.

To make a release, raise the version in `Directory.Build.props` and push to `main`. The build does the rest.

## Parts by others

Playback uses [LibVLC](https://www.videolan.org/vlc/libvlc.html) and LibVLCSharp (LGPL 2.1 or later). The font is Archivo (SIL Open Font License, see `src/PurreIPTV.App/Assets/Fonts/OFL.txt`).
