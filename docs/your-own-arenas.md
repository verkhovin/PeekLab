# Your own arenas

You decide where things are. PeekLab decides how the bots fight. An arena without a single extra setting must already be good practice.

## What you place

| Mode | You need | Good to have |
|---|---|---|
| Re-peek | A player start behind cover, and bots | 4 to 8 bots, so that nobody knows which one it is |
| Hold | A player start, and bots that swing | 4 to 8 bots, from different sides |
| Clear | A player start, bots, and a route | 12 to 20 bots along the whole route. About half of them swing |

## Which bots play

- **Clear:** nearly all of them. The setting "Share of bots that play" says how many, 85% if you do not change it. With 20 bots, 17 play and 3 are left out. Which 3 is random in every rep, so that nobody can learn the arena by heart.
- **Hold and Re-peek:** the setting "Bots" says how many. They are picked at random. Hold only uses bots that swing.

Who is left out in Clear:

1. Never a bot that is set to **Always**.
2. Most often one that stands close to others, within 200 units. A bot that guards a place alone is rarely left out.
3. When a bot is left out, the bots that wait for its death are left out with it.

To use every bot in every rep, set "Share of bots that play" to 1 in the settings of the arena, or give all bots **Always**. One rep has at most 30 bots.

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
| A bot in every rep | On the bot: Plays, "Always" |
| All bots in every rep, in Clear | In the settings of the arena: Share of bots that play, 1 |
| Two bots that always come together, in Clear | Tick both in the same zone of the route |
| Two bots of one zone, one after the other | Give them different waits |
| A bot that comes at an exact place, in Clear | Tick it in the zone at that place |
| A bot that always trades another one | On the bot: When, "When a bot dies" |
| A quick look, a wide swing or a slide | On the bot: How |
| A bot that comes sooner or later after it was called, in Clear | On the bot: Shortest and Longest wait |
| No trades except your own | In the settings of the arena: Chance that a kill is traded, 0 |
| A place that is used more often | On the bot: How often |
| More or fewer bots | In the settings of the arena: Share of bots that play, or Bots |

Reactions and aim are not part of a bot. They follow the rating of the player, so the same arena works for everyone.
