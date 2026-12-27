# PeekLab: build spec

Name: **PeekLab**. Tagline: open source peek and aim practice for CS2, built to be extended.
Spec version: 0.12, 27 December 2026. Version 0.5 replaced the in-game menu and in-game editor with a control panel in the browser. Version 0.6 adds a rating per mode that sets the difficulty, and makes the bots slower by default. Version 0.7 adds swings after the death of another bot, changing the map without a restart, and a clear split between the rating and custom difficulty. Version 0.8 starts each rep with the player's first step, explains deaths, and keeps results per arena. Version 0.9 replaces the first arenas with ones made from pro matches, and counts the length of a swing from the moment the bot comes into view. Version 0.10 makes Clear press the player: trades, bots that come together, and an even spread. Version 0.11 moves the swings out of the modes into the core, plays nearly every bot of a Clear arena, and allows 30 bots. All bots now fight in bursts, and step aside and crouch between them. Version 0.12 leaves it to the arena which bots play, in every mode.

## 1. What we are building

An open source practice tool for Counter-Strike 2 that people run on their own PC. The player opens a control panel in the browser, starts the server, picks a mode, and trains against bots on real maps.

It ships as a **core** plus three **modes**: Re-peek, Hold and Clear. The community can add arenas, presets and new modes without changing the core. A **control panel** runs the server and practice sessions, and holds the arena editor.

### Goals for v1

- Three modes that feel good to play on Mirage
- A control panel in the browser that starts the server and runs practice sessions
- A 2D top-down editor for making arenas, with no config editing
- Sharing arenas and presets as one file, with drag and drop
- A rating for each mode, so that the bots get as good as the player
- One-script install on Windows
- A mod API that the three built-in modes also use

### Not in v1

- Running the CS2 server on Linux, and Docker. The code already builds, passes its tests and runs in development on Linux, so that hosting there is possible later
- Remote use, hosted servers, accounts and payments. The design must allow them later, see section 10
- A clickable menu or HUD inside CS2, and the Workshop addon it would need
- Grenade practice, retakes, demo playback
- Arena suggestions from pro match demos in the control panel. The built-in arenas are made from demos with separate tools, see [making arenas](docs/making-arenas.md)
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
| Slide | A swing that ends by crouching back into cover while shooting. Also called a donk slide |
| Rep | One attempt at an arena, from spawn to success or failure |
| Preset | A JSON file that changes a mode's settings |
| Rating | A number for how good the player is in one mode, in the style of Elo |
| Pack | One file with arena sets and presets, for sharing |
| Control panel | The web page that runs the server, the sessions and the editor |
| Backend | The local program behind the control panel |
| Metamod | The loader that lets a CS2 server run plugins |
| CounterStrikeSharp (CSS) | The framework for writing CS2 server plugins in C# |

## 3. Technical stack

| Part | Choice | Notes |
|---|---|---|
| Server | CS2 dedicated server on Windows 10 or 11, 64-bit | Windows only. Use the Windows build of every dependency |
| Plugin framework | CounterStrikeSharp 1.0.381 or newer | Targets .NET 10 |
| Bot control | BotController (XBribo/CS2-Bot-Controller) | Native Metamod plugin with a C# API. AGPL-3.0 |
| Backend | ASP.NET Core on .NET 10 | The same language as the plugins, so it reuses `PeekLab.Domain` to check arenas |
| Frontend | TypeScript, React and Vite | Built to static files that the backend serves. Users do not need Node |
| Data | JSON through System.Text.Json | No database in v1 |
| Tests | xUnit and Vitest | For everything that does not need the game |
| Developer commands | just | The `justfile` in the root. `build`, `test` and `dev` work on Windows and Linux. Players do not need it |

Pin exact versions of every dependency in `versions.json`. CS2 updates often break plugins, so the installer must install a set known to work together, not "latest".

**Licence:** BotController is AGPL-3.0, so the plan is to release this project under AGPL-3.0 too. The project owner should confirm this before the first public release.

### Facts already checked in the documentation

BotController:

- `StartUsercmdMovement`, `UpdateUsercmdMovement` and `CancelUsercmdMovement` drive movement, clamped to `[-1, 1]`.
- `InjectUsercmd` presses buttons using engine masks such as `PlayerButtons.Attack`. Duration is in milliseconds. It returns a token, or `-1` on failure.
- `Lock` with `Aim` or `All` pauses parts of the bot AI. Physics keeps running.
- The shared API key is `botcontroller:api`.
- `StartViewControl` sets the view angle, since 0.10.3.
- Engine calls must run on the main thread.

