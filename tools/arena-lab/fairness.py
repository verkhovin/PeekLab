"""What makes an arena fair, for a player who moves. The builder and check.py use the same rules, so they cannot drift apart.

A bot that waits for its swing must be hidden from everywhere the player can be until then, not only from the start. And a
player who comes around a corner must never meet a crowd that stands in the open.
"""
import numpy as np

RUN = 225              # Units per second with a rifle out, about
BESIDE = 32            # People do not walk exactly on the line of a route
ENTER = 70             # A zone of 80 units is entered about this much before its middle
CROWD, WINDOW = 2, 200 # At most so many standing bots come into view within so many units of a route
COVER = 64             # A standing bot has something to hide behind within one side step
FAR_ENOUGH = 300       # A start is chosen by the enemies beyond this. Nearer ones come on top, for variety
NEAREST = 110          # In Re-peek, no bot is closer than this

OPEN = 250             # The player starts a peek with so much open space ahead, to see where that is
OPEN_INSIDE = 140      # The same in small rooms, where there is not more
OPEN_LEAST = 100       # Never less
SWING = 180            # In Re-peek, every bot comes into view within about this much of one swing
SIDEWAYS = 60          # The swing goes at least so many degrees to the side of the start view


def turn(yaw):
    return np.array([np.cos(np.radians(yaw)), np.sin(np.radians(yaw)), 0.0])


def on_floor(g, p, otherwise=None):
    p = p.copy()
    z = g.floor(p + [0, 0, 20])
    p[:, 2] = np.where(np.isnan(z), p[:, 2] if otherwise is None else otherwise, z)
    return p


def in_view_from(g, line, bot, crouch, shift):
    """The first place on a line from which a bot has come into view, wherever the game puts it: each rep shifts it a little,
    so that nobody learns the exact pixel. None when one of those places stays hidden."""
    seen = []
    for around in (None, *range(0, 360, 45)):
        at = bot if around is None else bot + turn(around) * shift
        now = g.surely_sees(line, np.broadcast_to(at, line.shape), False, crouch)
        if not now.any():
            return None
        seen.append(now.argmax())
    return max(seen)


def beside(g, line):
    """The line of a route, and the same a little to the left and right where there is room. Shape (3, N, 3)."""
    d = np.gradient(line[:, :2], axis=0) if len(line) > 1 else np.zeros((1, 2))
    d /= np.maximum(np.hypot(*d.T), 1e-6)[:, None]
    out = [line]
    for s in (-BESIDE, BESIDE):
        p = line + np.column_stack([-d[:, 1] * s, d[:, 0] * s, 0 * d[:, 0]])
        out.append(np.where(g.can_walk(line, p)[:, None], on_floor(g, p, line[:, 2]), line))
    return np.array(out)


def area(g, home, radius):
    """Places all over the area to hold, as far as the player can walk."""
    ways = [turn(a) for a in range(0, 360, 30)]
    p = np.array([home] + [home + w * radius * part for part in (0.5, 1) for w in ways])
    keep = g.can_walk(np.broadcast_to(home, p.shape), p)
    keep[0] = True
    return on_floor(g, p[keep], home[2])


def walked_before(zone_at, max_delay_ms, behind=0.0):
    """How far the player may have walked when a bot starts to move. behind: how much shorter its way is than that of the
    longest swing in the same zone, because the game lets the shorter one wait."""
    return zone_at - ENTER + RUN * max_delay_ms / 1000 + behind


def first_view(g, line, along, at, crouch):
    """How far along the route a standing bot comes into view, or None."""
    seen = g.sees(line, np.broadcast_to(at, line.shape), False, crouch)
    two = np.flatnonzero(seen[:-1] & seen[1:])
    return (float(along[two[0]]), line[two[0]]) if len(two) else None


def crowd(meets):
    """The most bots that come into view within one window."""
    m = np.sort(np.asarray(meets, float))
    return max((int(((m >= x) & (m < x + WINDOW)).sum()) for x in m), default=0)


def covered(g, at, crouch, viewer):
    """Whether a standing bot uses cover: one side step hides it, or its legs are hidden already."""
    d = at[:2] - viewer[:2]
    across = np.array([-d[1], d[0], 0]) / max(np.hypot(*d), 1e-6)
    steps = at + across * np.array([-COVER, -44, -24, 24, 44, COVER])[:, None]
    low = g.visible(viewer + [0, 0, 64], at + [0, 0, 8])[0]
    return bool(not low or (~g.sees(np.broadcast_to(viewer, steps.shape), steps, False, crouch)).any())
