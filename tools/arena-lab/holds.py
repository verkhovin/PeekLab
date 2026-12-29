"""Hold arenas, one card at a time, like peeks.py for Re-peek. How to judge them is in .claude/skills/make-arenas.

    python holds.py de_mirage found            Where pros hold on this map, the most used places first
    python holds.py de_mirage map              Numbered pictures of all holds in holds/de_mirage.json
    python holds.py de_mirage card 2 7         Draws cards: your area, every bot, and where in your view it appears
    python holds.py de_mirage trade 2 7        Adds bots to these cards that come when another one died, and draws them again
    python holds.py de_mirage approve 2 7      Keeps these cards in holds/de_mirage.json
    python holds.py de_mirage build --test     Writes the approved ones as a test set for the panel. Without --test: the built-in set

The pictures show the radar, which belongs to Valve, so they go to the data folder and are never committed.
"""
import argparse, concurrent.futures as cf, sys
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import numpy as np
import polars as pl
from matplotlib.patches import Wedge
import build, fairness
from build import TEAMS, clusters, near, off, toward, unit
from peeks import HERE, OUTLINE, approve, build_set, cards_dir, read, write
from select_demos import data_dir
from plot import ground

AROUND = 110   # A hold is everything this near to its place
ENOUGH = 5     # An area is shown when so many enemies fought from there
SIDE = 55      # Bots appear at most so many degrees beside the view, never from behind. "side" in a hold changes it
FAR = 1800     # ... and not farther away than this. "far" in a hold changes it
CLOSE = 220    # ... and not nearer
AREAS = (96, 72, 56, 44)  # How far you may walk. The largest one that leaves enough bots hidden
MOST, LEAST_PROS = 14, 3
DELAY = (700, 3200)  # Milliseconds that a bot waits after it was called
PLACES = 26    # So many places around a hold are tried, with this area:
TRY_AREA = 44
USED = 0.15    # ... and only places with at least this part of the pros within 70 units
SCREEN = 50    # Every bot appears within so many degrees of the first look, which is still on the screen
LATE = 200     # A bot that runs farther than this before it is in view comes too late
WALKS = 8      # Players who crossed a spot in any round, so that a corner there counts as a normal way
TRADED = .6    # So many of the bots have one that trades them
CHANCE = .5    # ... and how often that one is there
APART = 42     # Two bots stand at least this far from each other. One is 32 wide
THIN = 6       # With so few bots, all of them get traded
SAME = 3       # So many bots at one angle, within 6 degrees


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


# ---- cards ----

def steps(name):
    """Every step of every player, a few times per second. who is one player in one round."""
    columns = {"X": "x", "Y": "y", "Z": "z", "duck_amount": "duck", "tick": "tick", "steamid": "steamid", "team_num": "team", "total_rounds_played": "round", "is_bomb_planted": "planted"}
    parts = []
    for i, file in enumerate(sorted((data_dir() / name / "parsed").glob("*/ticks.parquet"))):
        t = pl.read_parquet(file, columns=list(columns)).rename(columns)
        parts.append(t.with_columns(who=pl.col("steamid").cast(pl.Utf8).rank("dense").cast(pl.Int64) + 100 * pl.col("round").cast(pl.Int64) + 10000 * i).drop("steamid", "round"))
    return pl.concat(parts).sort("who", "tick")


def belongs(b, hold, home, p):
    """Which places are part of this hold: in front of you, not too far, and not in an area that was taken out."""
    d = near(p, home)
    if len(p) == 1 and any(near(p[0], np.array(x[:2], float)) < 60 for x in hold.get("without", [])):
        return np.zeros(1, bool)
    ok = (d > CLOSE) & (d < hold.get("far", FAR)) & (off(np.degrees(np.arctan2(p[:, 1] - home[1], p[:, 0] - home[0])), hold["yaw"]) < hold.get("side", SIDE))
    if hold.get("not") and ok.any():
        i = np.flatnonzero(ok); ok[i] = [b.name(q, set()) not in hold["not"] for q in p[i]]
    return ok


