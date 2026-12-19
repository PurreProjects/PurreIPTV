# PurreIPTV

An IPTV player for Windows with two sides: films and series as rows of posters, and live TV as a channel list beside the picture. You give it an M3U playlist.

The app contains no channels, films or playlists. Use a playlist you have the right to watch.

## Get the app

1. Open **Actions**, choose the newest green **Build** run and download **PurreIPTV-windows**.
2. Unzip it and start `PurreIPTV.exe`. Nothing else needs to be installed.

Windows may warn about an unknown publisher, because the app isn't signed. Windows 10 or 11, 64-bit, is required.

## What it does

- Loads an M3U from a link or a file, remembers it, and updates it in the background when it is more than 12 hours old.
- When the link has a login in it (`get.php?username=...`), uses the provider's Xtream player interface, which also gives posters, descriptions and episodes. Many providers answer M3U downloads with error 884, and this is the way that works with them.
- Sorts everything into live TV, films and series, and groups episodes into seasons.
- Films and series: search, my list, continue watching, and the next episode starts by itself.
- Languages: shows Swedish, English and unmarked content to begin with, Swedish first. The button at the top right changes it.
- Live TV: groups, search, favourites, and it reconnects when a stream drops. The picture beside the list is silent until you turn the sound on or go full screen.
- Player: speed, picture size, audio tracks, subtitles from the stream or a file, subtitle and sound timing, an episode list, and stream info for finding out why something plays badly. Click to pause, double-click for full screen, wheel for volume.

Not in this version: a TV guide, and looking up posters and descriptions online. They come from your provider when it has them.

| Key | Does |
|---|---|
| F or F11 | Full screen |
| Esc | Leave full screen, or go back |
| Space | Pause a film |
| Left, Right | Jump 10 seconds |
| Up, Down | Volume |
| M | Sound on or off |
| , and . | Slower, faster |
| Home | From the beginning |
| I | Stream info |
| Page Up, Page Down | Previous or next channel |

## Your data

Saved in `%LOCALAPPDATA%\PurreIPTV`. The playlist and its link usually contain a password, so both are encrypted with your Windows account. Posters are cached there too, up to about 500 MB.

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

How languages are recognised is in `Languages.cs`. How M3U streams are sorted is in `LibraryBuilder.Classify`. The Xtream interface is in `Xtream.cs`.

## Parts by others

Playback uses [LibVLC](https://www.videolan.org/vlc/libvlc.html) and LibVLCSharp (LGPL 2.1 or later). The font is Archivo (SIL Open Font License, see `src/PurreIPTV.App/Assets/Fonts/OFL.txt`).
