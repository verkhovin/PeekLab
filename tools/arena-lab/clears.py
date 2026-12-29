"""Clear arenas, one route at a time, like holds.py for Hold. How to judge them is in .claude/skills/make-arenas.

    python clears.py de_mirage found           Which areas pros walk through one after another, the most used ways first
    python clears.py de_mirage map             Numbered pictures of all routes in clears/de_mirage.json
    python clears.py de_mirage map 2 7         Only these
    python clears.py de_mirage card 2 7        Draws cards: the route, every bot, and when and where you meet it
    python clears.py de_mirage keep 2 7        After feedback: all bots of these cards stay, and only "more" in the file adds others
    python clears.py de_mirage drop 5 --at -552 -2138     Takes the bot at this place out of the card, and nothing takes its place. Then draw the card again
    python clears.py de_mirage approve 2 7     Keeps these cards in clears/de_mirage.json
    python clears.py de_mirage build --test    Writes the approved ones as a test set for the panel. Without --test: the built-in set

A route in the file is a chain of areas ("way", with the names of the callouts in the plan). The line is a real walk of one pro.
The pictures show the radar, which belongs to Valve, so they go to the data folder and are never committed.
"""
import argparse, collections, concurrent.futures as cf, sys
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import numpy as np
import polars as pl
import build, fairness, holds
from build import EVERYWHERE, TEAMS, dense, near, off, place, resample, spawn, toward, unit
from holds import APART, CHANCE, LATE, clear_of_walls, drops, steps
from peeks import HERE, OUTLINE, approve, build_set, cards_dir, read, write
from plot import ground

SHORT = 4       # An area counts when somebody was in it for so many steps, a quarter of a second
MISS = 2        # So many other areas may lie between two areas of a way
BEFORE, INTO = 260, 160  # A route starts so far before the end of its first area, and goes so far into the last one
BESIDE = 130    # A fight belongs to a route when the player stood this near to its line
ENOUGH = 4      # An area is shown when so many enemies fought from there
SPEED = 200     # Units per second of somebody who clears a way without stopping
CALL = 110      # Bots can be called about every so many units of the route
AHEAD = 80      # Bots come from at most so many degrees beside the way that you walk
FAR = 1500      # ... and from not farther away than this. "far" in a route changes both
EVERY = 170     # One bot plays for about so many units of the route, and trades come on top
MOST = 10       # ... but never more than this. With 13 and their trades, the test player won 4 of 20 reps
POOL = 1.9      # ... and so many times more are in the arena, so that no two reps are the same
STANDING = .45  # So much of the pool stands and holds an angle. The others swing
TRADED = .6     # So many of the pool have one that trades them
AWAY = 125      # A swing that turns farther from you than this runs away, and is no peek
PASSED = 330    # A swing must be in view until you are so much farther, or somebody who walks on never meets it. One that trades starts up to 1.8 seconds after the kill
LIMIT = 40      # The game takes no more bots in one arena (PeekLabApi.MaxBots)
ASKED = 200     # ... and this much in the areas of "more", which a person asked for
LATER = 180     # The one that trades stays hidden until you are so far past the place where you met the first. Not everybody kills at once
CROWD = 3       # Standing bots that come into view within 200 units. About half of them play
DELAY = [(50 + 40 * k, 300) for k in range(6)]  # Those at one place do not get the same, or the game lets the one with the shorter way wait
SIDES = ((2, False), (3, True), (3, False), (2, True))
LABEL = lambda team, planted: f"{'CT' if team == 3 else 'T'} {'after' if planted else 'before'} the plant"


def areas(b, name):
    """Every step, with the callout where it was."""
    s = steps(name).with_columns((pl.col("x") / 48).round().alias("cx"), (pl.col("y") / 48).round().alias("cy"), (pl.col("z") / 64).round().alias("cz"))
    cells = s.group_by("cx", "cy", "cz").agg(pl.col("x", "y", "z").median())
    cells = cells.with_columns(area=pl.Series([b.name(np.array(p), set()) for p in cells.select("x", "y", "z").iter_rows()]))
    return s.join(cells.select("cx", "cy", "cz", "area"), on=["cx", "cy", "cz"]).sort("who", "tick")


