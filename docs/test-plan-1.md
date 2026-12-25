# Test plan: milestone 1, playable Re-peek

About 15 minutes. There is no menu yet, so everything is a chat command.

## Before you start

1. Close the server window. Your game can stay open.
2. Copy the new version to the server:

   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts\deploy.ps1
   ```

   This also removes the milestone 0 test plugins (`!sp_...`) from the server.
3. Start the server:

   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts\start-server.ps1
   ```

4. In the CS2 console, type `connect 127.0.0.1:27015` and join a team.

## Play

| # | Do this | You should see |
|---|---|---|
| 1 | Type `!start repeek` | You stand on A ramp behind cover, frozen for half a second, with a full AK |
| 2 | Strafe right to peek A site | One bot stands at one of five places, holding still |
| 3 | Peek and hide again quickly | The bot does not shoot. The first time you have about 450 ms |
| 4 | Peek again and stay out | It shoots sooner, after about 250 ms |
| 5 | Kill the bot | "Success", and the next rep starts within a second, with another place |
| 6 | Let the bot kill you | "You died", and you are back at the start within a second |
| 7 | Type `!debug` | Bot state, sightings, reaction timer and seed. Type it again to hide it |
| 8 | Type `!restart` in the middle of a rep | The same bot place again |
| 9 | Type `!set reactionMs 900`, then `!set playerWeapon usp_silencer` | Both work from the next rep. `!set` alone lists all settings |
| 10 | Type `!set headshotOnly true` and shoot the body | Body shots do nothing |
| 11 | Type `!stop` | The bot leaves and chat shows your stats |
| 12 | Start again, play, and disconnect in the middle of a rep. Join again | No bot is left on the server |
| 13 | **Play 50 reps in a row** | No stuck bot, no second bot, no manual restart |

`!next`, `!prev` and `!repeat` also work, but with one arena they only start a new rep.

## Please judge

- Is the start really hidden for all five places?
- Do the five places make sense, or is one of them odd, for example inside something or out of reach?
- Do 450 ms and 250 ms feel fair? Is the aim too good or too bad?
- Is the pause between reps comfortable?

If something goes wrong, type `!debug`, take a screenshot, and note the seed.