def entries(b, t, hold, home):
    """Where the other team walked into the view of somebody at home, and which way."""
    t = t.filter((pl.col("team") == 5 - TEAMS[hold["team"]]) & (pl.col("planted") == bool(hold.get("planted"))))
    p, who, tick = t.select("x", "y", "z").to_numpy().astype(float), t["who"].to_numpy(), t["tick"].to_numpy()
    d = near(p, home); angle = off(np.degrees(np.arctan2(p[:, 1] - home[1], p[:, 0] - home[0])), hold["yaw"])
    maybe = (d > CLOSE) & (d < hold.get("far", FAR)) & (angle < hold.get("side", SIDE))
    maybe = np.convolve(maybe, np.ones(13), "same") > .5
    p, who, tick, duck = p[maybe], who[maybe], tick[maybe], t["duck"].to_numpy()[maybe] > .5
    seen = b.views(np.broadcast_to(home, p.shape), p, False, duck)
    same = lambda k: (who[k:] == who[:-k]) & (tick[k:] - tick[:-k] == 4 * k)
    i = np.arange(6, len(p) - 6)
    i = i[seen[i] & seen[i + 2] & ~seen[i - 1] & ~seen[i - 4] & same(6)[i - 6] & same(6)[i]]
    way = p[i + 3] - p[i - 4]; walks = np.hypot(way[:, 0], way[:, 1]) > 7 * build.STEP * build.MOVING
    i, way = i[walks], way[walks]
    keep = belongs(b, hold, home, p[i]); i, way = i[keep], way[keep]
    yaw, out = np.degrees(np.arctan2(way[:, 1], way[:, 0])), []
    for members, middle, count in clusters(p[i], who[i], LEAST_PROS, 60):
        # Two ways through the same place are two different swings.
        rest = members
        for _ in range(2):
            if not len(rest):
                break
            main = max(yaw[rest], key=lambda y: (off(yaw[rest], y) < 40).sum())
            like = rest[off(yaw[rest], main) < 40]; rest = rest[off(yaw[rest], main) >= 70]
            if (pros := len(set(who[i][like]))) >= LEAST_PROS:
                out.append({"at": np.median(p[i][like], 0), "way": build.mean_yaw(yaw[like]), "count": pros, "places": p[i][like]})
    return sorted(out, key=lambda e: -e["count"]), len(i)


def corners(b, hold, home):
    """More ways into view, for holds with little data: edges between hidden and visible floor, where the other team walked at some time.
    Nobody has to have met a holder there. That is why these count less than entries()."""
    cells = WALKED[5 - TEAMS[hold["team"]]]
    p = cells.select("x", "y", "z").to_numpy().astype(float); p = p[(near(p, home) > CLOSE) & (near(p, home) < hold.get("far", FAR) + 100)]
    seen = b.views(np.broadcast_to(home, p.shape), p); inside = belongs(b, hold, home, p)
    dark, out = p[~seen], []
    for at in p[seen & inside]:
        d = near(dark, at); there = dark[(d > 24) & (d < 110) & (abs(dark[:, 2] - at[2]) < 40)]
        if not len(there):
            continue
        # From up to three sides, each at least 60 degrees apart.
        ways = []
        for q in there[near(there, at).argsort()]:
            way = toward(q, at)
            if len(ways) < 3 and all(off(way, w) > 60 for w in ways):
                ways.append(way); out.append({"at": at, "way": way, "count": 1, "places": at[None], "corner": True})
    # Enough different ones, and no copies, because each needs slow tests.
    place = lambda e: (toward(home, e["at"]), near(e["at"], home), e["way"])
    few = []
    for e in sorted(out, key=lambda e: near(e["at"], home) % 97):
        a = place(e)
        if all(off(a[0], x[0]) / 6 + abs(a[1] - x[1]) / 120 + off(a[2], x[2]) / 90 > 1 for _, x in few):
            few.append((e, a))
    return [e for e, _ in few]


