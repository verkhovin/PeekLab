# Milestone 0 findings

Checked on 25 December 2026 against CS2 1.42.0.2 (build 27459479) and the versions in `versions.json`.

"Source" means it was read in the dependency's code or docs. "Server" means it was measured on a real CS2 server with two bots and no player. Results from a person playing are marked as such.

## Open questions from the spec

| Question | Answer so far | Basis |
|---|---|---|
| Turn a bot smoothly toward a point | Works. BotController 0.10.3 added `StartViewControl` and `StartLookAt`. Both set the angle at once, so we do the smoothing by sending a new angle every tick. A 60 degree turn took 344 ms | Server |
| Line of sight | Works, also behind cover. CounterStrikeSharp has `Trace.TraceEndShape`. The spike also shows the engine's own `EntitySpottedState` for comparison. With a player and in full view, both agree. In the bot-only self-test the engine value stayed empty | Server and player |
| Does injected movement look natural? | Yes, judged by a person. Full AK speed (215 u/s), and a counter-strafe to under 15 u/s in 125 ms over 15 units | Server and player |
| Share one set of game files | Yes. The `.vpk` files are 66.1 GB of 69.2 GB and can be hard linked, so a separate server folder needs about 3 GB more. The server runs that way next to the open game | Server |

## Where the spec is out of date

1. **"No standalone view angle API is documented."** There is one since BotController 0.10.3 (15 December 2026).
2. **"API details in `TECH.md`."** That file is not in the BotController repository. Use `csharp/BotControllerApi/IBotControllerApi.cs` and https://xbribo.github.io/docs/controller/.
3. **HUD text going blank after a join.** Fixed in CounterStrikeSharp 1.0.376, so our pinned 1.0.381 should not need the rebuild workaround. To be confirmed in the game.

## BotController

- `LockKind.All` skips the bot's `Update` and `Upkeep`. Injected input is applied in a different hook, so it should still work while the AI is locked. (Source)
- Movement input is a usercmd, so it is relative to the view.
- **CS2 moves bots only in the 8 keyboard directions.** Asking for 30 degrees from the view gives 45, and 60 gives 90. With a turned view, a bot drifted 32 units sideways over 61. The spike now picks the closest keys and steers back to the line, which cuts that to about 1 unit. (Server)
- `InjectUsercmd` durations use real time, not game time.
- View and movement tokens end when the bot respawns, disconnects or the map changes.
- API calls that a version does not support return `-1` or `false`, not an exception. Always check the result.

- Aiming at the eye position hits a real player in the head: 3 of 3 shots in the first play session. In the self-test, some shots miss the stand-in bot. Its pose or facing may explain that, so use the real head position in milestone 1. (Server and player)

## Do the pinned versions load?

- Metamod must be build 1467 or newer for CounterStrikeSharp. We pin 1494.
- An open report says Metamod 1494 fails on this CS2 build, because `tier0.dll` no longer exports `g_bUpdateStringTokenDatabase`: https://github.com/alliedmodders/metamod-source/issues/298. **We could not reproduce the stated cause.** The symbol is indeed missing from `tier0.dll`, but our Metamod 1494 file does not import it. Every `tier0.dll` import of Metamod, CounterStrikeSharp, BotController and MultiAddonManager exists in the installed game. (Checked)
- All of them load on a real server, and the bot spike works. (Server)
- The server process crashes while shutting down after `quit`, also without bots. It happens after everything has finished. The cause is unknown. CounterStrikeSharp has an open pull request about a crash at exit: https://github.com/roflmuffin/CounterStrikeSharp/pull/1482.
- CounterStrikeSharp has an open pull request with two updated signatures for this build: https://github.com/roflmuffin/CounterStrikeSharp/pull/1517. They cover `RemovePlayerItem` and the nav mesh check. The spikes use neither, but later milestones might.

## Server settings

