"""Clear arenas, one route at a time, like holds.py for Hold. How to judge them is in .claude/skills/make-arenas.

    python clears.py de_mirage found           Which areas pros walk through one after another, the most used ways first
    python clears.py de_mirage map             Numbered pictures of all routes in clears/de_mirage.json
    python clears.py de_mirage map 2 7         Only these

A route in the file is a chain of areas ("way", with the names of the callouts in the plan). The line is a real walk of one pro.
The pictures show the radar, which belongs to Valve, so they go to the data folder and are never committed.
"""
import argparse, collections, concurrent.futures as cf, sys
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import numpy as np
import polars as pl
import build
from build import TEAMS, dense, near, off, resample, toward
from holds import steps
from peeks import HERE, OUTLINE, cards_dir, read
from plot import ground

SHORT = 4       # An area counts when somebody was in it for so many steps, a quarter of a second
MISS = 2        # So many other areas may lie between two areas of a way
BEFORE, INTO = 260, 160  # A route starts so far before the end of its first area, and goes so far into the last one
BESIDE = 130    # A fight belongs to a route when the player stood this near to its line
ENOUGH = 4      # An area is shown when so many enemies fought from there
SPEED = 200     # Units per second of somebody who clears a way without stopping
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


def main():
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    a.add_argument("map"); a.add_argument("what", choices=["found", "map"]); a.add_argument("numbers", nargs="*", type=int); a.add_argument("--workers", type=int, default=6)
    a = a.parse_args(); plan = read(HERE / "plans" / f"{a.map}.json")
    if a.what == "found":
        return found(areas(build.Namer(plan), a.map))
    b = build.Builder(plan, tracks=False)
    routes = [r for r in read(HERE / "clears" / f"{a.map}.json")["routes"] if r.get("status") != "dropped" and (not a.numbers or r["n"] in a.numbers)]
    draw_map(b, areas(b, a.map), routes, cards_dir(a.map), a.workers)


if __name__ == "__main__":
    sys.exit(main())