def swings(b, e, home, crouch=False):
    """All straight strafes into view along the way of an entry, the best first: (score, start, way, first and last step in view).
    Tested roughly and all at once. The few that are used get the exact tests in exact()."""
    g, turns = b.g, np.array([0, -15, 15, -30, 30, -45, 45.])
    centres = np.vstack([e["at"], e["places"][near(e["places"], e["at"]).argsort()[:6]]])
    back = np.arange(28, 260, 12.)
    c, w, k = (x.ravel() for x in np.meshgrid(np.arange(len(centres)), turns, back, indexing="ij")); c = c.astype(int)
    ways = np.column_stack([np.cos(np.radians(e["way"] + w)), np.sin(np.radians(e["way"] + w)), 0 * w])
    start = centres[c] - ways * k[:, None]
    z = g.floor(start + [0, 0, 8]); ok = ~np.isnan(z) & (abs(z - centres[c][:, 2]) < 30)
    start[ok, 2] = z[ok]; ok[ok] = g.can_stand(start[ok] + [0, 0, 1], crouch)
    ok[ok] = ~b.views(start[ok], np.broadcast_to(home, (ok.sum(), 3)), crouch)
    start, ways, c, w = start[ok], ways[ok], c[ok], w[ok]
    if not len(start):
        return []
    go = np.arange(8, 420, 12.)
    line = start[:, None] + ways[:, None] * go[None, :, None]
    flat = line.reshape(-1, 3).copy(); z = g.floor(flat + [0, 0, 20]); lost = np.isnan(z); flat[~lost, 2] = z[~lost]
    seen = (g.surely_sees(np.broadcast_to(home, flat.shape), flat, False, crouch) & ~lost).reshape(len(start), -1)
    real = seen[:, :-3] & seen[:, 1:-2] & seen[:, 2:-1] & seen[:, 3:]
    out = []
    for i in np.flatnonzero(real.any(1)):
        first = go[real[i].argmax()]
        out.append((abs(w[i]) + abs(first - 70) / 4 + near(centres[c[i]], e["at"]) / 4, start[i], e["way"] + w[i]))
    return sorted(out, key=lambda o: o[0])


def exact(b, start, way, home, area, crouch=False):
    """The tests of build.swing_bot for one strafe: hidden from the whole area, free to walk, and long enough in view."""
    if not b.hidden_around(start, area, way):
        return None
    d, go = unit(way), np.arange(8, 420, 8.)
    line = start + d * go[:, None]; z = b.g.floor(line + [0, 0, 20]); line[:, 2] = np.where(np.isnan(z), start[2], z)
    walk = b.strafe(start, line)
    seen = b.comes_into_view(home, line, crouch) & walk
    run = [j for j in range(len(seen) - 5) if seen[j:j + 5].all()]
    if not run:
        return None
    j = run[0]
    while j + 1 < len(seen) and seen[j + 1] and go[j + 1] - go[run[0]] <= build.AFTER_SEEN:
        j += 1
    return (float(go[run[0]]), float(go[j]), line[run[0]]) if b.g.can_walk(start, line[j])[0] else None


def drops(b, start, way, last):
    """A swing that falls off a ledge or the side of a stair looks clumsy."""
    z = b.g.floor(start + unit(way) * np.arange(0, last + 1, 4.)[:, None] + [0, 0, 20])
    return bool((np.diff(z) < -14).any())


def on_top(b, home):
    """Standing on an object or at an edge, where you fall down when you move."""
    turn = np.radians(np.arange(0, 360, 30)); ring = np.concatenate([home + np.column_stack([np.cos(turn), np.sin(turn), 0 * turn]) * r for r in (24, 44)])
    return float((b.g.floor(ring + [0, 0, 20]) < home[2] - 20).mean()) > .2


