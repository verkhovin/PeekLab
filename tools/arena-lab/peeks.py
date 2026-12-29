"""Re-peek arenas, one card at a time: a person approves each one before it becomes an arena. How to use it, and how to
judge a card, is in .claude/skills/make-arenas.

    python peeks.py de_mirage map              Numbered pictures of all peeks in peeks/de_mirage.json
    python peeks.py de_mirage card 4 7         Draws cards: the start, the swing and every bot
    python peeks.py de_mirage approve 4 7      Writes the cards into peeks/de_mirage.json. They never change by themselves again
    python peeks.py de_mirage build --test     Approved cards as a set in your own arenas, to play them
    python peeks.py de_mirage build            The same as the built-in set

The pictures show the radar, which belongs to Valve, so they go to the data folder and are never committed.
"""
import argparse, concurrent.futures as cf, json, pathlib, sys
import matplotlib
matplotlib.use("Agg")
import matplotlib.patheffects as pe
import matplotlib.pyplot as plt
import numpy as np
import polars as pl
from matplotlib.patches import Wedge
import build, by_hand, fairness, geometry
from build import BODY, SHIFT, TEAMS, near, off, toward, unit
from plot import ground
from select_demos import data_dir

HERE = pathlib.Path(__file__).parent
SEARCH = 165               # The start is looked for this far around the place where pros start
MARGIN = 12                # No part of a bot is in view until the player has moved more than this, in any direction
SWING = 160                # Every bot comes into view within this much of the swing
TIGHT = (0.8, 0.6)         # How much of the view next to the crosshair is wall on one side, and open on the other. Then less strict
CLOSE, CLOSE_BOTS = 700, 5 # So many bots nearer than this, off the usual angles, so that not every fight is far away
FAR_BOTS, PER_CALLOUT = 9, 4
MOVES = (56, 44, 32, 22, 12, 7)  # Sizes of the random shift, the largest one that fits is taken
RANGES = np.array([30, 60, 90, 130, 180, 250, 350, 500])
OUTLINE = [pe.withStroke(linewidth=4, foreground="black")]


def store(name):
    return HERE / "peeks" / f"{name}.json"


def read(path):
    return json.loads(pathlib.Path(path).read_text(encoding="utf8"))


def write(path, what, indent=1):
    path = pathlib.Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(what, indent=indent, ensure_ascii=False) + "\n", encoding="utf8", newline="\n")


def cards_dir(name):
    return data_dir() / name / "cards"


# ---- the numbered map ----

def usual_start(b, peek):
    """Where pros most often are just before this peek, and the enemies they meet."""
    f = b.lane(peek).filter(pl.col("me_speed") > 80).drop_nulls(["me_before_x", "me_before_y", "me_before_z"])
    f = f.filter((pl.col("me_x") - pl.col("foe_x")) ** 2 + (pl.col("me_y") - pl.col("foe_y")) ** 2 > 300 ** 2)
    still = f.filter(pl.col("foe_speed") < 80)
    f = still if len(still) >= 10 else f
    if not len(f):
        return None
    s = f.select("me_before_x", "me_before_y", "me_before_z").to_numpy()
    together = (np.hypot(s[:, None, 0] - s[None, :, 0], s[:, None, 1] - s[None, :, 1]) < 110) & (abs(s[:, None, 2] - s[None, :, 2]) < 70)
    group = s[together[together.sum(1).argmax()]]
    return group[near(group, np.median(group, 0)).argmin()], len(group), f.select("foe_x", "foe_y", "foe_z").to_numpy()


