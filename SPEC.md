# PeekLab: build spec

Name: **PeekLab**. Tagline: open source peek and aim practice for CS2, built to be extended.
Spec version: 0.4, 25 December 2026.

## 1. What we are building

An open source practice tool for Counter-Strike 2 that people run on their own PC. The player joins a local server, opens an in-game menu, picks a mode, and trains against bots on real maps.

It ships as a **core** plus three **modes**: Re-peek, Hold and Clear. The community can add arenas, presets and new modes without changing the core.

### Goals for v1

- Three modes that feel good to play on Mirage
- An in-game editor for making arenas, with no config editing
- A clickable in-game menu and a live HUD
- One-script install on Windows
- A mod API that the three built-in modes also use

### Not in v1

- Linux support, including Docker and Linux builds or tests
- Hosted servers, accounts, payments, a web dashboard
- Automatic difficulty (Elo or "smart" mode)
- Grenade practice, retakes, demo playback
- Arena suggestions from pro match demos (planned later, see section 14)
- Multiplayer. Design for one human, but key all state by player slot so a second player can be added later.

### Originality

Do not copy arenas, bot positions, text, names, logos or UI artwork from Refrag or any other product. All arenas are made by us or by contributors.

## 2. Terms

| Term | Meaning |
|---|---|
| Arena | One practice situation: where the player starts and where bots can appear |
| Arena set | A JSON file with arenas for one map and one mode |
| Bot spot | A place in an arena where a bot can stand, plus how it may swing |
| Swing | A bot stepping sideways out of cover to fight |
| Jiggle | A quick step out and straight back |
| Rep | One attempt at an arena, from spawn to success or failure |
| Preset | A JSON file that changes a mode's settings |
| Metamod | The loader that lets a CS2 server run plugins |
| CounterStrikeSharp (CSS) | The framework for writing CS2 server plugins in C# |
| Panorama | CS2's own UI system, using XML layouts and CSS-like styles |
| Workshop addon | Files that Steam delivers to players, needed here for the UI layout |

## 3. Technical stack

| Part | Choice | Notes |
|---|---|---|
| Server | CS2 dedicated server on Windows 10 or 11, 64-bit | Windows only. Use the Windows build of every dependency |
| Plugin framework | CounterStrikeSharp 1.0.381 or newer | Targets .NET 10. The custom HUD API needs 1.0.374 or newer |
| Bot control | BotController (XBribo/CS2-Bot-Controller) | Native Metamod plugin with a C# API. AGPL-3.0 |
| UI | `custom_hud_layout` through CSS | Evaluate `nvmxre/cs2-ui-kit` (MIT) before writing our own wrapper |
| UI delivery | MultiAddonManager | Makes players download our Workshop addon |
| Data | JSON through System.Text.Json | No database in v1 |
| Tests | xUnit | For everything that does not need the game |

Pin exact versions of every dependency in `versions.json`. CS2 updates often break plugins, so the installer must install a set known to work together, not "latest".

**Licence:** BotController is AGPL-3.0, so the plan is to release this project under AGPL-3.0 too. The project owner should confirm this before the first public release.

### Facts already checked in the documentation

BotController:

- `StartUsercmdMovement`, `UpdateUsercmdMovement` and `CancelUsercmdMovement` drive movement, clamped to `[-1, 1]`.
- `InjectUsercmd` presses buttons using engine masks such as `PlayerButtons.Attack`. Duration is in milliseconds. It returns a token, or `-1` on failure.
- `Lock` with `Aim` or `All` pauses parts of the bot AI. Physics keeps running.
- The shared API key is `botcontroller:api`.
- No standalone view angle API is documented.
- Engine calls must run on the main thread.

Custom HUD:

- Only panels, labels, images and buttons are supported. There is no client-side scripting.
- The server cannot send new layouts. It can set text and toggle style classes on a layout the player already has.
- The server cannot set widths directly. Progress bars need a fixed set of classes such as `w0` to `w20`.
- `cs2-ui-kit` documents text going blank after a player joins on some versions, with a rebuild about 1.5 seconds after full connect as the workaround.

### Not verified, do not assume

These are answered by the spikes in milestone 0:

- How to turn a bot's aim smoothly toward a point
- How to test line of sight between a bot and the player
- Whether injected movement looks like a natural CS2 strafe, including counter-strafing
- Whether a dedicated server and the game can share one set of game files on the same PC

If an API is not found in the docs or source, say so and stop. Never invent a method name.

## 4. Architecture