def find_bots(b, hold, home, ways, radius):
    """The bots that nobody in the area sees before they swing. As different as possible, in angle and distance."""
    area, found, out = fairness.area(b.g, home, radius), [], []
    def bot(start, way, s, pros, **more):
        first, last, shows = s
        return dict(pos=start.round(1).tolist(), way=float((way + 180) % 360 - 180), first=first, last=last, shows=shows.round(1).tolist(), pros=pros, dist=round(float(near(shows, home))),
                    angle=round(float((toward(home, shows) - hold["yaw"] + 180) % 360 - 180), 1), callout=b.name(shows, set()), **more)
    # The ones that a person approved or asked for come first, and stay as they are.
    for o in hold.get("bots", []):
        s = exact(b, np.array(o["pos"], float), o["way"], home, area)
        if s:
            out.append(bot(np.array(o["pos"], float), o["way"], s, o.get("pros", 0), fixed=True, **{k: o[k] for k in ("key", "after", "chance") if k in o}))
    if hold.get("only"):
        return sorted(out, key=lambda o: o["angle"], reverse=True)
    for e in ways:
        # Starts that are close to each other pass or fail together, so the tries are spread out.
        tried = []
        for _, start, way in e["swings"]:
            if len(tried) >= 10:
                break
            if any(near(start, s) < 20 and off(way, w) < 20 for s, w in tried):
                continue
            tried.append((start, way))
            s = exact(b, start, way, home, area)
            if s is None or s[0] > LATE or drops(b, start, way, s[1]) or not belongs(b, hold, home, s[2][None])[0]:
                continue
            found.append(bot(start, way, s, e["count"]))
            break
    most = max((o["pros"] for o in found), default=1)
    alike = lambda o, x: 0 if near(np.array(o["pos"]), np.array(x["pos"])) < 48 else min(1, abs(o["angle"] - x["angle"]) / 12 + abs(o["dist"] - x["dist"]) / 350 + .25 * (off(o["way"], x["way"]) > 90))
    while found and len(out) < MOST:
        worth = [(min([alike(o, x) for x in out] or [1]), o) for o in found]
        worth = [(new + .6 * (o["pros"] / most) ** .5, k) for k, (new, o) in enumerate(worth) if new > .12 and sum(abs(o["angle"] - x["angle"]) < 6 for x in out) < SAME]
        if not worth:
            break
        out.append(found.pop(max(worth)[1]))
    return sorted(out, key=lambda o: o["angle"], reverse=True)


def places(b, hold):
    """Where to stand: places around the hold that pros used, at least 24 units apart, the most used first."""
    mine = around(b.holds, hold); mine = mine.filter(pl.Series(off(mine["yaw"].to_numpy(), hold["yaw"]) < 50))
    used = mine.select("x", "y", "z").to_numpy()
    if "exact" in hold:
        home = b.stand(np.array(hold["exact"], float))
        return [] if home is None else [(home, float((near(used, home) < 40).mean()))]
    out, busy = [], used[np.argsort(-(near(used[:, None], used[None]) < 32).sum(1))]
    # Where pros stood first, and then the free floor around it: a step to the side can change everything that is hidden.
    around_it = [busy[0] + [x, y, 0] for x in range(-108, 109, 36) for y in range(-108, 109, 36)]
    if wide := hold.get("search"):
        around_it = [busy[0] + [x, y, 0] for x in range(-wide, wide + 1, 48) for y in range(-wide, wide + 1, 48)]
    for at in [np.array(hold["at"], float), *busy, *sorted(around_it, key=lambda q: -(near(used, q) < 70).sum())]:
        if any(near(at, p) < 24 for p, _ in out):
            continue
        home = b.stand(at)
        if home is None or (not wide and (near(used, home) < 70).mean() < USED) or on_top(b, home) or any(near(home, p) < 24 for p, _ in out):
            continue
        out.append((home, float((near(used, home) < 40).mean())))
        if len(out) >= (60 if wide else PLACES):
            break
    return out


