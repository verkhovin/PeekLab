# Hold and Clear

These modes still come from `build.py` and a plan, as `docs/making-arenas.md` describes. The review with numbered maps and cards has only been proven for Re-peek. What follows is what carries over, and what we know from people who played.

There is no card tool for them yet. Draw finished arenas with `plot.py <map> arenas <file>`, build into another folder with `--out`, and review those pictures in the same way: numbered, about three first, doubts named, nothing in `content/arenas` before a yes. When this has worked for one map, make a tool like `peeks.py` and write down here what was learned.

## What carries over

- The situation has to be one that players know, and the first look has to explain it.
- Variety: more places than play in one rep, a random shift where the place allows it, no two bots that are the same fight.
- Look at each bot and ask whether it belongs to this situation, and whether somebody really stands or comes from there.
- Decisions of people stay, apart from generated files.

## What does not

- **Free places that stand in the open.** They work in Re-peek, because only one bot plays and you expect it. In Clear, several standing bots in the open at once felt wrong: three or four waiting there is not a fight, it is a shooting range.
- **Places with only 2 pros.** In Hold and Clear a bot also needs a way that pros walked, so keep the 5 pros of the builder, and 3 for planted situations.

## Hold

The player stays in a small area, and bots swing out at them.

- The area that the game draws stays. It is a rule of the mode and not a hint.
- A bot is hidden from the whole area until it swings, not only from its middle.
- Bots come from different sides, within about 80 degrees of where pros look there. Several from one gap make you hold a single pixel.
- The most used place can be a bad one, if nobody can strafe into its view. Take the second one with `choice`.

## Clear

The player walks a route, and angles have to be cleared one by one.

- The route line stays, for the same reason.
- Bots seen before they swing are the most common complaint. Hidden means from every step of the route, also a little beside it.
- A mix: some hold an angle behind cover, others swing, and not more than 2 standing ones come into view together.
- 12 to 20 bots, with no long empty part and no long walk before the first one.
- The Mirage arenas ramp, palace and apartments hold bots that a person placed by hand. `check.py` and the check in the game complain about some of them. Leave them, and mention it.
