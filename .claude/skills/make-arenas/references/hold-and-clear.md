# Hold and Clear

Clear uses numbered maps and cards too. `clears.py` makes them. A person played the first three on Mirage and called them "alright", and asked for the rest without other changes, so these rules hold until they say more. Later they played all 16 and had them built in without a change. Hold uses numbered maps and cards, like Re-peek. A person reviewed all 20 cards of Mirage and played three of them (Firebox, Window, Van), without the trades that came later. When they say more, replace guesses here with it.


## What carries over

- The situation has to be one that players know, and the first look has to explain it.
- Variety: more places than play in one rep, a random shift where the place allows it, no two bots that are the same fight.
- Look at each bot and ask whether it belongs to this situation, and whether somebody really stands or comes from there.
- Decisions of people stay, apart from generated files.

## Bots that trade

A person made this a rule for both Hold and Clear: often there is another bot that trades the first one. It makes a rep more real, it trains the second fight, and it fills places with few bots.

- **Quite a few, not all.** About 60% of the bots have one. On a hold with 6 bots or fewer, all of them, and some from two sides.
- **Half of the time.** `chance` 0.5, so that nobody can count on it.
- **On top of the limit.** A trading bot does not count toward the 4 bots of a rep. The game does this by itself.
- **Not always from the same place.** About half start next to the bot they trade. The others come from another corner: one peeks from short, you kill them, and the next swings from connector.
- They obey the same rules as every other bot: hidden from the whole area, a way that fits, and a swing that you can see.

For Hold, `holds.py <map> trade <numbers>` adds them to finished cards. In the picture they are blue, and T4 trades bot 4. For Clear, `trade` in the plan says how many bots get one. The arenas of Clear do not follow this rule yet: only three of the seven on Mirage have trading bots, and just 2 to 4 each.

## What does not

- **Free places that stand in the open.** They work in Re-peek, because only one bot plays and you expect it. In Clear, several standing bots in the open at once felt wrong: three or four waiting there is not a fight, it is a shooting range.
- **Places with only 2 pros.** In Hold and Clear a bot also needs a way that pros walked, so keep the 5 pros of the builder, and 3 for planted situations.

## Hold

The player stays in a small area, and bots swing out at them. In Re-peek the question of a card is "where do I swing?". Here it is **"where will they come from, and can I stand here and be ready for it?"**

### Choose the holds

```
python holds.py de_mirage found     # where pros hold, the most used places first
python holds.py de_mirage map       # numbered pictures of ~/arena-lab-data/de_mirage/holds.json
python holds.py de_mirage card 2 7  # the area, every bot with its swing, and where in the view each one appears
```

1. Read `found` before the old list. On Mirage the old list lacked the most used CT position of the map (Firebox, 133 pros) and the CT inside apartments, because somebody had written the list from memory.
2. Take a place when players have a name for it, about 40 pros use it (10 after a plant, there is less data), and most look the same way. Where the views differ a lot, it is a place to pass through and not a hold.
3. Write it into the list `holds` in `~/arena-lab-data/<map>/holds.json`: `n`, `id`, `short`, `name`, `part` (one picture each), `team`, `at`, `yaw`, `planted`, `status`, `notes`. Numbers never change. Keep the ID of an arena that exists, so that its results stay.
4. Look at each picture. The cone is the view of the player, the red dots are where enemies fought from. Doubt a hold when the dots are not in the cone. After a plant, most pros in apartments looked away from the site, and most enemies of ticket came from behind. A person split that one: from ticket toward the site, and from ticket toward CT spawn.
5. **Nobody comes from behind, from too far, or from a place that is not part of the hold.** A person said this about Jungle, where a line went through connector to mid. The match data is full of such lines. Name the areas that do not belong in `not`.

| Field for the card | Meaning |
|---|---|
| `not` | Names of areas that are not part of this hold |
| `without` | Places `[x, y]` where no bot may appear, within 60 units |
| `yaw`, `side` | The middle of the hold, and how many degrees beside it count, normally 55. Turn `yaw` when a direction that belongs to it is missing |
| `look` | The first look, when the person wants another one than the tool chose |
| `exact`, `radius` | The place and the area, when the person gives them |
| `bots`, `only` | Bots that are fixed: `pos`, `way`, `pros`. With `only`, the tool adds no others |
| `search` | For a thin card: tries free floor up to so many units around, for example 144, also where no pro held |
| `key`, `after`, `chance` in `bots` | A bot with `after` only comes when the one with that `key` dies, in `chance` of the reps |

### Judge a card