def trades(job):
    """Bots that trade: each comes only when a certain other one died, in half of the reps, on top of the usual number of bots.
    Some start next to the one they trade. Others come from somewhere else, because in a match the next one often does."""
    hold, card = job
    b, home = build.BUILDER, np.array(card["start"], float)
    area, lead = fairness.area(b.g, home, card["radius"]), [dict(o) for o in card["bots"] if "after" not in o]
    old = [o for o in card["bots"] if "after" in o and "trade" not in o]
    for i, o in enumerate(lead):
        o.setdefault("key", f"bot-{i + 1}")

    def test(start, way, pros):
        s = None if start is None else exact(b, start, way, home, area)
        if s is None or s[0] > LATE or drops(b, start, way, s[1]) or not belongs(b, hold, home, s[2][None])[0]:
            return None
        angle = float((toward(home, s[2]) - card["yaw"] + 180) % 360 - 180)
        return None if abs(angle) > SCREEN else dict(pos=start.round(1).tolist(), way=float((way + 180) % 360 - 180), first=s[0], last=s[1], shows=s[2].round(1).tolist(), pros=pros,
                                                     dist=round(float(near(s[2], home))), angle=round(angle, 1), callout=b.name(s[2], set()))
    beside = {}
    for o in lead:
        d, at = unit(o["way"]), np.array(o["pos"], float); across = np.array([-d[1], d[0], 0]); mine = beside[o["key"]] = []
        for k, s in sorted(((k, s) for k in range(-24, 145, 24) for s in range(-120, 121, 24) if APART <= np.hypot(k, s) <= 170), key=lambda x: np.hypot(*x)):
            if len(mine) >= 4:
                break
            start = b.stand(at - d * k + across * s)
            if any(near(start, np.array(m["pos"])) < 30 for m in mine) if start is not None else True:
                continue
            for turn in (0, -20, 20):
                t = test(start, o["way"] + turn, o["pros"])
                if t and abs(t["angle"] - o["angle"]) < 15 and abs(t["dist"] - o["dist"]) < 300:
                    mine.append(t); break
    pool = [t for ts in beside.values() for t in ts]
    ways = entries(b, STEPS, hold, home)[0] + corners(b, hold, home)
    for e in ways:
        for _, start, way in swings(b, e, home)[:6]:
            if t := test(start, way, e["count"]):
                pool.append(t); break
    for o in lead:
        beside[o["key"]] += [t for t in pool if near(np.array(t["pos"]), np.array(o["pos"])) < 260 and abs(t["angle"] - o["angle"]) < 15 and abs(t["dist"] - o["dist"]) < 300 and t not in beside[o["key"]]]

    taken, out = [np.array(o["pos"]) for o in lead + old], []
    free = lambda t: all(near(np.array(t["pos"]), p) >= APART for p in taken)
    traded = {o["after"] for o in old}
    # On a thin hold everybody gets traded, and some from two sides.
    thin = len(lead) <= THIN
    want = [(o, False) for o in sorted(lead, key=lambda o: (not any(free(t) for t in beside[o["key"]]), -o["pros"])) if o["key"] not in traded]
    want = want + [(o, True) for o, _ in want[::2]] if thin else want
    most, n = len(want) if thin else round(TRADED * len(lead)), len(old)
    for o, second in want:
        if n >= most:
            break
        # Another corner: clearly somewhere else in the view. The ones that pros used first, and those that arrive soon.
        other = sorted((t for t in pool if free(t) and (abs(t["angle"] - o["angle"]) > 14 or abs(t["dist"] - o["dist"]) > 350)), key=lambda t: -min(t["pros"], 100) ** .5 + t["first"] / 25)
        near_by = [t for t in beside[o["key"]] if free(t)]
        for kind, ts in ((("other", other), ("beside", near_by)) if second or sum(x["trade"] == "other" for x in out) < sum(x["trade"] == "beside" for x in out) else (("beside", near_by), ("other", other))):
            if ts:
                out.append({**ts[0], "after": o["key"], "chance": CHANCE, "trade": kind}); taken.append(np.array(ts[0]["pos"])); n += 1
                break
    return hold["n"], {**card, "bots": [clear_of_walls(b, o) for o in lead + old + out]}


def clear_of_walls(b, o):
    """Rounding can push a bot into a wall that it only touched. Moves it back out, by less than a unit where possible."""
    p = np.array(o["pos"], float)
    for r in (0, .2, .5, 1, 2):
        for turn in range(0, 360 if r else 1, 45):
            q = (p + unit(turn) * r if r else p).round(1)
            if b.g.can_stand([q + [0, 0, 1]])[0]:
                return {**o, "pos": q.tolist()}
    raise ValueError(f"No room at {o['pos']}")


