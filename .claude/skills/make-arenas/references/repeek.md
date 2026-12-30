# Re-peek

The player starts hidden behind cover, swings, and meets one bot, chosen at random from all in the arena. What gets trained is the clean swing and the first shot at somebody whose place you do not know.

## The tool

Run in `tools/arena-lab` with the Python of the data folder (`~/arena-lab-data/venv`).

```powershell
python peeks.py de_mirage map             # map-T.png and map-CT.png, and how many peeks each one has
python peeks.py de_mirage card 4 7 8      # card-4.png and so on. About a minute for three
python peeks.py de_mirage approve 4 7     # after the person said yes
python peeks.py de_mirage test 4 7        # makes arenas from them in the test set, in ~/.peeklab/data
python sets.py de_mirage repeek publish ramp    # after playing: copies this arena from the test set into the built-in set
```

Pictures and drafts go to `~/arena-lab-data/<map>/cards`. Use `--workers 2` while the person plays, because CS2 needs the PC.

You write one entry per peek in `~/arena-lab-data/<map>/peeks.json`, a list called `peeks`:

| Field | Meaning |
|---|---|
| `n`, `short`, `id`, `name` | The number and label on the pictures, and the ID and name of the arena. Numbers never change or get reused, because people refer to them |
| `status` | `proposed`, `approved`, or `dropped`. Keep dropped ones with the reason in `notes`, so that nobody proposes them again |
| `you`, `them`, `planted`, `least` | As in a plan. `them` only helps to choose the start. The bots come from everywhere the swing shows |
| `start` | Optional `[x, y, z]`. The corner is looked for within 165 units of it. Without it, where most pros started |
| `box` | Optional `[x1, y1, x2, y2]`: the start must be inside, for example inside a room |
| `swing` | Optional `left` or `right`, when the person wants the other side |
| `exact` | Optional `{"pos": [x, y, z], "yaw": 90}`: exactly this start, when the person gives one |
| `without` | Places `[x, y]` where no bot may be. Everything within 60 units is taken out |
| `with` | Bots that the person asked for: `[x, y, z]`, or `[x, y, z, "crouch"]`. The tool says why when one cannot work |
| `notes` | Why it is like this |
| `card` | Written by `approve`. Never edit or regenerate it without a new approval |

Changes of people:

- `test` keeps an arena that is in the test set already, because the person may have changed it. With `--replace` the card counts. Only do that when they asked for it, or when they have not opened it yet.
- `publish` copies the arena exactly as it is in the test set.
- Both stop when the set has unsaved changes in the editor. Ask the person.
- A copy of a set from before each change is in the `before` folder of the map, in the data folder.

## Choosing the peeks

- Take corners that players name and peek in matches: exits onto a site, both ends of connector, window, the holding places that CTs re-peek from, and one retake per site.
- Each needs a corner of its own. "Mid to connector" on Mirage was called weird: you stand in the open middle of the map, and nothing there says which way to look.
- More than half of the pros from one spot means a clear start. Many starts, or under about 15 peeks, means that the opinion of the person counts for more. Say so, but do not drop it for that. They kept several of those.
- The person will name peeks that the data hides, like ladder room to mid. Look at where pros peek there, instead of doubting it.
- Check that the circles on the map are where the name says. One start sat at the wrong end of connector, because the peeks to mid outnumbered those to A.

## A good start explains itself

There is no arrow, so the first picture on the screen has to say it all:

- **At a corner, but a few steps back from it.** About 100 to 180 units from the edge of the cover, where the place allows it. Whoever is further from the edge sees the other one first, so good players do not hug the wall. The first Inferno starts were 30 to 65 units away, and the person said so after playing. Going back makes the swing longer, so stop when a bot needs more than about 150 units, and check in the game that all still come into view. Tiny places, like a balcony, stay close. `peeks.py` still likes starts near the edge, so look at the distance on every card.
- **The edge of the cover is near the crosshair.** One side of the view is wall, the other is open, and the open side is where you swing.
- **The swing goes sideways**, 70 to 110 degrees from the view. A view along the swing reads as "walk forward".
- **A place that you recognize.** Not the face against a wall, not the middle of a room.
- **Where pros start**, or within a few steps of it.
- **Every bot is hidden**, with the whole body and gun, also when the player stands a little off. All come into view within about 120 units, half a second of running.