Map data, checked in the installed game files:

- `resource/overviews/<map>.txt` has the world position and scale of the map image, so a pixel can be turned into map units. Maps with floors, such as Nuke and Train, also list the heights where each floor begins.
- `panorama/images/overheadmaps/<map>_radar_psd.vtex_c` is the map image.
- `maps/<map>.vpk` has the walkable surface (`<map>.nav`), which gives the floor height at a point, and the collision model (`world_physics.vmdl_c`).

### Not verified, do not assume

The questions of milestone 0 are answered in `docs/findings.md`. The map questions were answered at the start of milestone 4: the backend turns the map image into a PNG and reads the walkable surface, for all 17 maps of the server. Three of them (Debris, Eldorado and Poseidon) have no image, so the editor draws the surface instead. Still open:

- Whether checking walls and views without the running game is practical. Until then, those checks need the server

If an API is not found in the docs or source, say so and stop. Never invent a method name.

## 4. Architecture

```
PeekLab.Domain      Pure C#. Arena models, validation, randomizer, state
                    machines, scoring. No CSS reference. Fully unit tested.
PeekLab.Api         Interfaces and types that modes and mods use.
PeekLab.Core        CSS plugin. Loads arenas, runs sessions, controls bots,
                    owns chat commands and the link to the backend.
PeekLab.Modes.*     Re-peek, Hold, Clear. Each is a separate CSS plugin.
PeekLab.Panel       Backend. Runs the server process, stores content and
                    settings, imports and exports, offers the web API.
web/                Frontend. The control panel and the 2D editor.
content/            Arena sets and presets.
installer/          PowerShell scripts.
```

Rules:

1. Modes reference `PeekLab.Api` only, never `PeekLab.Core`.
2. All BotController calls go through one interface, `IBotDriver`. Nothing else touches it, so it can be replaced.
3. All messages to the player in the game go through one interface, `IHud`.
4. All randomness goes through one seeded `IRandom`. Log the seed for every rep so that bugs can be reproduced.
5. Domain code takes time as an input. It never reads the system clock.
6. The frontend only talks to the backend, and only through the documented web API. It never touches files or the game.
7. The backend works without a window or a frontend, so it can run headless.
8. The plugin connects to the backend, not the other way round. This also works later when they run on different computers.
9. Practice keeps working with chat commands when the backend is not running.

```
Browser  <-- web API and live updates -->  Backend  <-- live link -->  PeekLab.Core in the CS2 server
                                              |
                                              +-- starts and stops the CS2 server
                                              +-- arena, preset and settings files
```

## 5. Arena format

One file per arena set, at `content/arenas/<map>/<mode>/<name>.json`.

```json
{
  "formatVersion": 1,
  "id": "mirage-repeek",
  "name": "Mirage",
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
          "chance": 1.0,
          "jitterRadius": 8.0
        }
      ],
      "route": [],
      "overrides": {}
    }
  ]
}
```

The coordinates above are made up. Real ones come from the editor. The editor keeps unknown extra fields when it saves, so files from newer versions or mods are not damaged.

Field rules:

- `pos` is the player origin at the feet, in map units.
- `swing: null` means a static bot.
- `directions` are `left` and `right` from the bot's own point of view.
- `styles` are `wide` (step out and fight), `jiggle` (step out and back) and `slide` (step out, start to shoot, and crouch back into cover while shooting). With several, the bot picks one for every swing.
- `maxDistance` limits how far the bot moves from its spot.
- `afterDeathOf`, optional in `swing`, is the ID of another bot spot. This bot is its partner: it only plays in reps with that bot (and then with its own `chance`), on top of `botCount`, and swings when that bot dies. This is for trades. `maxActiveSwingers` does not hold it back. A partner can have a partner of its own. One rep has at most 40 bots, because CS2 itself adds no more than 46.
- `chance`, optional, is how often the bot plays, from 0.01 to 1. Without it, the bot always plays. `weight` and `always` of older files are ignored.
- `jitterRadius` moves the bot slightly at random. Skip the shift if the new place is blocked.
- `route` is an ordered list of `{ "pos": [x, y, z], "radius": n, "activates": ["botSpotId"] }`. Only Clear uses it. `activates` can be empty.
- `overrides` can replace any mode setting for this arena.
- With several `playerSpawns`, each rep picks one at random. All of them share the same bots and route.