def try_place(job):
    """How good a hold is from one place: many bots, at different angles and distances, where pros really stood."""
    hold, home, used = job
    b = build.BUILDER
    ways, times = entries(b, STEPS, hold, home)
    ways += corners(b, hold, home)
    for e in ways:
        e["swings"] = swings(b, e, home)
    ways = [e for e in ways if e["swings"]]
    best = None
    for radius in ([hold["radius"]] if "radius" in hold else (TRY_AREA,)):
        bots = find_bots(b, hold, home, ways, radius)
        # When everything appears at one angle, the edge of your own cover hides it, and no corner that they come around.
        angles = {round(o["angle"] / 8) for o in bots}
        usual = sum(o["pros"] ** .5 for o in bots) / max(sum(e["count"] ** .5 for e in ways if "corner" not in e), 1)
        best = min(len(bots), 12) + 1.5 * min(len(angles), 7) + 4 * usual + 4 * used, bots, radius
    if "radius" not in hold:
        for radius in [r for r in AREAS if r > TRY_AREA]:
            larger = find_bots(b, hold, home, ways, radius)
            if len(larger) >= max(8, len(best[1]) - 1):
                best = best[0], larger, radius
                break
    return best[0], home.round(1).tolist(), best[1], best[2], f"{times} times somebody walked into view, {len(ways)} different ways", used


def make_card(b, hold, tries):
    score, start, bots, radius, about, used = max(tries, key=lambda t: t[0])
    if not bots:
        return None
    # The first look goes to where most come from: at a real direction, and not between two.
    if "look" not in hold:
        by_angle = sorted(bots, key=lambda o: o["angle"]); half = np.cumsum([o["pros"] ** .5 for o in by_angle])
        middle = by_angle[int(np.searchsorted(half, half[-1] / 2))]["angle"]
        turn = max((o["angle"] for o in bots), key=lambda a: (sum(abs(o["angle"] - a) <= SCREEN for o in bots), -abs(a - middle)))
    else:
        turn = hold["look"] - hold["yaw"]
    bots = [{**o, "angle": round(o["angle"] - turn, 1)} for o in bots if abs(o["angle"] - turn) <= SCREEN]
    card = dict(start=start, yaw=round((hold["yaw"] + turn + 180) % 360 - 180, 1), radius=radius, bots=bots)
    write(cards_dir(b.map) / f"hold-{hold['n']}.json", card)
    draw_card(b.g, hold, card, cards_dir(b.map) / f"hold-{hold['n']}.png")
    show_card(b.map, hold, card, about + f". {used:.0%} of the pros stood within 40 units")
    print("   other places: " + ", ".join(f"{[round(v) for v in s[:2]]} {len(o)} bots {q:.0f}" for q, s, o, *_ in sorted(tries, key=lambda t: -t[0])[1:5]))
    return card


