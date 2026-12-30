# Nightwave

I wanted my Discord profile to show what I was listening to on Spotify without putting my Spotify username on the card. Nightwave does that, and it puts a couple of synced lyrics under the song when it can find them.

**[Download Nightwave.exe](https://github.com/EthanBurkett/nightwave/releases/latest/download/Nightwave.exe)**

You’ll need 64-bit Windows 10 or 11 and the desktop versions of Spotify and Discord. The download includes .NET. There’s no installer or extra login.

## Getting it running

1. Open Spotify and Discord, then play a song.
2. Run `Nightwave.exe`. Open your Discord profile and look under **Activity**.
3. Click **Hide to tray** or close the window to keep it running in the background.

Right-click the tray icon to turn lyrics on or off, pause sharing, or quit. **Start with Windows** is optional. Turning it on copies Nightwave to `%LOCALAPPDATA%\Nightwave` and adds a shortcut to your Windows Startup folder.

When you pause Spotify, the card keeps the last song and its cover. Close Spotify and the card goes away. Friends can use **Open in Spotify** and **View artist** on your card. Discord hides those buttons from you on your own profile.

## It can be a little iffy

- **Wrong song?** Spotify sometimes stops updating Windows when it’s minimized. Nightwave checks the window title too. If both get stuck, opening Spotify can get things moving again.
- **No card?** Nightwave waits for cover art before sharing a track. Some songs never get a match. Also check that Discord activity sharing is enabled.
- **Lyrics a line behind?** Discord only allows about one update every four seconds. The `>` marker aims for the middle of that interval, so it can be early or late. Fast songs can skip lines. Some tracks have no synced lyrics at all.
- **Explicit lyrics?** Nightwave masks common spellings of the n-word. Other explicit content can still appear on your profile.

## What gets shared

Nightwave reads the Spotify desktop session through Windows and sends the card to Discord locally. It checks Spotify for cover art and can look up the song or album on Deezer. With lyrics on, it sends the song title, artist, album and duration to [LRCLIB](https://lrclib.net/) to find a timed match. Nightwave saves the last track and its links in `%LOCALAPPDATA%\Nightwave\last.json`.

## Building from source

With the .NET 10 SDK on Windows, run this from the repo root.

```powershell
dotnet publish src/Nightwave.csproj -c Release -o publish
```

The executable is in `publish\Nightwave.exe`. Pushing a version tag like `v1.0.1` runs the [release workflow](.github/workflows/release.yml) and attaches the executable to a GitHub release.
