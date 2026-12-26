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
| 3 | Choose a team | You are alive after a second, and there is **no warmup notice** |
| 4 | Practise Hold with all arenas | At the start of each rep, **no blood, bullet marks or weapons** from the last one |
| 5 | Choose only "A site, two pairs that trade". Kill the first bot at the ramp or at connector | The second one swings right after it |
| 6 | Choose Dust2 at the top of the page | The page says that it is loading. Your game stays connected and loads the map |
| 7 | Choose a team, then type `!map de_mirage` | Back on Mirage |

## On the page

| # | Do this | You should see |
|---|---|---|
| 8 | Look at Difficulty with My rating | No settings, only your rating and what it means |
| 9 | Choose Custom, then Easy and Hard | The values below the levels change |
| 10 | Change First reaction, then choose My rating, then Custom again | Your value is still there |
| 11 | Edit a copy of the Hold arenas, and add a second player start | The starts have numbers, and the side panel says what happens in a rep |
| 12 | Press Make one arena per start | Two arenas with one start each |
| 13 | Give a bot a swing, and set When to "When a bot dies" | A dotted line to the other bot, and a hollow marker |

## Please judge

- Does the trade feel real? The second bot waits 150 to 500 ms. You can change that in the editor.
- Is it clear now what happens with several starts?
- Look at the ranking in [the UX review](ux-review.md). What would you put first?