def draw_card(g, hold, card, file):
    p = np.array(card["start"]); every = np.array([p] + [o[k] for o in card["bots"] for k in ("pos", "shows")])[:, :2]
    low, high = every.min(0) - 200, every.max(0) + 200; middle, half = (low + high) / 2, max(high - low) / 2
    fig, axes = plt.subplots(1, 2, figsize=(21, 12), gridspec_kw=dict(width_ratios=[1.35, 1])); ax = axes[0]
    ground(ax, g, (*(middle - half), *(middle + half))); ax.set_aspect("equal")
    ax.add_patch(Wedge(p[:2], half * 2.9, card["yaw"] - 53, card["yaw"] + 53, color="white", alpha=.08))
    ax.add_patch(plt.Circle(p[:2], card["radius"], color="#4dff7a", alpha=.25, zorder=4))
    ax.plot(*p[:2], "o", ms=14, color="#4dff7a", mec="black", mew=2, zorder=9)
    badge = lambda ax, x, y, i, colour: ax.text(x, y, str(i), ha="center", va="center", fontsize=12, weight="bold", color="black", zorder=10, bbox=dict(boxstyle="circle,pad=.25", fc=colour, ec="black", lw=1.5))
    leaders = [o.get("key") for o in card["bots"] if "after" not in o]
    number = lambda i, o: f"T{leaders.index(o['after']) + 1}" if "after" in o else str(i)
    for i, o in enumerate(card["bots"], 1):
        start, end = np.array(o["pos"]), np.array(o["pos"]) + unit(o["way"]) * o["last"]
        ax.plot(*np.array([p, o["shows"]])[:, :2].T, color="white", lw=1, alpha=.25, zorder=3)
        ax.annotate("", end[:2], start[:2], arrowprops=dict(arrowstyle="-|>", color="#ffd23e", lw=3, mutation_scale=20, shrinkA=0, shrinkB=0), zorder=8)
        badge(ax, *start[:2], number(i, o), "#6cc3ff" if "after" in o else "#ff6b5e")
    ax.set_title(f"{hold['n']}. {hold['short']}: {len(leaders)} bots, {len(card['bots']) - len(leaders)} trade", fontsize=24, color="white", weight="bold", loc="left")
    ax = axes[1]; ax.set_facecolor("#262a2c"); side = max(60, max(abs(o["angle"]) for o in card["bots"]) + 8)
    for i, o in enumerate(card["bots"], 1):
        badge(ax, -o["angle"], o["dist"], number(i, o), "#6cc3ff" if "after" in o else "#ff6b5e")
        ax.text(-o["angle"], o["dist"] - 38, o["callout"], ha="center", va="top", fontsize=12, color="white")
    ax.axvline(0, color="white", ls=":", alpha=.5); ax.set_xlim(-side, side); ax.set_ylim(0, max(o["dist"] for o in card["bots"]) + 150)
    ax.set_xlabel("left   <-   degrees from the start view   ->   right", fontsize=15, color="white"); ax.set_ylabel("distance", fontsize=15, color="white"); ax.tick_params(colors="white", labelsize=12); ax.grid(alpha=.15)
    ax.set_title("Where they appear in your view", fontsize=24, color="white", weight="bold", loc="left")
    fig.tight_layout(); fig.savefig(file, dpi=72, facecolor="#1b1b1b"); plt.close(fig)


def show_card(name, hold, card, about):
    print(f"\n{hold['n']}. {hold['short']}: start {card['start']}, yaw {card['yaw']}, area {card['radius']}. {about}")
    for i, o in enumerate(card["bots"], 1):
        print(f"  {i:>2} {o['callout']:<13} {o['dist']:>5} away, {-o['angle']:+4.0f} degrees, pros {o['pros']:>2}, in view after {o['first']:.0f}, swings {o['last']:.0f}, from {o['pos']}, height {o['shows'][2] - card['start'][2]:+.0f}")
    if (lost := len(hold.get("bots", [])) - sum("fixed" in o for o in card["bots"])):
        print(f"   LOOK: {lost} bots of the list in the hold do not work from here")
    angles = [o["angle"] for o in card["bots"]]
    for bad, text in ((len(angles) < 10, f"only {len(angles)} bots, 10 or more is the aim"), (max(angles) - min(angles) < 25, "all bots come from nearly the same direction"),
                      (card["radius"] < 72, f"a small area of {card['radius']}")):
        if bad:
            print("   LOOK:", text)
    print("  ", cards_dir(name) / f"hold-{hold['n']}.png")


def arena(b, hold, prefix):
    card, used, bots, ids = hold["card"], set(), [], {}
    for o in card["bots"]:
        # The same swing as in the other arenas. All play equally often, so that nobody learns which ones to expect.
        x = build.Builder.swing(b, (0, np.array(o["pos"]), o["way"], o["first"], o["last"]), np.array(card["start"]), used, 1, 1, DELAY if "after" not in o else b.plan["behaviour"]["tradeDelayMs"])
        x.pop("weight"); x.update({"chance": o["chance"]} if "chance" in o else {})
        ids[o.get("key")] = x["id"]; bots.append((x, o))
    for x, o in bots:
        if "after" in o:
            x["swing"]["afterDeathOf"] = ids[o["after"]]
            x["id"] = next(i for i in (f"{ids[o['after']]}-trade{k}" for k in ("", "-2", "-3")) if i not in {y["id"] for y, _ in bots})
    return {"id": prefix + hold["id"], "name": hold["name"], "playerSpawns": [{"pos": card["start"], "yaw": card["yaw"], "pitch": 0.0}],
            "botSpots": [x for x, _ in bots], "route": [], "overrides": {"areaRadius": card["radius"], **({"botCount": 3} if sum("after" not in o for o in card["bots"]) <= THIN else {})}}