Validation:

- Reject a file with an unknown `formatVersion`, a duplicate ID, no player spawn, no bot spots, a minimum above its maximum, a `route` entry or an `afterDeathOf` pointing to a missing spot, or bots that wait for each other in a circle.
- Unknown extra fields give a warning, not an error.
- One bad file must never stop the others from loading.
- Errors name the file, the arena and the field.
- Ship a JSON Schema file so that editors and CI can check contributions.

### Which bots play

The same in every mode:

1. The mode says which bots it can use. Hold needs a swing, the others use all.
2. Each of them plays with its own `chance`. A partner plays only when the bot that it waits for plays.
3. Only when more are ready than `botCount`, some are picked at random. Those that did not play in the last rep come first.
4. At least one bot always plays. Nobody else is left out, wherever they stand.

## 6. Settings and presets

Settings are resolved in this order, where later wins:

`mode defaults -> preset -> arena overrides -> what the player changed in the panel or in chat`

| Setting | Default | Meaning |
|---|---|---|
| `reactionMs` | 600 | Delay from first seeing the player to the first shot |
| `repeekReactionMs` | 400 | The same, for later sightings in the same rep |
| `reactionSpreadMs` | 100 | Random plus or minus added to each reaction |
| `aimErrorDeg` | 2.0 | Random aim error, in degrees |
| `trackingDelayMs` | 160 | How late a bot notices that the player stops or turns |
| `botCount` | per mode | Most bots in a rep, without partners. 0 is every bot that the arena wants. Hold 4, Re-peek 1, Clear 0 |
| `maxActiveSwingers` | 2 | How many bots may swing at once |
| `peekGapMinMs`, `peekGapMaxMs` | 300, 1500 | From one peek to the next, and until a bot comes out again |
| `doublePeekChance` | 0.3 | Chance that a second bot comes out with the first |
| `tradeChance` | 0, Clear 0.8 | Chance that a bot that is near comes out right after a kill |
| `swingMinMs`, `swingMaxMs` | 50, 400 | How long a bot goes on after it comes into view in a wide swing |
| `jiggleMinMs`, `jiggleMaxMs` | 50, 150 | The same for a jiggle, before it goes back |
| `jiggleChance` | 0.2 | Chance of a jiggle when the spot allows it. The rest are wide swings |
| `slideChance` | 0.15 | The same for a slide |
| `crouchChance` | 0.4 | How often a standing bot crouches shortly after its first shot |
| `burstChance` | 0.8 | How often a bot with an automatic weapon shoots in bursts instead of single shots |
| `dodgeChance` | 0.5 | How often a bot steps aside between two bursts |
| `headshotOnly` | false | Only headshots damage bots |
| `endlessAmmo` | true | The player never runs out of magazines, but still reloads |
| `playerWeapon` | `ak47` | Weapon given to the player |
| `botWeapon` | `ak47` | Weapon given to bots |
| `repeatCount` | 1 | Reps of the same arena before moving on. 0 means endless |
| `shuffleArenas` | true | Random arena order. It belongs to the whole session, so it does nothing in an arena, and the editor does not offer it |

The swing and jiggle numbers come from pro matches, see [making arenas](docs/making-arenas.md). The others are starting guesses. Keep them all in config, because they will be tuned by playing.

Difficulty presets for v1: Easy, Normal, Hard. They change reaction, aim error, swing timing, and in Hold how fast and how many bots come. Normal is the same as the defaults. Hard is what milestone 2 used for everyone, which was too hard in play.

A preset without `mode` works in every mode.

Choosing a preset undoes the player's changes to the settings that it sets. Choosing the rating undoes every change that affects the difficulty.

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

## 6a. Rating

The first players said that the bots react too fast and aim too well. No fixed setting suits everyone, so the bots follow the player's rating. The player should win a bit more than half of the reps.

### How it works

- Every mode has its own rating. A player can be strong in Hold and weak in Clear.
- It starts at 1000 and stays between the lowest and the highest level of the table below, because the bots do not change beyond them. The bots play at the level of the rating, so a win raises it and a loss lowers it.
- The target is to win 60% of the reps. At that rate the rating stays where it is: a win gives `K x 0.4`, a loss takes `K x 0.6`.
- `K` is 100 for the first 20 rated reps in a mode, to find the level quickly, and 20 after that. The first plan had 40 and 16. With those, a strong player still won 9 of 10 reps after 20 reps.
- The level only changes between reps.