- `gamemode_casual.cfg` runs after the start-up commands and adds 10 bots and normal rounds. The engine then runs `gamemode_casual_server.cfg`, so our settings go there.
- `bot_add_ct` with one player on the server added a CT and also a T bot. This does not happen on an empty server. The spike now uses `bot_join_team` and `bot_quota 1`, and kicks any other bot. `bot_quota` must be lowered at the same time, or the server replaces the kicked bot.
- Bots do not join an empty server unless `bot_join_after_player` is 0.

## Custom HUD

- **Never do slow work inside a command or click handler.** They run while the server handles a network message. Creating the first `custom_hud_layout` takes about 440 ms, and CS2 then disconnects the player with "Overflow error". The spike creates it 3 seconds after the map starts and handles commands and clicks in the next frame. Opening then takes 2 ms or less. (Server)
- The spike calls the CounterStrikeSharp API directly, to keep the number of unknowns low.
- `cs2-ui-kit` (MIT) has a `Panel` class close to the `IHud` we need. Its latest version is a preview. Decide in milestone 3.
- The outer panel must not have an `id`, the layout path must be the full `.xml` source path, and inline `style` attributes can stop a layout from loading. Failures are silent.
- Compiling a layout needs the CS2 Workshop Tools.

## Results from the game

Fill in while following `test-plan-0.md`.

| Test | Result |
|---|---|
| All plugins load | Yes |
| Swing: distance, peak speed, brake time, end speed | 96.7 of 96 units, 215 u/s, 125 ms, 12 u/s (self-test) |
| Swing looks natural (yes or no, and why) | **Yes** (project owner, 25 December 2026) |
| Turn time and bullets fired | 344 ms for 60 degrees, 1 bullet (self-test) |
| Impact distance from the aim angle | 0.15 to 0.36 degrees (self-test) |
| Line of sight agrees with what you see, including thin gaps | Yes |
| Hiding cancels the shot, smooth aim, returning after death | Yes |
| Panel shows and clicks arrive | Not tested, needs the Workshop addon. The first `!sp_hud` disconnected the player, see "Custom HUD" |
| Server and game run together on one PC | Yes |

# Milestone 1 findings

Measured on a real server on 25 December 2026, with a second bot in the place of the player.

## What we learned

- **Reading the game time during a map end crashes the server.** `Server.CurrentTime` is an access violation inside `OnMapEnd`, because the engine has already removed its globals. Do nothing with the engine there. The session is dropped, and bot settings go back when the next map starts.
- **The middle of the head is about 5 units in front of the eyes.** The eyes are at the back edge of the head hitbox. CounterStrikeSharp has no call to read a bone position, so `Game.Head` uses this offset.
- **Fast single shots build up recoil.** With 200 ms between AK shots, 16 of 128 bot shots hit. With 400 ms, 16 of 43 hit. The default is 400.
- **A player origin is slightly above the floor.** A check for ground must reach a few units lower than the origin.
- **The view angle of a bot can be out of date right after a teleport.** Use the angle that was asked for.
- **CS2 protects respawned players during warmup, even with `mp_respawn_immunitytime 0`.** The model turns pale blue and takes no damage. Only `-1` turns it off, so our server settings use that. The self-test checks it. Found by the project owner while playing.
- Respawning and reusing bots takes 0.48 seconds from the end of one rep to the start of the next, including 0.4 seconds of result message. Adding a bot takes about a second.

## Changes to the spec, for the owner to accept or refuse

1. **Bots are reused, not removed, between reps** (section 7, Loading). Removing and adding them would use up most of the 1.5 seconds. All bots are removed when the session stops.
2. **A new setting, `shotIntervalMs`** (section 6), with a default of 400. The spec does not say how fast a bot keeps shooting.
3. **The arena models are in `PeekLab.Api`**, not `PeekLab.Domain` (section 4), because modes need them and may only use the Api.
4. **The mode interface changed** (section 12): `PlanRep` also gets the previous spots, to avoid repeats. `Summarize` turns results into stats. `OnZoneEntered` and commands to a single bot are left out until Hold and Clear need them.
5. **`!restart` plays the same rep again**, with the same bot place.
6. **One session at a time** on the server, because bot settings belong to the whole server. Player settings are kept per slot.

