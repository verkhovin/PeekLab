# Test plan: milestone 2, Hold and Clear

About 25 minutes. Everything is still a chat command.

## Before you start

1. Close the server window. Your game can stay open.
2. Copy the new version to the server:

   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts\deploy.ps1
   ```

3. Start the server:

   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts\start-server.ps1
   ```

4. In the CS2 console, type `connect 127.0.0.1:27015` and join a team.

## Hold

| # | Do this | You should see |
|---|---|---|
| 1 | Type `!start hold` | You stand in a defensive position. Nobody is in view |
| 2 | Wait | One bot at a time steps out. Some only jiggle: out and straight back |
| 3 | Kill all four | "Success", then the next arena |
| 4 | Walk away from the start | "Go back to your position", and after two seconds the rep starts again |
| 5 | Let a bot swing, and hide | It goes back to its place and tries again later |
| 6 | Type `!set maxActiveSwingers 2` | From the next rep, two can come at once |
| 7 | Play all six arenas with `!next`, then `!stop` | Stats: success, kills, deaths, headshots, time to kill, multi-kill reps |

## Clear

| # | Do this | You should see |
|---|---|---|
| 8 | Type `!start clear` | A blue line on the ground shows the way |
| 9 | Follow it and kill what you meet | Most bots hold an angle. Some step out when you come near |
| 10 | Reach the end with bots left | "End of the route", with the number still alive |
| 11 | Kill everyone before the end | "All clear. Go to the end of the route" |
| 12 | Die once, and play the same arena again with `!prev` | Other places are used, because each rep takes about 70% of them |
| 13 | Type `!set showRoute false` | No line, from the next rep |
| 14 | Play all five arenas, then `!stop` | Stats: success, clear time, bots killed, first bullet hits, and who killed you most |

## Re-peek

| # | Do this | You should see |
|---|---|---|
| 15 | Type `!start repeek` and play all seven arenas | You start hidden, and can peek to one side |

## Please judge

- **Which arenas are good, which are bad, and which feel unlike a real match?** Type `!debug` to see the arena and spot names.
- Hold: is one swing at a time right? Do the bots come from places that make sense?
- Clear: is it too hard? Try `!set spotShare 0.4` for fewer bots, or `!set reactionMs 700` for slower ones, and tell me what feels right.
- Is the blue line helpful or in the way?
- Are all three modes worth practising with? That is the goal of this milestone.

Settings you change stay until you leave the server, also when you switch modes.
