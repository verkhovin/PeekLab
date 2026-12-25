# PeekLab

Open source peek and aim practice for CS2, built to be extended.

**Status: milestone 0.** There is nothing to play yet. This repository holds the [build spec](SPEC.md) and small test plugins ("spikes") that check whether the idea works in the game.

- [What we know so far](docs/findings.md)
- [How to test milestone 0](docs/test-plan-0.md)

Windows only.

## Build

You need the .NET 10 SDK.

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-spikes.ps1
```

This downloads the BotController API file, builds both spike plugins and runs the unit tests.

## Folders

| Folder | Contents |
|---|---|
| `spikes/BotSpike` | Bot strafing, stopping, aiming, shooting and line of sight |
| `spikes/HudSpike` | One clickable panel, plus its layout for a Workshop addon |
| `spikes/tests` | Unit tests for the aiming and movement math |
| `scripts` | Build the spikes, and set up and start a test server |
| `versions.json` | Pinned versions and hashes of everything the server needs |

## Licence

Not chosen yet. The plan is AGPL-3.0, because PeekLab uses [BotController](https://github.com/XBribo/CS2-Bot-Controller), which has that licence.