def draw_map(b, peeks, out):
    for team, colour in (("T", "#ffb03a"), ("CT", "#5cc8ff")):
        mine = [p for p in peeks if p["you"]["team"] == team and p.get("status") != "dropped"]
        if not mine:
            continue
        fig, ax = plt.subplots(figsize=(17, 17)); ground(ax, b.g); every = []
        for p in mine:
            found = usual_start(b, p)
            if found is None:
                print(f"{p['n']:>3} {p['short']}: NO peeks in the matches. Look at its places"); continue
            start, same, foes = found
            start = np.array(p.get("start", start), float)
            names = np.array([b.name(q, set()) for q in foes])
            top = sorted(set(names), key=lambda n: -(names == n).sum())[:4]
            print(f"{p['n']:>3} {p['short']}: {len(foes)} peeks, {same} from the same spot {start.round().tolist()}, to " + ", ".join(f"{n} {(names == n).sum()}" for n in top))
            for n in top:
                end = np.median(foes[names == n], 0); every.append(end)
                ax.annotate("", end[:2], start[:2], arrowprops=dict(arrowstyle="-|>", color=colour, lw=2, alpha=.65, shrinkA=16, shrinkB=2))
            every.append(start)
            ax.text(*start[:2], str(p["n"]), ha="center", va="center", fontsize=19, weight="bold", color="black", zorder=9, bbox=dict(boxstyle="circle,pad=.3", fc=colour, ec="black", lw=2))
            ax.text(start[0], start[1] - 95, p["short"], ha="center", va="top", fontsize=15, weight="bold", color="white", zorder=8, path_effects=OUTLINE)
        if not every:
            plt.close(fig); continue
        low, high = np.min(every, 0) - 260, np.max(every, 0) + 260
        ax.set_xlim(low[0], high[0]); ax.set_ylim(low[1], high[1]); ax.set_aspect("equal")
        fig.set_size_inches(17, 17 * (high[1] - low[1]) / (high[0] - low[0])); ax.set_position([0, 0, 1, 1])
        out.mkdir(parents=True, exist_ok=True); fig.savefig(out / f"map-{team}.png", dpi=90, facecolor="#222"); plt.close(fig)
        print(out / f"map-{team}.png")


# ---- the start ----

def swing_line(g, p, way, far):
    steps = np.arange(10, far + 1, 10.)
    line = p + unit(way) * steps[:, None]
    free = np.logical_and.accumulate(g.can_walk(np.broadcast_to(p, line.shape), line))
    return steps[free], fairness.on_floor(g, line[free], p[2]) if free.any() else line[:0]


def hidden(b, p, at, crouch):
    """No part of the bot is in view at the start, also not a little beside it."""
    at = np.atleast_2d(at); crouch = np.broadcast_to(crouch, len(at)); out = np.ones(len(at), bool)
    for m in [p] + [p + unit(w) * MARGIN for w in range(0, 360, 45)]:
        i = np.flatnonzero(out)
        if not len(i):
            break
        out[i] = ~b.views(m, at[i], False, crouch[i]) & ~np.any([b.g.shows(m, at[i], crouch[i], half=h) for h in BODY], 0)
    return out


def open_space(g, p):
    """How far you see in each direction, every 5 degrees."""
    ways = np.array([unit(a) for a in range(0, 360, 5)]); eye = p + [0, 0, geometry.EYE]
    ends = (eye + ways[:, None] * RANGES[None, :, None]).reshape(-1, 3)
    free = np.logical_and.accumulate(g.visible(np.broadcast_to(eye, ends.shape), ends).reshape(72, -1), 1)
    return np.where(free.any(1), RANGES[np.maximum(free.sum(1) - 1, 0)], 0)