### What the level changes

| Rating | First reaction | Later reaction | Aim error | Follows a moving player with a delay of |
|---|---|---|---|---|
| 200 | 1300 ms | 1050 ms | 5 degrees | 350 ms |
| 600 | 900 ms | 700 ms | 3.5 degrees | 250 ms |
| 1000 | 650 ms | 450 ms | 2.2 degrees | 160 ms |
| 1400 | 450 ms | 280 ms | 1.2 degrees | 90 ms |
| 1800 | 320 ms | 200 ms | 0.6 degrees | 40 ms |

Values in between are interpolated. All numbers are first guesses and live in `content/rating.json`.

- **The delay is new in milestone 3b.** Before, bots followed a moving player perfectly once they had reacted, which felt like an aimbot. It is a setting, `trackingDelayMs`, and the presets use it too.
- The level never changes the number of bots, the places or the weapons. The situation stays the same, only the opponent gets better.

### What counts

- A rep counts when difficulty is set to **My rating**, and the player has not changed a setting that makes it easier or harder.
- Only `showRoute`, `repeatCount` and `shuffleArenas` can be changed freely. All other settings make a rep easier or harder.
- Restarted reps, skipped reps and reps cut short by Stop do not count.
- Easy, Normal, Hard and own settings stay available. They are practice without a rating.

### Where it is

- The backend stores ratings, together with the last 200 changes for each mode, in `ratings.json` in the user's data folder. The plugin gets the rules and the ratings when it connects, changes the rating after each rep, and reports it over the live link.
- The panel shows the rating next to each mode. The chosen mode also has a small graph. In the game, the end of a rep shows the change, such as "Hold 1042 (+8)".
- In chat, `!preset rating` chooses it. Without the backend there is no rating.

### Not decided by this plan

Some arenas are harder than others, which moves the rating up and down with the arena. If that is a problem in play, each arena gets its own correction, learned from the results.

## 7. Session flow

```
Idle -> Loading -> Ready -> Live -> Result -> (next rep) Loading
                                  |
                                  +-> Stopped -> Idle
```

- **Loading:** remove old bots, pick the arena, choose spots, spawn bots, place the player, reset health, ammo and utility.
- **Ready:** the player stands still, can look around, and reads the last result. The rep starts when they press a move key, so every rep has a natural pause. A key that is still held from the last rep does not count. Bots do nothing until then. Settings changed in this pause already count for this rep.
- **Live:** the mode is in control.
- **Result:** record stats and show the outcome. It stays on the screen in Ready. After a death it says which bot it was, whether it held, swung or traded, how long after seeing the player it killed them, how far away the crosshair was at first, and when the player fired.
- **Stopped:** remove bots, restore server settings.

Requirements:

- From death or clear until the next rep is ready should take under 1.5 seconds. Fast restarts matter more than any visual polish.
- Map change, disconnect, plugin reload or an exception must always clean up bots, timers and injected input.
- Stop CS2's normal round logic from ending the session. No round timer, no bomb, no automatic team balance. No warmup either, because CS2 shows a notice all the time.
- Every rep starts on a clean map: no blood, bullet marks or weapons on the ground.

## 8. Bot behaviour

Each bot runs one state machine:

```
Hidden -> Swinging -> Fighting -> Returning -> Hidden
   |          |           |
   +----------+-----------+-> Dead
```

Static bots start in `Holding` instead of `Hidden`, and go to `Fighting` when they see the player.

### Who swings when

The core decides this, in the same way for every mode (`SwingDirector`). A mode chooses who plays and says when the rep is won. What the arena says comes first:

- **After a death:** a bot with `afterDeathOf` swings when that bot dies. `maxActiveSwingers` does not hold it back.
- **At a zone:** a bot swings when the player enters the zone that lists it. Bots of one zone with the same waits come out together. The one with the longer way starts earlier, so all arrive at the same moment, however far away they are.

For everything that the arena leaves open:

- With a route, a bot comes when the player is about 300 units away. Two of these within 300 units of each other come together with `doublePeekChance`.
- Without a route, the first bot comes after about a second, and then another one every `peekGapMinMs` to `peekGapMaxMs`, sometimes two.
- A bot that went back into cover comes again after such a gap.
- After a kill without a partner, one that was called, or that is within 300 units along the route, comes 0.2 to 0.7 seconds later with `tradeChance`.
- Never more than `maxActiveSwingers` at once.

