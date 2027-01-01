# Making arenas from pro matches

This is the recipe behind the built-in arenas on Mirage, Inferno, Ancient, Nuke and Dust 2. Follow it to do another map. The tools are in `tools/arena-lab`.

**Since December 2026, new arenas are made from cards**: a card is a picture of one proposed arena, and a person approves it before it becomes one. All arenas on Mirage, Inferno, Ancient and Nuke were made like this. It also works without matches, as on Ancient. Steps 1 to 3 are the same, step 4 needs only the `callouts`, and then `peeks.py`, `holds.py` and `clears.py` take over. How to use them, and how to judge an arena, is in [the skill for agents](../.claude/skills/make-arenas/SKILL.md), which people can read as well. `build.py` and the `arenas` of a plan are the older way, which made the arenas on Dust 2.

**The arena files are the master copy.** Cards, lists of places and match data are only for the work and stay in the data folder. No tool replaces or removes an arena that nobody named.

Expect most of the work in steps 4 and 6: choosing the situations, and looking at the results. The rest is commands.

## The idea

A good practice position answers three questions, and pro matches answer all of them:

| Question | What we take from the matches |
|---|---|
| Where does the enemy stand? | Places where many different players stand still, or hardly move when a fight starts |
| Where does the enemy come from? | Places where many different players walk into the view of somebody who holds |
| How does the player get there? | The start of real peeks, the most used holding place, and one real walk for a route |

A person chooses the situations, such as "ramp against A site". The matches give the positions. A model of the map checks each one. The game has the last word.

## 1. Prepare

You need the test server from `scripts\setup-server.ps1`, because the map comes from its files, and Python 3.12 or newer.

```powershell
cd tools\arena-lab
python -m venv $HOME\arena-lab-data\venv
& $HOME\arena-lab-data\venv\Scripts\Activate.ps1
pip install -r requirements.txt
```

All data goes to `arena-lab-data` in your home folder. Set `ARENA_LAB_DATA` to use another place.

## 2. Get the matches

```powershell
python select_demos.py de_inferno --count 40 --per-team 99 --events "IEM Rio 2026,PGL Bucharest 2026"
python download.py de_inferno --workers 3
```

The first command only makes a list with sizes. Look at it before the second one, because 35 maps were 17.5 GB. Each demo is read and then deleted, and what stays is small. When a download fails, run the command again: it goes on where it stopped.