```
PeekLab.Domain      Pure C#. Arena models, validation, randomizer, state
                    machines, scoring. No CSS reference. Fully unit tested.
PeekLab.Api         Interfaces and types that modes and mods use.
PeekLab.Core        CSS plugin. Loads arenas, runs sessions, controls bots,
                    owns commands, UI and editor.
PeekLab.Modes.*     Re-peek, Hold, Clear. Each is a separate CSS plugin.
hud/                Panorama layouts and styles for the Workshop addon.
content/            Arena sets and presets.
installer/          PowerShell scripts.
```

Rules:

1. Modes reference `PeekLab.Api` only, never `PeekLab.Core`.
2. All BotController calls go through one interface, `IBotDriver`. Nothing else touches it, so it can be replaced.
3. All HUD calls go through one interface, `IHud`.
4. All randomness goes through one seeded `IRandom`. Log the seed for every rep so that bugs can be reproduced.
5. Domain code takes time as an input. It never reads the system clock.

## 5. Arena format

One file per arena set, at `content/arenas/<map>/<mode>/<name>.json`.

```json
{
  "formatVersion": 1,
  "id": "mirage-repeek-starter",
  "name": "Mirage starter",
  "author": "your-name",
  "map": "de_mirage",
  "mode": "repeek",
  "arenas": [
    {
      "id": "example-01",
      "name": "Example arena",
      "playerSpawns": [
        { "pos": [0.0, 0.0, 0.0], "yaw": 90.0, "pitch": 0.0 }
      ],
      "botSpots": [
        {
          "id": "a",
          "pos": [100.0, 200.0, 0.0],
          "yaw": 270.0,
          "stance": "stand",
          "swing": {
            "directions": ["left"],
            "styles": ["wide", "jiggle"],
            "minDelayMs": 300,
            "maxDelayMs": 1500,
            "maxDistance": 96.0
          },
          "weight": 1.0,
          "jitterRadius": 8.0
        }
      ],
      "route": [],
      "overrides": {}
    }
  ]
}
```

The coordinates above are made up. Real ones come from the editor.

Field rules:

- `pos` is the player origin at the feet, in map units.
- `swing: null` means a static bot.
- `directions` are `left` and `right` from the bot's own point of view.
- `styles` are `wide` (step out and fight) and `jiggle` (step out and back).
- `maxDistance` limits how far the bot moves from its spot.
- `weight` is how often the spot is picked compared with the others.
- `jitterRadius` moves the bot slightly at random. Skip the shift if the new place is blocked.
- `route` is an ordered list of `{ "pos": [x, y, z], "radius": n, "activates": ["botSpotId"] }`. Only Clear uses it.
- `overrides` can replace any mode setting for this arena.

Validation:

- Reject a file with an unknown `formatVersion`, a duplicate ID, no player spawn, no bot spots, a minimum above its maximum, or a `route` entry pointing to a missing spot.
- Unknown extra fields give a warning, not an error.
- One bad file must never stop the others from loading.
- Errors name the file, the arena and the field.
- Ship a JSON Schema file so that editors and CI can check contributions.

## 6. Settings and presets

Settings are resolved in this order, where later wins:

`mode defaults -> preset -> arena overrides -> what the player changed in the menu`

| Setting | Default | Meaning |
|---|---|---|
| `reactionMs` | 450 | Delay from first seeing the player to the first shot |
| `repeekReactionMs` | 250 | The same, for later sightings in the same rep |
| `reactionSpreadMs` | 60 | Random plus or minus added to each reaction |
| `aimErrorDeg` | 1.0 | Random aim error, in degrees |
| `botCount` | per mode | Number of bots in a rep |
| `maxActiveSwingers` | 1 | How many bots may swing at once |
| `swingMinMs`, `swingMaxMs` | 350, 900 | How long a wide swing lasts |
| `jiggleMinMs`, `jiggleMaxMs` | 120, 250 | How long a jiggle lasts |
| `jiggleChance` | 0.25 | Chance of a jiggle when both styles are allowed |
| `headshotOnly` | false | Only headshots damage bots |
| `playerWeapon` | `ak47` | Weapon given to the player |
| `botWeapon` | `ak47` | Weapon given to bots |
| `repeatCount` | 1 | Reps of the same arena before moving on. 0 means endless |
| `shuffleArenas` | true | Random arena order |

These numbers are starting guesses, not measured values. Keep them all in config, because they will be tuned by playing.

Difficulty presets for v1: Easy, Normal, Hard. They change only reaction, aim error and swing timing.

