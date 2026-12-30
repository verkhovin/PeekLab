# Contributing

Arenas, bug reports and code are all welcome. To make arenas you do not need any of this: see [your own arenas](docs/your-own-arenas.md).

By contributing, you agree that your work is published under the [AGPL-3.0](LICENSE). Only send arenas that you made yourself. Do not copy positions, text or pictures from other tools.

## Set up

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), [Node](https://nodejs.org) 22 or newer, and [just](https://just.systems), for example with `winget install Casey.Just`. On Linux also `curl` and `unzip`. `just` alone lists all commands.

| Command | What it does | Works on |
|---|---|---|
| `just dev` | Runs the panel and the web page, and reloads both when you edit | Windows, Linux |
| `just test` | Unit tests of the C# code and the web page | Windows, Linux |
| `just build` | Release build of everything, with all tests | Windows, Linux |
| `just setup` | Builds everything and creates the CS2 server from your installed game, or updates it. `-ServerDir <folder>` puts it somewhere else | Windows |
| `just deploy` | Builds and copies to the CS2 server | Windows |
| `just up` | Starts the built panel, the same as `PeekLab.cmd` | Windows |
| `just apart` | Runs this checkout next to others, with its own server, data and ports. See [below](#try-several-versions-at-the-same-time) | Windows |
| `just hud` | Compiles the panel in the game, before publishing it in the Workshop. Needs the CS2 Workshop Tools | Windows |
| `just selftest hold 50` | Plays 50 reps on the server without a person | Windows |
| `just check-arenas clear` | Checks that every bot spot of a mode comes into view | Windows |
| `just check-switch` | Checks that another mode can start during practice, and that practice starts when the game lets no bots in | Windows |
| `just check-rejoin clear` | Checks that practice goes on after the player leaves and comes back, and after a new round | Windows |
| `just package 0.1.0` | Makes the zip for players in `dist` | Windows |
| `just release 0.1.0` | Lets GitHub build a new version. See [below](#make-a-release) | Windows |

- `just dev` uses your own data in `.peeklab/data` in your user folder, unless you add `--DataDir <folder>`. When an edit needs a restart of the panel, the CS2 server also stops. Changes to the plugins still need `just deploy`.
- `just dev --EditBuiltIn` lets the editor change the built-in arenas themselves. **Save** then writes to `content/arenas`, so look at the Git diff afterwards. Without it you get a copy, like players do.
- The two checks on the server write their results to the log. Look for `SELFTEST`.
- In WSL, use a separate clone inside the Linux file system, because build output and Node packages differ per system. The CS2 server runs only on Windows.
- Without `just`, run the files in `scripts` directly.

## Try several versions at the same time

`just apart` builds this checkout and starts it with a server, data and ports of its own. It prints the page to open and what to type in the CS2 console.

- Each worktree gets its own, named after its folder: `PeekLab-server-<name>`, `PeekLab-data-<name>` and two free ports. The next start uses the same ones again. `-Name` gives another name, `-NoBuild` starts what was built last time.
- **Always use it to test a change, also when nothing else runs.** `just up`, `just deploy` and `just selftest` use the normal server on port 27015, where somebody may be playing.
- For the checks on the server: `scripts/start-server.ps1 -ServerDir <folder> -Port <port> -SelfTest 50`, with the folder and the port of this checkout.
- Stop only what you started. A server costs about 1 GB, so delete the two folders when the work is done.

## How it fits together

```
Browser  <-- web API and live updates -->  Backend  <-- live link -->  PeekLab.Core in the CS2 server
                                              |
                                              +-- starts and stops the CS2 server
                                              +-- arena, preset and settings files
```

| Folder | Contents |
|---|---|
| `src/PeekLab.Domain` | The rules, without any game code |
| `src/PeekLab.Api` | What modes are written against. Experimental |
| `src/PeekLab.Core` | The server plugin: sessions, bots, chat commands |
| `src/PeekLab.Modes.*` | Re-peek, Hold and Clear, each a plugin of its own |
| `src/PeekLab.Panel` | The backend of the control panel |
| `web` | The page of the control panel |
| `hud` | The look of the panel in the game. Players get it from a Workshop item |
| `content` | Built-in arenas, presets and the rules of the rating |
| `schemas` | JSON Schemas for arena sets, presets and packs |
| `server` | Settings of the CS2 server |
| `tests` | Unit tests |
| `scripts` | Build, deploy, and make the zip. The setup of the server itself is in `src/PeekLab.Panel/Setup` |
| `tools/arena-lab` | Makes arenas from pro matches |
| `versions.json` | Pinned versions and hashes of everything the server needs |

More to read: [the web API](docs/web-api.md), [what we learned about CS2 and its plugins](docs/cs2-notes.md), and [making arenas from pro matches](docs/making-arenas.md).

## Rules for the code

1. Modes use only `PeekLab.Api`, never `PeekLab.Core`.
2. All calls to BotController go through `IBotDriver`, and all messages in the game through `IHud`.
3. All randomness goes through `IRandom`, so that a session can be repeated with its seed.
4. Code in `PeekLab.Domain` gets the time as an input and never reads the clock.
5. The web page talks only to the backend, and only through the web API.
6. No request to the backend may contain a file path, a program or a console command. It listens only on this PC and checks the `Host` and `Origin` of every request.
7. Files from others are data. They must never be able to run anything.
8. Practice also works with chat commands alone, without the backend.
9. Versions in `versions.json` are exact, because CS2 updates often break plugins.
10. Nothing may open, read or list the running game of the user, not even to find out where it is. Do not list all programs either.
11. Building, testing and `just dev` must keep working on Windows and Linux.

Run `just test` before you send a change. If it touches the plugins, also run `just selftest` for each mode, and say what you could not test.

## Make a release

This needs write access to the repository.

1. Run `just release 0.1.0`. It checks that everything is on GitHub, and adds the version tag.
2. GitHub builds and tests the zip, and makes a draft on the Releases page. Only people with write access can see it.
3. Download the zip from the draft and try it, if possible on a PC without developer tools.
4. Scan the zip and `PeekLab.exe` on [VirusTotal](https://www.virustotal.com). Everything you upload there is shared with others. Programs without a certificate can get a false alarm: look into every alarm before you publish.
5. Press **Edit**, add the links to the scans to the notes, and press **Publish release**.

As soon as it is published, every PeekLab installs it at its next start. So `PeekLab.zip` must keep its name and its folders, because older versions look for `PeekLab\PeekLab.exe` and `PeekLab\files` in it.

The build also makes a proof that the zip comes from this code. Without it, PeekLab does not install the version. [How to check it](README.md#check-the-download).

To get only a zip, start the Release workflow by hand on the Actions page, or run `just package 0.1.0` on your PC.

After a CS2 update that breaks the plugins, change `versions.json` first.

## A mode of your own

A mode is a CounterStrikeSharp plugin that implements [`IPracticeMode`](src/PeekLab.Api/IPracticeMode.cs) and registers itself. The mode chooses who plays in a rep and says when it is won. When bots swing and how they fight is not its business.

[`PeekLab.Modes.Hold`](src/PeekLab.Modes.Hold) is a good start: one file with the rules and one that registers it. A mode that was built for another major version of the API is refused. New modes appear in the control panel by themselves.