def find_start(b, peek):
    """The place that explains itself: tight at a corner, the edge of the cover near the crosshair, open on the side to swing to."""
    g, spots = b.g, b.positions(peek, peek.get("least", 4))
    if len(spots) < 8:
        # Where few pros stand still, also take the places where they fight on the move.
        f = b.lane(peek); q = f.select("foe_x", "foe_y", "foe_z").to_numpy()
        for members, middle, count in build.clusters(q, f["who"].to_numpy(), 2, 90):
            p = b.stand(middle)
            if p is not None and not any(near(s["at"], p) < 70 for s in spots):
                spots.append({"at": p, "crouch": False, "count": count})
    if len(spots) < 3:
        raise ValueError(f"only {len(spots)} places of enemies in the matches. Make them.places larger")
    at, count, crouch = (np.array([s[k] for s in spots]) for k in ("at", "count", "crouch"))
    names = [b.name(q, set()) for q in at]
    exact = peek.get("exact")
    if exact:
        centre, places = np.array(exact["pos"], float), [np.array(exact["pos"], float)]
    else:
        usual = usual_start(b, peek)
        if "start" not in peek and usual is None:
            raise ValueError("no peeks in the matches. Give a start")
        centre = np.array(peek["start"] if "start" in peek else usual[0], float)
        x0, y0, x1, y1 = peek.get("box", (-1e9, -1e9, 1e9, 1e9))
        around = [b.stand(centre + [x, y, 0]) for x in range(-160, 161, 16) for y in range(-160, 161, 16) if np.hypot(x, y) <= SEARCH]
        places = [p for p in around if p is not None and x0 <= p[0] <= x1 and y0 <= p[1] <= y1 and abs(p[2] - centre[2]) < 40]
        if not places:
            raise ValueError(f"nobody can stand near the start {centre.round().tolist()}")
        places = np.unique(np.round(places, 1), axis=0)
    for tight in (TIGHT if not exact else (0,)):
        found = []
        for p in places:
            hid = hidden(b, p, at, crouch) & (near(at, p) > fairness.FAR_ENOUGH)
            if hid.sum() < 3 and not exact:
                continue
            depth = open_space(g, p)
            for way in range(0, 360, 15):
                steps, line = swing_line(g, p, way, 120)
                if len(steps) < 4:
                    continue
                seen = hid & np.array([g.surely_sees(line, np.broadcast_to(q, line.shape), False, c).any() for q, c in zip(at, crouch)])
                if seen.sum() < 3 and not exact:
                    continue
                for side in (1, -1):  # 1 swings to the left of the view, -1 to the right
                    if peek.get("swing") and side != (1 if peek["swing"] == "left" else -1):
                        continue
                    for turned in (70, 80, 90, 100, 110):
                        view = way - side * turned
                        if exact:
                            if off(view, exact["yaw"]) > 8:
                                continue
                            view = exact["yaw"]
                        look = lambda o: depth[int(round((view + o) / 5)) % 72]
                        wall = np.mean([look(-side * o) <= 130 for o in (10, 15, 20, 25, 30)])
                        free = np.mean([look(side * o) >= 250 for o in (5, 10, 15, 20, 25, 30)])
                        if not exact and (wall < tight or free < tight or look(-side * 20) < 30):
                            continue
                        good = seen & (np.array([off(toward(p, q), view) for q in at]) < 50)
                        if good.sum() < 3 and not exact:
                            continue
                        score = count[good].sum() / count.sum() + .04 * min(good.sum(), 8) + .25 * (wall + free) + .06 * len({names[i] for i in np.flatnonzero(good)}) \
                            - look(-side * 20) / 400 - near(p, centre) / 500 - abs(turned - 90) / 300
                        found.append((score, tuple(p), way, view, side, good, float(min(wall, free))))
        if found:
            break
    if not found:
        raise ValueError(f"no corner works within {SEARCH} units of {centre.round().tolist()}, with {len(places)} places and {len(spots)} enemies. Move start, or add a box")
    best = None
    for score, p, way, view, side, good, clear in sorted(found, key=lambda r: -r[0])[:12]:
        steps, line = swing_line(g, np.array(p), way, 120)
        firm = sum(1 for i in np.flatnonzero(good) if fairness.in_view_from(g, line, at[i], crouch[i], SHIFT) is not None)
        if best is None or (min(firm, 6), score) > best[0]:
            best = ((min(firm, 6), score), np.array(p), way, view, side, clear)
    _, p, way, view, side, clear = best
    return p, float(way), float((view + 180) % 360 - 180), "left" if side == 1 else "right", clear


# ---- the bots ----