Preset example:

```json
{
  "formatVersion": 1,
  "id": "pistol-repeek",
  "name": "Pistol Re-peek",
  "mode": "repeek",
  "settings": { "playerWeapon": "usp_silencer", "reactionMs": 380 }
}
```

## 7. Session flow

```
Idle -> Loading -> Countdown -> Live -> Result -> (next rep) Loading
                                  |
                                  +-> Stopped -> Idle
```

- **Loading:** remove old bots, pick the arena, choose spots, spawn bots, place the player, reset health, ammo and utility.
- **Countdown:** short freeze, 500 ms by default. Skipped when restarting the same arena.
- **Live:** the mode is in control.
- **Result:** record stats and show the outcome for about 400 ms.
- **Stopped:** remove bots, restore server settings and close the HUD.

Requirements:

- From death or clear to the next live rep should take under 1.5 seconds. Fast restarts matter more than any visual polish.
- Map change, disconnect, plugin reload or an exception must always clean up bots, timers and injected input.
- Stop CS2's normal round logic from ending the session. No round timer, no bomb, no automatic team balance.

## 8. Bot behaviour

Each bot runs one state machine:

```
Hidden -> Swinging -> Fighting -> Returning -> Hidden
   |          |           |
   +----------+-----------+-> Dead
```

Static bots start in `Holding` instead of `Hidden`, and go to `Fighting` when they see the player.

### Swinging

1. Wait a random time between `minDelayMs` and `maxDelayMs`.
2. Pick a direction and style from what the spot allows.
3. Strafe with injected movement. Do not teleport the bot during a swing.
4. For a wide swing, counter-strafe to stop before shooting. Counter-strafing means briefly pressing the opposite direction to stop quickly.
5. For a jiggle, return to the spot at once without shooting.
6. If the bot is stuck, or goes past `maxDistance`, return it to the spot and log a warning with the arena and spot IDs.

### Seeing and shooting

1. Check line of sight from the bot's eyes to the player's head and chest at a fixed rate.
2. The first sighting in a rep uses `reactionMs`. Later ones, after the player was fully hidden for at least 150 ms, use `repeekReactionMs`.
3. If the player hides before the reaction time ends, cancel the shot.
4. Aim at the head or chest with `aimErrorDeg` added. Turn over several ticks, do not snap.
5. Fire with injected attack input so that the normal game handles bullets, recoil and damage.
6. A bot must never react to a player it cannot see.

## 9. Modes

| Display name | ID in JSON and commands | C# project |
|---|---|---|
| Re-peek | `repeek` | `PeekLab.Modes.Repeek` |
| Hold | `hold` | `PeekLab.Modes.Hold` |
| Clear | `clear` | `PeekLab.Modes.Clear` |

Use the display name in the UI and docs, and the ID everywhere in code and files.

### 9.1 Re-peek (build first)

**Trains:** jiggling to gather information, then taking the fight properly.

- The player starts behind cover.
- One bot appears at a random spot from the arena's pool. It is static and holds an angle.
- The player can peek as many times as they like. The first sighting gives the slower reaction, later ones the faster reaction.
- **Success:** the bot dies. **Failure:** the player dies.
- Avoid the same spot twice in a row when there is more than one.
- **Stats:** success rate, number of peeks before the kill, time exposed to the bot, first-bullet accuracy.

### 9.2 Hold

**Trains:** holding angles and reacting to peeks.

- The player spawns in a defensive position with a small allowed area. Leaving it for more than 2 seconds shows a warning, then restarts the rep.
- `botCount` bots (default 4) start hidden and swing at random times, up to `maxActiveSwingers` at once.
- A bot that survives its swing hides and can swing again.
- **Success:** all bots dead. **Failure:** the player dies.
- **Stats:** kills, deaths, headshot rate, average time from a bot being visible to the kill, multi-kill reps.

### 9.3 Clear

**Trains:** clearing a path while some enemies peek.

- The player follows a `route` of zones. An optional line on the ground shows the path.
- Most bots are static. Around 30% swing, picked only from spots that have swing data.
- Swinging bots become active when the player enters the zone that lists them.
- Each rep uses a random share of the spots, 70% by default, so the player has to clear every angle.
- **Success:** the last zone is reached with all spawned bots dead. **Failure:** the player dies.
- **Stats:** clear time, bots killed, spots where the player died, first-bullet accuracy.

## 10. In-game UI

The UI is a set of generic pieces that the server fills in. Do not build a layout for one specific mode, because a new layout means republishing the Workshop addon.

