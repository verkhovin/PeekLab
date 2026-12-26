# Test plan: the Mirage arenas from pro matches

About 25 minutes. The old Mirage arenas are gone. Your own copies stay in your Library.

1. Close the PeekLab window, and copy the new version to the server:

   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts\deploy.ps1
   ```

2. Start `PeekLab.cmd`, press Start below a mode, and press Join.

## In the game

| # | Do this | You should see |
|---|---|---|
| 3 | Play each Re-peek arena for a few reps | You start hidden, and a short step to the side shows the bot. The bots stand where you would expect somebody |
| 4 | Play each Hold arena | You look at the angle you would hold. Bots come from real entrances, not from strange corners |
| 5 | Watch how a bot swings | It comes **fully into view**, then stops and shoots. Before, some stopped behind the wall |
| 6 | Watch the short peeks | The bot shows itself for a moment and goes back |
| 6a | In Hold, change the setting "Chance of a slide" to 1 for a while | The bot steps out, shoots, and crouches back into cover while it shoots in bursts |
| 6b | Fight bots that stand still | Some crouch just after their first shot, and stand up when you hide |
| 7 | In "A site: two pairs that trade", kill the first bot | A second one comes from the same side, up to about 2 seconds later |
| 8 | Play each Clear arena | The blue line is a way that you would take, and you can walk all of it |
| 9 | Play the retakes and the two "After the plant" arenas | They feel different from the normal ones |

## What to write down

For each arena, one word is enough: **good**, **odd** or **remove**. For an odd one, write the name of the arena and what was wrong, for example "Hold van: nobody ever comes from there".

Useful to know:

- A spot that is never used in your games
- A spot that you miss
- A wrong callout, because the names were not checked by a second person
- Bots that come too early, too late or too often from one place
- An arena that is much harder than the others

The positions can be fixed in `tools/arena-lab/plans/de_mirage.json`. See [making arenas](making-arenas.md).
