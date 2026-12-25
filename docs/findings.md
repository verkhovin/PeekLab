# Milestone 0 findings

Checked on 25 December 2026 against CS2 1.42.0.2 (build 27459479) and the versions in `versions.json`.

**Nothing here has been tested in the game yet.** "Source" means it was read in the dependency's code or docs. "Checked" means it was run or measured on a PC, outside the game.

## Open questions from the spec

| Question | Answer so far | Basis |
|---|---|---|
| Turn a bot smoothly toward a point | Possible. BotController 0.10.3 added `StartViewControl` and `StartLookAt`. Both set the angle at once, so we do the smoothing by sending a new angle every tick | Source |
| Line of sight | Possible. CounterStrikeSharp has `Trace.TraceEndShape`. The spike also shows the engine's own `EntitySpottedState` for comparison | Source |
| Does injected movement look natural? | Unknown. A person has to judge it | - |
| Share one set of game files | Partly. The `.vpk` files are 66.1 GB of 69.2 GB and can be hard linked, so a separate server folder needs about 3 GB more. Whether the server runs that way is untested | Checked (sizes only) |

## Where the spec is out of date

1. **"No standalone view angle API is documented."** There is one since BotController 0.10.3 (15 December 2026).
2. **"API details in `TECH.md`."** That file is not in the BotController repository. Use `csharp/BotControllerApi/IBotControllerApi.cs` and https://xbribo.github.io/docs/controller/.
3. **HUD text going blank after a join.** Fixed in CounterStrikeSharp 1.0.376, so our pinned 1.0.381 should not need the rebuild workaround. To be confirmed in the game.

## BotController

- `LockKind.All` skips the bot's `Update` and `Upkeep`. Injected input is applied in a different hook, so it should still work while the AI is locked. (Source)
- Movement input is a usercmd, so it is relative to the view. If the bot turns while strafing, forward and left must be recalculated each tick. `SpikeMath.MoveInput` does this and has unit tests.
- Any non-zero value also holds the matching movement key.
- `InjectUsercmd` durations use real time, not game time.
- View and movement tokens end when the bot respawns, disconnects or the map changes.
- API calls that a version does not support return `-1` or `false`, not an exception. Always check the result.

## Do the pinned versions load?

- Metamod must be build 1467 or newer for CounterStrikeSharp. We pin 1494.
- An open report says Metamod 1494 fails on this CS2 build, because `tier0.dll` no longer exports `g_bUpdateStringTokenDatabase`: https://github.com/alliedmodders/metamod-source/issues/298. **We could not reproduce the stated cause.** The symbol is indeed missing from `tier0.dll`, but our Metamod 1494 file does not import it. Every `tier0.dll` import of Metamod, CounterStrikeSharp, BotController and MultiAddonManager exists in the installed game. (Checked)
- That does not prove they load. The first server start is the real test.
- CounterStrikeSharp has an open pull request with two updated signatures for this build: https://github.com/roflmuffin/CounterStrikeSharp/pull/1517. They cover `RemovePlayerItem` and the nav mesh check. The spikes use neither, but later milestones might.

## Custom HUD

- The spike calls the CounterStrikeSharp API directly, to keep the number of unknowns low.
- `cs2-ui-kit` (MIT) has a `Panel` class close to the `IHud` we need. Its latest version is a preview. Decide in milestone 3.
- The outer panel must not have an `id`, the layout path must be the full `.xml` source path, and inline `style` attributes can stop a layout from loading. Failures are silent.
- Compiling a layout needs the CS2 Workshop Tools.

## Results from the game

Fill in while following `test-plan-0.md`.

| Test | Result |
|---|---|
| All plugins load | |
| Swing: distance, peak speed, brake time, end speed | |
| Swing looks natural (yes or no, and why) | |
| Turn time and bullets fired | |
| Impact distance from the aim angle | |
| Line of sight agrees with what you see, including thin gaps | |
| Panel shows and clicks arrive | |
| Server and game run together on one PC | |
