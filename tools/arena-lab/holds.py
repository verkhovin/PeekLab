"""Hold arenas, one card at a time, like peeks.py for Re-peek. How to judge them is in .claude/skills/make-arenas.

    python holds.py de_mirage found            Where pros hold on this map, the most used places first
    python holds.py de_mirage map              Numbered pictures of all holds in holds/de_mirage.json

The pictures show the radar, which belongs to Valve, so they go to the data folder and are never committed.
"""
import argparse, sys
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import numpy as np
import polars as pl
from matplotlib.patches import Wedge
import build
from build import TEAMS, clusters, near, off
from peeks import HERE, OUTLINE, cards_dir, read
from plot import ground

AROUND = 110   # A hold is everything this near to its place
ENOUGH = 5     # An area is shown when so many enemies fought from there


def looks(yaw):
    """The direction that most look in, and how many of them do."""
    yaw = np.asarray(yaw)
    main = max(yaw, key=lambda y: (off(yaw, y) < 35).sum())
    return float(main), float((off(yaw, main) < 35).mean())


def found(b):
    for team, planted in ((3, False), (2, False), (2, True), (3, True)):
        h = b.holds.filter((pl.col("team") == team) & (pl.col("planted") == planted))
        yaw = h["yaw"].to_numpy()
        print(f"\n{'CT' if team == 3 else 'T'} {'after' if planted else 'before'} the plant")
        for members, middle, count in clusters(h.select("x", "y", "z").to_numpy(), h["who"].to_numpy(), 6, AROUND)[:26]:
            main, share = looks(yaw[members])
            print(f"{count:4} pros {b.name(middle, set()):<14} {middle.round().astype(int).tolist()}, {share:.0%} look {main:.0f}")


def around(frame, hold, who=""):
    """Rows of one side of the matches near the place of a hold, and with the same view."""
    team = pl.col("me_team" if who else "team") == TEAMS[hold["team"]]
    f = frame.filter(team & (pl.col("planted") == bool(hold.get("planted")))).drop_nulls([who + "x", who + "y", who + "z"])
    p = f.select(who + "x", who + "y", who + "z").to_numpy()
    return f.filter(pl.Series((near(p, hold["at"]) < AROUND) & (abs(p[:, 2] - hold["at"][2]) < 60)))


def enemies(b, hold):
    """Where the enemies stood in the fights from this place, by area: (name, how many, the middle)."""
    q = around(b.fights, hold, "me_").select("foe_x", "foe_y", "foe_z").drop_nulls().to_numpy()
    names = np.array([b.name(x, set()) for x in q])
    areas = [(n, int((names == n).sum()), np.median(q[names == n], 0)) for n in set(names)]
    return len(q), sorted((a for a in areas if a[1] >= ENOUGH), key=lambda a: -a[1])


def draw_map(b, holds, out):
    out.mkdir(parents=True, exist_ok=True)
    for part in dict.fromkeys(h["part"] for h in holds):
        fig, ax = plt.subplots(figsize=(17, 17)); ground(ax, b.g); every = []
        for h in holds:
            if h["part"] != part or h.get("status") == "dropped":
                continue
            at, colour = np.array(h["at"], float), "#5cc8ff" if h["team"] == "CT" else "#ffb03a"
            mine = around(b.holds, h); pros = mine["who"].n_unique(); fights, areas = enemies(b, h)
            agree = float((off(mine["yaw"].to_numpy(), h["yaw"]) < 45).mean()) if len(mine) else 0
            print(f"{h['n']:>3} {h['short']}: {pros} pros, {agree:.0%} look there, {fights} fights against " + ", ".join(f"{n} {c}" for n, c, _ in areas[:7]))
            ax.add_patch(Wedge(at[:2], 330, h["yaw"] - 40, h["yaw"] + 40, color=colour, alpha=.2, zorder=3))
            for _, count, middle in areas[:7]:
                ax.plot(*np.array([middle, at])[:, :2].T, color=colour, lw=1.5, alpha=.45, zorder=4)
                ax.plot(*middle[:2], "o", ms=7 + min(count, 60) / 5, color="#ff6b5e", mec="black", alpha=.85, zorder=5); every.append(middle)
            ax.text(*at[:2], str(h["n"]), ha="center", va="center", fontsize=19, weight="bold", color="black", zorder=9, bbox=dict(boxstyle="circle,pad=.3", fc=colour, ec="black", lw=2))
            ax.text(at[0], at[1] - 80, h["short"], ha="center", va="top", fontsize=15, weight="bold", color="white", zorder=8, path_effects=OUTLINE); every.append(at)
        if every:
            low, high = np.min(every, 0) - 260, np.max(every, 0) + 260
            ax.set_xlim(low[0], high[0]); ax.set_ylim(low[1], high[1]); ax.set_aspect("equal")
            fig.set_size_inches(17, 17 * (high[1] - low[1]) / (high[0] - low[0])); ax.set_position([0, 0, 1, 1])
            file = out / f"holds-{part}.png"; fig.savefig(file, dpi=80, facecolor="#222"); print(file)
        plt.close(fig)


def main():
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    a.add_argument("map"); a.add_argument("what", choices=["found", "map"])
    a = a.parse_args()
    b = build.Builder(read(HERE / "plans" / f"{a.map}.json"), tracks=False)
    if a.what == "found":
        found(b)
    else:
        draw_map(b, read(HERE / "holds" / f"{a.map}.json")["holds"], cards_dir(a.map))


if __name__ == "__main__":
    sys.exit(main())
