# Test plan: milestone 3b, the rating

Play about 30 reps in one mode. That takes 10 to 15 minutes.

1. Close the PeekLab window, and copy the new version to the server:

   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts\deploy.ps1
   ```

2. Start `PeekLab.cmd`, start the server and join.
3. Difficulty should already be **My rating**, with 1000 for every mode. Start a session.

| # | Do this | You should see |
|---|---|---|
| 4 | Play a rep | At its end, the rating and its change, such as "Hold 1040 (+40)" |
| 5 | Look at the panel | The same number, and a graph that grows with each rep |
| 6 | Type `!set botCount 2` in chat | The panel says that reps do not count now. The number stays the same |
| 7 | Press Undo this on the page | From the next rep on, they count again |
| 8 | Use Restart rep, and play that rep to the end | It does not count, because you knew where the bots were |
| 9 | Choose Easy, and play a rep | It does not count |
| 10 | Go back to My rating, and play until you have about 30 rated reps | Later reps change the rating less, by 8 or 12 points |
| 11 | Close PeekLab and start it again | Your rating is still there |

## Please judge

- **Did you win about 6 of 10 of the last reps?**
- **Do the bots feel like people now?** Strafe in front of one, then stop or turn suddenly. Its aim should run on for a moment.
- Which part feels wrong, if any: the reaction, the aim, or how they follow you? Each has its own number in `content/rating.json`.
- Does the rating jump up and down with the arena? Then each arena needs its own correction.