- **The place to stand decides everything.** The middle of where pros hold is often right behind their own cover. From there, all of mid appears at one angle, which is the edge of your own window, and no bot can hide. Moving 37 units gave 13 bots instead of 6. The tool tries up to 14 places that pros used and prefers different corners. Look at the right side of the card: a column of bots at one angle is the sign of this mistake.
- **Stand on the ground, with room to move.** A person stood on the bumper of the van and found it weird. The tool leaves out places on objects and at edges. When the place moves, some directions can become hard to see. Take those out, as with apartments at Van.
- **A small area of 44 is fine for players**, and often doubles the bots. The tool starts with it and takes a larger one when that costs no bots.
- **Every bot appears on the screen from the first look**, so within 50 degrees.
- **At most 3 at one angle, trades counted**, within about 3 degrees to each side. The tool does not count trades, so look yourself. Look for copies that the tool does not notice, and take out the one with the fewest pros.
- **A long run before it is in view is a doubt.** A person took out one with 360 units. More than about 200 means that the bot is late, and that you hear it coming.
- **No swing that drops down stairs or a ledge.** A person called that clunky (connector stairs on Mirage). Look at the heights along the way.
- **Near and far on both sides.** A person missed close bots at Window, where most were 1,500 units away, and missed the palace side at Firebox, where most came from the left.
- **Two that run out of the same opening, one after the other, are fun**, but only sometimes. Use `after` with a `chance` near 0.6.
- **10 or more bots.** With 3 to 5, and up to 4 in each rep, you see nearly the same fight every time. That is what was wrong with 5 or 6 bots in Re-peek, and many Hold arenas have fewer.
- **Two or three directions, and every one named.** The player should be able to say "ramp, palace, connector". All from one gap makes you hold a single pixel, and more than about 80 degrees to the side cannot be held by one person.
- **Different distances and different edges** in each direction: near and far, left and right side of the same opening. Otherwise the crosshair never has to move.
- **Hidden from the whole area until the swing**, not only from its middle, and with a margin as in Re-peek. The first complaint of a player was that bots were seen before they swung.
- **The way of the swing is one that pros walked.** Swings into the view of a real holder come first (many `pros`). Then the tool adds corners that at least 8 players passed at some time (`pros 1`), because after a plant there is little data. That gave 11 bots instead of 3.
- **The area is a place to play from.** There is something to hide behind in it. A larger area is not better: each unit more takes hidden places away from the bots.
- The first look goes to where most enemies come from, not to a wall and not to the middle between two directions.
- Leave `styles` out of a swing. Which movement a bot uses is the job of the mode, and limits in an arena made all bots move alike. What fits depends on the place: quick peeks and slides back need the corner within 90 units of the hidden spot, and slides into the open need 60 units of `maxDistance` after it. If neither is true, only wide, strafe and jiggle are left.

The area that the game draws stays. It is a rule of the mode and not a hint. The most used place can be a bad one, if nobody can strafe into its view. Then take the next one near it.

### After feedback

Keep what the person approved. Copy those bots into `bots` of the hold, set `only`, and add the new ones there, so that nothing else moves. Then look for a start from which the kept ones still work and the new ones are hidden, usually within 40 units. When no start keeps everybody, say which ones went and why.

### Build

```
python holds.py de_mirage trade 2 7       # after the card and before the approval
python holds.py de_mirage approve 2 7
python holds.py de_mirage test 2 7    # makes arenas from them in the test set. "sets.py de_mirage hold publish <id>" after playing
```

Changes of people in the editor are safe, see `repeek.md`. Then check in the game with `peeklab_checkarenas hold`: every bot comes into view, and the circle of the area is drawn at a good part of its size. It once was a bright dot at the feet of the player.

A hold that stays under 7 bots after `search` does not have to go. I proposed to drop three, and the person kept them and wanted trades there instead. With 6 or fewer, the build also lowers the rep to 3 bots, so that the reps differ.

## Clear

The player walks a route, and angles have to be cleared one by one. The question of a card is **"what do I have to clear next, and does it come from where I would check?"**

### Choose the routes

```
python clears.py de_mirage found      # chains of areas that pros walk, the most used first
python clears.py de_mirage map        # numbered pictures of ~/arena-lab-data/de_mirage/clears.json. Numbers after it draw only these
python clears.py de_mirage card 1 6   # the route, every bot, and when and where in the view you meet it
python clears.py de_mirage keep 6     # after feedback: every bot of this card stays, and a new card only adds
python clears.py de_mirage drop 5 --at -552 -2138   # takes one bot out, and nothing takes its place
python clears.py de_mirage approve 1 6
python clears.py de_mirage test 1 6    # as for Hold
```