def find_bots(b, peek, p, way, view):
    """Everywhere that pros stand and the swing shows, and free places near the player where that gives too few."""
    g, foe, planted = b.g, 5 - TEAMS[peek["you"]["team"]], bool(peek.get("planted"))
    steps, line = swing_line(g, p, way, SWING)
    h = b.holds.filter((pl.col("team") == foe) & (pl.col("planted") == planted))
    f = b.fights.filter((pl.col("me_team") != foe) & (pl.col("planted") == planted))
    q = np.vstack([h.select("x", "y", "z").to_numpy(), f.select("foe_x", "foe_y", "foe_z").to_numpy()])
    who, duck = np.concatenate([h["who"].to_numpy(), f["who"].to_numpy()]), np.concatenate([h["duck"].to_numpy(), f["foe_duck"].to_numpy()]).astype(float)
    ahead = lambda x: off(np.degrees(np.arctan2(x[:, 1] - p[1], x[:, 0] - p[0])), view) < 85
    in_view = lambda x, c: np.sum([g.surely_sees(np.broadcast_to(l, x.shape), x, False, c) for l in line], 0) >= min(2, len(line))
    keep = (near(q, p) > fairness.NEAREST) & (near(q, p) < 2200) & ahead(q)
    q, who, duck = q[keep], who[keep], duck[keep]
    keep = in_view(q, duck > .5); q, who, duck = q[keep], who[keep], duck[keep]
    never = [np.array(x[:2], float) for x in peek.get("without", [])]

    def works(x, crouch):
        x = np.atleast_2d(x)
        return hidden(b, p, x, np.full(len(x), crouch)) & in_view(x, crouch)

    def room(x, crouch):
        """How far the random shift may go: still hidden at the start, in view on the swing, and on the same floor."""
        for r in MOVES:
            ring = np.vstack([x + unit(a) * k for k in (r / 2, r) for a in range(0, 360, 45)]); z = g.floor(ring + [0, 0, 10])
            if np.isnan(z).any() or (abs(z - x[2]) > 18).any():
                continue
            ring[:, 2] = z
            if g.can_walk(np.broadcast_to(x, ring.shape), ring).all() and g.can_stand(ring + [0, 0, 1], crouch).all() and works(ring, crouch).all():
                return r
        return 0

    out = []

    def add(x, crouch, pros, kind):
        x = b.stand(x, crouch)
        if x is None:
            return "nobody fits there"
        far = near(x, p)
        if kind != "asked" and any(near(x, n) < 60 for n in never):
            return "taken out"
        if far < fairness.NEAREST:
            return "too close"
        if not works(x, crouch)[0]:
            return "in view at the start, or not on the swing"
        if any(near(np.array(o["pos"]), x) < (75 if far < CLOSE else 95) for o in out):
            return "next to another bot"
        r = room(x, crouch)
        if r < (7 if far > 900 or kind == "asked" else 12):
            return "no room for a random shift"
        seen = next(k for k, l in enumerate(line) if g.surely_sees(l[None], x[None], False, crouch)[0])
        out.append(dict(pos=x.round(1).tolist(), yaw=round(toward(x, line[seen]), 1), crouch=bool(crouch), pros=int(pros), move=r, seen=float(steps[seen]), dist=round(float(far)), kind=kind, callout=b.name(x, set())))

    for x in peek.get("with", []):
        if problem := add(np.array(x[:3], float), len(x) > 3, 0, "asked"):
            print(f"  {peek['n']}: the bot at {x} does not work: {problem}")
    asked = len(out)
    for members, middle, count in build.clusters(q, who, 2, 80):
        for x in [middle, *q[members][near(q[members], middle).argsort()[:6]]]:
            if add(x, duck[members].mean() > .5, count, "pro") is None:
                break
    keep, per, far = out[:asked], {}, 0
    for o in sorted(out[asked:], key=lambda o: -o["pros"]):
        per[o["callout"]] = per.get(o["callout"], 0) + 1
        if per[o["callout"]] <= PER_CALLOUT and (o["dist"] <= CLOSE or far < FAR_BOTS):
            keep.append(o); far += o["dist"] > CLOSE
    out[:] = keep
    lacking = lambda: sum(o["dist"] <= CLOSE for o in out) < CLOSE_BOTS
    if lacking():
        grid = np.array([[p[0] + x, p[1] + y, p[2]] for x in range(-650, 651, 32) for y in range(-650, 651, 32) if 160 < np.hypot(x, y) <= 650])
        z = g.floor(grid + [0, 0, 60]); ok = ~np.isnan(z) & (abs(z - p[2]) < 40); grid, z = grid[ok], z[ok]; grid[:, 2] = z
        grid = grid[g.can_stand(grid + [0, 0, 1]) & ahead(grid)]
        grid = grid[works(grid, False)] if len(grid) else grid
        while lacking() and len(grid):
            # As different as possible from the others, in direction and distance.
            others = [(toward(p, o["pos"]), o["dist"]) for o in out]
            apart = [min([off(toward(p, x), t) / 25 + abs(near(x, p) - d) / 250 for t, d in others] or [1]) for x in grid]
            k = int(np.argmax(apart)); add(grid[k], False, 0, "free"); grid = np.delete(grid, k, 0)
    return sorted(out, key=lambda o: o["dist"])


# ---- cards ----

def make_card(peek):
    b = build.BUILDER
    try:
        p, way, yaw, swing, tight = find_start(b, peek)
        bots = find_bots(b, peek, p, way, yaw)
        if not bots:
            raise ValueError("no bot is hidden at the start and in view on the swing")
    except ValueError as e:
        return peek, None, str(e)
    card = dict(start=p.round(1).tolist(), yaw=yaw, swing=swing, way=way, far=max(o["seen"] for o in bots), tight=tight, bots=bots)
    write(cards_dir(b.map) / f"card-{peek['n']}.json", card)
    draw_card(b.g, peek, card, cards_dir(b.map) / f"card-{peek['n']}.png")
    return peek, card, None


