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

The webhook address is optional. Starting with **v0.1.3** you can save the settings without one, for example when only people you share the server with use Plekt. They still get their events through [Events for users' own Plekt](#events-for-users-own-plekt). With no address set, Emby's log notes it once after each start, not once per event.

To send other people's activity to their own Plekt accounts, first connect each person's Plekt account to their Emby user. Then, on the plugin settings page, choose that person in **Additional user 1** and paste the complete webhook address from their Plekt account into **Additional user 1 webhook address**. Up to five additional users are supported. Each additional address receives only its own user's events; the main address keeps its existing behavior. Keep these addresses private: they contain webhook tokens.

People you share this server with do not need either of these. Starting with **v0.1.3**, their own Plekt can read their events straight from the plugin (see [Events for users' own Plekt](#events-for-users-own-plekt)). This is on by default; to turn it off, clear **Let users' own Plekt read their playback events** on the plugin settings page.

If an Emby webhook under **Settings > Notifications** already posts to the same Plekt server, turn it off. Otherwise every event arrives twice.

Play and pause a movie or episode, then check Plekt's **Sync Activity** for incoming Emby events. If none arrive, confirm the saved address includes its token and is reachable from Emby. Delivery failures appear in Emby's server log without exposing the address or token.

To update, replace the DLL with a newer release and restart Emby Server. To remove the plugin, uninstall it from Emby's plugin settings or delete the DLL, then restart Emby Server. Emby retains its saved plugin settings.

## What it sends

The plugin posts the same JSON shape as Emby's built-in webhook to Plekt's existing `/api/webhook` endpoint:

- `playback.start`, `playback.pause`, `playback.unpause` and `playback.stop`, every time.
- `playback.progress`, at most once every 30 seconds per play session, item and user.
- `item.markplayed` and `item.markunplayed`, only when the played flag is explicitly toggled. Playback's own user data saves are not sent.

Item ids are Emby's numeric ids and user ids are the id without dashes, the same form Emby's API uses, so Plekt recognises changes it made itself.

Starting with **v0.1.1**, payloads also include an optional versioned `LibraryContext` object (`Version: 1`, `ServerId`, `ItemId`, `LibraryId`, `LibraryIds`, `LibraryName`, `CollectionType`, `ResolutionStatus`) and `Server.Id`, resolved from Emby's `ILibraryManager.GetCollectionFolders` API with short-lived caching and cache invalidation on library changes. This lets Plekt enforce its monitored-library selection without an extra API lookup per event. Library selection stays centralized in Plekt (**Settings > Media Servers**); the plugin does not keep a separate library filter. Older Plekt servers safely ignore the extra fields, and newer Plekt servers fall back to Emby's `/Items/{id}/Ancestors` API for older plugin builds or Emby's built-in webhook.

Starting with **v0.1.2**, every payload also includes `PluginVersion`, the plugin's own version (for example `0.1.2.0`), so Plekt can tell you when a newer plugin release is available. Older Plekt servers ignore it.

Delivery is best-effort: one request at a time in event order, a 5-second timeout, and no retry. If Plekt is unreachable, the first failure is logged as a warning and later ones at debug level until delivery recovers. Plekt's scheduled Emby sync remains the catch-up path. Logs never include the webhook address or its token.

## Events for users' own Plekt

Starting with **v0.1.3**, someone you share this Emby server with can run their own Plekt, signed in as their own Emby user, and get their playback and watched changes within seconds. Nobody sets anything up: no webhook address and no **Additional user** row. Their Plekt connects to Emby and asks for new events, so Emby never needs to reach their Plekt machine.

- The plugin keeps each user's recent events in memory: at most 200 events and nothing older than 15 minutes. They are not saved to disk and are gone after Emby restarts.
- The events are the same ones the webhook sends, with the same content: start, pause, unpause, stop, progress at most every 30 seconds, and explicit watched or unwatched changes.
- **Privacy:** each Emby user can read only their own events. A request must be signed in as an Emby user; a server API key without a user is refused. The response never includes webhook addresses or tokens.
- The server owner can turn this off by clearing **Let users' own Plekt read their playback events** on the plugin settings page. While it is off, the plugin keeps no events and the endpoint only reports that it is off.
- Webhook delivery is unchanged and works the same whether this is on or off.

For Plekt developers, the endpoint is `GET /Plekt/Events?after=<seq>&wait=<seconds>` on Emby's usual API address, authenticated with the caller's own Emby access token (`X-Emby-Token` header or `api_key`). It returns events newer than `after` for the signed-in user only. If there are none, it waits up to `wait` seconds (0 to 25, default 0) for one. The response is:

```json
{
  "enabled": true,
  "pluginVersion": "0.1.3.0",
  "serverId": "<Emby server ID>",
  "bootId": "<random ID for this plugin load>",
  "latestSeq": 42,
  "gap": false,
  "events": [{ "seq": 42, "payload": { "Event": "playback.pause", "...": "the webhook payload" } }]
}
```

`seq` numbers rise for the life of one plugin load. `latestSeq` is the newest number among the caller's own events (0 when there are none). `bootId` changes when Emby restarts; an `after` value from an earlier load returns everything still kept for that user. `gap` is true when some of the caller's events newer than `after` may be missing: the 200-event or 15-minute limit dropped them, the owner switched the feed off in between, or `after` came from an earlier load while events exist. Because `seq` numbers are shared by all users, a reader cannot spot missing events from the numbers alone. Each user may have at most 4 waiting requests, and the server at most 100; beyond that the plugin answers HTTP 429 with `Retry-After: 5` instead of waiting. A request with `wait=0` is never refused. When the owner turned the feed off, the response is `{ "enabled": false, "pluginVersion": "...", "serverId": "..." }`. Older plugin versions answer 404.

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