### Swinging

1. Wait a random time between `minDelayMs` and `maxDelayMs`, or as long as the rules above say.
2. Pick a direction and style from what the spot allows.
3. Strafe with injected movement. Do not teleport the bot during a swing.
4. Go on until the player is in view, and then for a random time between `swingMinMs` and `swingMaxMs`, but never past `maxDistance`. For a wide swing, counter-strafe to stop before shooting. Counter-strafing means briefly pressing the opposite direction to stop quickly.
5. For a jiggle, use `jiggleMinMs` and `jiggleMaxMs`, and return to the spot at once without shooting.
6. For a slide, swing and stop like a wide swing. Soon after the first shot, crouch and walk back while shooting in bursts: 4 to 8 bullets up close, 3 to 5 from 600 units, 1 to 3 from 1400. Once the player is out of view, stand up and run the rest of the way. A bot that never gets to shoot goes back like after a wide swing.
7. If the bot is stuck, or goes past `maxDistance`, return it to the spot and log a warning with the arena and spot IDs.

### Seeing and shooting

1. Check line of sight from the bot's eyes to the player's head and chest at a fixed rate.
2. The first sighting in a rep uses `reactionMs`. Later ones, after the player was fully hidden for at least 150 ms, use `repeekReactionMs`.
3. If the player hides before the reaction time ends, cancel the shot.
4. Aim at the head or chest with `aimErrorDeg` added. The bot knows where the player was `trackingDelayMs` ago, and expects 80% of that movement to go on. So an even strafe is followed closely, and a sudden stop or turn is not. Turn over several ticks, do not snap.
5. Fire with injected attack input so that the normal game handles bullets, recoil and damage.
6. With an automatic weapon, a bot mostly shoots in bursts (`burstChance`): 4 to 8 bullets up close, 3 to 5 from 600 units, 1 to 3 from 1400, with a pause of 0.3 to 0.6 seconds. Otherwise it fires single shots every `shotIntervalMs`.
7. In the pause it may step 24 to 56 units to the side (`dodgeChance`), or crouch or stand up again. This is for static bots too, which stay within 48 units of their spot and go back to it when the player is gone. A bot that swings steps along the line of its swing. Nobody steps into a wall or off an edge, and nobody shoots on the run.
8. A standing bot sometimes crouches 0.1 to 0.3 seconds after its first shot (`crouchChance`), and stands up when the player is gone. If it loses the player by crouching, its cover is too low, and it stays up for the rest of the rep.
9. A bot must never react to a player it cannot see.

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

- The player spawns in a defensive position with a small area, marked by a ring on the ground. Nothing pulls the player back.
- Up to `botCount` bots (default 4) start hidden. They come out one after the other, see section 8.
- A bot that survives its swing hides and can swing again.
- **Success:** all bots dead. **Failure:** the player dies.
- **Stats:** kills, deaths, headshot rate, average time from a bot being visible to the kill, multi-kill reps.

### 9.3 Clear

**Trains:** clearing a path while some enemies peek.

- The player follows a `route` of zones. An optional line on the ground shows the path.
- Every bot of the arena plays, except for the chance that the arena gives to a bot, see "Which bots play" in section 5.
- Bots with swing data swing, see section 8. The others are static.
- **Success:** the last zone is reached with all spawned bots dead. **Failure:** the player dies.
- **Stats:** clear time, bots killed, spots where the player died, first-bullet accuracy.

## 10. Control panel

A web page for everything around playing. It is dark, clear and made for a second screen or a quick alt-tab. Use original styling and do not copy Refrag's.

### First version

- **Server:** start and stop it, choose the map, also while it runs, and see whether it is stopped, starting, ready or failed. A failure shows one readable sentence and where the log is.
- **Join:** a button that opens CS2 and connects, plus the console command to copy.
- **Practice, choosing a mode:** the first view has only the modes. Each one says what it is, what the bots do and how to win, and has a button that starts it with the last choices. The button does what is missing: it starts the server, then asks the player to join, and practice starts by itself after that. The server puts the player in a team. Arenas and settings are changed in the dashboard, also while playing.
- **Practice, dashboard:** the view of one mode. It opens by itself when a session starts, also from the chat. It shows the current arena, the score, the rating and the arenas. Each arena has a small still map with the player starts, the bots and the route, drawn like in the editor. Everything else is under **Advanced settings**, which is closed at first. The difficulty is either **My rating**, without any settings, or **Custom**, with levels that fill in the settings below them. Each arena shows how many of the last 20 reps there were won. Restarted reps do not count. While playing: next arena, previous arena, restart, repeat and stop.
- **Library:** all arenas and presets, with import, export, copy and delete. The editor opens from here.