def draw_card(g, peek, card, file):
    p, at = np.array(card["start"]), np.array([o["pos"] for o in card["bots"]])
    fig, axes = plt.subplots(1, 2, figsize=(20, 11), gridspec_kw=dict(width_ratios=[1.45, 1]))
    every = np.vstack([p, at])[:, :2]; low, high = every.min(0) - 220, every.max(0) + 220
    middle, half = (low + high) / 2, max(high - low) / 2
    for ax, box in ((axes[0], (*(middle - half), *(middle + half))), (axes[1], (*(p[:2] - 270), *(p[:2] + 270)))):
        ground(ax, g, box); size = box[2] - box[0]
        ax.add_patch(Wedge(p[:2], size * .3, card["yaw"] - 53, card["yaw"] + 53, color="white", alpha=.13))
        ax.plot(*np.array([p, p + unit(card["yaw"]) * size * .3])[:, :2].T, color="white", lw=1.5, ls=":")
        ax.annotate("", (p + unit(card["way"]) * max(card["far"], size * .09))[:2], p[:2], arrowprops=dict(arrowstyle="-|>", color="#4dff7a", lw=4, mutation_scale=28, shrinkA=0, shrinkB=0), zorder=8)
        ax.plot(*p[:2], "o", ms=17, color="#4dff7a", mec="black", mew=2, zorder=9)
        for i, o in enumerate(card["bots"], 1):
            x, y = o["pos"][:2]
            if box[0] < x < box[2] and box[1] < y < box[3]:
                colour = "#ff6b5e" if o["kind"] == "pro" else "#ffd23e"
                ax.add_patch(plt.Circle((x, y), o["move"], color=colour, alpha=.35, zorder=7))
                ax.text(x, y, str(i), ha="center", va="center", fontsize=12, weight="bold", color="black", zorder=10, bbox=dict(boxstyle="circle,pad=.25", fc=colour, ec="black", lw=1.5))
        ax.set_aspect("equal")
    for ax, text in zip(axes, (f"{peek['n']}. {peek['short']}: {len(card['bots'])} bots", f"Start, close up: swing {card['swing']}")):
        ax.set_title(text, fontsize=24, color="white", weight="bold", loc="left")
    fig.tight_layout(); fig.savefig(file, dpi=75, facecolor="#1b1b1b"); plt.close(fig)


def show_card(name, peek, card):
    print(f"\n{peek['n']}. {peek['short']}: start {card['start']}, yaw {card['yaw']:.0f}, swing {card['swing']}, all in view after {card['far']:.0f}")
    for i, o in enumerate(card["bots"], 1):
        print(f"  {i:>2} {o['callout']:<14} {o['dist']:>5} away, {('pros ' + str(o['pros'])) if o['kind'] == 'pro' else o['kind']:<8} shift {o['move']:>2}, in view after {o['seen']:.0f}, height {o['pos'][2] - card['start'][2]:+.0f}{', crouches' if o['crouch'] else ''}, at {o['pos']}")
    close = sum(o["dist"] <= CLOSE for o in card["bots"])
    for bad, text in ((card.get("tight", 1) < TIGHT[0], "the corner is less clear than usual, look at the close-up"), (len(card["bots"]) < 10, f"only {len(card['bots'])} bots, 10 or more is the aim"),
                      (close < 3, f"only {close} close bots"), (card["far"] > 130, f"the last bot needs a swing of {card['far']:.0f}, which the game may miss")):
        if bad:
            print("   LOOK:", text)
    print("  ", cards_dir(name) / f"card-{peek['n']}.png")


# ---- arenas ----

def arena(b, peek, prefix):
    card, used = peek["card"], set()
    return {"id": prefix + peek["id"], "name": peek["name"], "playerSpawns": [{"pos": card["start"], "yaw": card["yaw"], "pitch": 0.0}],
            "botSpots": [{"id": b.name(o["pos"], used), "pos": o["pos"], "yaw": o["yaw"], "stance": "crouch" if o["crouch"] else "stand", "swing": None, "jitterRadius": o["move"]} for o in card["bots"]],
            "route": [], "overrides": {}}