Pieces:

- A title and subtitle
- A grid of 12 cards, each with a title, a description line, a selected state and a hidden state, plus previous and next page buttons
- 10 settings rows, each with a label, a value, and minus and plus buttons
- A HUD strip with 6 label and value pairs
- One large result message
- Toast messages, meaning small notices that disappear by themselves
- An editor toolbar with 8 buttons and a status line

Screens:

1. **Main menu:** mode, then map and arena set, then preset, then Start.
2. **Settings:** the rows from section 6.
3. **Live HUD:** arena name, rep number, success rate, and the mode's own stats.
4. **Pause:** resume, restart arena, next arena, settings, stop.
5. **Editor:** see section 11.

Rules:

- Everything in the menu also has a chat command, so the tool still works if the addon fails to load.
- If the addon is missing, print one clear chat message explaining it.
- Send an update only when a value changes.
- Use original styling. Do not copy Refrag's.

Commands:

| Command | Action |
|---|---|
| `!menu` | Open the menu |
| `!start <mode> [set]` | Start a session |
| `!stop` | End the session |
| `!next`, `!prev` | Change arena |
| `!restart` | Restart this rep |
| `!repeat <n>` | Repeat this arena n times. No number means endless |
| `!set <setting> <value>` | Change a setting |
| `!edit` | Open the editor |

## 11. Arena editor

Creating a simple arena should take under two minutes.

1. `!edit` starts editing. The player can fly and cannot die.
2. "New arena" asks for the mode and creates a draft.
3. "Set player spawn" uses the player's current position and view.
4. "Add bot" uses the player's current position and view. The player then picks static, left, right or both.
5. For Clear, "Add zone" places a route zone at the player's position.
6. Aiming at a marker selects it. A selected item can be moved here, turned, copied or deleted.
7. "Test" starts the arena at once. Stopping returns to the editor with nothing lost.
8. "Save" validates and writes the JSON file.

Also required:

- Visible markers for spawns, bots, swing directions and zones
- Undo for at least the last 20 actions
- Autosave of the draft every 30 seconds
- A warning when a bot can see the player spawn at the start, since most arenas should not begin that way
- Files saved in a user folder, so updates never overwrite them

## 12. Mod API

Three levels, from easiest to hardest:

1. **Arena sets:** JSON files in a folder
2. **Presets:** JSON files in a folder
3. **Modes:** a C# plugin using `PeekLab.Api`

Sketch of the mode interface. Improve it while building the three modes:

```csharp
public interface IPracticeMode
{
    string Id { get; }
    string DisplayName { get; }
    ModeSettings Defaults { get; }

    RepPlan PlanRep(ArenaDefinition arena, ModeSettings settings, IRandom random);

    void OnRepStarted(IRepContext rep);
    void OnBotSpotted(IRepContext rep, IPracticeBot bot, int sightingNumber);
    void OnBotKilled(IRepContext rep, IPracticeBot bot, KillInfo kill);
    void OnPlayerDied(IRepContext rep, IPracticeBot? killer);
    void OnZoneEntered(IRepContext rep, int zoneIndex);
    void OnTick(IRepContext rep, TimeSpan elapsed);
    void OnRepEnded(IRepContext rep, RepResult result);
}
```

`IRepContext` lets a mode end the rep, tell a bot to swing, hold or return, read settings and set HUD values.

Rules:

- Modes register through CSS shared plugin capabilities, its way for one plugin to offer an API to another.
- An exception in a mode ends the rep and shows an error. It must not crash the core.
- The API has its own version number. A mode built for another major version is refused with a clear message.
- The API is marked experimental until all three built-in modes work on it.
- C# mods can run any code on the user's PC. The README must say so. JSON files must never be able to run commands or load code.

## 13. Installation and running

Target user: a CS2 player on Windows who has never run a server.

`install.ps1`:

1. Check disk space and show how much is needed.
2. Install SteamCMD, Valve's command-line downloader, and the CS2 dedicated server in a separate folder.
3. Install the pinned Metamod, CounterStrikeSharp, BotController and MultiAddonManager versions, and check their hashes.
4. Install PeekLab, its config and its starter arenas.
5. Create a `play.bat` file.

`play.bat` starts the server on this PC only, waits until it is ready, then opens CS2 and connects.

- Never change the user's normal CS2 installation. Plugins go in the dedicated server folder only.
- Bind to the local PC by default. Playing with friends is a separate, documented option.
- `update.ps1` updates everything and keeps user arenas and settings.
- `uninstall.ps1` removes only what we installed and offers to keep user arenas.
- `doctor.ps1` checks versions, plugin loading, the addon and ports, then prints a report to paste into a GitHub issue.

