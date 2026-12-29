# Make your own arenas

You choose the places: where the player starts, where the bots stand and where they swing. PeekLab takes care of how they fight: they shoot in bursts, step aside and crouch without any help from you. That makes an arena good practice without changing a single setting.

## Make one

1. Open the **Arena editor** at the top of the page, press **New arena**, and choose a map and a mode.
2. Place the player start, then the bots. Keep the mouse button down and drag to turn each one to where it should look.
3. For a bot that swings, select it, choose Left, Right or Both next to Swing, and drag the arrow to set how far it may go.
4. In Clear, place the route zones in the order you want the player to walk.
5. Press **Save**. The arena is now on the Practice page, in the list of its mode.

What works well in each mode:

| Mode | Place |
|---|---|
| Re-peek | The player tight at a corner, and 10 or more bots at different distances, so you can't guess which one is there |
| Hold | 4 to 8 bots that swing, from different sides. Bots without a swing don't play in this mode |
| Clear | 12 to 20 bots along the whole route, about half of them with a swing |

While you work, the editor describes your arena in words under "What happens in a rep". If that isn't what you had in mind, something is still set wrong.

## Which bots play

In Clear, every bot you place plays in every rep. Hold picks up to 4 of yours each time and Re-peek picks one. To change that, set "Most bots" for the arena. 0 means all of them, and 40 is the most the game can handle.

When there are more bots than that, they are picked at random, and those that sat out the last rep go first.

You can also set a single bot to play only "Sometimes" and give it a chance. It gets a dashed circle on the map. A few of these in an arena stop you from learning it by heart.

## When bots swing

If you set nothing, bots in Clear swing shortly before you reach them. In Hold they come out one after the other, sometimes two together. A bot that survives goes back into cover and tries again later.

In Clear, a bot near one that you killed often comes out right away to trade. To turn this off, set "Chance that a kill is traded" to 0 for the arena.

You can also decide it yourself:

- To make a bot swing at an exact spot in Clear, select the route zone there and tick the bot. Tick two bots in one zone and they come out together. Give them different waits if you want one after the other.
- To make a bot always trade another one, set When to "When a bot dies" and choose which bot it waits for. It then only plays in reps with that bot, and doesn't count towards "Most bots".
- Leave Movement on Natural, and the bot does something else in every swing: it peeks wide, jiggles, slides, takes a quick peek or strafes in and out. It leaves out what does not fit its corner. Choose Limited only if a bot should never do some of these.

There is no reaction time or aim to set on a bot. Those follow the rating of whoever is playing, so you and a much better friend can use the same arena.

## Share them

In the Arena editor, tick the arenas you want to share and press **Export**. You get one file ending in `.peeklab.json` that you can send to a friend or put online.

To add somebody else's arenas, drop their file on that page. You see what is in it before anything is added. If you already have an arena set with the same ID, you choose whether to keep both, replace yours or skip it. The file only holds data and can't run anything on your PC.

You can also write arenas by hand or with a program. See [the arena format](arena-format.md).
