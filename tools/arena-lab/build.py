"""Make arena sets for PeekLab from mined pro matches and a plan.

    python build.py plans/de_mirage.json --out ../../content/arenas [--only arena-id]

The plan says which situations are worth an arena: who you are, where you are and where they are. The places of the bots,
their view, their swings and how often each one plays all come from the matches. Every place is checked with the map model.
See docs/making-arenas.md.
"""
import argparse, concurrent.futures as cf, hashlib, json, os, pathlib, sys, time
os.environ.setdefault("POLARS_MAX_THREADS", "2")  # Several arenas are made at the same time
import numpy as np
import polars as pl
import check
import fairness
import geometry
from mine import MOVING, STEP, STILL
from select_demos import data_dir

TEAMS = {"T": 2, "CT": 3}
SPREAD = 60            # Points closer than this are the same position
CLOSE = 170            # Nearer than this is a fight without aiming
LEAST = 5              # So many different pros in different rounds make a position
LEVEL = 40             # ... when their height is also this close
EVERYWHERE = [-1e5, -1e5, 1e5, 1e5]
EMPTY = 0.2            # In Clear, a longer part of the route without a bot is filled with rarer positions
LEAD_IN = 220          # In Clear, the first bot can be met after about so many units
SECTIONS = 6           # In Clear, the bots are shared out over so many equal parts of the route
RARE_SWING = 3         # In Clear, a swing of so few pros is good enough for a part of the route without a better one
CALL = 150             # In Clear, a swing can be called about every so many units
PAIR = 250             # In Clear, two single swings called within so many units become a pair that comes together
IN_VIEW = 110          # In Clear, a bot must stay in view for this much of the route
SHIFT = 6              # Each rep moves a standing bot up to this much, at random
PEEK = 150             # In Re-peek, every bot must come into view within this many units along one swing
AREAS = (96, 72, 48)   # In Hold, how far you may walk. The first one with enough bots that stay hidden from all of it
ENOUGH = 5             # So many bots are enough to make a hold different each time
BODY = (18, 24)        # Half the width of a body, and with a little more for the random shift of its place
AFTER_SEEN = 90        # Nine of ten pros stop within this distance after they come into view


def near(a, b):
    return np.hypot(*(np.asarray(a)[..., :2] - np.asarray(b)[..., :2]).T)


def mean_yaw(yaw):
    r = np.radians(np.asarray(yaw))
    return float(np.degrees(np.arctan2(np.sin(r).mean(), np.cos(r).mean())))


def toward(a, b):
    return float(np.degrees(np.arctan2(b[1] - a[1], b[0] - a[0])))


def off(a, b):
    return abs((a - b + 180) % 360 - 180)


def unit(yaw):
    return np.array([np.cos(np.radians(yaw)), np.sin(np.radians(yaw)), 0.0])


def expr_in(places, x="x", y="y", place="place"):
    """Places are names of the game, such as "TRamp", or boxes [x0, y0, x1, y1]. An optional 5th and 6th number are the lowest and highest z."""
    names = [p for p in places if isinstance(p, str)]
    e = pl.col(place).is_in(names)
    for b in places:
        if not isinstance(b, str):
            box = pl.col(x).is_between(min(b[0], b[2]), max(b[0], b[2])) & pl.col(y).is_between(min(b[1], b[3]), max(b[1], b[3]))
            if len(b) > 4:
                box = box & pl.col(x[:-1] + "z").is_between(b[4], b[5])
            e = e | box
    return e


def clusters(points, who, least=LEAST, spread=SPREAD):
    """Groups of points, the most used first. Only different players in different rounds count, so nobody counts twice."""
    points, who = np.asarray(points, float).reshape(-1, 3), np.asarray(who)
    left, out = np.ones(len(points), bool), []
    while left.any():
        idx = np.flatnonzero(left)
        p = points[idx]
        close = (np.hypot(p[:, None, 0] - p[None, :, 0], p[:, None, 1] - p[None, :, 1]) < spread) & (np.abs(p[:, None, 2] - p[None, :, 2]) < LEVEL)
        count = np.array([len(set(who[idx][c])) for c in close])
        best = count.argmax()
        if count[best] < least:
            break
        members = idx[close[best]]
        middle = np.median(points[members], 0)
        out.append((members, middle, int(count[best])))
        left[members] = False
    return out


class Namer:
    """Knows only the callouts, so it is ready at once."""
    def __init__(self, plan):
        self.plan, self.map = plan, plan["map"]

    def name(self, p, used):
        """The callout that players know, from the plan, or the name of the game."""
        best = min(self.plan["callouts"].items(), key=lambda c: min(np.hypot(p[0] - q[0], p[1] - q[1]) + (abs(p[2] - q[2]) * 3 if len(q) > 2 else 0) for q in c[1]))[0]
        n, i = best, 2
        while n in used:
            n, i = f"{best}-{i}", i + 1
        used.add(n)
        return n


