# Plekt for Emby

An Emby server plugin that sends playback and explicit watched or unwatched changes to [Plekt](https://github.com/Lasikiewicz/plekt).

## Requirements

Emby Server 4.9.1 or newer. The plugin is built against `MediaBrowser.Server.Core` 4.9.1.90 (`netstandard2.0`).

## Install

1. Download `Emby.Plugin.Plekt.dll` from the release.
2. Copy it into Emby's `plugins` folder (for the linuxserver.io image, `/config/plugins`).
3. Restart Emby.

Emby plugins are a single DLL. There is no archive or manifest.

## Configure

Open **Settings > Plugins > Plekt** in Emby and paste **Plekt webhook address**: the complete address from **Plekt > Settings > Media Servers > Webhooks**, including its token. Emby must be able to reach the host in that address. In Docker, `localhost` means Emby's own container, not Plekt's.

If an Emby webhook under **Settings > Notifications** already posts to the same Plekt server, turn it off. Otherwise every event arrives twice.

## What it sends

The plugin posts the same JSON shape as Emby's built-in webhook to Plekt's existing `/api/webhook` endpoint:

- `playback.start`, `playback.pause`, `playback.unpause` and `playback.stop`, every time.
- `playback.progress`, at most once every 30 seconds per play session, item and user.
- `item.markplayed` and `item.markunplayed`, only when the played flag is explicitly toggled. Playback's own user data saves are not sent.

Item ids are Emby's numeric ids and user ids are the id without dashes, the same form Emby's API uses, so Plekt recognises changes it made itself.

Delivery is best-effort: one request at a time in event order, a 5-second timeout, and no retry. If Plekt is unreachable, the first failure is logged as a warning and later ones at debug level until delivery recovers. Plekt's scheduled Emby sync remains the catch-up path. Logs never include the webhook address or its token.

## Build

```powershell
./build.ps1
```

The script builds the release DLL, runs the tests, and writes `artifacts/<version>/Emby.Plugin.Plekt.dll` with its SHA-256 checksum. To build or test only:

```powershell
dotnet build Emby.Plugin.Plekt.sln --configuration Release
dotnet test Emby.Plugin.Plekt.sln --configuration Release
```

## License

GPL-3.0-or-later. See [LICENSE](LICENSE).
