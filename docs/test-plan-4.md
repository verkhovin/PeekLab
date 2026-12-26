# Test plan: milestone 4, first part, the arena editor

About 20 minutes. Steps 3 to 15 do not need the server.

1. Close the PeekLab window, and copy the new version to the server:

   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts\deploy.ps1
   ```

2. Start `PeekLab.cmd`.

## A first arena

Look at the clock: the goal is less than two minutes.

| # | Do this | You should see |
|---|---|---|
| 3 | Library, New arena, Mirage and Hold, Create | The map from above |
| 4 | Click where you want to start, keep the button down and drag | A yellow player start that turns with the mouse |
| 5 | Click three places for bots | Red bots that look at you |
| 6 | Select a bot and drag the small white arrow at its side | A red line. The bot swings that far |
| 7 | Give the arena a name, and press Save to Library | It is in the list on the Practice page |

## Editing

| # | Do this | You should see |
|---|---|---|
| 8 | Turn the wheel, and drag an empty place | The map zooms and moves |
| 9 | Click outside the map | A message that nobody can stand there |
| 10 | Place a bot in the hatched stairs near A, under palace | A question: which level? |
| 11 | Shift-click two bots, then Ctrl+C, point somewhere else, Ctrl+V | Two copies, already selected |
| 12 | Delete, then Ctrl+Z and Ctrl+Y a few times | Every step goes back and forth |
| 13 | Change something, close the browser tab at once, and open PeekLab again | In the Library, the set has Unsaved changes. Edit shows your change |
| 14 | Edit a copy of Mirage starter | Your own copy. The built-in one stays the same |
| 15 | New arena on Nuke | A switch for the lower level |

## Play it

| # | Do this | You should see |
|---|---|---|
| 16 | Start the server, join, and play only your arena | You and the bots stand where you put them, and nobody is stuck in the floor |
| 17 | Make an arena for Clear with a route of three zones, and one bot that swings at zone 2 | It swings when you reach that zone |

## Please judge

- **How long did the first arena take?**
- What did you look for and not find?
- The starter arenas have some strange spots, such as bots behind you at the start. You can now fix them in a copy. If you like the result better, the exported file can become the new built-in set.

## Not done yet

You are here, Add my position, Test, and the checks by the game come in the next part. So the editor does not know yet when a bot sees you at the start, or when a swing runs into a wall.

## Changes to the spec, for the owner to accept or refuse

1. **The plugin corrects places a little.** It puts everybody on the real floor, and up to 18 units away from a wall. Without this, about 1 in 7 places from the editor would leave somebody stuck.
2. **A click within 16 units of the walkable area counts,** and moves onto it.
3. **Two bots cannot have the same name,** and names have only a-z, 0-9, - and _, because they are the IDs in the file. The editor changes other letters.
