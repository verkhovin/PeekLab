# PeekLab

Open source peek and aim practice for CS2, built to be extended. You run a server on your own PC and practise against bots on real maps.

**Status: milestone 4, first part.** Three modes with arenas on Mirage made from pro matches, a control panel in the browser, a rating for each mode that sets the difficulty, and a 2D arena editor. Next, the editor will work together with the running server. See the [build spec](SPEC.md) for the plan.

Windows only to play. You can also develop on Linux.

## Try it

You need CS2, the .NET 10 SDK, [Node](https://nodejs.org) 22 or newer, and a few GB of space.

```powershell
powershell -ExecutionPolicy Bypass -File scripts\setup-server.ps1 -LinkFrom "C:\Program Files (x86)\Steam\steamapps\common\Counter-Strike Global Offensive"
```

This makes a separate server folder that shares the big files with your game. Your game itself is not changed.

Then double-click `PeekLab.cmd`. The control panel opens in your browser. Press Start below a mode, and press Join when the server is ready. Each rep waits until you move.

| Mode | What you do | Arenas |
|---|---|---|
| `repeek` | Peek a bot that holds an angle, as often as you like, then take the fight | 11 |
| `hold` | Hold a position while hidden bots swing out. In two arenas, a second bot trades the first | 13 |
| `clear` | Follow the blue line and clear every angle. About half of the bots swing, trade kills and come out together | 7 |

The positions come from 35 pro matches in the [OpenCS2 dataset](https://huggingface.co/datasets/blanchon/opencs2_dataset_demo) (CC BY 4.0, demos from HLTV.org). [How they were made, and how to do another map](docs/making-arenas.md).

To make your own arenas, open the Library and press New arena. The editor works for every map of your server, also while the server is off. [What you decide, and what the bots do by themselves](docs/your-own-arenas.md).

Playing also works in chat, and without the panel if you start the server with `scripts\start-server.ps1`:

| Command | Action |
|---|---|
| `!start <mode> [set] [arena,arena]` | Start a session |
| `!stop` | End the session and show your stats |
| `!restart` | Play this rep again |
| `!next`, `!prev` | Change arena |
| `!map <name>` | Change the map while the server runs |
| `!repeat [n]` | Repeat this arena n times, or endlessly |
| `!set [setting] [value]` | Change a setting, or list them all |
| `!reset [setting]` | Undo `!set` for one setting, or for all |
| `!preset [name]` | Use Easy, Normal, Hard, your own preset, or `rating` |
| `!debug` | Show bot states, sightings, reaction timers and the seed |

## Folders

| Folder | Contents |
|---|---|
| `src/PeekLab.Api` | What modes are written against. Experimental |
| `src/PeekLab.Domain` | The rules, without any game code |
| `src/PeekLab.Core` | The server plugin |
| `src/PeekLab.Modes.*` | Re-peek, Hold and Clear, each a plugin of its own |
| `src/PeekLab.Panel` | The backend of the control panel |
| `web` | The page of the control panel |
| `content` | Built-in arenas and presets as JSON |
| `schemas` | JSON Schemas for arena sets, presets and packs |
| `server` | Server settings |
| `tests` | Unit tests |
| `justfile` | Commands for developers |
| `scripts` | Build, deploy, set up and start the server |
| `tools/arena-lab` | Makes arenas from pro matches |
| `spikes` | Milestone 0 test plugins. Not part of PeekLab |
| `versions.json` | Pinned versions and hashes of everything the server needs |

## Develop

Install [just](https://just.systems), for example with `winget install Casey.Just`. It works in PowerShell and in Git Bash. `just` alone lists all commands.

| Command | What it does | Works on |
|---|---|---|
| `just dev` | Runs the panel and the web page, and reloads both when you edit | Windows, Linux |
| `just test` | Unit tests of the C# code and the web page | Windows, Linux |
| `just build` | Release build of everything, with all tests | Windows, Linux |
| `just setup` | Creates the CS2 server from your installed game, or updates it | Windows |
| `just deploy` | Builds and copies to the CS2 server | Windows |
| `just up` | Starts the built panel, like `PeekLab.cmd` | Windows |
| `just selftest hold 50` | Plays 50 reps on the server without a person | Windows |
| `just check-arenas clear` | Checks that every bot spot of a mode comes into view | Windows |

`just dev` uses your own `PeekLab-data`, unless you add `--DataDir <folder>`. When an edit needs a restart of the panel, the CS2 server also stops. Changes to the plugins still need `just deploy`.

On Linux you need the .NET 10 SDK, Node 22 or newer, `curl` and `unzip`. In WSL, use a separate clone inside the Linux file system, because build output and Node packages differ per system. The CS2 server does not run on Linux yet.

Without `just`, use the scripts: `scripts\build.ps1` builds everything and runs the unit tests. `scripts\deploy.ps1` also copies it to the server.

`scripts\start-server.ps1 -SelfTest 50 -Mode hold` plays 50 reps on the server without a person, checks the cleanup, and quits. `-CheckArenas -Mode clear` checks that every bot spot of a mode comes into view. Look for `SELFTEST` in the output.

- How to test [the control panel](docs/test-plan-3.md), [the rating](docs/test-plan-3b.md) and [the editor](docs/test-plan-4.md)
- [How to test the changes after the first play test](docs/test-plan-4b.md)
- [UX review: what players practise and what to improve next](docs/ux-review.md)
- [Making arenas from pro matches](docs/making-arenas.md), and [how to test the new Mirage arenas](docs/test-plan-5.md)
- [The web API](docs/web-api.md)
- [What we learned about CS2 and its plugins](docs/findings.md)

C# modes are normal server plugins and can run any code on your PC, so only install ones you trust. Arenas, presets and packs are data and cannot run anything.

The control panel listens only on your own PC, and other websites cannot use it. Your arenas, drafts, presets, ratings, results and its secret are in `PeekLab-data` in your home folder. Do not share `secrets.json`.

## Licence

Not chosen yet. The plan is AGPL-3.0, because PeekLab uses [BotController](https://github.com/XBribo/CS2-Bot-Controller), which has that licence.

## Pictures

The pictures of the modes in `web/src/art` are our own renderings of CS2, but the map and the characters in them belong to Valve. PeekLab is not connected to Valve.
