# What we learned about CS2 and its plugins

Notes for people who work on the code. Measured in December 2026 with CS2 1.42.0.2 and the versions in `versions.json`, mostly on a real server with a bot in the place of the player. A CS2 update can change any of this.

## Bots and BotController

- **CS2 moves bots only in the 8 keyboard directions,** relative to their view. PeekLab picks the closest keys and steers back to the line. A bot that looks elsewhere mixes keys from tick to tick, which bends its path by about 1 unit.
- `StartViewControl` and `StartLookAt` set the angle at once. For a smooth turn, send a new angle every tick.
- `LockKind.All` pauses the AI, and injected input still works.
- `InjectUsercmd` durations use real time, not game time.
- View and movement tokens end when the bot respawns or leaves, or the map changes.
- A call that a version does not support returns `-1` or `false`, not an exception. Always check the result.
- **BotController refuses a bot for a moment after it respawned.** Try again in the next tick.
- A bot can crouch and stand up during a rep. With an AK it then walks at most 73 units per second.
- **A step of 23 units stops a strafing bot,** although the slope next to it can be walked.
- **Fast single shots build up recoil.** With 200 ms between AK shots, 16 of 128 hit, with 400 ms 16 of 43. Long sprays hit almost nothing, because bots do not control recoil.
- The view angle of a bot can be out of date right after a teleport. Use the angle that was asked for.
- **The middle of the head is about 5 units in front of the eyes.** CounterStrikeSharp has no call to read a bone, so `Game.Head` uses this offset.
- **A plain aim delay does not look human.** A bot that aims where the player was 160 ms ago never hits somebody who strafes. So the bot expects 80% of the movement to go on.

## Adding bots

- **CS2 adds 46 bots at most,** and then stops without a word. PeekLab allows 40 and starts the server with 64 places.
- **A team has two more limits:** `MaxNumCTs`, and one player per spawn point of the map. The plugin raises the first and adds spawn points for the second. Spawn points that are switched off do not count: Inferno has 4 more in each team for 2v2.
- `bot_add_ct` with a player on the server can also add a T bot. Use `bot_join_team` and `bot_quota`, and lower `bot_quota` when you kick a bot, or the server replaces it.
- Bots do not join an empty server unless `bot_join_after_player` is 0.
- **The game goes on counting kicked bots** (`NumCT`, `NumTerrorist` in the game rules) until somebody joins or a round starts. After 17 bots left a team with 17 spawn points, the team is "full", and `bot_quota` adds nobody and says nothing. Only `bot_add_ct` prints the reason. So PeekLab corrects the numbers before it adds bots, a new mode keeps the bots of the last one, and when no bots join for 2 seconds, a new round starts.
- Adding a bot takes about a second, so bots are reused between reps. Bots that do not play wait under the map.
- **A bot under the map must be frozen again on every tick,** because the spawn code undoes it. Otherwise it falls out of the world, and the errors slow the server to a halt.
- **Do not give a gun and a knife in the same moment.** The game sometimes picks the knife, and a bot with a knife never shoots.

## Rounds and settings

- `gamemode_casual.cfg` runs after the start-up commands. The engine then runs `gamemode_casual_server.cfg`, so our settings go there.
- **An endless round works without warmup,** with `mp_ignore_round_win_conditions 1` and respawning. Do not add `mp_maxrounds 0`: CS2 then thinks that the game is over, and refuses bots.
- **Respawned players are protected during warmup, even with `mp_respawn_immunitytime 0`.** Only `-1` turns it off.
- **CS2 forgets the match when the last person leaves.** When that person comes back and the bots join the other team, it starts a warmup of some seconds and then a new round, even with `mp_warmuptime 0`. A new round puts everybody at the normal spawns. So the plugin ends every warmup, and places everybody again when a round starts. Bots that leave and join do not cause this, so `just check-rejoin` starts the round and the warmup itself.
- `sv_human_autojoin_team 2` puts people in T. The plugin does it when that did not happen.
- Keys of a frozen player still arrive, so a rep can wait for a move key. Keys that BotController presses do not show up there.
- Blood and bullet marks are drawn by the game of the player. `r_cleardecals` is gone, so the plugin sends the network message `GE_ClearWorldDecalsEvent` (202).

## The server process

- **Reading the game time during a map end crashes the server.** `Server.CurrentTime` is an access violation inside `OnMapEnd`. Do nothing with the engine there.
- **Windows lets a program without a window sleep in steps of 15 ms.** The server then skips ticks, and the player is pulled back all the time. PeekLab asks Windows for exact timing.
- Never do slow work inside a command handler. It runs while the server handles a network message, and the player can be disconnected.
- The server process crashes while shutting down after `quit`, after everything has finished. The cause is unknown.
- The log goes to `addons/metamod/console.log`, not where `-condebug` suggests. The log of the plugins is in `addons/counterstrikesharp/logs`.
- `changelevel` takes about a second on the server, and players stay connected. Bots are gone after it.
- Several servers can run from one folder on different ports. Start them some seconds apart, because CounterStrikeSharp writes its `gamedata.json` at every start.
- Windows does not tell .NET's web host that its console window was closed, so the panel handles that itself. If the panel crashes, the plugin stops the server after 15 seconds.
- Nearly all of CS2 is in its `.vpk` files, 66 GB. With hard links to them, a separate server needs only about 1 GB of its own. Hard links need one drive, formatted with NTFS.

## The panel in the game

- **Parts.** The server makes a `custom_hud_layout` entity and sends only text and class names. The layout and style come from a Workshop item, which MultiAddonManager tells the player's game to download.
- **The name of the layout** must be the source file, `.xml` and not `.vxml_c`. With a wrong name the game shows nothing and says nothing.
- **The server cannot see** whether the panel arrived. `!hud` switches to text.
- **Visibility of the item.** Hidden works only for its owner. Others need it Unlisted or Public.
- **An update comes late.** Steam asks for new versions of such items only about every 45 minutes, and the game keeps a loaded layout until it restarts. So players can have an older panel than the server: keep the old ids and classes working.
- **Re-Upload in the Workshop Manager** cuts the description off. Paste it again from `hud/workshop/description.txt`.

## Map files

- **Archives (`.vpk`).** Version 2, with a list of names at the start. A file is either in the same archive or in a numbered part next to it, and its first bytes can be in the list itself.
- **Pictures (`_radar_psd.vtex_c`).** All are 1024x1024, with the data as one LZ4 block. Most have plain colours (format 28), Italy has DXT5 (format 2). Debris, Eldorado and Poseidon have no picture.
- **Position.** `pos_x` and `pos_y` in the overview file are the top left corner, and `scale` is map units per pixel.
- **Floors.** Nuke, Train and Vertigo have two pictures, with the height where they meet in the overview file.
- **Doors (`prop_door_rotating`)** start closed, and our bots do not open them. The plugin removes the four on Nuke, again in every new round, because the game brings them back. Inferno has one too, and it stays.
- **Walkable surface (`.nav`).** Versions 35 and 36. Corners, then flat shapes with 3 or 4 corners. Version 36 has an extra block before them, which we skip.
- **The surface is not exactly the floor.** It is typically 3 to 4 units too high, and in 5 to 10% of the places too low, where a player would be stuck. So the plugin looks for the real floor when it places somebody, and moves up to 18 units sideways when the place touches a wall.
- **Collision without the game** (`world_physics.vmdl_c`) is good enough to test views and steps. Doors, glass and moving parts are missing. Views that only just work in the model can fail in the game, so ask for a margin.