STEPS = WALKED = None


def begin(plan):
    global STEPS, WALKED
    build.begin(plan, False)
    STEPS = steps(plan["map"])
    cell = [(pl.col(k) / size).floor().alias("c" + k) for k, size in (("x", 32), ("y", 32), ("z", 48))]
    WALKED = {team: STEPS.filter(pl.col("team") == team).group_by(cell).agg(pl.col("x", "y", "z").median(), pl.col("who").n_unique()).filter(pl.col("who") >= WALKS).sort("cx", "cy", "cz") for team in (2, 3)}


def main():
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    a.add_argument("map"); a.add_argument("what", choices=["found", "map", "card", "trade", "approve", "build"]); a.add_argument("numbers", nargs="*", type=int); a.add_argument("--workers", type=int, default=6)
    a.add_argument("--test", action="store_true"); a.add_argument("--replace", action="store_true", help="approve: use the card although a person changed the arena in the editor. Only when they asked for it")
    a = a.parse_args()
    plan = read(HERE / "plans" / f"{a.map}.json")
    if a.what == "found":
        return found(build.Builder(plan, tracks=False))
    path = HERE / "holds" / f"{a.map}.json"; file = read(path); holds = file["holds"]
    if a.what == "map":
        return draw_map(build.Builder(plan, tracks=False), holds, cards_dir(a.map))
    want = [h for h in holds if h["n"] in a.numbers]
    if missing := set(a.numbers) - {h["n"] for h in want}:
        sys.exit(f"No hold {sorted(missing)}")
    if a.what == "trade":
        jobs = [(h, read(cards_dir(a.map) / f"hold-{h['n']}.json")) for h in holds if h["n"] in a.numbers]
        g = build.Builder(plan, tracks=False).g
        with cf.ProcessPoolExecutor(min(a.workers, len(jobs)), initializer=begin, initargs=(plan,)) as pool:
            for (h, _), (n, card) in zip(jobs, pool.map(trades, jobs)):
                write(cards_dir(a.map) / f"hold-{n}.json", card); draw_card(g, h, card, cards_dir(a.map) / f"hold-{n}.png")
                extra = [o for o in card["bots"] if "after" in o]; names = {o["key"]: o["callout"] for o in card["bots"] if "after" not in o}
                print(f"{n:>2} {h['short']:<22} {len(names):>2} bots, {len(extra)} trade: " + ", ".join(f"{names[o['after']]} > {o['callout']}{'' if o.get('trade') == 'beside' else ' (elsewhere)' if 'trade' in o else ' (before)'}" for o in extra))
        return
    if a.what == "approve":
        return approve(a, file, path, holds, "hold", "hold")
    if a.what == "build":
        return build_set(a, file, path, holds, plan, "hold", arena)
    b = build.Builder(plan, tracks=False)
    jobs = [(h, home, used) for h in want for home, used in places(b, h)]
    with cf.ProcessPoolExecutor(min(a.workers, len(jobs)), initializer=begin, initargs=(plan,)) as pool:
        done = list(pool.map(try_place, jobs))
    failed = 0
    for h in want:
        tries = [d for job, d in zip(jobs, done) if job[0]["n"] == h["n"]]
        if not tries or make_card(b, h, tries) is None:
            failed += 1; print(f"\n{h['n']}. {h['short']}: NO CARD, no swing works from {len(tries)} places")
    return bool(failed)


if __name__ == "__main__":
    sys.exit(main())