Not in the first version: live statistics, installing and updating, and a log viewer. Stats stay in chat, and installing stays in scripts (section 13). The live link carries session events, so statistics can be added without changing the design.

### Rules

- Everything in Practice also has a chat command. Panel and chat control the same session, and each shows changes made by the other.
- Closing the browser does not stop the server or the session. Closing the backend stops the server that it started, and never another one. If the backend crashes, that server stops by itself.
- Settings use the names, limits and defaults that modes report. A new mode from the community appears in the panel without any change to the frontend.

### Chat commands

| Command | Action |
|---|---|
| `!start <mode> [set] [arena,arena]` | Start a session, with all arenas of a set or only some |
| `!stop` | End the session |
| `!next`, `!prev` | Change arena |
| `!restart` | Restart this rep |
| `!map <name>` | Change the map. Everybody stays connected |
| `!repeat <n>` | Repeat this arena n times. No number means endless |
| `!set <setting> <value>` | Change a setting |
| `!reset [setting]` | Back to the value of the preset or the mode. Without a name, all settings |
| `!preset <name>` | Use a preset. `rating` for the own rating, `none` for no preset |

### Safety

A local web server can be reached by any website open in the same browser, and this one starts programs. So from the first version:

- It listens only on this PC, and checks the `Host` and `Origin` of every request.
- The page uses a secret that is created at the first start. The plugin gets a new one each time the server starts.
- No request can contain a file path, a program or a console command. The backend only accepts known actions.

### Later: remote

1. **One owner.** The backend and the CS2 server run headless on a rented server or another PC. The owner opens the panel from anywhere with a password over HTTPS.
2. **A public service.** People use PeekLab on a website without installing it. This needs accounts, storage per user, one CS2 server per player, and a way to pay for it.

Neither is built now. To keep both possible:

- Every request belongs to a user and a server, even while there is only one of each.
- Storage is behind one interface. Files now, a database later.
- The frontend never assumes that the server is on the same PC.
- The public service must follow AGPL-3.0, which includes offering the source code to its users. Valve's rules for public servers must be checked first.

## 11. Arena editor

A 2D map seen from above, in the control panel. Creating a simple arena should take under two minutes.

### The map

- The map image is taken from the user's own CS2 files. We do not ship Valve's images in the repository or in packs. The only exception is the three pictures of the modes in `web/src/art`. They are our own renderings, but they show Valve's map and characters.
- Zoom and pan with the mouse. Maps with several floors have a floor switch.
- Clicking a place sets X and Y. The height comes from the walkable surface. If there are several floors at that point, the editor asks which one. The surface can be some units off, so the plugin puts players and bots on the real floor at the start of a rep.
- Places where nobody can stand are refused, with the reason.

### Editing

| Item | On the map | In the side panel |
|---|---|---|
| Player spawn | Click to place, drag to move, drag a handle to turn | Up and down angle |
| Bot | The same, and a dashed circle for a bot that only plays sometimes | Stance, how often it plays, random shift |
| Swing | Drag an arrow out of the bot, to one side or both. Its length is the farthest the bot goes | Any of wide, jiggle and slide, shortest and longest wait, and whether it waits for the death of another bot |
| Route zone, for Clear | Click to place in order, drag the edge to resize | Which bots it activates |
| Arena | | Name, author, setting overrides |

Bots swing exactly sideways, so the arrow only goes left or right of where the bot looks.

The side panel also says in words what happens in one rep of the arena.

Also required:

- Undo and redo for at least 100 actions
- Copy, paste and delete, with keyboard shortcuts
- Drafts saved automatically. Closing the browser loses nothing
- Problems shown on the item itself, using the same checks as the game
- Files saved in a user folder, so updates never overwrite them. Built-in arenas are read-only, and editing one makes a copy

### With the server running

The editor works without the server. When the server runs, it also offers:

- **You are here:** the player's position and view on the map
- **Add my position:** adds the place and view the player has in the game as a spawn or a bot. This is the exact way to set difficult spots
- **Test:** plays the arena as it is now, also before saving. Stopping the test changes nothing in the editor
- **Checks by the game:** a warning when a bot can see the player spawn, when a swing runs into a wall, or when a bot never gets a view of the player