## 14. Milestones

Do these in order. Stop after each one for the human to test in the game.

### Milestone 0: spikes

Small throwaway plugins that answer the open questions. Write the results in `docs/findings.md`.

- [ ] Strafe a bot out of cover and stop it, using BotController
- [ ] Turn a bot smoothly toward a point and fire one accurate shot
- [ ] Detect line of sight in both directions, including through thin gaps
- [ ] Show a clickable panel from a Workshop addon and receive the click
- [ ] Run the server and the game on the same Windows PC, with every pinned plugin loading in its Windows build

**Done when:** the human has seen a bot swing and shoot, and says it looks believable. If it does not, stop and discuss options before going on.

### Milestone 1: playable Re-peek

- [ ] Domain models, validation, randomizer and state machines with tests
- [ ] Session flow and cleanup
- [ ] Re-peek with one Mirage arena and five bot spots
- [ ] Chat commands, no UI yet

**Done when:** 50 reps in a row work without a stuck bot, a leftover bot or a manual restart.

### Milestone 2: editor

- [ ] Everything in section 11, with chat commands and simple markers first
- [ ] JSON Schema and a command-line validator

**Done when:** the human makes 10 Re-peek arenas without opening a JSON file.

### Milestone 3: UI

- [ ] Workshop addon with the generic pieces from section 10
- [ ] Main menu, settings, HUD, pause and editor toolbar

**Done when:** a full session can be played without typing in chat.

### Milestone 4: Hold and Clear

- [ ] Both modes, built only on `PeekLab.Api`
- [ ] Changes the API needs, applied to Re-peek too

**Done when:** no mode references `PeekLab.Core`, and each mode has 10 arenas.

### Milestone 5: public release

- [ ] Installer, updater, uninstaller and doctor script
- [ ] README, arena guide, mod guide and one example mod
- [ ] GitHub Actions on Windows runners for build, tests and arena validation
- [ ] Issue and arena submission templates

**Done when:** someone who has not seen the project installs it and plays within 15 minutes, not counting downloads.

### Later

- Arena suggestions from pro demos: find common duel positions and turn them into drafts for a human to approve
- Automatic difficulty
- Two players
- More maps
- Linux support, if people ask for it

## 15. Testing

The coding agent probably cannot run CS2, so keep as much logic as possible in `PeekLab.Domain`.

Automated tests must cover:

- Arena loading and every validation rule
- Settings order
- The randomizer: same seed gives the same result, weights work, no immediate repeats
- Every bot and session state change, including cancelled reactions
- Stats

For each milestone, also write `docs/test-plan-<n>.md`: short numbered steps for the human, with what they should see. Add a `!debug` command that shows bot states, sightings, reaction timers and the seed on screen.

## 16. Instructions for the coding agent

1. Read this whole file, then start with milestone 0 only.
2. Read the current docs and source of each dependency before using it. The custom HUD API dates from August 2026, so your training data may not include it.
3. Do not invent APIs. If something cannot be confirmed, write it in `docs/findings.md` and ask.
4. Say clearly what was tested automatically and what still needs a human in the game.
5. Keep commits small. Run the tests before each one.
6. If this spec turns out to be wrong or impractical, propose a change instead of quietly working around it.
7. Do not add features outside the current milestone.
8. Target Windows only. Write scripts in PowerShell, and do not add Linux code paths, Docker files or Linux CI jobs.

## 17. Open decisions for the project owner

- Confirming AGPL-3.0
- First map (this spec assumes Mirage)

## 18. References

- CounterStrikeSharp: https://github.com/roflmuffin/CounterStrikeSharp
- BotController: https://github.com/XBribo/CS2-Bot-Controller (API details in `TECH.md`)
- cs2-ui-kit: https://github.com/nvmxre/cs2-ui-kit (read `docs/GOTCHAS.md`)
- PanoramaManager, an alternative UI library: https://github.com/Next-il/PanoramaManager
- OpenPrefirePrac, an MIT-licensed prefire plugin to learn from: https://github.com/lengran/OpenPrefirePrac
- Valve's scripting and custom HUD docs: https://developer.valvesoftware.com/wiki/Counter-Strike_2_Workshop_Tools/Scripting/API
- Valve's dedicated server docs: https://developer.valvesoftware.com/wiki/Counter-Strike_2/Dedicated_Servers
