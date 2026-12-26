# Your own arenas

You decide where things are. PeekLab decides how the bots fight. An arena without a single extra setting must already be good practice.

## What you place

| Mode | You need | Good to have |
|---|---|---|
| Re-peek | A player start behind cover, and bots | 4 to 8 bots, so that nobody knows which one it is |
| Hold | A player start, and bots that swing | 4 to 8 bots, from different sides |
| Clear | A player start, bots, and a route | 12 to 16 bots along the whole route. About half of them swing |

## What PeekLab does by itself

- Picks some of the bots for every rep. In Clear it spreads them along the route.
- Aims, reacts and moves like the level of the player.
- Decides when bots swing, so that the player is never left alone for long.
- **Clear:** calls a swinging bot when the player gets near it.
- **Clear:** trades. When a bot dies, one that is near often comes out right after.
- **Clear:** lets two bots that are near each other come out together. The one with the longer way starts first, so they arrive at the same moment, however far away they are.

## What you can change

All of this is optional.

| You want | Do this |
|---|---|
| Two bots that always come together, in Clear | Tick both in the same zone of the route |
| A bot that comes at an exact place, in Clear | Tick it in the zone at that place |
| A bot that always trades another one | On the bot: When, "When a bot dies" |
| A quick look, a wide swing or a slide | On the bot: How |
| A bot that comes sooner or later after it was called, in Clear | On the bot: Shortest and Longest wait |
| A place that is used more often | On the bot: How often |
| More or fewer bots | In the settings of the arena: Share of spots used, or Bots |

Reactions and aim are not part of a bot. They follow the rating of the player, so the same arena works for everyone.
