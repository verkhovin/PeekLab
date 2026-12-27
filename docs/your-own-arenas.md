# Your own arenas

You decide where things are. PeekLab decides how the bots fight. An arena without a single extra setting must already be good practice.

## What you place

| Mode | You need | Good to have |
|---|---|---|
| Re-peek | A player start behind cover, and bots | 4 to 8 bots, so that nobody knows which one it is |
| Hold | A player start, and bots that swing | 4 to 8 bots, from different sides |
| Clear | A player start, bots, and a route | 12 to 20 bots along the whole route. About half of them swing |

## Which bots play

You decide. **Every bot that you place plays in every rep**, until you say something else. There are two things to change, and they work the same in every mode:

- **On a bot:** Plays, "Sometimes", with a chance. A bot with 50% is there in about half of the reps. On the map it has a dashed circle. A few of these keep players from learning the arena by heart.
- **In the settings of the arena:** "Most bots". 0 means all. Clear uses 0, Hold uses 4 and Re-peek uses 1, if you do not change it. When more bots are ready, some of them are picked at random, first those that did not play in the last rep.

Good to know:

- A bot that waits for the death of another one only plays when that one does, and comes on top of "Most bots".
- Where bots stand makes no difference. Two bots right next to each other both play.
- Hold only uses bots that swing.
- One rep has at most 40 bots. The game itself does not add many more.

The editor says all this for your arena, under "What happens in a rep".

## What PeekLab does by itself

These rules are the same in every mode. A mode only says who plays and how you win.

- Bots aim, react and move like the level of the player. In a fight they shoot in bursts, step aside and crouch, also those without a swing. They go back to their place afterwards.
- A bot swings when you said: at its zone, or when another bot dies.
- When you did not say, it swings shortly before the player reaches it. Without a route, bots come one after the other.
- A bot that went back into cover comes out again.
- After a kill, a bot that is near often comes out right away. In Hold this is off.

## What you can change

All of this is optional.

| You want | Do this |
|---|---|
| A bot that is not always there | On the bot: Plays, "Sometimes" |
| All bots in every rep, in Hold or Re-peek | In the settings of the arena: Most bots, 0 |
| Two bots that always come together, in Clear | Tick both in the same zone of the route |
| Two bots of one zone, one after the other | Give them different waits |
| A bot that comes at an exact place, in Clear | Tick it in the zone at that place |
| A bot that always trades another one | On the bot: When, "When a bot dies" |
| A quick look, a wide swing or a slide | On the bot: How |
| A bot that comes sooner or later after it was called, in Clear | On the bot: Shortest and Longest wait |
| No trades except your own | In the settings of the arena: Chance that a kill is traded, 0 |
| Fewer bots at a time | In the settings of the arena: Most bots |

Reactions and aim are not part of a bot. They follow the rating of the player, so the same arena works for everyone.

## Share your arenas

1. In the Library, press **Export**, and choose arena sets and presets.
2. You get one file that ends in `.peeklab.json`. Send it to a friend, for example on Discord, or put it online.
3. The other person drops it on their PeekLab page, looks at what is inside, and presses **Import**. The arenas are then in their list.

If they already have arenas with the same ID, PeekLab asks what to do. Built-in arenas are never replaced. Such a file is only data and cannot run anything.

Arenas can also be written by hand or with a program: [the arena format](arena-format.md).