### Sharing

- **Export** makes one file, a pack, ending in `.peeklab.json`. It holds the chosen arena sets and presets, with name, author and format version.
- **Import** is dropping that file on the panel. It first shows what is inside and any problems. Nothing is added before the user agrees.
- If an ID already exists, the user chooses: replace, keep both, or skip. Built-in content is never replaced.
- A pack is plain JSON that people can read, edit by hand or keep on GitHub. A normal arena set file can be imported too.
- A pack is only data. It can never contain code, and modes in C# are not part of it. If a pack needs a mode that is not installed, import says which one.

## 11a. User flows

**First practice**
1. Start PeekLab. The panel opens in the browser.
2. Press Start Re-peek. The server starts too.
3. Press Join, which takes the place of the button. CS2 opens and connects.
4. The server puts the player in a team, and practice starts by itself.
5. Play. The panel shows the dashboard. Change arena or settings there or in chat.
6. Press Stop. The server keeps running for the next session.

**Make an arena**
1. In the Library, press New arena, then choose the map and mode.
2. Click where the player starts and turn the view.
3. Click to add bots. Drag an arrow from each bot that should swing.
4. If the server runs, press Test, play a few reps, and move what feels wrong.
5. Give it a name and save. It is now in the Practice list.

**Use a spot found while playing**
1. Stand in the exact place in the game.
2. In the editor, press Add my position and choose player spawn or bot.
3. The place appears on the map, ready to adjust.

**Share arenas**
1. Select arenas in the Library, and a preset if wanted.
2. Press Export and send the file, for example on Discord.
3. The other person drops it on their panel, looks at the contents, and presses Import.
4. The arenas appear in their Practice list.

**Something goes wrong**
1. The server stops or fails. The panel shows this at once, with one readable reason.
2. Press Start server again. Arenas, drafts and settings are still there.

## 12. Mod API

Three levels, from easiest to hardest. The first two can be shared as a pack, see section 11.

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

`IRepContext` lets a mode end the rep, tell a bot to swing, hold or return, and read settings.

Rules:

- Modes register through CSS shared plugin capabilities, its way for one plugin to offer an API to another.
- Modes report their name, settings and stats through the API, so the control panel can show any mode.
- An exception in a mode ends the rep and shows an error. It must not crash the core.
- The API has its own version number. A mode built for another major version is refused with a clear message.
- The API is marked experimental until all three built-in modes work on it.
- C# mods can run any code on the user's PC. The README must say so. JSON files must never be able to run commands or load code.

## 13. Installation and running

Target user: a CS2 player on Windows who has never run a server.

`install.ps1`:

1. Check disk space and show how much is needed.
2. Install SteamCMD, Valve's command-line downloader, and the CS2 dedicated server in a separate folder.
3. Install the pinned Metamod, CounterStrikeSharp and BotController versions, and check their hashes.
4. Install PeekLab, its config and its starter arenas.
5. Create a PeekLab shortcut that starts the backend and opens the control panel.

- Never change the user's normal CS2 installation. Plugins go in the dedicated server folder only.
- Bind to the local PC by default. Playing with friends is a separate, documented option.
- `update.ps1` updates everything and keeps user arenas and settings.
- `uninstall.ps1` removes only what we installed and offers to keep user arenas.
- `doctor.ps1` checks versions, plugin loading and ports, then prints a report to paste into a GitHub issue.

## 14. Milestones

Do these in order. Stop after each one for the human to test in the game.

### Milestone 0: spikes (done)

Small throwaway plugins that answer the open questions. Write the results in `docs/findings.md`.

- [x] Strafe a bot out of cover and stop it, using BotController
- [x] Turn a bot smoothly toward a point and fire one accurate shot
- [x] Detect line of sight in both directions, including through thin gaps
- Dropped in version 0.5: show a clickable panel from a Workshop addon
- [x] Run the server and the game on the same Windows PC, with every pinned plugin loading in its Windows build

**Done when:** the human has seen a bot swing and shoot, and says it looks believable. If it does not, stop and discuss options before going on.

### Milestone 1: playable Re-peek (done)

- [x] Domain models, validation, randomizer and state machines with tests
- [x] Session flow and cleanup
- [x] Re-peek with one Mirage arena and five bot spots
- [x] Chat commands, no UI yet

**Done when:** 50 reps in a row work without a stuck bot, a leftover bot or a manual restart.

### Milestone 2: Hold and Clear, the MVP (done)

