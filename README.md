# PeekLab

Open source peek and aim practice for CS2, built to be extended. You run a server on your own PC and practise against bots on real maps.

**Status: milestone 1.** One mode, Re-peek, with one Mirage arena and chat commands. Next come the Hold and Clear modes, then a control panel in the browser, then a 2D arena editor. See the [build spec](SPEC.md) for the plan.

Windows only.

## Try it

You need CS2, the .NET 10 SDK and a few GB of space.

```powershell
powershell -ExecutionPolicy Bypass -File scripts\setup-server.ps1 -LinkFrom "C:\Program Files (x86)\Steam\steamapps\common\Counter-Strike Global Offensive"
powershell -ExecutionPolicy Bypass -File scripts\start-server.ps1
```

The first command makes a separate server folder that shares the big files with your game. Your game itself is not changed. Then type `connect 127.0.0.1:27015` in the CS2 console, join a team, and type `!start repeek` in chat.

| Command | Action |
|---|---|
| `!start <mode> [set]` | Start a session |
| `!stop` | End the session and show your stats |
| `!restart` | Play this rep again |
| `!next`, `!prev` | Change arena |
| `!repeat [n]` | Repeat this arena n times, or endlessly |
| `!set [setting] [value]` | Change a setting, or list them all |
| `!debug` | Show bot states, sightings, reaction timers and the seed |

## Folders

| Folder | Contents |
|---|---|
| `src/PeekLab.Api` | What modes are written against. Experimental |
| `src/PeekLab.Domain` | The rules, without any game code |
| `src/PeekLab.Core` | The server plugin |
| `src/PeekLab.Modes.Repeek` | The Re-peek mode, a plugin of its own |
| `content/arenas` | Arenas as JSON |
| `server` | Server settings |
| `tests` | Unit tests |
| `scripts` | Build, deploy, set up and start the server |
| `spikes` | Milestone 0 test plugins. Not part of PeekLab |
| `versions.json` | Pinned versions and hashes of everything the server needs |

## Develop

`scripts\build.ps1` builds everything and runs the unit tests. `scripts\deploy.ps1` also copies it to the server.

`scripts\start-server.ps1 -SelfTest 50` plays 50 reps on the server without a person, checks the cleanup, and quits. Look for `SELFTEST` in the output.

- [How to test milestone 1 in the game](docs/test-plan-1.md)
- [What we learned about CS2 and its plugins](docs/findings.md)

C# modes are normal server plugins and can run any code on your PC, so only install ones you trust. Arena files are data and cannot run anything.

## Licence

Not chosen yet. The plan is AGPL-3.0, because PeekLab uses [BotController](https://github.com/XBribo/CS2-Bot-Controller), which has that licence.