def visits(s, team, planted):
    """For each player and round: (who, positions, [(area, first step, last step)])."""
    for (who,), g in s.filter((pl.col("team") == team) & (pl.col("planted") == planted)).group_by(["who"], maintain_order=True):
        a = g["area"].to_numpy(); cut = np.flatnonzero(a[1:] != a[:-1]) + 1; out = []
        for i, j in zip([0, *cut], [*cut, len(a)]):
            if out and out[-1][0] == a[i]:
                out[-1][2] = j
            elif j - i >= SHORT:
                out.append([a[i], i, j])
        yield who, g, out


def found(s):
    for team, planted in SIDES:
        n, players = collections.Counter(), 0
        for _, _, v in visits(s, team, planted):
            names, players = [x[0] for x in v], players + 1
            n.update({w for k in (3, 4, 5) for i in range(len(names) - k + 1) if len(set(w := tuple(names[i:i + k]))) == k})
        print(f"\n{LABEL(team, planted)}, {players} players in all rounds")
        for k in (3, 4, 5):
            print(f"  {k} areas: " + " ; ".join(f"{c} {' > '.join(w)}" for w, c in [x for x in n.most_common() if len(x[0]) == k][:30]))


def walks(s, route):
    """The walks of all players who went this way."""
    way, out = route["way"], []
    for _, g, v in visits(s, TEAMS[route["team"]], bool(route.get("planted"))):
        for i in (i for i, x in enumerate(v) if x[0] == way[0]):
            k, miss, first = 1, 0, v[i][2]
            for j in range(i + 1, len(v)):
                if v[j][0] == way[k]:
                    k += 1
                elif v[j][0] == way[0]:
                    break  # Turned around, and the next try counts
                else:
                    miss += 1
                if k == len(way) or miss > MISS:
                    break
            if k < len(way):
                continue
            p = g.select("x", "y", "z").to_numpy().astype(float); step = near(p[1:], p[:-1]); along = np.concatenate([[0], np.cumsum(step)])
            a = np.searchsorted(along, along[first - 1] - route.get("before", BEFORE)); a = max(a, v[i][1] if route.get("inside") else 0)
            z = min(np.searchsorted(along, along[v[j][1]] + route.get("into", INTO)), v[j][2] - 1)
            if z - a > 8 and step[a:z].max() < 40:
                out.append(resample(p[a:z + 1], 60)); break
    return np.array(out)