## Good bots

Variety is the point of the mode. 5 or 6 bots are learned very fast.

- **10 to 16 bots.**
- **About 5 of them close**, nearer than 700 units, down to about 110. Off the usual angle, and not hugging cover: "you pick, and the bot is right there". Without them, every fight is at the same distance.
- **Different directions and distances.** Not more than 4 at one callout, not two next to each other.
- **Hidden with a margin.** No part of a bot shows until the player is more than 12 units from the start, in any direction (`MARGIN`). Without it, the search takes the largest random shift that only just hides the bot. A person saw on a card that three bots looked as if they were in plain view: a pillar hid them, by a few units. When a pillar or a box and not the corner hides a bot, say so with the card, because it is hard to see on the radar.
- **Feedback on one card must not move the others.** After a change to a rule, keep the starts that the person has seen with `exact`, and let only the bots change.
- **A random shift for each**, as large as the place allows, up to 56 units. Tight places like a window allow only 7. The bot must stay hidden at the start and come into view on the swing from everywhere in that circle.
- **Rare places are fine.** 2 pros are enough here, unlike in the other modes. The mix is worth more than each single place.
- **Free places fill up what the matches lack**, mostly the close ones. They are yellow on the card, because they are guesses.

## Look at the card yourself

The tool obeys the numbers. You check the sense, on the picture and in the printed list:

1. **Is the start where the name says**, at a corner a player would use? Look at the close-up.
2. **Does every bot belong to this peek?** From the ladder room, four bots were visible through connector on A site. Correct by the numbers, and nonsense: it is a peek to mid. Take those out with `without`.
3. **Does somebody really stand there?** The middle of an open lane, a ledge, a railing or a place that people only run through is suspicious, most of all with 2 pros. A height of more than about 100 over the floor nearby is a box or a roof. Ticket boxes with 34 pros are fine, a ledge with 4 is not.
4. **Is anything missing?** If all bots are at one place although the area has three known ones, the start or swing is wrong for this peek. Try another `start` or `swing` before you accept it. Often the missing place is in view at the start already, so its bots were left out. On Mirage stairs that hid all of palace, the main thing to peek from there. Moving the start 23 units back, with `exact`, brought in 7 bots at and under palace. Never force such bots in with `with`: they would be given away.
   Also compare with where pros fight from there. A third of the fights from Mirage connector are at top mid, and the first card had nobody there: its start was at another corner of the same place. One name can have two peeks. Limit `them` and `box` to the one you want, and offer the other one under its own number.
   The opposite also happens: the model shows bots that the game does not, behind shutters and closed windows. No bots inside market from the B side of Mirage.
5. **Is the first bot too much?** A bot right at the edge of the swing is good, one that touches you is not.
6. **Read the `LOOK` lines.** Fewer than 10 bots, few close ones, a corner that is less clear, or a bot that only shows at the very end.

Fix, draw again, and look again. When the tool finds no corner, move `start` or add a `box`. Do not lower the rules in the code for one peek.

Three finished examples are in `content/arenas/de_mirage/repeek`, all played and called very good: A ramp, Top mid and Ladder room to mid.

## Check it in the game

The model does not know doors, glass and invisible walls, so check the test set too. `deploy.ps1` refuses while the panel runs. Ask the person to close it, never stop it yourself.

```powershell
scripts\start-server.ps1 -Map de_mirage -Mode repeek -CheckArenas -ArenaFile $HOME\.peeklab\data\arenas\de_mirage\repeek\mirage-repeek-test.json -Port 27021
```

Look for `SELFTEST` in the log of the server. The shift is random, so run it about 4 times, on different ports and 7 seconds apart. A bot that is missed once in several runs is at the edge: mention it, or take it out. A bot that is always missed goes into `without`.

Arena IDs of a test set begin with `test-`. Results are counted by arena ID, so the same ID in two sets would mix them up.