## Not done yet

- Presets from files. The order of settings already has a place for them.
- Swinging bots are used only by the self-test, where the stand-in swings. Hold will be the first mode with them.

## Automatic test result

`start-server.ps1 -SelfTest 50`, final build: 50 reps in a row, 0 failed checks, no stuck or leftover bot. The longest pause between reps was 0.48 seconds. `!restart`, `!stop`, an error during a session, a map change and a leaving player all clean up.

A person still has to play it: see [test-plan-1.md](test-plan-1.md).

# Milestone 2 findings

Measured on a real server on 25 and 26 December 2026.

## What we learned

- **CS2 respawns killed bots during warmup, in the middle of a rep.** They stood at their team's spawn, where a player could meet them. PeekLab now keeps every bot that is not playing frozen under the map.
- **A bot under the map must be frozen again on every tick.** The spawn code undoes the freeze. The bot then falls out of the world after a minute, and the errors about it slow the server to a halt.
- **Do not give a gun and a knife in the same moment.** The game sometimes picks the knife, and a bot with a knife never shoots. The gun comes first, and the player gets the knife a few ticks later. Bots have none.
- **Nine bots and a player do not fit on a server started with 10 places.** The start script asks for 16 since milestone 3. In milestone 2 it still asked for 10, although this page said otherwise, so Clear could fail to start with `spotShare` near 1.
- **Arenas can be found by calculation.** Every spot was checked with the game's own traces: hidden at the start, in view from the right place, and enough room to swing. In Clear, a spot must stay in view for about 110 units of the route, because a narrower gap is no fun to clear. Whether the places make sense in a match still needs a person.

## Changes to the spec, for the owner to accept or refuse

1. **New settings:** `spotShare` (0.7) and `swingShare` (0.3) for Clear, `areaRadius` (150) for Hold, and `showRoute`.
2. **A hidden bot fights when it sees the player**, also before its swing. Without this, a bot that waits for its zone would stand still while the player shoots it.
3. **Bots that had to wait for another bot's swing get a new random delay.** Otherwise the next one would come out at once.
4. **Leaving the position in Hold shows the message at once** and restarts after two seconds. The restarted rep does not count.
5. **In Clear, the last zone only has to be reached once.** Killing a missed bot afterwards ends the rep.
6. **Skipping a zone counts as entering it**, so its bots still wake up.
7. **In Clear, a spot with swing data always gets a swinging bot.** Such a spot can be completely hidden, so a bot standing still there could not be found from the route.
8. **The mode API is now version 2**, with zones, `Activate`, `RestartRep`, `Show`, `State` and `Problem`. Every mode still uses only `PeekLab.Api`.

## Not done yet

- Presets from files. They come with the control panel in milestone 3.
- Settings belong to the player, not to a mode, so a change in one mode also counts in the others.

## Automatic test results

| Test | Result |
|---|---|
| Unit tests | 87 passed |
| Every bot spot of all 18 arenas comes into view | Yes |
| Re-peek, 50 reps in a row | 0 failed checks |
| Hold, 30 reps in a row | 0 failed checks |
| Clear, 3 x 20 reps | 0 failed checks |
| Longest pause between reps | 0.98 seconds with a new arena, 0.48 with the same one |

The Re-peek and Hold runs came just before the last change, which only affects how Clear picks its bots.

In Clear, the stand-in survived only 3 of 60 reps. It walks in the open and never uses cover, so this says little about a person. It may still be a hint that the defaults are hard.

# Milestone 3 findings

Measured on a real server on 26 December 2026.

## What we learned

