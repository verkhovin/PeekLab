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
