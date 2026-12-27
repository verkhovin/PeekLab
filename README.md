# PeekLab

Peek and aim practice for CS2, against bots on real maps. It runs on your own PC, is free and open source, and you can make your own arenas.

![The start page of PeekLab, with the three modes](docs/images/start.webp)

## What you can practise

| Mode | What you do | Arenas on Mirage |
|---|---|---|
| **Re-peek** | Peek a bot that holds an angle, as often as you like, then take the fight | 11 |
| **Hold** | Hold a position while hidden bots swing out | 13 |
| **Clear** | Follow a route and clear every angle. Bots hold, swing and trade each other | 7 |

- **The bots get as good as you.** Each mode has a rating. Win, and they react faster and aim better. You can also set the difficulty yourself.
- **The positions come from pro matches,** 35 of them.
- **You make your own arenas** in the browser, on any map of the game, and share them as one file.

Only Mirage has arenas so far.

## What you need

- Windows 10 or 11, 64-bit
- CS2, installed on the same drive as your user folder, usually `C:`
- About 5 GB of free space

There is no ready-made download yet, so for now you also need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and [Node](https://nodejs.org) 22 or newer.

## Install

1. Get the files: press **Code** on this page, then **Download ZIP**, and unpack it to a folder that you keep.
2. Close CS2.
3. Open PowerShell in that folder and run this. If your CS2 is somewhere else, change the path.

```powershell
powershell -ExecutionPolicy Bypass -File scripts\setup-server.ps1 -LinkFrom "C:\Program Files (x86)\Steam\steamapps\common\Counter-Strike Global Offensive"
```

This makes a separate server in the folder `PeekLab-server`, which shares the big files with your game. Your game itself is not changed.

## Play

1. Double-click `PeekLab.cmd`. The control panel opens in your browser. Keep the PeekLab window open while you play.
2. Press Start below a mode, and press **Join** when the server is ready. CS2 opens and connects.
3. Each rep waits until you move. Change arenas and settings in the browser, or type in the chat of the game.

<details>
<summary>Chat commands</summary>

| Command | Action |
|---|---|
| `!start <mode> [set] [arena,arena]` | Start a session. The modes are `repeek`, `hold` and `clear` |
| `!stop` | End the session and show your stats |
| `!restart` | Play this rep again |
| `!next`, `!prev` | Change arena |
| `!map <name>` | Change the map while the server runs |
| `!repeat [n]` | Repeat this arena n times, or endlessly |
| `!set [setting] [value]` | Change a setting, or list them all |
| `!reset [setting]` | Undo `!set` for one setting, or for all |
| `!preset [name]` | Use Easy, Normal, Hard, your own preset, or `rating` |

</details>

## When something does not work

- **After a CS2 update,** close CS2 and PeekLab and run the command from Install again. Your arenas and ratings stay. Some updates break the plugins that PeekLab needs. Then it only works again after PeekLab was updated too.
- **"Hard links need both folders on one drive":** CS2 is on another drive than your user folder. PeekLab cannot use it from there yet.
- **Anything else:** [open an issue](https://github.com/verkhovin/PeekLab/issues) with what you did and what you saw.

## Make and share arenas

Open the Library and press **New arena**. [How to make a good arena, and how to share it](docs/your-own-arenas.md).

You can also write arenas by hand or with a program, because they are simple text files: [the arena format](docs/arena-format.md).

## Safety and your data

- The server and the control panel can only be reached from your own PC.
- Arenas, presets and packs are data and cannot run anything. Modes made by others are programs and can do anything on your PC, so only install ones you trust.
- Your arenas, ratings and results are in `PeekLab-data` in your user folder. Do not share the file `secrets.json` in it.

To remove PeekLab, delete its folder and `PeekLab-server`. Delete `PeekLab-data` too if you do not want to keep your arenas and ratings.

## Help to build it

See [CONTRIBUTING](CONTRIBUTING.md).

## Licence and credits

PeekLab is free software under the [AGPL-3.0](LICENSE).

- It uses [Metamod:Source](https://www.metamodsource.net), [CounterStrikeSharp](https://github.com/roflmuffin/CounterStrikeSharp) and [BotController](https://github.com/XBribo/CS2-Bot-Controller). The setup downloads them from their own sites.
- The positions of the arenas come from the [OpenCS2 dataset](https://huggingface.co/datasets/blanchon/opencs2_dataset_demo) (CC BY 4.0), with demos from HLTV.org.
- PeekLab is not connected to Valve. The pictures of the modes are our own renderings of CS2, but the map and the characters in them belong to Valve, so the licence above does not cover them.