- **BotController refuses a bot for a moment after it respawned.** In milestone 2, changing the arena at that moment ended the session with "BotController did not accept the bot". PeekLab now tries again in the next tick.
- **CS2 does not write its log where `-condebug` suggests.** With Metamod it goes to `addons/metamod/console.log`. The useful log of the plugins is in `addons/counterstrikesharp/logs`, and the panel points there.
- **Windows does not tell .NET's web host that its console window was closed.** Without extra code, the CS2 server would keep running unseen.
- **A backend that crashes cannot stop its server.** So the plugin stops the server when the backend has been gone for 15 seconds.

## Changes to the spec, for the owner to accept or refuse

1. **Softer defaults,** because the bots were too fast and too exact: 600 ms first reaction, 400 ms later, 2 degrees of aim error. Hard has the old values.
2. **The plugin gets a new secret at each start of the server,** instead of one that is made once. A server left over from a crash can then never connect.
3. **A preset without `mode` works in every mode.** Easy, Normal and Hard need this.
4. **New chat commands `!preset` and `!reset`, and `!start <mode> <set> <arena,arena>`,** because everything on the Practice page must also work in chat.
5. **Modes can have a description, and say which settings they use.** The panel hides the others. Both are optional, so the API version stays 2.
6. **The map can only be changed while the server is stopped.**
7. **The page needs Node to build.** Users of a release will not need it.

## Not done yet

- There is no way to save the current settings as a preset. The spec does not ask for it, but it would be useful.
- A pack was tested between two separate data folders, not yet between two PCs.
- The Join button uses `steam://connect`. Whether Steam accepts it for a server on the same PC needs a person.

## Automatic test results

| Test | Result |
|---|---|
| Unit tests, including the web API and requests that must be refused | 147 passed |
| Tests of the page's logic | 6 passed |
| Panel with a real server: start, practice, change settings, import, stop | Worked, with a bot as the player |
| 45 arena changes in a row, some while bots were dying | No error |
| Server crash, backend crash (server gone after 16 seconds), closed window | All cleaned up |
| Self-test: Re-peek 20 reps, Hold 15, Clear 15 | 0 failed checks |
| Clear with 9 bots at once, in 2 arenas, and 3 Hold arenas | Every bot came into view |

With the softer defaults, the stand-in wins 12 of 15 Clear reps. With the old ones it won 3 of 60.

# Milestone 3b findings

Measured on 26 December 2026.

## What we learned

- **A plain delay does not look human.** A bot that aims where the player was 160 ms ago can never hit someone who strafes. So the bot expects 80% of the movement to go on. An even strafe is followed to within half a body, and a sudden turn throws the aim off.
- **The planned rating steps were too small.** In a simulation, a strong player still won 9 of 10 reps after the first 20. On the server, the rating in Hold still went up after 59 reps. The steps are now 100 instead of 40 for the first 20 reps, and 20 instead of 16 after that.
- **A bot test cannot say whether the bots feel human.** The stand-in reacts in 80 ms and never gets tired. Its rating only shows that the mechanism works.

## Changes to the spec, for the owner to accept or refuse

1. **Larger rating steps,** as described above. In return, the rating moves more from rep to rep.
2. **The rating stays between 600 and 1800,** because the bots do not change beyond those levels.
3. **Another weapon also pauses the rating,** because it makes reps easier or harder. If you always play with another weapon, this rule should change.
4. **Only the chosen mode has a graph.** The other modes show just the number.

## Not done yet

- Every arena counts the same, though some are harder. The plan leaves that open until it is a problem in play.
- One Re-peek spot, `apartments/bombsite-b-2`, is at the edge of what the stand-in can see, because it steps out only 140 units. Its reps can take 25 seconds or more, with and without the aim delay, and one passed the test's limit of 60 seconds. A person can step out further.

## Automatic test results

| Test | Result |
|---|---|
| Unit tests | 171 passed |
| Tests of the page's logic | 8 passed |
| Self-test: Re-peek 20 reps, Hold 15, Clear 15 | 1 failed check, the Re-peek spot described above |

Rated reps on a real server, with the stand-in as the player, for about 7 minutes in each mode:

