# PeekLab

[![Tests](https://github.com/verkhovin/PeekLab/actions/workflows/test.yml/badge.svg?branch=main)](https://github.com/verkhovin/PeekLab/actions/workflows/test.yml)
[![CodeQL](https://github.com/verkhovin/PeekLab/actions/workflows/codeql.yml/badge.svg?branch=main)](https://github.com/verkhovin/PeekLab/actions/workflows/codeql.yml)

Peek and aim practice for CS2, against bots on real maps. It runs on your own PC, is free and open source, and you can make your own arenas.

**[Download PeekLab for Windows](https://github.com/verkhovin/PeekLab/releases/latest/download/PeekLab.zip)** (108 MB), then follow [Install](#install).

![A rep on Mirage: two bots on the A site, and the line that shows the route](docs/images/game.webp)

![The start page of PeekLab, with the three modes](docs/images/start.webp)

## What you can practise

| Mode | What you do |
|---|---|
| **Re-peek** | Peek a bot that holds an angle, as often as you like, then take the fight |
| **Hold** | Hold a position while hidden bots swing out |
| **Clear** | Follow a route and clear every angle. Bots hold, swing and trade each other |

- **The bots get as good as you.** Each mode has a rating. Win, and they react faster and aim better. You can also set the difficulty yourself.
- **You make your own arenas** in the browser, on any map of the game, and share them as one file.

The built-in arenas are on Mirage, Inferno, Ancient, Nuke and Dust 2.

## What you need

- Windows 10 or 11, 64-bit
- CS2, on any drive
- About 1 GB of free space on that drive. The practice server uses the big files of your game, so they are not copied

You do not need to install anything else.

## Install

1. Download [PeekLab.zip](https://github.com/verkhovin/PeekLab/releases/latest/download/PeekLab.zip). This is always the newest version. Older ones are on the [Releases page](https://github.com/verkhovin/PeekLab/releases).
2. Right-click the zip, choose **Extract All**, and pick a folder that you keep.
3. Open the new folder and double-click `PeekLab.exe`. Windows may warn you, because PeekLab has no paid certificate. You can [check the download](#check-the-download) first. If you trust it, choose **More info**, then **Run anyway**.

PeekLab opens in your browser and sets up a separate practice server. It finds your CS2 by itself, needs no internet, and is usually done within a few minutes. Your game is not changed, and it can stay open.

Everything that PeekLab makes is in one hidden folder, `.peeklab` in your user folder. To open it, paste `%USERPROFILE%\.peeklab` into the address bar of Explorer. Only when CS2 is on another drive, the server is in a hidden folder `.peeklab` directly on that drive.

## Play

1. Start `PeekLab.exe`. The control panel opens in your browser.
2. Press Start below a mode, and press **Join** when the server is ready. CS2 opens and connects.
3. Each rep waits until you move. Change arenas and settings in the browser, or type in the chat of the game.
4. When you leave the practice server, it stops by itself after about 20 seconds. Start it again from the browser when you want to play more.
5. To close PeekLab, choose **Quit PeekLab** in the menu at the top right of the page. This stops PeekLab and the practice server, but not your game.

You can close the page while you play. PeekLab keeps running as an icon by the clock, next to the other small icons of Windows. Click the icon or start `PeekLab.exe` again to get the page back. Right-click it to quit. When the page is closed and nobody is on the practice server for a few minutes, PeekLab closes by itself.

PeekLab looks for a new version each time it starts, and installs it by itself. This takes a minute or so. If you want to play right away, press **Not now**. Your arenas and ratings stay.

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
| `!hud` | Switch between the panel under the radar and plain text |

</details>

## When something does not work

- **After a CS2 update,** PeekLab updates its server by itself, when you start PeekLab or the server. Some updates break the plugins that PeekLab needs. Then you have to wait for a new version of PeekLab.
- **Something is broken:** right-click the PeekLab icon by the clock and choose **Repair**. This sets up the server again. Your arenas and ratings stay.
- **PeekLab does not update itself:** it needs internet, and must be allowed to write in its own folder. The file `peeklab.log` says why it did not work. You can always update by hand: download the new zip, unpack it to a new folder, and start `PeekLab.exe` there. Versions up to 0.3.0 can only be updated this way.
- **Anything else:** [open an issue](https://github.com/verkhovin/PeekLab/issues) with what you did and what you saw. The file `peeklab.log` in the folder `.peeklab\data` in your user folder helps to find the reason.

## Make and share arenas

Open the **Arena editor** at the top of the page and press **New arena**. [How to make a good arena, and how to share it](docs/your-own-arenas.md).

![The arena editor, with a route, bots and swing arrows](docs/images/editor.webp)

To share arenas, tick them in the list and press **Export**. You get one file, and your friends import it on the same page.

![The list of arenas, with two of them ready to export](docs/images/arenas.webp)

You can also write arenas by hand or with a program, because they are simple text files: [the arena format](docs/arena-format.md).

## Safety and your data

- **Your game stays as it is.** The plugins go only into the separate practice server. To save space, the server shares the big `.vpk` files with your game, and PeekLab only reads them.
- **Bans:** PeekLab is not a cheat. It does not change the files of your CS2, and never looks at your running game. The bots and plugins run in a separate practice server, which you join like any community server. It stops when you leave. PeekLab is not made or approved by Valve.
- **No admin rights.** PeekLab does not ask for them.
- **Internet:** PeekLab sends no data about you anywhere. At each start it asks GitHub for the newest version, and downloads it when there is one. It installs only a file that GitHub built from the code here, as in [Check the download](#check-the-download). To turn this off, start it with `PeekLab.exe --Updates false`. It also downloads a plugin again if one in the zip is missing or damaged. When you join the practice server, your game downloads the small panel under the radar from the [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3865895355), like the add-ons of community servers. It has only a layout and a style, and no program. The practice server is Valve's own CS2 program, so it may contact Steam like CS2 normally does.
- The server and the control panel can only be reached from your own PC.
- **Programs of others:** the zip has Metamod:Source, CounterStrikeSharp, MultiAddonManager and BotController, exactly as their authors published them. We check that the files are the right ones, but we did not check all of their code. The versions and hashes are in [versions.json](versions.json).
- Arenas, presets and packs are data and cannot run anything. Modes made by others are programs and can do anything on your PC, so only install ones you trust.
- Your arenas, ratings and results are in `.peeklab\data` in your user folder. Older versions had them in `PeekLab-data`. PeekLab moves that folder and the old `PeekLab-server` by itself.

### Check the download

You can make sure that your zip is the official one and that nobody changed it. Open PowerShell in the folder of the zip and run this. You do not need to install anything:

```powershell
if ((irm "https://api.github.com/repos/verkhovin/PeekLab/attestations/sha256:$((Get-FileHash PeekLab.zip).Hash)").attestations) { "Download verified: this is an official PeekLab release." }
```

If you see **Download verified**, your zip is exactly the file that GitHub built from the code that you see here. If you see an error with **404** or **Not Found**, the zip is not an official one, or the download was damaged. Delete it and download it again from this page. If it also says **Cannot find path**, PowerShell is not in the folder of the zip. This works for every version after 0.1.0.

<details>
<summary>Check the signature too</summary>

The command above asks GitHub if it knows your zip. To also check the signature on your own PC, install the [GitHub CLI](https://cli.github.com), sign in with `gh auth login`, and run this:

```powershell
gh attestation verify PeekLab.zip --repo verkhovin/PeekLab
```

</details>

Did you find a security problem? [Report it privately](SECURITY.md).

### Remove PeekLab

To remove PeekLab, close it and delete its folder and `.peeklab` in your user folder. To keep your arenas and ratings, delete only `server` in `.peeklab`. If CS2 is on another drive, also delete `.peeklab` there.

## Help to build it

See [CONTRIBUTING](CONTRIBUTING.md).

## Licence and credits

PeekLab is free software under the [AGPL-3.0](LICENSE).

- It uses [Metamod:Source](https://www.metamodsource.net), [CounterStrikeSharp](https://github.com/roflmuffin/CounterStrikeSharp), [MultiAddonManager](https://github.com/Source2ZE/MultiAddonManager) and [BotController](https://github.com/XBribo/CS2-Bot-Controller). They are in the zip, unchanged and with their own licences.
- The positions of the arenas come from the [OpenCS2 dataset](https://huggingface.co/datasets/blanchon/opencs2_dataset_demo) (CC BY 4.0), with demos from HLTV.org.
- PeekLab is not connected to Valve. The pictures of the modes are our own renderings of CS2, but the maps and the characters in them belong to Valve, and so do the map pictures in the editor, so the licence above does not cover them.
