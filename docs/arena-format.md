# The arena format

The editor writes these files for you. Read this if you want to write arenas by hand or with a program.

An arena set is one JSON file with arenas for one map and one mode. Import it in the Arena editor, or drop it on the page. The page shows every problem in the file and adds nothing before you agree.

For checks while you type, use the [JSON Schema](../schemas/arena-set.schema.json). The [built-in arenas](../content/arenas) are complete examples.

```json
{
  "formatVersion": 1,
  "id": "my-mirage-hold",
  "name": "My Mirage",
  "author": "your-name",
  "map": "de_mirage",
  "mode": "hold",
  "arenas": [
    {
      "id": "example-01",
      "name": "Example arena",
      "playerSpawns": [
        { "pos": [0.0, 0.0, 0.0], "yaw": 90.0, "pitch": 0.0 }
      ],
      "botSpots": [
        {
          "id": "a",
          "pos": [100.0, 200.0, 0.0],
          "yaw": 270.0,
          "stance": "stand",
          "swing": {
            "directions": ["left"],
            "minDelayMs": 300,
            "maxDelayMs": 1500,
            "maxDistance": 96.0
          },
          "chance": 1.0,
          "jitterRadius": 8.0
        }
      ],
      "route": [],
      "overrides": {}
    }
  ]
}
```

These coordinates are made up. Real ones come from the editor, or from `getpos` in the console of the game. `getpos` gives the height of your eyes, which is 64 units above your feet when you stand.

## Fields

IDs have small letters, digits, `-` and `_`, at most 64 characters.

| Field | Meaning |
|---|---|
| `map` | The name of the map file, such as `de_mirage` |
| `mode` | `repeek`, `hold` or `clear` |
| `pos` | Where the feet are, in map units: `[x, y, z]`. A player is 32 units wide and 72 high |
| `yaw` | The direction, in degrees. 0 looks along x, 90 along y |
| `pitch` | Up and down, for the player only. Negative looks up |
| `playerSpawns` | With several, each rep picks one. All share the same bots |
| `stance` | `stand` or `crouch` |
| `swing` | Leave it out, or use `null`, for a bot that stays in place |
| `chance` | How often the bot plays, from 0.01 to 1. Without it, always |
| `jitterRadius` | Moves the bot a little at random, at most this far |
| `route` | Only for Clear: the zones that the player walks through, in order |
| `overrides` | Settings that this arena changes |

A **swing**:

| Field | Meaning |
|---|---|
| `directions` | `left`, `right` or both, as the bot sees it. Bots move exactly sideways from where they look |
| `styles` | Optional, and best left out: then the bot mixes all of them, and skips what does not fit its corner. With a list, it only uses those, and picks one each time. See below |
| `minDelayMs`, `maxDelayMs` | How long the bot waits after it was called |
| `maxDistance` | The farthest it goes from its place |
| `afterDeathOf` | Optional. The ID of another bot. This one only plays together with it, and swings when it dies |

The styles:

| Style | What the bot does |
|---|---|
| `wide` | Steps out, stops and fights. Some of these run far into the open first |
| `jiggle` | Shows about half of its body around the corner one to three times, then comes out for real. In most looks after the first it shoots a bullet or two. The real peek after it has a faster reaction |
| `slide` | Crouches at speed and glides, back into cover or on into the open, shooting whenever it is slow enough to hit |
| `quick` | Steps out, shoots a few bullets and hides again |
| `strafe` | Changes sides between its bursts, in and out of cover |

`quick` and a slide back need a corner within 90 units of the bot. A slide into the open needs 60 units of room after the corner. If other styles are allowed, the bot uses those instead. A bot with `afterDeathOf` comes to fight, so its mix has no `jiggle` and no `quick`.

A **zone of a route** has a `pos`, a `radius` and `activates`: the IDs of the bots that swing when the player gets there. The list can be empty.

One rep has at most 40 bots.

## Settings for `overrides`

Most arenas need none. Reactions and aim should follow the rating of the player, so leave them out.

| Setting | Meaning | Normally |
|---|---|---|
| `botCount` | Most bots in a rep, 0 is all | Re-peek 1, Hold 4, Clear 0 |
| `maxActiveSwingers` | Bots that swing at once | 2 |
| `peekGapMinMs`, `peekGapMaxMs` | Time between two peeks | 300, 1500 |
| `doublePeekChance` | Chance that two peek together | 0.3 |
| `tradeChance` | Chance that a bot that is near answers a kill | 0, in Clear 0.8 |
| `jiggleChance`, `slideChance`, `quickChance`, `strafeChance` | The shares of the styles. The rest is `wide`. If a spot allows only some, they keep their proportions, but the share of `jiggle` never grows, and two bots never jiggle at once | 0.08, 0.2, 0.1, 0.15 |
| `farSwingChance` | How many of the wide swings go far into the open | 0.25 |
| `crouchChance`, `burstChance`, `dodgeChance` | How bots fight | 0.4, 0.8, 0.5 |
| `playerWeapon`, `botWeapon` | Weapons, such as `awp` or `usp_silencer` | `ak47` |
| `playerArmour`, `botArmour` | `helmet` (with kevlar), `kevlar` or `none` | `helmet` |
| `ammo` | `endless` without reloading, `reload` for endless with reloading, or `limited` | `endless` |
| `headshotOnly` | Only headshots hurt bots | `false` |

The [schema of the presets](../schemas/preset.schema.json) has all settings with their limits. A preset is a file with an `id`, a `name`, an optional `mode` and `settings`, which are the same as here. [Example](../content/presets/easy.json).

What counts last wins: the mode, then the preset, then the arena, then what the player changes.

## Packs

A pack is one file with several arena sets and presets. Its name ends in `.peeklab.json`.

```json
{
  "formatVersion": 1,
  "kind": "peeklab-pack",
  "name": "My arenas",
  "author": "your-name",
  "arenaSets": [],
  "presets": []
}
```

Put whole arena sets and presets in the two lists. At least one of them needs something in it.
