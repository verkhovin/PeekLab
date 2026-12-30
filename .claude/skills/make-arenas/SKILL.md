---
name: make-arenas
description: Make, rework or judge PeekLab arenas on any CS2 map, with numbered maps and review cards that a person approves before anything is built. Use this whenever somebody wants arenas, peeks, holds, routes or bot positions for a map or a place ("do Inferno next", "make the other Mirage cards", "add a peek from ladder room", "this start feels weird", "the bots are too easy to learn"), wants a new map covered, or gives feedback after playing an arena, even if they do not say "arena" or "card". Covers Re-peek, Hold and Clear, and arenas that need an update after new matches.
---

# Making arenas

A data pipeline alone does not make a good arena. We tried: positions from 35 pro matches, checked by a map model and in the game with 0 failures, and playing them still felt weird. The starts faced walls, nobody could tell where to swing, and with 5 or 6 bots you knew them all after a few reps. Arenas became "very good" when three parties each did what only they can do:

| Who | Does what | Cannot do |
|---|---|---|
| Matches and map model | Where pros stand and peek, what is hidden, what comes into view | Know whether a place means anything to a player |
| You | Choose the situations, look at every picture, throw out what makes no sense, say what you doubt | Feel how it plays |
| The person | Knows the map, approves each card, plays the result | Read 200 coordinates |

So use the tools for candidates, use your own judgement on every one of them, and spend the person's attention only on pictures and real doubts.

## The rules that keep the work safe

- **No arena file changes before the card is approved.** Changing files first cost the person a lot of play tests.
- **The arena is the master copy**, with everything the person changed in the editor. A card is only a proposal, and when it has become an arena, its work is done. The lists of places and the cards are in the data folder (`~/arena-lab-data/<map>/peeks.json`, `holds.json`, `clears.json`), not in Git. The person decided this on purpose: they may be lost, and then we think again. So never build an arena again from an old card.
- **Never remove or overwrite what a person placed by hand**, even when a check complains about it. A rebuild once wiped 19 hand-made bots. The tools keep every arena that you do not name, and print `KEPT`. Use `--replace` only when the person asked for exactly that. After a change to the code that writes arenas, run `python test_sets.py`.
- **No arrows, hints or text in the game that explain an arena.** Three versions were tried and all confused people. If a start needs explaining, it is the wrong start. The arrow on a card is only for the review.

## The workflow

1. **Prepare the map.** For a map without `tools/arena-lab/plans/<map>.json` and mined data, follow steps 1 to 4 of `docs/making-arenas.md` first. That includes a download of many GB, so say how large it is and ask before you start it.
2. **List the situations on a numbered map.** Send the pictures with a short table: the number, the name, how sure the start is. Coordinates or a list of names without a picture cannot be reviewed. The person answers "drop 6, add one from ladder room to mid".
3. **Make cards for about three of them**, different kinds. Look at every picture yourself, fix what is wrong, and only then send them. More cards before the first feedback only multiply the same mistake.
4. **Apply the feedback.** Decide whether each remark is about this card or about all of them. "Should be closer and off-angle" was said about one ramp and is now a rule for the whole mode. Write general ones into this skill, and special ones into `notes` of that peek.
5. **Put the approved ones into the test set** with `test 4 7`, in the person's own arenas next to the built-in ones, and check it in the game.
6. **The person plays.** Ask short questions: Is the start obvious? Are the close bots fair? Is it still fresh after 20 reps? Nothing counts as finished before this step, and nothing is pushed. They may fix things themselves in the editor, and those changes are part of the arena from then on.
7. **Publish what they approved**: `python sets.py de_mirage clear publish ramp short`. It copies these arenas from the test set as they were played, and leaves the others alone. Then make the rest of the cards. An old arena that has to go is deleted in the editor (`just dev --EditBuiltIn`), after the person said so.

## A whole map with a maker and a reviewer

On Inferno the person asked for all modes in one go, without approving cards in between: one agent makes the cards, another one judges them, and the person plays the result. Do this only when they ask for it, because agents cost a lot. What worked:

1. **Settle the callouts in the plan first.** Routes, `not` and names all depend on them.
2. **Three cards per mode, then the review, then all the rest.** The first nine showed mistakes that would have been in all 43: a first view beside the fight, many bots at one angle, a crowd at the last step of a route.
3. **The reviewer does not see the reasons of the maker.** Give it the pictures, the card files and the lists without `notes`. Somebody who has read the reason stops looking. It also judges the set: what is missing, and which two are the same.
4. **Every "must" names a bot or a coordinate**, so that the fix needs no discussion. Taking a bot out is better than moving things. Two rounds are enough, and you settle what is left.
5. **Check the drafts in the game before the last fixes, not after them.** The game finds other things than a reviewer: a trade that never comes into view, a start area against a wall. Then there is one round of fixes and not two.
6. **Send the person a short list of doubts**, with the arena names, and say that no person has seen these arenas yet.

## A whole map without matches

Ancient was made in one afternoon this way, and the person was happy with all of it. Choose the spots and routes from the top view of the map and from what you know about how it is played, and let the map model check what can be seen. Then make the cards of all modes in one go, drop the thin and the double ones yourself, and send the rest with a short list of doubts. The checks in the game stay the same. Matches still help where you do not know the map well.

## When an arena exists already

New matches do not mean a new arena. The person wants to see what to add to theirs and what to take away.

1. Make a new card for the same place from the new matches.
2. Compare it with the arena in `content/arenas`: spots in both stay exactly where the arena has them. Spots only in the card may be added. Spots only in the arena may go, but not the ones that a person placed. The history of the file in Git shows those.
3. Send one picture with the three groups and a reason for each suggestion. The person decides.
4. `python sets.py <map> <mode> test <id>` copies the arena into the test set. Make only the agreed changes there, check it in the game, and let the person play. Then publish. Keep its ID, so that results stay.

There is no tool for the comparison yet. Write it when this comes up for the first time.

For each mode, read its reference before step 2:

- **Re-peek**: `references/repeek.md`. The tool, what makes a good start and good bots, and how to look at a card. Proven by playing.
- **Hold and Clear**: `references/hold-and-clear.md`. For Hold, `holds.py` finds the holds of a map, draws the cards, adds bots that trade and makes the arenas. `clears.py` does the same for the routes of Clear. Mirage is done in all modes.

## How to send something for review

- Send the pictures themselves, not paths. Say once how to read them: green dot is you, green arrow is the swing, red bots come from matches, yellow ones are your additions, the halo is the random shift.
- Name your doubts by number, with a recommendation: "5, bots 4 and 5: only 2 pros each, the first I would drop". Yellow bots deserve the most doubt.
- Say what you already took out yourself, and why.
- Show how to answer in few words: "3 good", "5: remove 4", "15: add a bot on cat".
- Say that no map files changed, as long as that is true, and what was only checked on the model and not in the game.
- Close with one question.

## Keep learning

When a person corrects something that this skill did not warn about, add it here or in the reference, with the reason. A rule without its reason cannot be applied to the next map. When feedback contradicts a rule, the feedback wins: the old "no bot nearer than 300 units" was reasonable, and wrong.

Pictures show Valve's radar and stay in the data folder. Commit the arena files and the plan, never pictures, cards or match data.
