# Test plan: milestone 3, the control panel

About 20 minutes. Do not type in chat or a terminal after step 2, except where it says so.

## Start

1. Close the old server window. Your game can stay open.
2. Copy the new version to the server:

   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts\deploy.ps1
   ```

3. Double-click `PeekLab.cmd` in the project folder. A window with some text opens, and then the panel in your browser. Keep the window open.

## Play a session

| # | Do this | You should see |
|---|---|---|
| 4 | Press **Start server** | "Starting", and after about half a minute "Ready" |
| 5 | Press **Join** with CS2 closed | CS2 opens and connects. **This is the step I could not test.** If nothing happens, use the command next to the button |
| 6 | Leave, and press **Join** again with CS2 open | It connects |
| 7 | Do not choose a team yet | The panel asks you to choose one, and Start practice is off |
| 8 | Choose a team, then Hold, two arenas and **Easy**. Press **Start practice** | The session starts in the game with only these arenas |
| 9 | Press Next arena, Restart rep, and Stay on this arena | The game follows at once |
| 10 | Change Bots to 2, and your weapon to the USP-S | Both count from the next rep. "Undo" appears next to them |
| 11 | Type `!set botCount 3` in chat | The panel shows 3 |
| 12 | Choose Clear and press **Switch to this selection** | The new session starts |
| 13 | Press **Stop practice** | The stats come in chat. The server keeps running |

## Share

| # | Do this | You should see |
|---|---|---|
| 14 | In the Library, tick one arena set and one preset, and press Export | A `.peeklab.json` file in your downloads |
| 15 | Drop that file on the page | Its contents, and that you have them already. Nothing is added yet |
| 16 | Press Import with "Keep both" | A second set. It is also on the Practice page |
| 17 | Delete it | It asks first, then it is gone |
| 18 | If you can: send the file to a friend, or copy it to another PC, and import it there | It works there too |

## When something goes wrong

| # | Do this | You should see |
|---|---|---|
| 19 | Close the browser during a session, and open the panel again with `PeekLab.cmd` | The session is still running |
| 20 | Close the PeekLab window | The CS2 server stops too |

## Please judge

- **Are Easy, Normal and Hard right?** Normal is slower and less exact than what you played in milestone 2. Hard is the same as before.
- Do the bots still feel like an aimbot on Easy? They follow a moving player without any delay. The rating plan (section 6a of the spec) changes that.
- Is anything missing on the Practice page while you play?