| Mode | Reps | Rating at the end | Won after the first 20 reps |
|---|---|---|---|
| Hold | 67 | 1356 | 66% (74% with the smaller steps) |
| Re-peek | 46 | 1028 | 65% |
| Clear | 41 | 1208 | 38% |

The target is 60%. Clear went too high in the first 20 reps, and was still coming down at the end. So few reps leave a lot to chance: 20 to 50 reps can easily be 10 to 20 points off.

## Milestone 4, first part: map data and the editor

### Map files

Checked on 26 December 2026 with the 17 maps of the server.

- **Archives (`.vpk`).** Version 2, with a list of names at the start. A file is either in the same archive or in a numbered part next to it, and its first bytes can be in the list itself.
- **Pictures (`_radar_psd.vtex_c`).** All are 1024x1024, with the data as one LZ4 block. Most have plain colours (format 28). Italy has DXT5 (format 2). Debris, Eldorado and Poseidon have no picture.
- **Position.** `pos_x` and `pos_y` in the overview file are the top left corner, and `scale` is map units per pixel. On the 14 maps with a picture, the walkable surface lies on the drawn area. Italy and Cobblestone leave parts of it transparent, so the editor draws the surface below the picture.
- **Floors.** Nuke, Train and Vertigo have two pictures, with the height where they meet in the overview file.
- **Walkable surface (`.nav`).** Versions 35 (Italy) and 36. Corners, then flat shapes with 3 or 4 corners. Version 36 has an extra block before them, which we skip. The rest of the file is not needed.
- A CS2 update can change all of this. The editor then says that the map could not be read. Nothing else in PeekLab depends on it.

### Heights

The surface is not exactly the floor. Against 1267 places measured in the game on Mirage, it is typically 3 to 4 units too high, but in 5 to 10% of the places it is below the floor. A player who starts there is stuck.

So the plugin now looks for the real floor when it places somebody, and moves up to 18 units sideways when the place touches a wall. Tested with 4000 random places on each of four maps, with the collision of the game:

| Map | Stuck without this | Stuck with it |
|---|---|---|
| Mirage | 565 | 0 |
| Nuke | 379 | 4 |
| Debris | 982 | 0 |
| Italy | 497 | 0 |

The 4 on Nuke are in two very tight spots. At 14 more places, only a crouching player fits. The editor does not warn about these yet. That is part of the checks by the game, which come next.

### Test limits

- `peeklab_checkarenas repeek` places five bots at once in a mode that normally has one. The stand-in does not always kill them all within the limit of 35 seconds, mostly in `apartments`. The version before this milestone fails in the same way. All bots of all arenas come into view.

### Starting the server from the panel

- Two changes at the same moment could reach the page in the wrong order, and it kept showing "Server starting". Now 17 of 18 starts of a real server ended as ready on three open pages.
- In the other start, CS2 itself ended about 5 seconds after its start, right after "server module init ok". The panel reported that correctly. The cause is unknown, and it did not come back in 12 more starts. The backend log now has the exit code when the server ends by itself.

## After the first longer play test

Measured on a real server on 26 December 2026.

- **An endless round works without warmup.** `mp_ignore_round_win_conditions 1` and respawning keep it going, also after the round clock has run out. Do not add `mp_maxrounds 0`: CS2 then thinks that the game is over, and refuses bots.
- **Somebody who joins such a round late would wait forever,** so the plugin brings them to life after they choose a team. Not tested with a real player yet.
- **`sv_human_autojoin_team 2` puts people in T.** The help text of the server says "Force human players on to a team". The plugin does it a second after joining when that did not happen. Bots do not go through this, so it needs a test with a person.
- **Blood and bullet marks are drawn by the player's own game.** `r_cleardecals` is not in the list of commands any more. The engine has a network message for it, `GE_ClearWorldDecalsEvent` (202), and the plugin sends that. The server cannot see whether the blood is gone, so a person must look.
- **`changelevel` loads a map in about one second** on the server, and players stay connected. The game of the player needs longer. Bots are gone after it.
- **Trades:** in 5 checks of the new arena, all 4 bots came into view each time. In the first check, one bot died without a shot from the player. That did not come back in the next 4. The log now says who did it.
- A real map change with two sessions, one before and one after it, never brought the warmup back.
- **Keys of a frozen player still arrive.** The button state changes while the player cannot move, so a rep can wait for a move key. Seen with a bot that its own AI controls, not yet with a person. Keys that BotController presses do not show up there.
- **The next rep is ready 0.48 seconds after the last one ends.** Before, it was 0.98, with a countdown that is gone now.