1. Read `found` before the old list. It showed five kinds of retake where the old list had two, and that CTs push apartments, palace, mid and ramp often enough to train it.
2. Write each route as a chain of 3 to 6 areas in `way`, with the callouts of the plan. The line is a real walk of one player, the one most like the others that works without a jump. About 20 walks are enough, after a plant 10.
3. Look at the end of each line first. Many first tries stopped at the edge of the site, before anything there was cleared. Add an area to `way`, or raise `into`.
4. Then the length: 1,200 to 2,300 units, 6 to 11 seconds without a stop. A shorter one has no room for enough bots.
5. No route at all mostly means that pros jump or get boosted there. Start after the jump, as with palace from the balcony.
6. Grey dots are enemies who mostly shot from behind the player. They do not belong to the route. If they are more than about a third of the fights, doubt the route.
7. Two routes with the same first half and the same site become one. A person merged apartments to site and apartments to bench: "we do not bring all the bots to the actual rep", so one pool with the bots of both varies enough. Two that split early, like ramp and under palace, stay apart.

| Field | Meaning |
|---|---|
| `way`, `team`, `planted`, `part` | The chain, who walks it, and which picture it is in |
| `not`, `without`, `side`, `far` | As in Hold: areas and places where no bot may be, and how far to the side (80) and away (1,500) they may be |
| `more` | After `keep`: how many bots to add in an area, such as `{"connector": 2, "window": 2}`. A shorter view (200 units) is enough there, because a person asked for the place |
| `bots`, `only` | The bots that stay, written by `keep`. Take one out or move it here |
| `before`, `into` | How many units before the end of the first area it starts (260), and how far it goes into the last one (160) |

### Judge a card

- **The pool is about twice as big as a rep.** One bot plays for about 170 units of the route, never more than 10, and fewer when the pool is small, and trades come on top. With 13 and their trades, the test player won only 4 of 20 reps.
- **About half stand and hold an angle, the others swing.** Squares and circles in the picture.
- **Nobody comes from more than 80 degrees to the side**, and nobody runs away from you. The first cards had bots nearly behind the player, and one that ran from mid into connector.
- **Look at the lower chart.** It shows the bots in the order in which you meet them. A gap of more than 350 units is a doubt, and so is a pile at one place.
- **A swing stays in view while you walk on**, for 330 units. A trade starts up to 1.8 seconds after the kill. Without this rule, somebody who kept walking never met the bot, one stayed alive, and the rep did not end. For a trade 330 is not enough: on Ancient, those that were in view for less than about 1,000 units, with more of the route still to come, were missed now and then, a different one in each run. Take all of these out at once.
- **A bot that trades is hidden for longer**, until 180 units past the place of the first one, because not everybody kills at once. All bots that were seen too early in the game were such ones. At 230 units none were seen, but a third of the trades were lost. At 180 it is about 3 in 100.
- **Test in the game twice, and play normal reps too** (`peeklab_selftest`). The bot that stops a rep from ending is named in the log. When the model says yes and the game says no more than once at the same place, put it into `without`. Two runs can both pass by luck: one bot was missed in 3 of 6, so use three after a change.
- **Take a bot that was missed out with `drop`.** With only `without`, the tool put a neighbour in its place, and the game missed that one too. About one bot in 30 had to go on Mirage, mostly trades at the far end of the site.
- **Normal reps find what the check of all bots does not.** On Inferno a bot on the edge of a wall could not move, and one behind an unknown object was never seen. Both passed `peeklab_checkarenas`, and both kept a rep from ending. `peeklab_selftest` plays only the built-in sets, so copy the test set into the `content/arenas/<map>/<mode>` folder of the plugin on the server for the run, and remove it afterwards.
- **At the end, check the whole test set together, three full runs.** Other bots play then than in a check of a few arenas, and three more misses came up. A run of 16 arenas takes about 2.5 minutes, so start no more than three at once.
- **"The route can be walked. Stuck" in the self-test may be harmless.** The test player turns around at the end, and after a jump there is no way back up. Look for the bot that was left.
- **`LOOK: nobody between` at the end of a route is no problem.** The rep ends when the last bot is dead.
- **The game takes 40 bots in one arena.** The tool leaves out trades when a card has more, those with the fewest pros first.
- **A long line is fine when it is a real angle.** A person kept a bot deep in connector, seen from mid, and wanted more there and in window. Another one far away was moved, not removed. So ask about far bots, and do not remove them by yourself.
- **No crowd at the last step.** Stepping onto a site or a balcony shows everything at once. More than 3 new bots in 100 units is too many. Six at the end of one route were half of its bots.
- **Adding bots elsewhere does not fill a gap.** Connector and window are only in view at the start of the route to short, so the empty part on short stayed. Check the lower chart again before you say that it is solved.

### Older rules for the bots


- The route line stays, for the same reason.
- Bots seen before they swing are the most common complaint. Hidden means from every step of the route, also a little beside it.
- A mix: some hold an angle behind cover, others swing, and not more than 2 standing ones come into view together.
- No long empty part, and no long walk before the first one.
- The old Mirage arenas ramp, palace and apartments hold bots that a person placed by hand. That person said yes to replacing all seven old arenas of Clear on Mirage. On other maps, ask first.