- **Source:** the [OpenCS2 dataset](https://huggingface.co/datasets/blanchon/opencs2_dataset_demo), CC BY 4.0. Its demos come from HLTV.org.
- **How many:** 30 maps or more. With fewer, rare situations such as retakes do not have enough different players.
- **Which:** top events, many different teams, and only matches from the current version of the map. Check when the map last changed. Old positions on a changed map are the worst mistake, because they look right.

## 3. Read out the fights

```powershell
python geometry.py de_inferno     # The walls and floors of the map. Again after each update of the map
python mine.py de_inferno         # Fights, holds and trades
python behaviour.py de_inferno    # How pros move and shoot
python plot.py de_inferno holds   # A picture of where they hold
```

| What | How it is found | Used for |
|---|---|---|
| Hold | A living player who stands still for a while | Bots that stand, and your place in Hold |
| Fight | Two players who come into each other's view, with damage | Who peeks whom, from where |
| Entry | A step from hidden into view of a holding place. From all rounds, not only fights | Swinging bots |
| Trade | A teammate who comes into view after a death | Second bots, and their delay |
| Walk | One player's way through two or three areas | Routes in Clear |

## 4. Write the plan

Copy `plans/de_dust2.json` and change it. This is the part that needs somebody who knows the map.

- **`callouts`**: names that players use, each with one or more points. Bots get the nearest name. A third number is the height, for places above each other.
- **`arenas`**: one line per situation.

| Field | Meaning |
|---|---|
| `mode`, `id`, `name` | As in the arena file |
| `you.team`, `you.places` | Your side, and where you may be |
| `you.yaw` | Only holds that look about this way, when one place has several |
| `you.choice` | Only for Hold: 1 takes the second most used place, 2 the third. Use it when the most used one gives few bots |
| `them.places` | Where the bots may be |
| `route.from`, `via`, `to` | Only for Clear: the areas that the walk goes through |
| `planted` | `true` for retakes and after the plant, `false` before it |
| `least` | How many different pros make a position. 5 normally, 3 for planted situations, which are rare |
| `spots`, `bots` | How many places an arena has, and in Hold how many bots play in one rep. In Clear nearly all play |
| `never` | Only for Re-peek: places `[x, y]` where no bot may stand. For a bot that the check in the game never sees, because the map has something there that the tools do not know |
| `trade` | How many bots get a partner that trades them |

A place is an area name from the game, or a box: `[x1, y1, x2, y2]`, with two heights at the end if needed. To find numbers, use the pictures or `getpos` in the game.

Choose situations like this:

1. List each entrance to each site, and the important parts of mid.
2. For each one, ask who attacks and who holds. The attacker's side becomes Re-peek and Clear, the holder's side becomes Hold.
3. Add one retake and one after-plant situation per site.
4. Leave out situations with few samples. The builder says how many there are.

Mirage has 51: 15 for Re-peek, 20 for Hold and 16 for Clear. Inferno has 43: 17, 12 and 14. Ancient has 42: 17, 11 and 14. Nuke has 49: 21, 15 and 13. Dust 2 has 34: 12, 15 and 7.

## 5. Build and check

The player moves, so every rule is about all the places where the player can be, and not only about the start. These rules are in `fairness.py`. The builder and the check both use them:

| Mode | Rule |
|---|---|
| Clear | A bot that will swing is hidden from the whole route until it starts to move, also from 32 units beside the line |
| Clear | At most 2 standing bots come into view within 200 units of the route |
| Clear, Re-peek | A standing bot uses cover: one side step hides it, or its legs are hidden |
| Hold | A bot is hidden from the whole circle that the game draws. The builder takes the largest circle, of 96, 72 or 48 units, that leaves enough bots |
| Re-peek | One swing to the side brings every bot into view, and none is nearer than 110 units. At the start the player looks toward the fight, with open space ahead |

A bot that breaks a rule is left out, so a crowded place gets fewer bots and not worse ones.

```powershell
python build.py plans/de_inferno.json --out ../../content/arenas
python check.py ../../content/arenas/de_inferno
```

`--only hold/ticket` builds one arena. An arena that is in the file already stays as it is. The output says how many pros used each place, and which places were left out and why.

What the builder does with the matches:

- Points closer than 60 units are one position. Only **different players in different rounds** count, so one player who always stands in the same place does not win.
- How often a place is used decides the chance that its bot plays. In Re-peek it is the square root of the use, compared with the most used place, and never less than a quarter. In Hold and Clear, the third of the bots with the least used places plays in half of the reps, and the others always.
- In Hold and Clear, no bot is nearer than 170 units. That is a surprise, not aim practice.
- All bots are hidden when the rep starts, also when somebody is a little off. A bot that must come into view does so by a clear margin. The game and the model differ by a few units, and a view that only just works in one often fails in the other.
- In Re-peek, every bot comes into view within 150 units along one swing, and stands ahead of you, not behind.
- In Hold, bots come from within 80 degrees of where the pros looked. In a match, a teammate covers the rest.
- A swing is one straight strafe from cover, along the way that pros walked. It ends at most 90 units after the bot comes into view, and has no high step, because a strafing bot gets stuck there.
- A route is one real walk of a player, the one most similar to all others that needs no jump, with as few straight parts as possible.
- In Clear, a swinging bot is also in view from the next part of the route, because the player walks on while it comes out. It never comes from behind.
- In Clear, the route has six equal parts, and the part with the fewest bots gets the next one. Swings can be called about every 150 units, also between two corners. Rare swings, of only 3 pros, are used where there is nothing better. Two single swings within 250 units go into one zone, so they come out together.

`check.py` looks at the finished files again and must report 0 problems. With `--compare folder` it also says how close we are to the routes of [OpenPrefirePrac](https://github.com/lengran/OpenPrefirePrac), which people placed by hand. Use that only to compare. Do not copy positions.

## 6. Look at it

```powershell
python plot.py de_inferno arenas ../../content/arenas/de_inferno/hold/inferno-hold.json
```

Go through every picture and ask:

- Do I know this position? Would I expect somebody here?
- Does the name fit?
- Is a well-known position missing? Then its box is probably too small.
- Do several bots stand almost on top of each other?
- Does the player look the right way?

Fix the plan and build again with `--replace hold/ticket`, or improve an arena by hand in the editor, with `just dev --EditBuiltIn`. `--replace` loses the changes that people made to that arena, so look at its history in Git first.

To work on arenas without touching the built-in ones, use your own test set:

```powershell
python sets.py de_inferno hold test ticket        # copies a built-in arena into the test set
python sets.py de_inferno hold publish ticket     # copies it back, exactly as it is, with your changes
```

`python test_sets.py` checks that no tool loses the work of people.

## 7. Check it in the game

The model does not know everything: doors, glass and invisible walls are missing. So:

```powershell
scripts\deploy.ps1
scripts\start-server.ps1 -Map de_inferno -CheckArenas -Mode hold
scripts\start-server.ps1 -Map de_inferno -SelfTest 50 -Mode hold
```

Do this for all three modes. Look for `SELFTEST FAILED`, and for `SELFTEST hidden`, which counts the bots that were seen before they swung. The first test puts every bot of an arena in the game at once, and each one must come into view. In Clear only nine fit, chosen at random, so run it at least twice. The second plays normal reps with real fights.

Several servers can run at the same time on different ports. Start them a few seconds apart: they write one shared file at the start, and otherwise some of them come up without plugins.

Then **play every arena**. No test can say whether it feels like a match.

## How bots behave

These numbers are about pros in general, so they are the same for all maps. They are in the presets, not in the arenas. Measured on 35 Mirage maps with 745 rounds:

| What | Half of the pros | Used for |
|---|---|---|
| A peeker stops after coming into view | 0.19 s, nine of ten within 0.56 s | Length of a swing: 50 to 400 ms after coming into view |
| A peeker goes on after coming into view | 23 units, nine of ten within 80 | End of a swing: at most 90 units |
| A short look before the fight | 0.25 s, in 21% of the fights | Jiggles: 8%, and never two bots at once. At 20% it felt like too many |
| A teammate comes into view after a death | 1.2 s, half between 0.6 and 2.3 | Delay of a trade: 200 to 1800 ms before the bot starts |
| First shot after coming into view | Holder 0.19 s, peeker 0.25 s | Not used. Bots are slower on purpose, and the rating changes it |
| The holder crouches | In 39% of the fights | A bot crouches where most pros crouch |
| A standing player crouches after the first shot | Peekers 53%, holders 30%, usually 0.2 s after it | Crouching in a fight: 40% |
| A peeker crouches back at least 20 units while shooting | 2% of the fights, 36 units and 7 bullets | Slides: 20%, back or into the open, more than pros, to have something to practice |
| Strafes, quick peeks, slides into the open and far swings | Not measured. Partly seen in a recording of another trainer | Strafes 15%, quick peeks 10%, a quarter of the wide swings go far |
| Bullets before the first pause, rifles | 5, half between 3 and 8. The pause is 0.3 to 0.6 s | Bursts in every fight |

A swing counts from the moment the bot **comes into view**, not from its first step. Before, a bot with a far corner often stopped while still hidden.

The bots do not copy this: a pro who survives a fight often moves. Half of them go more than 212 units from their place within 5 seconds.

## Mistakes we made

- **Speed from the demo was 4 times too high** when only every fourth tick was read. We now use the change of position.
- **Area names of the game are not callouts.** `CTSpawn` on Mirage reaches up to ticket. Use a box where it matters.
- **Only fights are not enough.** Most entries end without a fight, for example because a smoke is up. Fights alone gave too few swings.
- **Counting ticks or samples** makes one patient player win. Count different players.
- **Most used is not always useful.** Some popular places are an ambush at arm's length.
- **Pros jump through windows.** The first route for the B retake went through the market window, where nobody can walk.
- **Shutters and other moving parts** are missing in the model. On Mirage, the closed market window hid three bots from apartments. In matches somebody has usually broken it. We left market out of that arena.
- **The model passed, the game did not.** The first sets had 0 problems in the model, but about a third of the arenas failed in the game. Most were views or steps that only just worked.
- **The most used place to hold can look straight down a corridor.** On Dust 2, nobody can strafe into view of the back of B platform. The front of it works.
- **Pros stand on boxes.** The game does not keep the player there, so such a place fails the check in the game. Look at the height of the start.
- **The map model has no smokes**, so the matches show views that nobody had. Asking for several players hides most of this.
- **Only the head and chest were tested for "hidden".** A shoulder, a foot or the gun gave the bot away. `geometry.shows()` tests the whole body.
- **A swing was only tested from the exact place of the player.** Now it must also come into view after a step of 14 units. A plan entry can lower that with `moved` when too few swings are left.
- **A route began long before the first bot.** The builder now starts it about 220 units before, and fills long empty parts with positions that only 2 pros or more used.

- **Everything was only tested from the start.** The check reported 0 problems, but on the first two maps most swinging bots could be seen before they swung as soon as the player walked a few steps, and up to 6 standing bots came into view at once. Test the way that a player moves, not a single place.

## What to commit

Commit the plan and the arena files. Never commit demos, tables made from them, map files, radar pictures or pictures from `plot.py`: they belong to others. Name the dataset when you publish arenas made with it.