## Arenas from pro matches

Measured on 26 December 2026. [Making arenas](making-arenas.md) has the numbers about how pros play.

- **Collision without the game.** The walls and floors in the server's map file are good enough to test views and steps outside the game: 128 of 132 places that were tested in the game before had the right floor height, and 131 had room. Doors, glass and moving parts are missing.
- **Small differences matter.** Views that only just worked in the model failed in the game, and the other way round. Both heads now need a margin of 8 units to count as in view.
- **A step of 23 units stops a strafing bot,** although the slope next to it can be walked. Seen on A ramp.
- **Several servers from one folder can run at the same time** on different ports. They must start some seconds apart, because CounterStrikeSharp writes its `gamedata.json` at every start. When three started together, two came up without plugins.
- **The arena check does not fight any more.** Nine bots at once against one that cannot die often took longer than the limit. Now a bot is taken away as soon as both have seen each other, and in Re-peek the check only looks for a way into view. It takes about a minute per mode. Real fights are in the self-test.
- **Self-tests with the new arenas,** 25 reps per mode: no failures in Re-peek and Clear, one in Hold. In "After the plant: hold B site", the stand-in had moved 11 units, behind its own cover, and a bot peeked 22 times without a fight. The stand-in does not step back out, a person does. Watch this arena in the play test.

## Slides and crouching

Measured on a real server on 26 December 2026.

- **A bot can crouch and stand up during a rep.** The injected crouch key takes effect and lets go again. A crouching bot walks at most 73 units per second with an AK.
- **A long spray hits nothing.** With 10 bullets per second all the way back, 1 of about 200 hit, because bots do not control recoil. In bursts it is 12 of 111. Standing bots with single shots hit 24 of 61.
- **Some standing bots have lower eyes than others,** such as `short/cat` in Clear with 52 instead of 64 units. They never crouched. The cause is unknown, maybe a low ceiling.
- **The self-test takes the reaction of the stand-in as a third value,** for example `peeklab_selftest 10 hold 1500`. With the usual 80 ms, most bots die before they can slide.

## After the play test of the pro arenas

What the player saw, and what was behind it.

- **"I am constantly pulled back into my position."** The server ran late. Windows lets a program without a window sleep in steps of 15 ms, so the server skipped ticks several times per second, and the game of the player kept correcting the position. The log of that evening has about 5000 "long frame" lines. PeekLab now asks Windows for exact timing. Idle server, started like the panel does it: 142 late frames in about 45 seconds before, 0 after. A person still has to confirm that the feeling is gone.
- **The note "Go back to your position" and the restart are gone.** The area to hold is a ring on the ground.
- **"I can see a shoulder or a hand at the start."** The arena tools only tested the head and the chest. A test of the whole body, with feet, shoulders and the gun, found 10 of 258 bots. The builder, `check.py` and the self-test now all test it.
- **"They swing by a weird path and take time to turn."** Bots looked straight ahead until they saw the player, and then turned. Now they come out with the crosshair on the place where the player was, up to 3 degrees off, as pros do. Keys only go in 8 directions, so a bot that looks elsewhere mixes them from tick to tick, also while it stops. Measured in the game: the path bends by about 1 unit (most 2.8), and in Hold the crosshair is 1.3 degrees off at first sight.
- **"Sometimes I wait for a long time."** Each bot had its own random wait of up to 3.2 seconds, and a new one when another bot was out. Now the mode calls them one after the other. A rep with 3 or 4 bots took 6 to 20 seconds, and takes about 3.5 in the self-test.
- **A swing must also work for a player who moved a little.** 11 units to the side were enough for bots to come out again and again where nobody saw them.
- **"The paths in Clear feel empty."** 5 of 14 bots played, picked by chance, and some routes began with a long empty walk. Now 7 play. A pick with a long empty part is made again in three of four reps, the last one is left to chance so that no corner is sure. The builder starts the route near the first bot and fills empty parts with rarer positions. A simulation of the old arenas had more than half of the way empty in 2 to 49% of the reps, now it is almost never.
- **Clear is harder now.** The stand-in wins 37 to 52% instead of 56 to 72%. The rating evens that out for a person.