def main():
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    a.add_argument("map"); a.add_argument("what", choices=["map", "card", "approve", "build"]); a.add_argument("numbers", nargs="*", type=int)
    a.add_argument("--again", action="store_true", help="card: also draw approved ones again. The approved card stays until you approve the new one")
    a.add_argument("--test", action="store_true"); a.add_argument("--replace", action="store_true", help="approve: use the card although a person changed the arena in the editor. Only when they asked for it"); a.add_argument("--workers", type=int, default=4)
    a = a.parse_args()
    file, plan = read(store(a.map)), read(HERE / "plans" / f"{a.map}.json")
    by_number = {p["n"]: p for p in file["peeks"]}
    if missing := [n for n in a.numbers if n not in by_number]:
        sys.exit(f"No peek {missing} in {store(a.map)}")
    if a.what == "map":
        draw_map(build.Builder(plan, tracks=False), file["peeks"], cards_dir(a.map))
    elif a.what == "card":
        want = [p for n in a.numbers if (p := by_number[n]) and (a.again or "card" not in p)]
        for n in set(a.numbers) - {p["n"] for p in want}:
            print(f"{n} is approved already. --again draws a new one")
        if not want:
            return
        failed = 0
        with cf.ProcessPoolExecutor(min(a.workers, len(want)), initializer=build.begin, initargs=(plan, False)) as pool:
            for peek, card, problem in pool.map(make_card, want):
                if card:
                    show_card(a.map, peek, card)
                else:
                    failed += 1; print(f"\n{peek['n']}. {peek['short']}: NO CARD, {problem}")
        sys.exit(1 if failed else 0)
    elif a.what == "approve":
        approve(a, file, store(a.map), file["peeks"], "repeek", "card")
    else:
        build_set(a, file, store(a.map), file["peeks"], plan, "repeek", arena)


# Hold uses these too, see holds.py.

def approve(a, file, path, items, mode, card):
    by_number = {p["n"]: p for p in items}
    look_for_edits(a.map, file, mode)
    for n in a.numbers:
        mine = file["byHand"].get(by_number[n]["id"], {"use": "card"})
        if mine["use"] != "card":
            if not a.replace:
                sys.exit(f"{n} was {'deleted' if mine['use'] == 'deleted' else 'changed'} by hand, and that counts. Use --replace only when the person wants the card instead. Nothing is approved")
            mine["use"] = "card"
        by_number[n]["card"], by_number[n]["status"] = read(cards_dir(a.map) / f"{card}-{n}.json"), "approved"
    write(path, file)


def build_set(a, file, path, items, plan, mode, make):
    ready = [p for p in items if p.get("status") == "approved" and "card" in p and (not a.numbers or p["n"] in a.numbers)]
    if not ready:
        sys.exit("No approved cards")
    if not a.test and (a.numbers or len(ready) < sum(p.get("status") != "dropped" for p in items)):
        sys.exit("The built-in set is replaced as a whole, so every place needs an approved card first. Use --test until then")
    label, out, record, prefix = sets(a.map, mode)[a.test]
    if (draft := pathlib.Path.home() / "PeekLab-data" / "drafts" / f"{out.stem}.json").exists():
        sys.exit(f"{out.stem} has changes in the editor that are not saved. The person has to save or discard them first ({draft})")
    look_for_edits(a.map, file, mode)
    write(path, file)
    b = build.Namer(plan)
    made = by_hand.arenas(file, [make(b, p, prefix) for p in ready], prefix)
    by_hand.back_up(out, cards_dir(a.map) / "before")
    made = build.keep_work_of_people(out, a.map, mode, made, by_hand.given_up(file, out, label, prefix, mode), record)
    title = f"{plan['name']} {'Re-peek' if mode == 'repeek' else mode.capitalize()}" + (" test" if a.test else "")
    head = {"formatVersion": 1, "id": out.stem, "name": title, "author": plan["author"], "map": a.map, "mode": mode}
    write(out, {**head, **({k: v for k, v in read(out).items() if k != "arenas"} if out.exists() else {}), "arenas": made}, indent=2)  # Like the editor, so that a change by hand stays a small change
    print(f"{len(made)} arenas in {out.resolve()}")


def sets(name, mode="repeek"):
    """The built-in set and the test set: label, file, record of what was built, and prefix of the arena IDs."""
    short = name.split("_", 1)[1]
    return (("built-in", HERE / "../../content/arenas" / name / mode / f"{short}-{mode}.json", HERE / "built.json", ""),
            ("test", pathlib.Path.home() / "PeekLab-data" / "arenas" / name / mode / f"{short}-{mode}-test.json", cards_dir(name) / "built-test.json", "test-"))


def look_for_edits(name, file, mode="repeek"):
    try:
        for text in by_hand.take_over(file, name, sets(name, mode), mode):
            print("TAKEN OVER", text)
    except ValueError as e:
        sys.exit(str(e))


if __name__ == "__main__":
    main()
