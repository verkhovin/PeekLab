# Test plan: after your feedback on the pro arenas

Close PeekLab, then run `scripts\deploy.ps1`, and start it again. About 10 minutes.

| # | Do this | You should see |
|---|---|---|
| 1 | Hold, stand still and then step around in the ring | No drifting or pulling back. The ring is on the ground, and leaving it does nothing |
| 2 | Hold, 10 reps | The first bot comes after about a second, then one after the other, sometimes two together |
| 3 | Hold, watch how they come out | A straight path, with the gun already pointing at you |
| 4 | Any mode, look around before you move | No shoulder, hand or gun of a bot in view |
| 5 | Clear, 10 reps, also Palace and Retake B | Bots along the whole way, and still sometimes an empty corner |

Tell me:

- Is the pulling really gone? Only a person can feel that.
- Is Hold now too fast? `peekGapMinMs`, `peekGapMaxMs` and `doublePeekChance` are in the settings.
- Is Clear too hard with 7 bots?