## More pressure in Clear

The player compared Clear with a similar mode elsewhere: "On PeekLab it just feels weak." What was behind it, on 26 December 2026:

- **The player started nearly every fight.** 5 of 7 bots stood still, a kill had no answer, and only the corners of a route could call a swing. Two bots never came out together on purpose.
- **Losing made it emptier.** At a rating of 600 only one bot could swing at a time. Now at least two can at every rating. The rating has a new lowest level, 200, for reaction and aim.
- **The builder took the most used places first,** and those are all on the bomb site. Now every part of the route gets its share.
- **Bots called at the same moment do not arrive together.** Their ways to the corner differ by up to 200 units, almost a second. The one with the longer way now starts earlier.
- **An arena from the community works without zones for its bots.** The Mirage arenas with every zone link and setting removed gave the same pressure in the self-test.
- **A route along a wall gets people stuck.** The corners of a route now keep 16 units of room where they can.
- **Some spots are at the edge of something low that the map model does not know.** The bot is placed 16 to 20 units too high and slides about 5 units while it lands. That is over before the rep starts.

## All the bots that somebody placed

The user built an arena with 21 bots, and 9 played, whatever the settings said. 27 December 2026:

- **The limit of 9 was from the first server with 10 places.** The share of spots was applied first, and then cut to 9 without a word. The limit is now 30, and the server starts with 32 places.
- **The game has two limits of its own for a team:** 20 players (`MaxNumCTs`), and one for each spawn point of the map, 16 on Mirage. More bots are silently not added, and the session ended after 10 seconds. The plugin now raises the first and adds spawn points for the second. 21 and 30 bots join within a second.
- **Modes no longer decide about swings.** Hold and Clear each had their own rules for it, and what the arena said came second. One class in the core now does it for all modes.
- **Pairs of the Mirage arenas are in the arena file.** Before, the mode joined swings of different zones by chance.

## Bots that fight like people

"Our bots are shooting this kind of single bullet bursts, feels very dull." 27 December 2026:

- **Bots stood still and fired one bullet every 0.4 seconds.** Only slides had bursts. The pros in our data shoot 5 bullets and pause 0.3 to 0.6 seconds, so now everybody does, and uses the pause for a side step or to crouch or stand up.
- **It is a little harder, but the numbers are noisy.** Hold against a slow stand-in (1.2 s reaction): 0.6 hits per second in view before (25 reps, 9 won), 0.8 now (29 reps, 4 won). Two runs of the same version differed by a factor of two. In Clear against the fast stand-in there was no difference.
- **Pulling the gun down in a burst made no difference** to the hits, so bots do not do it.

## The arena decides who plays

The player asked to "restrain the logic of bots removal and left it out fully to arena customization". 27 December 2026:

- **The rule about crowds was wrong for trades.** A bot that trades stands close to the one it waits for, so both were left out most often. Now nobody is left out because of a place.
- **One rule replaced three.** Clear used a share, Hold and Re-peek a number and weights. Now every bot has a chance, and `botCount` is an optional limit, in all modes.
- **CS2 adds 46 bots at most.** With 64 places, the game adds 46 when it is asked for 50 or 60, and then stops without a word. So the limit is 40, and the server starts with 64 places.
- **40 waiting bots do not fit in one column under the map.** They stand in columns of 16 now.