def line_of(b, w):
    """The walk with the most others close to it that somebody can walk without a jump."""
    apart = np.array([np.sort(np.hypot(*(w - x)[:, :, :2].transpose(2, 0, 1)).mean(1))[:max(3, len(w) // 2)].mean() for x in w])
    for n, i in enumerate(apart.argsort()):
        first = next((k for k, p in enumerate(w[i][:10]) if b.stand(p) is not None), None)
        if first is None:
            continue
        corners = b.zones(w[i][first:], 40)
        if all(b.walkable(p, q) for p, q in zip(corners[:-1], corners[1:])):
            corners = b.off_walls(corners); corners[0] = b.stand(corners[0])
            return corners, n
    return None, len(w)


def enemies(b, route, corners):
    """Who fought somebody on this way: (area, how many, middle), and how many of them came from behind."""
    f = b.fights.filter((pl.col("me_team") == TEAMS[route["team"]]) & (pl.col("planted") == bool(route.get("planted")))).drop_nulls(["me_x", "me_y", "me_z", "foe_x", "foe_y", "foe_z"])
    me, foe = f.select("me_x", "me_y", "me_z").to_numpy().astype(float), f.select("foe_x", "foe_y", "foe_z").to_numpy().astype(float)
    line = dense(corners, 20); d = np.array([near(line, p) for p in me]); at = d.argmin(1)
    on = (d.min(1) < BESIDE) & (abs(line[at][:, 2] - me[:, 2]) < 60); me, foe, at = me[on], foe[on], at[on]
    ahead = line[np.minimum(at + 8, len(line) - 1)]; last = at > len(line) - 9
    back = np.array([not l and off(toward(p, q), toward(line[i], h)) > 100 for p, q, i, h, l in zip(me, foe, at, ahead, last)], bool)
    names = np.array([b.name(q, set()) for q in foe])
    out = [(n, int((names == n).sum()), np.median(foe[names == n], 0), float(back[names == n].mean())) for n in set(names)]
    return len(me), float(back.mean()) if len(me) else 0, sorted((x for x in out if x[1] >= ENOUGH), key=lambda x: -x[1])


def one(job):
    route, w = job; b = build.BUILDER
    if len(w) < 3:
        return route["n"], None
    corners, tried = line_of(b, w)
    return route["n"], None if corners is None else (corners, tried, *enemies(b, route, corners))


def draw_map(b, s, routes, out, workers):
    out.mkdir(parents=True, exist_ok=True)
    jobs = [(r, walks(s, r)) for r in routes]
    with cf.ProcessPoolExecutor(min(workers, len(jobs)), initializer=build.begin, initargs=(b.plan, False)) as pool:
        done = dict(pool.map(one, jobs))
    for r, w in jobs:
        if done[r["n"]] is None:
            print(f"{r['n']:>3} {r['short']}: NO ROUTE from {len(w)} walks"); continue
        corners, tried, fights, back, foes = done[r["n"]]; far = near(corners[1:], corners[:-1]).sum()
        print(f"{r['n']:>3} {r['short']}: {len(w)} walks{f', the first {tried} need a jump' if tried else ''}, {far:.0f} units, {far / SPEED:.0f} s, {len(corners) - 1} parts, {fights} fights, {back:.0%} from behind: "
              + ", ".join(f"{n} {c}" + (f" ({k:.0%} behind)" if k > .3 else "") for n, c, _, k in foes[:9]))
    for part in dict.fromkeys(r["part"] for r in routes):
        mine = [r for r in routes if r["part"] == part and done[r["n"]]]
        if not mine:
            continue
        columns = min(3, len(mine)); rows = -(-len(mine) // columns)
        fig, axes = plt.subplots(rows, columns, figsize=(9 * columns, 9.6 * rows), squeeze=False)
        for ax in axes.flat[len(mine):]:
            ax.axis("off")
        for ax, r in zip(axes.flat, mine):
            corners, _, fights, _, foes = done[r["n"]]; colour = "#5cc8ff" if r["team"] == "CT" else "#ffb03a"
            every = np.vstack([corners] + [x[2][None] for x in foes[:9]])[:, :2]; low, high = every.min(0) - 220, every.max(0) + 220
            middle, half = (low + high) / 2, max(high - low) / 2
            ground(ax, b.g, (*(middle - half), *(middle + half))); ax.set_aspect("equal")
            ax.plot(*corners[:, :2].T, color=colour, lw=6, alpha=.9, zorder=5, solid_joinstyle="round")
            ax.annotate("", corners[-1][:2], corners[-1][:2] - (corners[-1] - corners[-2])[:2] * .01, arrowprops=dict(arrowstyle="-|>", color=colour, lw=6, mutation_scale=45, shrinkA=0, shrinkB=0), zorder=6)
            for n, c, p, k in foes[:9]:
                ax.plot(*p[:2], "o", ms=9 + min(c, 80) / 4, color="#8a8a8a" if k > .5 else "#ff6b5e", mec="black", alpha=.9, zorder=7)
                ax.text(p[0], p[1] - half * .045, n, ha="center", va="top", fontsize=12, color="white", zorder=8, path_effects=OUTLINE)
            ax.text(*corners[0][:2], str(r["n"]), ha="center", va="center", fontsize=20, weight="bold", color="black", zorder=9, bbox=dict(boxstyle="circle,pad=.3", fc=colour, ec="black", lw=2))
            ax.set_title(f"{r['n']}. {r['short']}", fontsize=24, color="white", weight="bold", loc="left")
        fig.tight_layout(); file = out / f"clears-{part}.png"; fig.savefig(file, dpi=62, facecolor="#1b1b1b"); plt.close(fig); print(file)


# ---- cards ----

class Way:
    """The line of a route, and the places on it where bots can be called."""
    def __init__(self, g, corners):
        self.corners = corners = np.array(corners, float)
        line = dense(corners, 10); z = g.floor(line + [0, 0, 24]); line[:, 2] = np.where(np.isnan(z), line[:, 2], z)
        self.line, self.along = line, np.concatenate([[0], np.cumsum(near(line[1:], line[:-1]))])
        self.wide = fairness.beside(g, line); self.far = self.along[-1]
        # Corners are always zones, because the line turns there. Long parts between them get more.
        self.points, reach = [], np.concatenate([[0], np.cumsum(near(corners[1:], corners[:-1]))])
        for a, z in zip(reach, reach[1:]):
            n = max(1, round((z - a) / CALL))
            self.points += [float(a + (z - a) * k / n) for k in range(1, n + 1)]

    def at(self, m):
        return self.line[min(np.searchsorted(self.along, m), len(self.line) - 1)]

    def ahead(self, m):
        """The direction in which you walk there."""
        a, z = (m, m + 120) if m + 120 < self.far else (self.far - 120, self.far)
        return toward(self.at(a), self.at(z))

    def until(self, m):
        """Everywhere you can have been before."""
        return self.wide[:, self.along <= m][:, ::3].reshape(-1, 3)


def situation(route, way, m):
    """The same as a hold, so that the tools for Hold work at one place of a route."""
    return {**route, "yaw": way.ahead(m), "side": route.get("side", AHEAD), "far": route.get("far", FAR)}


def describe(b, way, m, start, turn, s, pros, **more):
    first, last, shows = s; at = way.at(m)
    return dict(kind="swing", pos=start.round(1).tolist(), way=float((turn + 180) % 360 - 180), first=first, last=last, target=at.round(1).tolist(), shows=shows.round(1).tolist(), pros=pros, m=round(m), dist=round(float(near(shows, at))),
                angle=round(float((toward(at, shows) - way.ahead(m) + 180) % 360 - 180), 1), callout=b.name(shows, set()), **more)


def works(b, route, way, m, start, turn, pros, waits=False, **more):
    """One swing that is called when you are at m: hidden on the whole way there, and in view when you walk on. A bot that trades waits longer."""
    if any(near(start, np.array(x[:2], float)) < 60 for x in route.get("without", [])):
        return None
    late = LATER if waits else fairness.walked_before(0, DELAY[0][1]) + 10
    s = holds.exact(b, start, turn, way.at(m), way.until(m + late))
    if s is None or s[0] > LATE or drops(b, start, turn, s[1]) or not holds.belongs(b, situation(route, way, m), way.at(m), s[2][None])[0] or near(way.line, start).min() < 60 or off(turn, toward(s[2], way.at(m))) > AWAY:
        return None
    # Somebody who asked for an area by name will look there, so a shorter view of it is enough.
    asked = not waits and b.name(s[2], set()) in route.get("more", {})
    walk = way.line[(way.along > m) & (way.along < m + (ASKED if asked else PASSED))]
    return describe(b, way, m, start, turn, s, pros, **more) if not len(walk) or b.stays_in_view((0, start, turn, *s[:2]), walk) else None


def at_point(job):
    """All swings that can be called at one place of the route, and those that can trade somebody there."""
    route, corners, i = job; b = build.BUILDER; way = Way(b.g, corners); m = way.points[i]; at = way.at(m); here = situation(route, way, m); out = []
    for e in holds.entries(b, holds.STEPS, here, at)[0][:12] + holds.corners(b, here, at)[:14]:
        tried = {False: [], True: []}
        for trade in (False, True):
            for _, start, turn in holds.swings(b, e, at):
                if len(tried[trade]) >= 6:
                    break
                if any(near(start, s) < 20 and off(turn, w) < 20 for s, w in tried[trade]):
                    continue
                tried[trade].append((start, turn))
                if o := works(b, route, way, m, start, turn, e["count"], trade, point=i, trade=trade):
                    out.append(o); break
    return out


def stand_bot(b, route, way, p, crouch, yaws, pros):
    """One that waits for somebody on this route, behind something, and not in view at the start. None when it does not work there."""
    g = b.g; d = near(way.line, p)
    if d.min() < 60 or d.min() > route.get("far", FAR) or (view := fairness.first_view(g, way.line, way.along, p, crouch)) is None:
        return None
    m = view[0]; seen = g.surely_sees(np.broadcast_to(p, way.line.shape), way.line, crouch); early = way.line[way.along < 60]
    if b.views(np.broadcast_to(p, early.shape), early, crouch).any() or any(g.shows(early, p, crouch, half=w).any() for w in build.BODY):
        return None
    if seen.sum() * 10 < build.IN_VIEW or not fairness.covered(g, p, crouch, view[1]) or not holds.belongs(b, situation(route, way, m), way.at(m), p[None])[0]:
        return None
    good = [y for y in yaws if off(y, toward(p, view[1])) < 45]
    return dict(kind="stand", pos=p.round(1).tolist(), yaw=round(float(build.mean_yaw(good) if len(good) >= 2 else toward(p, view[1])), 1), crouch=crouch, shows=p.round(1).tolist(), pros=pros, m=round(m),
                dist=round(float(near(p, way.at(m)))), angle=round(float((toward(way.at(m), p) - way.ahead(m) + 180) % 360 - 180), 1), callout=b.name(p, set()))


def standing(job):
    route, corners = job; b = build.BUILDER; way = Way(b.g, corners)
    a = {"you": {"team": route["team"]}, "them": {"places": [EVERYWHERE]}, "planted": bool(route.get("planted"))}
    return [o for s in b.positions(a, 2) if (o := stand_bot(b, route, way, s["at"], s["crouch"], s["yaws"], s["count"]))]


def beside(job):
    """Bots that wait right behind another one and come the same way when it dies."""
    route, corners, o = job; b = build.BUILDER; way = Way(b.g, corners); at, out = np.array(o["pos"], float), []
    turns = [o["way"]] if o["kind"] == "swing" else [toward(at, way.at(o["m"])) + s for s in (90, -90, 60, -60)]
    for turn in turns:
        d = unit(turn); across = np.array([-d[1], d[0], 0])
        for k, s in sorted(((k, s) for k in range(-24, 169, 24) for s in range(-120, 121, 24) if APART <= np.hypot(k, s) <= 180), key=lambda x: np.hypot(*x)):
            start = b.stand(at - d * k + across * s)
            if start is None or any(near(start, np.array(x["pos"])) < 30 for x in out):
                continue
            if t := works(b, route, way, o["m"], start, turn, o["pros"], True, trade=True):
                out.append(t)
            if len(out) >= 3:
                return out
    return out


def choose(route, way, stand, swing):
    """A pool that is spread over the whole way, with different directions and distances."""
    want = max(10, round(way.far / EVERY * POOL)); out = [dict(o) for o in route.get("bots", []) if "after" not in o]
    part = lambda m: min(int(m / way.far * 6), 5)
    most = {k: max([o["pros"] for o in x] or [1]) for k, x in (("stand", stand), ("swing", swing))}
    left = [o for o in stand if o["pros"] >= (2 if route.get("planted") else 3)] + [o for o in swing if not o["trade"]]
    alike = lambda o, x: 0 if near(np.array(o["pos"]), np.array(x["pos"])) < 70 else min(1, abs(o["m"] - x["m"]) / 250 + abs(o["angle"] - x["angle"]) / 25 + abs(o["dist"] - x["dist"]) / 500)
    # What a person asked for on top, by the name of the area.
    for area, n in route.get("more", {}).items():
        for _ in range(n):
            here = [o for o in left if o["callout"] == area and min([alike(o, x) for x in out] or [1]) > .15]
            if not here:
                print(f"   LOOK: no more bots work at {area}"); break
            out.append(max(here, key=lambda o: min(alike(o, x) for x in out if x["callout"] == area) if any(x["callout"] == area for x in out) else 1 + o["pros"] / 1e4)); left.remove(out[-1])
    while left and len(out) < want and not route.get("only"):
        have = np.bincount([part(o["m"]) for o in out], minlength=6); still = sum(o["kind"] == "stand" for o in out); best = None
        for k, o in enumerate(left):
            new = min([alike(o, x) for x in out] or [1])
            if new < .15 or (o["kind"] == "stand" and fairness.crowd([x["m"] for x in out if x["kind"] == "stand"] + [o["m"]]) > CROWD) or (o["kind"] == "swing" and sum(x.get("point") == o["point"] for x in out) >= 2):
                continue
            # The kind that is missing counts more, and so does a part of the way with few bots.
            short = (still < STANDING * (len(out) + 1)) == (o["kind"] == "stand")
            score = new + .8 * (o["pros"] / most[o["kind"]]) ** .5 + .5 * short - .35 * have[part(o["m"])]
            if best is None or score > best[0]:
                best = score, k
        if best is None:
            break
        out.append(left.pop(best[1]))
    return sorted(out, key=lambda o: o["m"])


def add_keys(lead):
    used = {o.get("key") for o in lead}
    for o in lead:
        if "key" not in o:
            o["key"] = next(k for i in range(1, 99) if (k := f"bot-{i}") not in used); used.add(o["key"])


def add_trades(way, lead, close, swing, old):
    """The same rule as in Hold: many bots have one that trades them in half of the reps, from right behind or from another corner."""
    out, taken = list(old), [np.array(o["pos"]) for o in lead + old]; traded = {o["after"] for o in old}
    free = lambda t: all(near(np.array(t["pos"]), p) >= APART for p in taken)
    for o in sorted((o for o in lead if o["key"] not in traded), key=lambda o: (not close[o["key"]], -o["pros"])):
        if len(out) >= round(TRADED * len(lead)):
            break
        other = sorted((t for t in swing if t["trade"] and free(t) and -60 <= t["m"] - o["m"] <= 130 and near(np.array(t["shows"]), np.array(o["shows"])) > 200), key=lambda t: -min(t["pros"], 100) ** .5 + t["first"] / 25)
        near_by = [t for t in close[o["key"]] if free(t)]
        kinds = (("other", other), ("beside", near_by))
        for kind, ts in kinds if sum(x["trade"] == "other" for x in out) < sum(x["trade"] == "beside" for x in out) else kinds[::-1]:
            if ts:
                out.append({**ts[0], "after": o["key"], "chance": CHANCE, "trade": kind}); taken.append(np.array(ts[0]["pos"])); break
    # The new ones go first, and then those that the fewest pros used.
    while len(lead) + len(out) > LIMIT:
        out.remove(min(out, key=lambda o: (o in old, o["pros"])))
    return out


def make_cards(b, s, routes, workers):
    jobs = [(r, walks(s, r)) for r in routes]
    with cf.ProcessPoolExecutor(workers, initializer=holds.begin, initargs=(b.plan,)) as pool:
        lines = {n: x[0] for n, x in pool.map(one, jobs) if x is not None}
        routes = [r for r in routes if r["n"] in lines or print(f"{r['n']}. {r['short']}: NO ROUTE")]
        ways = {r["n"]: Way(b.g, lines[r["n"]]) for r in routes}
        stand = {r["n"]: pool.submit(standing, (r, lines[r["n"]])) for r in routes}
        swing = {r["n"]: [pool.submit(at_point, (r, lines[r["n"]], i)) for i in range(len(ways[r["n"]].points) - 1)] for r in routes}
        for r in routes:
            n = r["n"]; way = ways[n]; stand[n] = stand[n].result(); swing[n] = [o for f in swing[n] for o in f.result()]
            lead = choose(r, way, stand[n], swing[n])
            add_keys(lead); old = [dict(o) for o in r.get("bots", []) if "after" in o]
            close = dict(zip([o["key"] for o in lead], pool.map(beside, [(r, lines[n], o) for o in lead])))
            bots = [clear_of_walls(b, o) if o["kind"] == "swing" else o for o in lead + (old if r.get("noNewTrades") else add_trades(way, lead, close, swing[n], old))]
            card = dict(corners=way.corners.round(1).tolist(), points=[round(m, 1) for m in way.points], yaw=round(way.ahead(0), 1), play=max(6, min(MOST, round(way.far / EVERY), round(len(lead) / 1.75))), bots=bots)
            write(cards_dir(b.map) / f"clear-{n}.json", card); draw_card(b.g, r, card, way, cards_dir(b.map) / f"clear-{n}.png")
            show_card(r, card, way, stand[n], swing[n])


def names(card):
    keys = [o["key"] for o in card["bots"] if "after" not in o]
    return [f"T{keys.index(o['after']) + 1}" if "after" in o else str(i + 1) for i, o in enumerate(card["bots"])]


def draw_card(g, route, card, way, file):
    every = np.vstack([way.line[:, :2], [o["pos"][:2] for o in card["bots"]]]); low, high = every.min(0) - 160, every.max(0) + 160; middle, half = (low + high) / 2, max(high - low) / 2
    fig, axes = plt.subplots(2, 1, figsize=(15, 20), gridspec_kw=dict(height_ratios=[3, 1])); ax = axes[0]
    ground(ax, g, (*(middle - half), *(middle + half))); ax.set_aspect("equal"); ax.plot(*way.corners[:, :2].T, color="#4dff7a", lw=5, alpha=.8, zorder=4)
    ax.annotate("", way.line[-1][:2], way.line[-4][:2], arrowprops=dict(arrowstyle="-|>", color="#4dff7a", lw=5, mutation_scale=40, shrinkA=0, shrinkB=0), zorder=4); ax.plot(*way.line[0][:2], "o", ms=20, color="#4dff7a", mec="black", mew=2, zorder=5)
    colour = lambda o: "#6cc3ff" if "after" in o else "#ff6b5e"
    def badge(ax, x, y, name, o):
        ax.text(x, y, name, ha="center", va="center", fontsize=9 if "after" in o else 12, weight="bold", color="black", zorder=9 if "after" in o else 10, bbox=dict(boxstyle="square,pad=.3" if o["kind"] == "stand" else "circle,pad=.25", fc=colour(o), ec="black", lw=1.5))
    for name, o in zip(names(card), card["bots"]):
        p = np.array(o["pos"]); ax.plot(*np.array([way.at(o["m"]), o["shows"]])[:, :2].T, color="white", lw=1, alpha=.3, zorder=3)
        if o["kind"] == "swing":
            ax.annotate("", (p + unit(o["way"]) * o["last"])[:2], p[:2], arrowprops=dict(arrowstyle="-|>", color="#ffd23e", lw=3, mutation_scale=20, shrinkA=0, shrinkB=0), zorder=8)
        badge(ax, *p[:2], name, o); badge(axes[1], o["m"] + (22 if "after" in o else 0), -o["angle"], name, o)
    lead = sum("after" not in o for o in card["bots"])
    ax.set_title(f"{route['n']}. {route['short']}: {lead} bots, {len(card['bots']) - lead} trade, {card['play']} + trades play", fontsize=24, color="white", weight="bold", loc="left")
    ax = axes[1]; ax.set_facecolor("#262a2c"); ax.axhline(0, color="white", ls=":", alpha=.5); ax.set_xlim(0, way.far); ax.set_ylim(-110, 110); ax.grid(alpha=.15); ax.tick_params(colors="white", labelsize=12)
    ax.set_xlabel("how far you have walked", fontsize=15, color="white"); ax.set_ylabel("right  <-  degrees  ->  left", fontsize=15, color="white"); ax.invert_yaxis()
    ax.set_title("When you meet them, and where in your view. Square: stands. Round: swings. Blue: trades", fontsize=17, color="white", loc="left")
    fig.tight_layout(); fig.savefig(file, dpi=66, facecolor="#1b1b1b"); plt.close(fig)


def show_card(route, card, way, stand, swing):
    lead = [o for o in card["bots"] if "after" not in o]; m = [o["m"] for o in lead]
    print(f"\n{route['n']}. {route['short']}: {way.far:.0f} units, {len(lead)} bots ({sum(o['kind'] == 'stand' for o in lead)} stand), {len(card['bots']) - len(lead)} trade, {card['play']} play. Chosen from {len(stand)} standing and {len(swing)} swings")
    for name, o in zip(names(card), card["bots"]):
        print(f"  {name:>3} {o['kind']:<5} {o['callout']:<13} at {o['m']:>4}, {o['dist']:>4} away, {-o['angle']:+4.0f} degrees, pros {o['pros']:>3}" + (f", in view after {o['first']:.0f}, swings {o['last']:.0f}" if o["kind"] == "swing" else ", crouches" if o["crouch"] else "") + (f", {o['trade']}" if "after" in o else ""))
    ends = np.sort([0, *m, way.far]); k = np.diff(ends).argmax()
    for bad, text in ((len(lead) < 1.5 * card["play"], f"a pool of only {len(lead)} for {card['play']} that play"), (np.diff(ends).max() > 350, f"nobody between {ends[k]:.0f} and {ends[k + 1]:.0f}"), (ends[1] > 350, f"the first bot comes after {ends[1]:.0f} units")):
        if bad:
            print("   LOOK:", text)


def arena(b, route, prefix):
    card, used, bots, ids = route["card"], set(), [], {}
    for o in card["bots"]:
        if o["kind"] == "stand":
            x = {"id": b.name(o["pos"], used), "pos": o["pos"], "yaw": o["yaw"], "stance": "crouch" if o["crouch"] else "stand", "swing": None, "jitterRadius": build.SHIFT}
        else:
            x = build.Builder.swing(b, (0, np.array(o["pos"]), o["way"], o["first"], o["last"]), np.array(o["target"]), used, 1, 1, DELAY[sum(y.get("point") == o["point"] for _, y in bots if "after" not in y)] if "after" not in o else b.plan["behaviour"]["tradeDelayMs"])
            x.pop("weight"); x.update({"chance": o["chance"]} if "chance" in o else {})
        ids[o.get("key") if "after" not in o else id(o)] = x["id"]; bots.append((x, o))
    for x, o in bots:
        if "after" in o:
            x["swing"]["afterDeathOf"] = ids[o["after"]]; x["id"] = f"{ids[o['after']]}-trade"
    corners, points = np.array(card["corners"]), card["points"]; line = dense(corners, 10); along = np.concatenate([[0], np.cumsum(near(line[1:], line[:-1]))]); reach = np.cumsum(near(corners[1:], corners[:-1]))
    zones = []
    for i, m in enumerate(points):
        calls = [x["id"] for x, o in bots if "after" not in o and o["kind"] == "swing" and o["m"] == round(m)]
        if calls or abs(reach - m).min() < 2:
            zones.append({"pos": place(line[min(np.searchsorted(along, m), len(line) - 1)]), "radius": 80, "activates": calls})
    return {"id": prefix + route["id"], "name": route["name"], "playerSpawns": [spawn(corners[0], card["yaw"])], "botSpots": [x for x, _ in bots], "route": zones, "overrides": {"botCount": card["play"]}}


def main():
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    a.add_argument("map"); a.add_argument("what", choices=["found", "map", "card", "keep", "drop", "approve", "build"]); a.add_argument("numbers", nargs="*", type=int); a.add_argument("--workers", type=int, default=6)
    a.add_argument("--test", action="store_true"); a.add_argument("--at", nargs=2, type=float, help="drop: where the bot is"); a.add_argument("--replace", action="store_true", help="approve: use the card although a person changed the arena in the editor. Only when they asked for it")
    a = a.parse_args(); plan = read(HERE / "plans" / f"{a.map}.json")
    if a.what == "found":
        return found(areas(build.Namer(plan), a.map))
    path = HERE / "clears" / f"{a.map}.json"; file = read(path)
    if a.what == "drop":
        r = next(r for r in file["routes"] if r["n"] == a.numbers[0]); bots = read(cards_dir(a.map) / f"clear-{r['n']}.json")["bots"]
        o = min(bots, key=lambda o: near(np.array(o["pos"]), np.array(a.at)))
        if near(np.array(o["pos"]), np.array(a.at)) > 60:
            sys.exit("No bot there")
        gone = [x for x in bots if x is o or ("after" in x and x["after"] == o.get("key"))]
        r["bots"], r["only"], r["noNewTrades"] = [x for x in bots if x not in gone], True, True
        r.setdefault("without", []).append([round(v) for v in o["pos"][:2]])
        print("Out:", ", ".join(f"{x['kind']} {x['callout']} {x['pos']}" for x in gone))
        return write(path, file)
    if a.what == "keep":
        for r in (r for r in file["routes"] if r["n"] in a.numbers):
            r["bots"], r["only"] = read(cards_dir(a.map) / f"clear-{r['n']}.json")["bots"], True
        return write(path, file)
    if a.what == "approve":
        return approve(a, file, path, file["routes"], "clear", "clear")
    if a.what == "build":
        return build_set(a, file, path, file["routes"], plan, "clear", arena)
    b = build.Builder(plan, tracks=False)
    routes = [r for r in file["routes"] if r.get("status") != "dropped" and (not a.numbers or r["n"] in a.numbers)]
    if a.what == "card":
        return make_cards(b, areas(b, a.map), routes, a.workers)
    draw_map(b, areas(b, a.map), routes, cards_dir(a.map), a.workers)


if __name__ == "__main__":
    sys.exit(main())