- [x] Both modes, built only on `PeekLab.Api`
- [x] Changes the API needs, applied to Re-peek too
- [x] At least 5 test arenas on Mirage for each mode, made without an editor and checked on a real server

**Done when:** no mode references `PeekLab.Core`, and the human has played all three modes and says they are worth practising with.

### Milestone 3: control panel

- [x] Backend, live link to the plugin, and the safety rules from section 10
- [x] Server, Join and Practice
- [x] Library with import and export, and presets from files
- [x] JSON Schema for arenas and packs

**Done when:** a full session can be played without typing in chat or a terminal, and a pack made on one PC works on another.

### Milestone 3b: rating

Small, and it needs only the backend and the live link from milestone 3. It can come before or after the editor.

- [x] `trackingDelayMs`, used by the rating and the presets
- [x] Rating rules from section 6a, with tests
- [x] My rating as the default difficulty in the panel, and the change shown after each rep

**Done when:** after about 30 reps in a mode, the human wins roughly 60% of them, and says that the bots feel like people.

### Milestone 4: 2D editor

- [x] First, answer the open questions about map data in section 3
- [x] Map, editing, drafts and sharing, working without the server
- [ ] You are here, Add my position, Test, and checks by the game

**Done when:** the human makes 10 arenas, with at least two for each mode, without opening a JSON file, and a simple one takes under two minutes.

### Milestone 5: public release

- [ ] Installer, updater, uninstaller and doctor script
- [ ] README, arena guide, mod guide and one example mod
- [ ] GitHub Actions on Windows runners for build, tests and arena validation
- [ ] Issue and arena submission templates

**Done when:** someone who has not seen the project installs it and plays within 15 minutes, not counting downloads.

### Later

- Live statistics, updates and logs in the control panel
- Remote use for one owner, then a public service, see section 10
- Arena suggestions from pro demos in the control panel. The tools for it exist, see [making arenas](docs/making-arenas.md)
- Two players
- More maps, made with the same recipe
- Bots that move to another place after a fight, as many pros do
- Linux, which hosting needs. Every dependency already has a Linux version. First run the self-test on a Linux server and measure memory and processor use per player

## 15. Testing

The coding agent probably cannot run CS2, so keep as much logic as possible in `PeekLab.Domain`.

Automated tests must cover:

- Arena loading and every validation rule
- Settings order
- The randomizer: same seed gives the same result, chances work, no immediate repeats
- Every bot and session state change, including cancelled reactions
- The web API, including requests that must be refused
- Export followed by import gives the same content, and damaged packs are refused
- Stats

For each milestone, also write `docs/test-plan-<n>.md`: short numbered steps for the human, with what they should see. Add a `!debug` command that shows bot states, sightings, reaction timers and the seed on screen.

## 16. Instructions for the coding agent

1. Read this whole file, then start with milestone 0 only.
2. Read the current docs and source of each dependency before using it. Some of them are newer than your training data.
3. Do not invent APIs. If something cannot be confirmed, write it in `docs/findings.md` and ask.
4. Say clearly what was tested automatically and what still needs a human in the game.
5. Keep commits small. Run the tests before each one.
6. If this spec turns out to be wrong or impractical, propose a change instead of quietly working around it.
7. Do not add features outside the current milestone.
8. `just build`, `just test` and `just dev` must work on Windows and Linux. Everything that needs the CS2 server is Windows only for now. Write scripts for players in PowerShell. Scripts for developers must work on both systems, or have a version for each. Keep the C# and web code portable: no Windows-only APIs, `Path.Combine` for paths, and exact upper and lower case in file names. What differs per system, such as starting the CS2 server, goes behind one interface. Do not add Docker files or Linux CI jobs yet.

## 17. Open decisions for the project owner

- Confirming AGPL-3.0
- First map (this spec assumes Mirage)

## 18. References

- CounterStrikeSharp: https://github.com/roflmuffin/CounterStrikeSharp
- BotController: https://github.com/XBribo/CS2-Bot-Controller (API details in `TECH.md`)
- OpenPrefirePrac, an MIT-licensed prefire plugin to learn from: https://github.com/lengran/OpenPrefirePrac
- Valve's scripting docs: https://developer.valvesoftware.com/wiki/Counter-Strike_2_Workshop_Tools/Scripting/API
- Valve's dedicated server docs: https://developer.valvesoftware.com/wiki/Counter-Strike_2/Dedicated_Servers
