# UX review: what players practise, and where PeekLab gets in the way

26 December 2026, after the project owner's first longer play test.

**How sure is this?** Three kinds of evidence, best first: what the owner said, requests that players wrote for a similar open source plugin ([OpenPrefirePrac](https://github.com/lengran/OpenPrefirePrac/issues?q=is%3Aissue)), and guides, many of them by companies that sell training. No study was found that measures whether this kind of practice helps in matches. The ranking at the end is a judgement.

## What players want to practise

| Situation | In PeekLab | What is missing |
|---|---|---|
| Clear a path into a site | Clear | Maps other than Mirage |
| Hold an angle | Hold | An AWP or pistol with the rating |
| Jiggle for information, then fight | Re-peek | |
| Win the second duel after a kill | New: a bot that swings when another one dies | More arenas with it |
| Trade a teammate | Nothing | A second player, or a bot on your side |
| Retake, or defend a planted bomb | Nothing | A bomb and a clock. Other plugins do this well |
| Warm up for ten minutes before a match | Possible | A start with one click, and an end |
| Work on one weakness | Results for each arena | |
| Practise a spot where you just died | The editor | Add my position, planned in milestone 4 |

## What was wrong, and is changed now

| Problem | Now |
|---|---|
| CS2 always showed a warmup notice | One endless round without warmup |
| Blood and guns stayed on the ground | Removed before every rep and at the end |
| With My rating, all settings were visible, and touching one switched the rating off | **My rating** and **Custom** are two choices. My rating has no settings. Custom remembers yours |
| Easy, Normal and Hard did not show what they do | The values that a level sets are directly below it |
| Another map needed a server restart | Choose it at the top, or type `!map`. The server keeps running |
| A map without arenas was a dead end | A button makes arenas for that map |
| Several player starts: unclear what happens | The editor says in words what happens in a rep, numbers the starts, and can make one arena per start |
| Every swing was random | A swing can wait for the death of another bot |
| Reps followed each other without a break | A rep starts when you move |
| You did not see where you lose | Each arena shows how many of your last 20 reps you won |
| You died and did not know why | The bot, how fast it was, how far away your crosshair was, and when you fired |

About several starts: players of OpenPrefirePrac [complained about bots that look the wrong way](https://github.com/lengran/OpenPrefirePrac/issues/18), and suspected that it comes from sharing one position between practices. Several starts with the same bots have the same weakness. So the advice is one arena per start, unless the starts are close together.

## What is still not good

Ranked by how much it helps, compared with the work.

| # | Problem | Suggestion | Work |
|---|---|---|---|
| 1 | **Only Mirage has arenas.** Players practise the maps that they play, and 16 of 17 maps are empty | Starter arenas for two or three more maps, made in the editor and judged by a person | Medium |
| 2 | **The rating only works with the AK.** An AWPer or a pistol round cannot be practised with it. Players of similar tools [ask for a free choice of weapon](https://github.com/lengran/OpenPrefirePrac/issues/20) | Choose the weapon next to My rating. First decide whether each weapon gets its own rating | Medium |
| 3 | **From editing to playing takes too many steps:** save, back, Practice, find the arena, start | The planned Test button | Medium |
| 4 | **The first start has many steps:** start the server, join, choose a team, go back to the browser, start | "Start practice" does what is missing: starts the server and waits for you, and PeekLab puts you in a team (**done**) | Medium |
| 5 | **Arena names say little** if you do not know the map well | A small map next to each arena, with the start and the bots (**done**) | Small |
| 6 | **Practice has no end** | An optional goal, such as 30 reps or 10 minutes, and a summary at the end | Small |
| 7 | "Reps per arena, 0 is endless" is a riddle | A choice: 1, 3, 5, Endless | Tiny |
| 8 | Switching to the browser during play is slow | Bind keys for next, restart and stop, and show how on the page | Small |

Decided on 26 December 2026: the Test button (3) waits, and there is no button for the worst arenas for now. Number 1 is worth the most, but it needs somebody who plays these maps.

## Better left out

- **More conditions for swings,** such as "when the player shoots" or "after 5 seconds". Each one makes the editor harder to understand. The trade covers the common case.
- **Different bots for each player start.** Two arenas do the same and are easier to read.
- **Retakes, grenades and aim maps.** Other free tools cover them.

## Sources

- Requests by players of OpenPrefirePrac: [all routes in a row](https://github.com/lengran/OpenPrefirePrac/issues/25), [bots that come back at once](https://github.com/lengran/OpenPrefirePrac/issues/23), [finer difficulty](https://github.com/lengran/OpenPrefirePrac/issues/17), [fewer steps between runs](https://github.com/lengran/OpenPrefirePrac/issues/14), [help when joining](https://github.com/lengran/OpenPrefirePrac/issues/8)
- What a commercial tool offers: Refrag on [holding against crossfires](https://refrag.gg/blog/crossfire-cs2-training-mode-by-refrag/), [prefire](https://refrag.gg/blog/prefire-cs2-training-mode/), [modes for two, including trades](https://refrag.gg/blog/refrag-modes-that-are-great-for-co-op-with-friends) and [common entry mistakes](https://refrag.gg/blog/4-of-the-worst-cs2-entry-fragging-mistakes-that-you-probably-make/)