class Builder(Namer):
    def __init__(self, plan, tracks=True):
        """tracks: also every step of every player, for Hold and Clear. That takes much longer to load."""
        super().__init__(plan)
        root = data_dir() / self.map
        self.g = geometry.load(self.map)
        self.holds = pl.read_parquet(root / "mined" / "holds.parquet").with_columns(who=pl.col("demo") + pl.col("round").cast(pl.Utf8) + pl.col("steamid"))
        f = pl.read_parquet(root / "mined" / "fights.parquet").filter(~pl.col("whole") & ~pl.col("blind"))
        sides = []
        for me, foe in (("a", "b"), ("b", "a")):
            s = f.rename({c: ("me_" if c.startswith(me + "_") else "foe_") + c[2:] for c in f.columns if c[:2] in ("a_", "b_") and c != "a_team"})
            s = s.with_columns(me_team=pl.col("a_team") if me == "a" else 5 - pl.col("a_team"), won=pl.lit(me == "a"),
                               who=pl.col("demo") + pl.col("round").cast(pl.Utf8) + pl.col(foe))
            sides.append(s)
        self.fights = pl.concat(sides, how="diagonal_relaxed")
        self.report, self.cache, self.moved = [], (None, None), 14
        if not tracks:
            return
        cols = ["X", "Y", "Z", "yaw", "duck_amount", "tick", "steamid", "team_num", "last_place_name", "total_rounds_played", "is_bomb_planted"]
        parts = [pl.read_parquet(d, columns=cols).with_columns(demo=pl.lit(d.parent.name)) for d in sorted((root / "parsed").glob("*/ticks.parquet"))]
        t = pl.concat(parts).rename({"X": "x", "Y": "y", "Z": "z", "last_place_name": "place", "total_rounds_played": "round", "is_bomb_planted": "planted"})
        t = t.with_columns(who=pl.col("demo") + pl.col("round").cast(pl.Utf8) + pl.col("steamid"), place=pl.col("place").fill_null("")).sort("who", "tick")
        self.tracks = t
        self.rounds = t.select(pl.struct("demo", "round").n_unique()).item()

    # ---- places ----

    def stand(self, p, crouch=False):
        """The same place on the floor, moved a little when it touches a wall. None when nobody fits."""
        p = np.asarray(p, float)
        # Mostly the place itself is fine, and one test is much faster than all.
        z = self.g.floor(p[None] + [0, 0, 8])[0]
        if abs(z - p[2]) < 30 and self.g.can_stand([[p[0], p[1], z + 1]], crouch)[0]:
            return np.array([p[0], p[1], z])
        tries = [p] + [p + unit(a) * r for r in (4, 8, 14, 20) for a in range(0, 360, 45)]
        tries = np.array(tries)
        z = self.g.floor(tries + [0, 0, 8])
        ok = ~np.isnan(z) & (np.abs(z - p[2]) < 30)
        tries[ok, 2] = z[ok]
        ok[ok] = self.g.can_stand(tries[ok] + [0, 0, 1], crouch)
        return tries[np.flatnonzero(ok)[0]] if ok.any() else None

    def views(self, a, b, crouch_a=False, crouch_b=False):
        """Whether either of the two sees the other."""
        return self.g.sees(a, b, crouch_a, crouch_b) | self.g.sees(b, a, crouch_b, crouch_a)

    @staticmethod
    def flat(start, line):
        """No high step in a swing. A strafing bot gets stuck at some that the model lets through."""
        return np.abs(np.diff(np.concatenate([[start[2]], line[:, 2]]))) <= 10

    def strafe(self, start, line):
        """How far a bot gets along the points of a line, all tested at once. can_walk() is exact, and has the last word."""
        free = self.g._free(line, geometry.STEP, geometry.HEIGHT - 1)
        return np.logical_and.accumulate(free & self.flat(start, line))

    def hidden_around(self, p, others, way, radius=24):
        """Hidden also when one of the two moves a little."""
        ring = np.array([p] + [p + unit(a) * radius for a in range(0, 360, 60)])
        # The game moves a player who touches a wall, so the other place is not exact either.
        others = np.concatenate([np.atleast_2d(others)] + [np.atleast_2d(others) + unit(a) * 14 for a in range(0, 360, 90)])
        # The gun points across the way, to the side of the player.
        yaw = min((way - 90, way + 90), key=lambda y: off(y, toward(p, others[0])))
        # Most places fail here already, and this is much faster.
        if self.g.shows(others[:len(others) // 5], p, yaw=yaw).any():
            return False
        # A little higher too, because the edge of a box is not exact in the game.
        if any(self.g.shows(others + [0, 0, up], p + [0, 0, up], yaw=yaw, half=w).any() for w in BODY for up in (0, 1.5)):
            return False
        a, b = np.repeat(ring, len(others), 0), np.tile(others, (len(ring), 1))
        # A little higher too: the place in the game is not exact, and the edge of a box is.
        return not (self.views(a, b) | self.views(a + [0, 0, 1.5], b + [0, 0, 1.5])).any()

    def comes_into_view(self, home, line, crouch=False, moved=None):
        """Which points of a swing are in view, also when the player has moved a little. Otherwise a bot can come out
        again and again where nobody sees it, and the player only waits."""
        moved = self.moved if moved is None else moved
        seen = self.g.surely_sees(np.broadcast_to(home, line.shape), line, crouch)
        for a in range(0, 360, 90) if moved else ():
            p = home + unit(a) * moved
            if self.g.can_stand(p + [0, 0, 1])[0]:
                seen &= self.g.surely_sees(np.broadcast_to(p, line.shape), line, crouch)
        return seen

    # ---- what the matches say ----

    def lane(self, a):
        you, them = a["you"], a["them"]
        f = self.fights.filter((pl.col("me_team") == TEAMS[you["team"]]) & expr_in(you.get("places") or [EVERYWHERE], "me_x", "me_y", "me_place") & expr_in(them["places"], "foe_x", "foe_y", "foe_place"))
        return f if a.get("planted") is None else f.filter(pl.col("planted") == a["planted"])

    def positions(self, a, least=LEAST):
        """Where the other team stands: still for a while, or hardly moving when a fight starts."""
        them, team = a["them"], 5 - TEAMS[a["you"]["team"]]
        h = self.holds.filter((pl.col("team") == team) & expr_in(them["places"]))
        f = self.lane(a).filter((pl.col("foe_speed") < 1.5 * MOVING) | (((pl.col("foe_x") - pl.col("foe_before_x")) ** 2 + (pl.col("foe_y") - pl.col("foe_before_y")) ** 2).sqrt() < 40))
        if a.get("planted") is not None:
            h = h.filter(pl.col("planted") == a["planted"])
        rows = pl.concat([h.select("x", "y", "z", "yaw", "duck", "who"),
                          f.select(x="foe_x", y="foe_y", z="foe_z", yaw="foe_yaw", duck="foe_duck", who="who")], how="vertical_relaxed")
        p = rows.select("x", "y", "z").to_numpy()
        out = []
        for members, middle, count in clusters(p, rows["who"].to_numpy(), least):
            m = rows[members]
            crouch = m["duck"].mean() > 0.5
            at = self.stand(middle, crouch)
            if at is None:
                at = next((s for i in near(p[members], middle).argsort() if (s := self.stand(p[members][i], crouch)) is not None), None)
            if at is not None:
                out.append({"at": at, "yaws": m["yaw"].to_numpy(), "crouch": bool(crouch), "count": count})
        return out

    def walkers(self, a):
        """Every step of the other team in the places of this arena, and a moment before and after."""
        if self.cache[0] is not a:
            t = self.tracks.filter(pl.col("team_num") == 5 - TEAMS[a["you"]["team"]])
            if a.get("planted") is not None:
                t = t.filter(pl.col("planted") == a["planted"])
            inside = t.select(expr_in(a["them"]["places"])).to_series().to_numpy()
            keep = np.convolve(inside, np.ones(13), "same") > 0.5
            self.cache = a, (t.filter(keep), inside[keep])
        return self.cache[1]

    def entries(self, a, home, crouch, least=LEAST):
        """Where the other team walks into the view of somebody at one place, and in which direction. From every round, not only from fights."""
        t, inside = self.walkers(a)
        p = t.select("x", "y", "z").to_numpy().astype(float)
        seen = self.views(np.broadcast_to(home, p.shape), p, crouch, t["duck_amount"].to_numpy() > 0.5)
        who, tick = t["who"].to_numpy(), t["tick"].to_numpy()
        same = lambda k: (who[k:] == who[:-k]) & (tick[k:] - tick[:-k] == 4 * k)
        i = np.arange(6, len(p) - 6)
        ok = seen[i] & seen[i + 2] & ~seen[i - 1] & ~seen[i - 4] & same(6)[i - 6] & same(6)[i]
        i = i[ok & inside[i]]
        way = p[i + 3] - p[i - 4]
        i, way = i[np.hypot(way[:, 0], way[:, 1]) > 7 * STEP * MOVING], way[np.hypot(way[:, 0], way[:, 1]) > 7 * STEP * MOVING]
        out = []
        for members, middle, count in clusters(p[i], who[i], least, 90):
            # Opposite ways through the same place are two different swings.
            yaw = np.degrees(np.arctan2(way[members, 1], way[members, 0]))
            main = max(yaw, key=lambda y: (np.abs((yaw - y + 180) % 360 - 180) < 40).sum())
            like = members[np.abs((yaw - main + 180) % 360 - 180) < 40]
            out.append({"at": np.median(p[i][like], 0), "way": mean_yaw(np.degrees(np.arctan2(way[like, 1], way[like, 0]))), "count": len(set(who[i][like])), "places": p[i][like]})
        return sorted([e for e in out if e["count"] >= least], key=lambda e: -e["count"])

    # ---- one bot ----

    def still_bot(self, s, face, used, most):
        """Looks where the pros looked, unless they looked somewhere else than at you."""
        good = [y for y in s["yaws"] if off(y, face) < 45]
        return {"id": self.name(s["at"], used), "pos": place(s["at"]), "yaw": round(mean_yaw(good) if len(good) >= 2 else face, 1),
                "stance": "crouch" if s["crouch"] else "stand", "swing": None, "weight": weight(s["count"], most), "jitterRadius": SHIFT}

    def swing_bot(self, e, home, crouch, hide_from=None, back=(28, 260), moved=None):
        """A start behind cover, on the line that pros walked, from which one straight strafe comes into view."""
        g, hide = self.g, np.atleast_2d(home if hide_from is None else hide_from)
        best = None
        centres = [e["at"], *e["places"][near(e["places"], e["at"]).argsort()[:6]]]
        for centre in centres:
            for turn_by in (0, -15, 15, -30, 30, -45, 45):
                if best and best[0] < abs(turn_by) + near(centre, e["at"]) / 4 - 10:
                    continue  # Cannot get better than what was found
                way = unit(e["way"] + turn_by)
                for k in range(back[0], back[1], 12):
                    start = self.stand(centre - way * k)
                    if start is None or np.abs(start[2] - centre[2]) > 60 or not self.hidden_around(start, hide, e["way"] + turn_by):
                        continue
                    steps = np.arange(8, k + 180, 8)
                    line = start + way * steps[:, None]
                    line[:, 2] = np.where(np.isnan(z := g.floor(line + [0, 0, 20])), start[2], z)
                    walk = self.strafe(start, line)
                    seen = self.comes_into_view(home, line, crouch, moved) & walk
                    # In view for at least 40 units in a row, so that it is a real fight.
                    run = [j for j in range(len(seen) - 5) if seen[j:j + 5].all()]
                    if not run:
                        continue
                    first = steps[run[0]]
                    last = first
                    for j in range(run[0], len(seen)):
                        if not seen[j] or steps[j] - first > AFTER_SEEN:
                            break
                        last = steps[j]
                    score = abs(turn_by) + abs(first - 70) / 4 - (last - first) / 4 + near(centre, e["at"]) / 4
                    if (best is None or score < best[0]) and g.can_walk(start, line[np.searchsorted(steps, last)])[0]:
                        best = (score, start, e["way"] + turn_by, float(first), float(last))
                    break
        return best

    def swing(self, found, target, used, most, count, delay):
        _, start, way, first, last = found
        face = toward(start, target)
        # The bot strafes, so it looks across its way, on the side of the player.
        side = min((("left", way - 90), ("right", way + 90)), key=lambda s: off(s[1], face))
        # Without "styles" the bot mixes all of them, and leaves out what does not fit its corner.
        return {"id": self.name(start, used), "pos": place(start), "yaw": round((side[1] + 180) % 360 - 180, 1), "stance": "stand",
                "swing": {"directions": [side[0]], "minDelayMs": delay[0], "maxDelayMs": delay[1], "maxDistance": round(last)},
                "weight": weight(count, most), "jitterRadius": 4}

    # ---- the three modes ----

    def look(self, c, way, yaw, bots):
        """Where the player looks at the start: toward the bots behind the cover, with the swing going to the side. A view along
        the swing would say "walk forward". Never at a wall right in front. Also returns how bad the view is, from 0."""
        side = 1 if off(way + 90, yaw) < 90 else -1
        middle = mean_yaw([toward(c, p) for p in bots])
        eye, best = c + [0, 0, geometry.EYE], None
        for turned in range(fairness.SIDEWAYS, 181 - fairness.SIDEWAYS, 10):
            view = way + side * turned
            ahead = np.array([unit(view + a) for a in (-12, 0, 12)])
            for room in (fairness.OPEN, fairness.OPEN_INSIDE, fairness.OPEN_LEAST):
                if self.g.visible(np.broadcast_to(eye, ahead.shape), eye + ahead * room).all():
                    bad = 0.25 * (1 - room / fairness.OPEN) + 0.15 * off(view, middle) / 60
                    if best is None or bad < best[1]:
                        best = (view, bad)
                    break
        return best

    def repeek(self, a):
        f = self.lane(a)
        spots = self.positions(a, a.get("least", LEAST))
        moving = f.filter(pl.col("me_speed") > STILL)
        lane = moving.select("me_x", "me_y", "me_z").to_numpy()
        from_ = np.concatenate([moving.select(f"me_{k}x", f"me_{k}y", f"me_{k}z").to_numpy() for k in ("before_", "still_")])
        inside = pl.DataFrame({"x": from_[:, 0], "y": from_[:, 1], "z": from_[:, 2]}).with_columns(place=pl.lit("")).select(
            expr_in([b for b in a["you"]["places"] if not isinstance(b, str)] or [EVERYWHERE])).to_series().to_numpy()
        from_ = from_[inside]
        if not spots or not len(from_):
            raise ValueError(f"only {len(f)} fights, {len(spots)} positions and {len(from_)} starts")
        at, count = np.array([s["at"] for s in spots]), np.array([s["count"] for s in spots])
        crouch = np.array([s["crouch"] for s in spots])
        best = None
        # The most used starts, on a grid of 16 units
        grid = np.unique(np.round(from_ / 16) * 16, axis=0)
        crowd = np.array([(near(from_, c) < 80).sum() for c in grid])
        for c in grid[(-crowd).argsort()[:150]]:
            c = self.stand(c)
            if c is None:
                continue
            hidden = ~np.array([self.views(c + unit(w) * r, at, False, crouch) for w, r in ((0, 0), (0, 8), (90, 8), (180, 8), (270, 8))]).any(0)
            hidden &= ~np.any([self.g.shows(c, at, crouch, half=w) for w in BODY], 0)
            popular = (near(from_, c) < 80).sum() / len(from_)
            # All 24 directions at once
            steps, ways = np.arange(10, PEEK + 1, 10), np.array([unit(w) for w in range(0, 360, 15)])
            across = np.column_stack([-ways[:, 1], ways[:, 0], 0 * ways[:, 0]])
            views, room = True, None
            # Also a little to the left and right of the line. What only just works here often fails in the game.
            for beside in (0, -8, 8):
                line = (c + across[:, None] * beside + ways[:, None] * steps[None, :, None]).reshape(-1, 3)
                walk = self.g.can_walk(np.repeat(c + across * beside, len(steps), 0), line).reshape(len(ways), -1)
                room = np.logical_and.accumulate(walk, 1) if room is None else room
                line[:, 2] = np.where(np.isnan(z := self.g.floor(line + [0, 0, 10])), c[2], z)
                seen = self.g.surely_sees(np.repeat(line, len(at), 0), np.tile(at, (len(line), 1)), False, np.tile(crouch, len(line)))
                views = views & seen.reshape(len(ways), len(steps), -1) & np.logical_and.accumulate(walk, 1)[:, :, None]
            # A gap of one step is luck, not a peek.
            views = views[:, :-2] & views[:, 1:-1] & views[:, 2:]
            first = np.where(views.any(1), steps[views.argmax(1)], 999)
            for way in range(0, 360, 15):
                # One way to swing must be right for every bot.
                seen = first[way // 15] < 999
                far = steps[room[way // 15]]
                walked = fairness.on_floor(self.g, c + unit(way) * far[:, None], c[2])
                for yaw in (way + 90, way - 90):
                    ahead = np.array([off(toward(c, p), yaw) < 60 for p in at])
                    good = hidden & seen & ahead & (near(at, c) > fairness.FAR_ENOUGH)
                    if best is not None and good.any() and count[good].sum() / count.sum() + 0.5 * popular + 0.02 * good.sum() <= best[0]:
                        continue
                    reach = first[way // 15].copy()
                    for i in np.flatnonzero(good):
                        step = fairness.in_view_from(self.g, walked, at[i], crouch[i], SHIFT)
                        reach[i] = 999 if step is None else max(reach[i], far[step])
                        good[i] = step is not None and fairness.covered(self.g, at[i], crouch[i], c + unit(way) * reach[i])
                    # Most of the positions that pros use, from a start that pros use.
                    score = count[good].sum() / count.sum() + 0.5 * popular + 0.02 * good.sum()
                    if good.any() and (best is None or score > best[0]) and (look := self.look(c, way, yaw, at[good])) is not None:
                        # A good view is worth a few positions, but with very few bots you learn them by heart.
                        score -= look[1] + 0.15 * max(0, 5 - good.sum())
                        if best is None or score > best[0]:
                            best = (score, c, look[0], good, reach, way)
        if best is None:
            raise ValueError("no start is hidden from the bots and close to a peek")
        _, c, yaw, good, reach, way = best
        never = [np.array(p) for p in a.get("never", [])]
        keep = [i for i in np.flatnonzero(good) if all(np.hypot(*(at[i][:2] - p)) > 20 for p in never)][:a.get("spots", 8)]
        used, most = set(), count[keep].max()
        # From the spot, the player appears at the edge of cover, not at the start.
        edge = c if not len(lane) else np.median(lane[near(lane, c).argsort()[:15]], 0)
        bots = [self.still_bot(spots[i], toward(at[i], edge), used, most) for i in keep]
        self.note(a, len(f), [(b["id"], spots[i]["count"], f"in view after {reach[i]:.0f} units") for b, i in zip(bots, keep)], f"{len(spots) - len(keep)} positions left out")
        return spawn(c, yaw), bots, []

    def hold(self, a):
        you, self.moved = a["you"], a.get("moved", 14)
        team = TEAMS[you["team"]]
        h = self.holds.filter((pl.col("team") == team) & expr_in(you["places"]))
        if a.get("planted") is not None:
            h = h.filter(pl.col("planted") == a["planted"])
        if you.get("yaw") is not None:
            h = h.filter(((pl.col("yaw") - you["yaw"] + 180) % 360 - 180).abs() < 60)
        found = clusters(h.select("x", "y", "z").to_numpy(), h["who"].to_numpy(), a.get("least", LEAST))
        if not found:
            raise ValueError(f"nobody holds here, {len(h)} holds")
        members, middle, count = found[you.get("choice", 0)]
        m = h[members]
        crouch = False  # The player decides, so the bots must work for somebody who stands
        home = self.stand(middle, crouch)
        if home is None:
            raise ValueError("no room at the most used place")
        entries = self.entries(a, home, crouch, a.get("least", LEAST))
        yaw = mean_yaw(m["yaw"].to_numpy())
        # Nobody comes from behind. In a match a teammate covers that side.
        entries = [e for e in entries if off(toward(home, e["at"]), yaw) < 80 and near(home, e["at"]) > CLOSE]
        made = None
        for radius in AREAS:
            now = self.hold_bots(a, home, crouch, entries, radius)
            if made is None or len(now[0]) > len(made[0]):
                made = now
            if len(made[0]) >= min(ENOUGH, len(entries)):
                break
        bots, note, radius = made
        a.setdefault("overrides", {})["areaRadius"] = radius
        self.note(a, len(m), note, f"your place: {count} pros held here, your area: {radius} units")
        if not bots:
            raise ValueError(f"no swing works, from {place(home)} with {len(entries)} entries")
        return spawn(home, yaw, float(np.clip(m["pitch"].median(), -20, 20))), bots, []

    def hold_bots(self, a, home, crouch, entries, radius):
        """The bots that stay hidden from everywhere in an area of this size until they swing."""
        area = fairness.area(self.g, home, radius)
        delay = a.get("delay", [700, 3200])
        bots, used, note, taken = [], set(), [], []
        for e in entries:
            if len(bots) >= a.get("spots", 8):
                break
            s = self.swing_bot(e, home, crouch, hide_from=area)
            if s is None or any(near(s[1], t) < 48 for t in taken):
                note.append(("left out near " + self.name(e["at"], set()), e["count"], "no hidden start with a straight strafe" if s is None else "same start as another"))
                continue
            taken.append(s[1])
            b = self.swing(s, home, used, entries[0]["count"], e["count"], delay)
            bots.append(b)
            note.append((b["id"], e["count"], f"in view after {s[3]:.0f} units"))
        if a.get("trade"):
            partners = self.partners(a, home, bots, used, taken, area)
            traded = {p["swing"]["afterDeathOf"] for p in partners}
            bots = [b for b in bots if b["id"] in traded] + partners  # Every bot here gets traded
        return bots, note, radius

    def partners(self, a, home, bots, used, taken, area):
        """The second player of a trade starts near the first, and comes the same way."""
        out = []
        for b in bots[:a["trade"]]:
            way = unit(b["yaw"] + (90 if b["swing"]["directions"][0] == "left" else -90))
            across = np.array([-way[1], way[0], 0])
            best = None
            for k in range(24, 260, 12):
                for s in (0, 36, -36, 60, -60, 90, -90):
                    p = self.stand(np.array(b["pos"]) - way * k + across * s)
                    if p is None or any(near(p, t) < 40 for t in taken) or not self.hidden_around(p, area, toward((0, 0), way)):
                        continue
                    e = {"at": p + way * (k + b["swing"]["maxDistance"] - 40), "way": toward((0, 0), way), "places": np.empty((0, 3)), "count": 1}
                    found = self.swing_bot_from(p, e["way"], home)
                    if found and (best is None or found[0] < best[0]):
                        best = found
            if best:
                taken.append(best[1])
                p = self.swing(best, home, used, 1, 1, self.plan["behaviour"]["tradeDelayMs"])
                p["swing"]["afterDeathOf"] = b["id"]
                p["id"] = b["id"] + "-trade"
                out.append(p)
        return out

    def swing_bot_from(self, start, way, home):
        d = unit(way)
        steps = np.arange(8, 330, 8)
        line = start + d * steps[:, None]
        line[:, 2] = np.where(np.isnan(z := self.g.floor(line + [0, 0, 20])), start[2], z)
        walk = self.strafe(start, line)
        seen = self.comes_into_view(home, line) & walk
        run = [j for j in range(len(seen) - 5) if seen[j:j + 5].all()]
        if not run:
            return None
        j = run[0]
        while j + 1 < len(seen) and seen[j + 1] and steps[j + 1] - steps[run[0]] <= AFTER_SEEN:
            j += 1
        return (float(steps[run[0]]), start, way, float(steps[run[0]]), float(steps[j])) if self.g.can_walk(start, line[j])[0] else None

    def path(self, a):
        """Real walks of one player, the one that is most like the others first."""
        r, team = a["route"], TEAMS[a["you"]["team"]]
        t = self.tracks.filter(pl.col("team_num") == team)
        if a.get("planted") is not None:
            t = t.filter(pl.col("planted") == a["planted"])
        stages = [r["from"], *r.get("via", []), r["to"]]
        t = t.with_columns([expr_in(s).alias(f"s{i}") for i, s in enumerate(stages)])
        walks = []
        for (who,), rows in t.group_by(["who"], maintain_order=True):
            s = rows.select([f"s{i}" for i in range(len(stages))]).to_numpy()
            ends = np.flatnonzero(s[:, -1])
            if not len(ends) or not s[:, 0].any():
                continue
            i, ok = 0, True
            for k in range(1, len(stages)):
                nxt = np.flatnonzero(s[i:, k])
                before = np.flatnonzero(s[:, 0])
                if k == 1:
                    after = np.flatnonzero(s[:, 1])
                    after = after[after > before[0]]
                    if not len(after):
                        ok = False
                        break
                    first = before[before < after[0]][-1]
                    i = after[0]
                    continue
                if not len(nxt):
                    ok = False
                    break
                i += nxt[0]
            if not ok or i - first < 8:
                continue
            p = rows.select("x", "y", "z").to_numpy()[first:i + 1].astype(float)
            if near(p[1:], p[:-1]).max() > 40:
                continue
            walks.append(resample(p, 40))
        if len(walks) < 3:
            raise ValueError(f"only {len(walks)} pros walked this way")
        w = np.array(walks)
        apart = np.array([[np.hypot(*(x - y)[:, :2].T).mean() for y in w] for x in w])
        # The walk with the most others close to it. A detour of one player cannot win.
        return w[np.sort(apart, 1)[:, :max(3, len(w) // 2)].mean(1).argsort()], len(walks)

    def zones(self, path, wide):
        """As few straight parts as possible that can all be walked."""
        g, keep, i = self.g, [0], 0
        path = path.copy()
        z = g.floor(path + [0, 0, 10])
        path[:, 2] = np.where(np.isnan(z), path[:, 2], z)
        while i < len(path) - 1:
            for j in range(len(path) - 1, i, -1):
                a, b = path[i], path[j]
                if j == i + 1:
                    break
                d, p = b - a, path[i:j + 1] - a
                gap = np.abs(d[0] * p[:, 1] - d[1] * p[:, 0]) / max(near(b, a), 1)
                if gap.max() < wide and self.walkable(a, b):
                    break
            keep.append(j)
            i = j
        return path[keep]

    def off_walls(self, corners, room=16):
        """Moves the corners of a route away from walls. Pros slide along them, but somebody who follows the line gets stuck."""
        g, out = self.g, corners.copy()
        for i in range(1, len(out) - 1):
            tries = np.array([out[i]] + [out[i] + unit(w) * r for r in range(8, 41, 8) for w in range(0, 360, 30)])
            tries[:, 2] = g.floor(tries + [0, 0, 10])
            for p in tries[~np.isnan(tries[:, 2]) & (np.abs(tries[:, 2] - out[i][2]) < 10)]:
                ring = np.array([p + unit(w) * room for w in range(0, 360, 45)])
                if g.can_stand(np.vstack([p, ring]) + [0, 0, 1]).all() and self.walkable(out[i - 1], p) and self.walkable(p, out[i + 1]):
                    out[i] = p
                    break
        return out

    def walkable(self, a, b):
        """Walking, or dropping down."""
        if self.g.can_walk(a, b)[0]:
            return True
        if b[2] > a[2] - 18:
            return False
        flat = np.linspace(0, 1, int(near(a, b) // 12) + 2)[:, None]
        line = a + (b - a) * flat
        z = self.g.floor(line + [0, 0, 10])
        height = a[2]
        for p in line:
            f = self.g.floor(np.array([p[0], p[1], height + 4]))[0]
            low = self.g.floor(np.array([p[0], p[1], height - 90]))[0] if np.isnan(f) else f
            if np.isnan(low) or low > height + 18 or not self.g.can_stand(np.array([p[0], p[1], max(low, height - 4) + 18]), True)[0]:
                return False
            height = low
        return abs(height - b[2]) < 30

    def stays_in_view(self, swing, ahead):
        """The player walks on while the bot comes out, so the bot must be in view from there too."""
        _, start, way, _, last = swing
        out = start + unit(way) * last
        out[2] = z if not np.isnan(z := self.g.floor(out + [0, 0, 20])[0]) else out[2]
        return self.g.surely_sees(ahead, np.broadcast_to(out, ahead.shape)).mean() > 0.7 and self.g.surely_sees(ahead[-1:], out[None])[0]

    def clear(self, a):
        paths, walks = self.path(a)
        for path in paths:
            # A pro can start in a jump or against a wall.
            first = next((i for i, p in enumerate(path[:10]) if self.stand(p) is not None), None)
            if first is None:
                continue
            corners = self.zones(path[first:], a.get("wide", 40))
            # Pros jump through windows, but a route must work for somebody who only walks.
            if all(self.walkable(p, q) for p, q in zip(corners[:-1], corners[1:])):
                break
        else:
            raise ValueError(f"none of {walks} walks works without a jump")
        corners = self.off_walls(corners)
        start, corners = self.stand(corners[0]), corners[1:]
        made = self.clear_bots(a, start, corners, walks)
        if made[0] > LEAD_IN + 80:
            # A long walk before the first bot is no practice, so the route starts later.
            line, along = made[2], made[3]
            later = self.stand(line[np.searchsorted(along, made[0] - LEAD_IN)])
            reach = np.concatenate([[0], np.cumsum(near(corners, np.vstack([start, corners[:-1]])))])[1:]
            ahead = corners[reach > made[0] - LEAD_IN + 40]
            if later is not None and len(ahead) and self.walkable(later, ahead[0]):
                self.report.pop()
                start, corners = later, ahead
                made = self.clear_bots(a, start, corners, walks)
        return made[1]

    def clear_bots(self, a, start, corners, walks):
        """Returns how far the player walks before the first bot, the arena, and the line of the route."""
        line = dense(np.vstack([start, corners]), 10)
        line[:, 2] = np.where(np.isnan(z := self.g.floor(line + [0, 0, 24])), line[:, 2], z)
        along = np.concatenate([[0], np.cumsum(near(line[1:], line[:-1]))])
        reach = np.concatenate([[0], np.cumsum(near(corners, np.vstack([start, corners[:-1]])))])[1:]
        used, note, bots, taken, meets, rare = set(), [], [], [], [], []
        section = lambda at: min(SECTIONS - 1, int(at / along[-1] * SECTIONS))
        spots = self.positions(a, 2)
        most = max([s["count"] for s in spots] or [1])
        fit, first_seen = [], []
        fair = lambda s: fairness.crowd(first_seen + [s["view"][0]]) <= fairness.CROWD
        for s in spots:
            seen = self.g.surely_sees(np.broadcast_to(s["at"], line.shape), line, s["crouch"])
            early = (self.views(np.broadcast_to(s["at"], line[:3].shape), line[:3], s["crouch"]) | np.any([self.g.shows(line[:3], s["at"], s["crouch"], half=w) for w in BODY], 0)).any()
            close = near(line, s["at"])
            if early or seen.sum() * 10 < IN_VIEW or close.min() < 40:
                note.append(("left out near " + self.name(s["at"], set()), s["count"], "in view at the start" if early else f"in view for {seen.sum() * 10} units"))
                continue
            s["view"] = fairness.first_view(self.g, line, along, s["at"], s["crouch"])
            if s["view"] is None or not fairness.covered(self.g, s["at"], s["crouch"], s["view"][1]):
                note.append(("left out near " + self.name(s["at"], set()), s["count"], "stands in the open"))
                continue
            fit.append((along[seen.argmax()], s, seen))
        # The part of the way with the fewest goes first, and there the place that most pros use.
        for _ in range(len(fit)):
            have = np.bincount([section(m) for m in meets], minlength=SECTIONS)
            _, _, k = min((have[section(m)], -s["count"], k) for k, (m, s, _) in enumerate(fit))
            m, s, seen = fit.pop(k)
            if any(near(s["at"], t) < 80 for t in taken):
                continue
            if len(bots) >= a.get("spots", 8) or s["count"] < a.get("least", LEAST):
                rare.append((m, s, seen))
                continue
            if not fair(s):
                note.append(("left out near " + self.name(s["at"], set()), s["count"], "too many come into view together"))
                continue
            first_seen.append(s["view"][0])
            first = seen.argmax()
            meets.append(m)
            taken.append(s["at"])
            b = self.still_bot(s, toward(s["at"], line[first]), used, most)
            bots.append(b)
            note.append((b["id"], s["count"], f"in view for {seen.sum() * 10} units, from {along[first]:.0f}"))
        # A swing can be called at the corners and also between them, or a long straight part would be quiet.
        points = []
        for c, end, before in zip(corners, reach, [0, *reach[:-1]]):
            n = int((end - before) // CALL)
            for k in range(1, n):
                m = before + (end - before) * k / n
                points.append((m, line[np.searchsorted(along, m)], False))
            points.append((end, c, True))
        points = [q for q in points[:-1] if q[2] or self.stand(q[1]) is not None] + points[-1:]
        activates, want, found = [[] for _ in points], a.get("swings", 10), []
        # Swings: where they walk into the view of somebody at one of these points.
        for i, (m, at, _) in enumerate(points[:-1]):
            for e in self.entries(a, at, False, RARE_SWING)[:8]:
                found.append((e["count"], i, e))
        walk = fairness.beside(self.g, line)
        delay = a.get("delay", [50, 300])
        top, calls, homes = max([f[0] for f in found] or [1]), [], {}
        while found and len(calls) < want:
            have = np.bincount([section(m) for m in calls], minlength=SECTIONS)
            k = min(range(len(found)), key=lambda k: (have[section(points[found[k][1]][0])], -found[k][0]))
            count, i, e = found.pop(k)
            m, at, _ = points[i]
            if len(activates[i]) >= 2:
                continue
            until = walk[:, along <= fairness.walked_before(m, delay[1]) + 10][:, ::3].reshape(-1, 3)
            s = self.swing_bot(e, at, False, hide_from=until, moved=0)
            if s is None or not self.stays_in_view(s, line[(along > m) & (along < m + 250)]) or any(near(s[1], t) < 90 for t in taken) or near(line, s[1]).min() < 60:
                continue
            # Nobody comes from behind, where the player has already been.
            ahead = line[np.clip(np.searchsorted(along, m + 100), 0, len(line) - 1)]
            if off(toward(at, s[1]), toward(at, ahead)) > 100:
                continue
            taken.append(s[1])
            calls.append(m)
            b = self.swing(s, at, used, top, count, delay)
            homes[b["id"]] = (s[1], b)
            bots.append(b)
            activates[i].append(b["id"])
            note.append((b["id"], count, f"called after {m:.0f} units, in view after {s[3]:.0f} units"))
        # Two that are close come out together, called where the second one is. The first one stays in view that long.
        single = [i for i, x in enumerate(activates) if len(x) == 1]
        for i, j in zip(single, single[1:]):
            if len(activates[i]) == 1 and len(activates[j]) == 1 and points[j][0] - points[i][0] <= PAIR and self.can_wait(
                    [homes[activates[k][0]] for k in (i, j)], points[j][0], delay[1], walk, along):
                activates[j], activates[i] = activates[i] + activates[j], []
        meets += calls
        # Parts of the route without anybody get the positions that fewer pros used.
        for _ in range(4):
            ends = np.sort([0, *meets, along[-1]])
            order = np.diff(ends).argsort()[::-1]
            for k in order:
                low, high = ends[k], ends[k + 1]
                middle = [(abs(m - (low + high) / 2), j) for j, (m, s, _) in enumerate(rare)
                          if m > low + 60 and m < high - 60 and fair(s) and all(near(s["at"], t) >= 80 for t in taken)]
                if high - low > EMPTY * along[-1] and middle:
                    break
            else:
                break
            m, s, seen = rare.pop(min(middle)[1])
            meets.append(m)
            first_seen.append(s["view"][0])
            taken.append(s["at"])
            bots.append(self.still_bot(s, toward(s["at"], line[seen.argmax()]), used, most))
            note.append((bots[-1]["id"], s["count"], f"fills an empty part, in view for {seen.sum() * 10} units, from {m:.0f}"))
        if len(bots) < 4:
            raise ValueError(f"only {len(bots)} bots on {along[-1]:.0f} units, {note}")
        self.note(a, walks, note, f"{walks} pros walked this way, {along[-1]:.0f} units")
        route = [{"pos": place(c), "radius": a.get("radius", 80), "activates": x} for (_, c, corner), x in zip(points, activates) if corner or x]
        return min(meets), (spawn(start, toward(start, line[min(12, len(line) - 1)])), bots, route), line, along

    def can_wait(self, pair, m, delay, walk, along):
        """Whether both bots are still hidden when they are called at the same place. The one with the shorter way starts later."""
        longest = max(b["swing"]["maxDistance"] for _, b in pair)
        for start, b in pair:
            before = walk[:, along <= fairness.walked_before(m, delay, longest - b["swing"]["maxDistance"]) + 10].reshape(-1, 3)
            if not self.hidden_around(start, before[::2], b["yaw"] + (90 if b["swing"]["directions"][0] == "left" else -90)):
                return False
        return True

    def note(self, a, n, bots, text):
        self.report.append((a, n, bots, text))

    def arena(self, a):
        start, bots, route = getattr(self, a["mode"])(a)
        bots, route = self.drop_unfair(a, start, bots, route)
        overrides = dict(a.get("overrides", {}))
        if a["mode"] == "hold":
            leaders = sum("afterDeathOf" not in b["swing"] for b in bots)
            overrides.setdefault("botCount", min(a.get("bots", 3), leaders))
        set_chances(bots, a["mode"], overrides.get("botCount", 0))
        return {"id": a["id"], "name": a["name"], "playerSpawns": [start], "botSpots": bots, "route": route, "overrides": overrides}


    def drop_unfair(self, a, start, bots, route):
        """The builder looks at fewer places than the check, so a few bots can still be wrong. Those do not play."""
        while True:
            arena = {"id": a["id"], "playerSpawns": [start], "botSpots": bots, "route": route, "overrides": a.get("overrides", {})}
            ids = {b["id"] for b in bots}
            bad = {x.split(":")[0]: x for x in check.problems(self.g, a["mode"], arena) if x.split(":")[0] in ids}
            if not bad:
                return bots, route
            self.note(a, 0, [(i, 0, x) for i, x in bad.items()], "left out after the check")
            bots = [b for b in bots if b["id"] not in bad and (b["swing"] or {}).get("afterDeathOf") not in bad]
            route = [{**z, "activates": [i for i in z["activates"] if any(b["id"] == i for b in bots)]} for z in route]
            if len(bots) < 2:
                raise ValueError("too few bots are fair")


def place(p):
    return [round(float(x), 1) for x in p]


def spawn(p, yaw, pitch=0.0):
    return {"pos": place(p), "yaw": round((float(yaw) + 180) % 360 - 180, 1), "pitch": round(pitch, 1)}


def set_chances(bots, mode, most):
    """Turns how much the pros use a place into the chance that its bot plays. Only one plays in Re-peek, so there it is the
    same number. In the others the third that is used least plays in half of the reps, but Hold always has enough bots."""
    leaders = sorted((b for b in bots if not (b["swing"] or {}).get("afterDeathOf")), key=lambda b: b["weight"])
    rare = [b["id"] for b in leaders[:max(0, min(len(leaders) // 3, len(leaders) - most))]]
    for b in bots:
        used = b.pop("weight")
        chance = round(used, 2) if mode == "repeek" else 0.5 if b["id"] in rare else 1
        if chance < 1:
            b["chance"] = chance


def weight(count, most):
    """How much a place is used, from a quarter to 1 for the most used one. The root keeps one place from winning every time."""
    return round(max(0.25, min(1.0, (count / most) ** 0.5)), 2)


def resample(p, n):
    d = np.concatenate([[0], np.cumsum(near(p[1:], p[:-1]))])
    s = np.linspace(0, d[-1], n)
    return np.column_stack([np.interp(s, d, p[:, k]) for k in range(3)])


def dense(p, step):
    d = np.concatenate([[0], np.cumsum(near(p[1:], p[:-1]))])
    s = np.arange(0, d[-1], step)
    return np.column_stack([np.interp(s, d, p[:, k]) for k in range(3)])


def fingerprint(arena):
    """The same for the same arena, however its numbers are written."""
    same = lambda x: {k: same(v) for k, v in x.items()} if isinstance(x, dict) else [same(v) for v in x] if isinstance(x, list) \
        else float(x) if isinstance(x, (int, float)) and not isinstance(x, bool) else x
    return hashlib.sha256(json.dumps(same(arena), sort_keys=True).encode()).hexdigest()[:16]


def keep_work_of_people(file, plan_map, mode, arenas, replace, record=None):
    """Somebody may have improved an arena in the editor. The builder only replaces what it made itself, which it knows from built.json."""
    record = record or pathlib.Path(__file__).parent / "built.json"
    built = json.loads(record.read_text(encoding="utf8")) if record.exists() else {}
    old = {x["id"]: x for x in json.loads(file.read_text(encoding="utf8"))["arenas"]} if file.exists() else {}
    out = []
    for x in arenas:
        key = f"{plan_map}/{mode}/{x['id']}"
        if file.exists() and key in built and x["id"] not in old and f"{mode}/{x['id']}" not in replace:
            print(f"LEFT OUT {key}: a person deleted it. Use --replace {mode}/{x['id']} to bring it back")
            continue
        if x["id"] in old and built.get(key) != fingerprint(old[x["id"]]) and f"{mode}/{x['id']}" not in replace:
            print(f"KEPT {key}: a person changed it. Use --replace {mode}/{x['id']} to lose those changes")
            x = old[x["id"]]
        else:
            built[key] = fingerprint(x)
        out.append(x)
    made = {x["id"] for x in arenas}
    for i, x in old.items():
        if i not in made and built.get(f"{plan_map}/{mode}/{i}") != fingerprint(x):
            print(f"KEPT {plan_map}/{mode}/{i}: a person made or changed it")
            out.append(x)
        elif i not in made:
            built.pop(f"{plan_map}/{mode}/{i}", None)  # The builder itself takes it away, so nobody deleted it
    record.write_text(json.dumps(built, indent=1, sort_keys=True) + "\n", encoding="utf8", newline="\n")
    return out


BUILDER = None


def begin(plan, tracks=True):
    global BUILDER
    BUILDER = Builder(plan, tracks)


def one(want):
    """Returns the arena, or the reason why there is none, and what the matches said."""
    BUILDER.report, start = [], time.time()
    try:
        arena, problem = BUILDER.arena(want), None
    except ValueError as e:
        arena, problem = None, str(e)
    return arena, problem, BUILDER.report, time.time() - start


def main():
    p = argparse.ArgumentParser()
    p.add_argument("plan"); p.add_argument("--out", required=True); p.add_argument("--only"); p.add_argument("--mode"); p.add_argument("--replace", nargs="*", default=[]); p.add_argument("--workers", type=int, default=7)
    a = p.parse_args()
    plan = json.loads(pathlib.Path(a.plan).read_text(encoding="utf8"))
    wanted = [w for w in plan["arenas"] if (not a.only or a.only in (w["id"], f"{w['mode']}/{w['id']}")) and a.mode in (None, w["mode"])]
    peeks = pathlib.Path(__file__).parent / "peeks" / f"{plan['map']}.json"
    if a.mode != "repeek" and peeks.exists() and any(w["mode"] == "repeek" for w in wanted):
        print(f"Re-peek of {plan['map']} is made from cards, see peeks.py. It stays as it is")
        wanted = [w for w in wanted if w["mode"] != "repeek"]
    # What is built somewhere else says nothing about the arenas in content.
    out, content_dir = pathlib.Path(a.out).resolve(), (pathlib.Path(__file__).parent / "../../content/arenas").resolve()
    record = None if out == content_dir else data_dir() / f"built-{hashlib.sha256(str(out).encode()).hexdigest()[:8]}.json"
    with cf.ProcessPoolExecutor(min(a.workers, len(wanted)), initializer=begin, initargs=(plan,)) as pool:
        # Clear takes longest, so it goes first
        jobs = {i: pool.submit(one, wanted[i]) for i in sorted(range(len(wanted)), key=lambda i: wanted[i]["mode"] != "clear")}
        made = [jobs[i].result() for i in range(len(wanted))]
    for mode in ("repeek", "hold", "clear"):
        arenas = [m[0] for w, m in zip(wanted, made) if w["mode"] == mode and m[0]]
        if arenas:
            name = f"{plan['map'].split('_')[-1]}-{mode}"
            file = pathlib.Path(a.out) / plan["map"] / mode / f"{name}.json"
            file.parent.mkdir(parents=True, exist_ok=True)
            arenas = keep_work_of_people(file, plan["map"], mode, arenas, a.replace, record)
            content = {"formatVersion": 1, "id": name, "name": plan["name"], "author": plan["author"], "map": plan["map"], "mode": mode, "arenas": arenas}
            file.write_text(json.dumps(content, indent=2, ensure_ascii=False) + "\n", encoding="utf8", newline="\n")
    for want, (arena, problem, report, took) in zip(wanted, made):
        for _, n, bots, text in report:
            print(f"\n{want['mode']}/{want['id']}: {n} samples, {text} ({took:.0f} s)")
            for name, count, why in bots:
                print(f"   {count:4} {name}: {why}")
        if problem:
            print(f"\nFAILED {want['mode']}/{want['id']}: {problem}")
    return sum(m[0] is None for m in made)


if __name__ == "__main__":
    sys.exit(main())
