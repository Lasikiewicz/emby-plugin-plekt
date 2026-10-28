# Plekt for Emby

An Emby server plugin that sends playback and explicit watched or unwatched changes to [Plekt](https://github.com/Lasikiewicz/plekt). No Emby Premiere subscription is required.

This is a beta plugin installed manually; it is not in Emby's plugin catalog.

## Requirements

Runtime-tested on Emby Server **4.10.1.0**. Other server versions have not been runtime-verified. The plugin is built against `MediaBrowser.Server.Core` 4.9.1.90 (`netstandard2.0`).

## Install

1. Open [Releases](https://github.com/Lasikiewicz/emby-plugin-plekt/releases) and download `Emby.Plugin.Plekt.dll` from the newest beta. The initial version is [v0.1.0.1](https://github.com/Lasikiewicz/emby-plugin-plekt/releases/tag/v0.1.0.1).
2. Copy the DLL into Emby's `plugins` folder. For the linuxserver.io Docker image this is `/config/plugins` inside the container; otherwise use the `plugins` folder in Emby's program data directory.
3. Restart **Emby Server**, then confirm **Plekt** appears under **Settings > Plugins**.

Emby plugins are a single DLL. There is no archive or manifest.

Each release includes `Emby.Plugin.Plekt.dll.sha256`. To verify a download in PowerShell, run `Get-FileHash ./Emby.Plugin.Plekt.dll -Algorithm SHA256` and compare it with the value in the checksum file.

## Configure

Open **Settings > Plugins > Plekt** in Emby and paste **Plekt webhook address**: the complete address from **Plekt > Settings > Media Servers > Webhooks**, including its token. Emby must be able to reach the host in that address. In Docker, `localhost` means Emby's own container, not Plekt's.

If an Emby webhook under **Settings > Notifications** already posts to the same Plekt server, turn it off. Otherwise every event arrives twice.

Play and pause a movie or episode, then check Plekt's **Sync Activity** for incoming Emby events. If none arrive, confirm the saved address includes its token and is reachable from Emby. Delivery failures appear in Emby's server log without exposing the address or token.

To update, replace the DLL with a newer release and restart Emby Server. To remove the plugin, uninstall it from Emby's plugin settings or delete the DLL, then restart Emby Server. Emby retains its saved plugin settings.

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

The script requires the .NET SDK and the .NET 8 runtime for the test project. It builds the release DLL, runs the tests, and writes `artifacts/<version>/Emby.Plugin.Plekt.dll` with its SHA-256 checksum. To build or test only:

```powershell
dotnet build Emby.Plugin.Plekt.sln --configuration Release
dotnet test Emby.Plugin.Plekt.sln --configuration Release
```

## License

GPL-3.0-or-later. See [LICENSE](LICENSE).
