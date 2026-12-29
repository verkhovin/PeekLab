"""Pictures of the mined data and of finished arenas on the radar. For your own eyes: the radar is Valve's, so do not commit it.

    python plot.py de_mirage holds
    python plot.py de_mirage arenas path/to/arena-set.json
"""
import argparse, json, pathlib
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import numpy as np
import polars as pl
import geometry
from select_demos import data_dir


def ground(ax, g, box=None):
    r = g.radar
    picture = plt.imread(geometry.data_dir() / f"{g.name}.png")
    ax.imshow(picture, extent=[r["x"], r["x"] + r["size"], r["y"] - r["size"], r["y"]], alpha=.75)
    ax.set_facecolor("#222")
    if box:
        ax.set_xlim(box[0], box[2]); ax.set_ylim(box[1], box[3])
    ax.set_xticks([]); ax.set_yticks([])


def around(points, margin=250):
    p = np.array(points)[:, :2]
    (x0, y0), (x1, y1) = p.min(0) - margin, p.max(0) + margin
    side = max(x1 - x0, y1 - y0) / 2
    cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
    return cx - side, cy - side, cx + side, cy + side


def holds(g, root):
    h = pl.read_parquet(root / "mined" / "holds.parquet")
    fig, axes = plt.subplots(2, 2, figsize=(20, 20))
    for ax, (team, planted) in zip(axes.flat, [(3, False), (2, False), (2, True), (3, True)]):
        d = h.filter((pl.col("team") == team) & (pl.col("planted") == planted))
        ground(ax, g)
        a = np.radians(d["yaw"].to_numpy())
        ax.quiver(d["x"], d["y"], np.cos(a), np.sin(a), color="#5cf" if team == 3 else "#fb4", scale=60, width=.0012, alpha=.6)
        ax.set_title(f"{'CT' if team == 3 else 'T'} stands still, {'after' if planted else 'before'} the plant: {len(d)}")
    fig.tight_layout(); fig.savefig(root / "holds.png", dpi=80)
    print(root / "holds.png")


def arenas(g, root, path):
    s = json.loads(pathlib.Path(path).read_text(encoding="utf8"))
    n = len(s["arenas"]); cols = min(4, n); rows = -(-n // cols)
    fig, axes = plt.subplots(rows, cols, figsize=(7 * cols, 7 * rows), squeeze=False)
    for ax in axes.flat[n:]:
        ax.axis("off")
    for ax, a in zip(axes.flat, s["arenas"]):
        you = a["playerSpawns"][0]
        every = [you["pos"]] + [b["pos"] for b in a["botSpots"]] + [z["pos"] for z in a["route"]]
        ground(ax, g, around(every))
        arrow = lambda p, yaw, c, l: ax.arrow(p[0], p[1], l * np.cos(np.radians(yaw)), l * np.sin(np.radians(yaw)), color=c, width=4, head_width=22)
        if a["route"]:
            line = np.array([you["pos"]] + [z["pos"] for z in a["route"]])
            ax.plot(line[:, 0], line[:, 1], "-o", color="#4af", ms=4)
        arrow(you["pos"], you["yaw"], "#4f4", 90)
        if s["mode"] == "hold":
            ax.add_patch(plt.Circle(you["pos"][:2], a["overrides"].get("areaRadius", 150), color="#efb395", fill=False, lw=2))
        for b in a["botSpots"]:
            arrow(b["pos"], b["yaw"], "#f55", 60)
            ax.text(b["pos"][0], b["pos"][1], f"{b['id']} {b.get('chance', 1):g}", color="w", fontsize=8)
            if b["swing"]:
                for d in b["swing"]["directions"]:
                    y = np.radians(b["yaw"] + (90 if d == "left" else -90)); m = b["swing"]["maxDistance"]
                    ax.plot([b["pos"][0], b["pos"][0] + m * np.cos(y)], [b["pos"][1], b["pos"][1] + m * np.sin(y)], "--", color="#ff4", lw=2)
        ax.set_title(f"{a['id']}: {a['name']}")
    fig.tight_layout(); out = root / f"{s['id']}.png"; fig.savefig(out, dpi=60)
    print(out)


if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("map"); p.add_argument("what", choices=["holds", "arenas"]); p.add_argument("file", nargs="?")
    a = p.parse_args()
    g, root = geometry.load(a.map), data_dir() / a.map
    holds(g, root) if a.what == "holds" else arenas(g, root, a.file)
