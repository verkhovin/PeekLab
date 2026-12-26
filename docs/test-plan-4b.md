# Test plan: changes after the first play test

About 15 minutes.

1. Close the PeekLab window, and copy the new version to the server:

   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts\deploy.ps1
   ```

2. Start `PeekLab.cmd`, press Start server, and press Join.

## In the game

| # | Do this | You should see |
|---|---|---|
| 3 | Do nothing after joining | You are in a team by yourself, **without the team menu**, and alive after a second. There is **no warmup notice** |
| 4 | Practise Hold with all arenas | At the start of each rep, **no blood, bullet marks or weapons** from the last one |
| 5 | Choose only "A site, two pairs that trade". Kill the first bot at the ramp or at connector | The second one swings right after it |
| 5a | Wait before a rep. Look around, but do not move | "Move to start". The bots do nothing, for as long as you wait |
| 5b | Keep W pressed while a rep ends | The next rep does **not** start by itself. It starts when you press a key again |
| 5c | Let a bot kill you | It says which bot it was, how fast, how far away your crosshair was, and when you fired. It stays until you move |
| 5d | Change a setting on the page while the rep waits | The bots are placed again, with the new setting |
| 6 | Choose Dust2 at the top of the page | The page says that it is loading. Your game stays connected and loads the map |
| 7 | Type `!map de_mirage` | Back on Mirage, in a team again |

## On the page

| # | Do this | You should see |
|---|---|---|
| 7b | Stop the server, open Practice, and press Start Hold. Press Join on the card, and do **not** choose a team | First only the three modes with explanations. The server starts, and practice begins without another click. Then a dashboard with the arena, the score and your rating |
| 7c | Press All modes, then Start on another mode | Hold is marked as running, and the other mode takes over |
| 7a | Look at the arenas after some reps | "3 of 5 won" next to each one. Reps after Restart rep do not count |
| 8 | Open Advanced settings with My rating | No bot settings, only the order of the arenas |
| 9 | Choose Custom, then Easy and Hard | The values below the levels change |
| 10 | Change First reaction, then choose My rating, then Custom again | Your value is still there |
| 11 | Edit a copy of the Hold arenas, and add a second player start | The starts have numbers, and the side panel says what happens in a rep |
| 12 | Press Make one arena per start | Two arenas with one start each |
| 13 | Give a bot a swing, and set When to "When a bot dies" | A dotted line to the other bot, and a hollow marker |

## Please judge

- **Does the start with a move key feel natural?** In Hold too, where you do not really want to move?
- Is the text after a death short enough to read?
- Does the trade feel real? The second bot waits 150 to 500 ms. You can change that in the editor.
- Is it clear now what happens with several starts?
- Look at the ranking in [the UX review](ux-review.md). What would you put first?
