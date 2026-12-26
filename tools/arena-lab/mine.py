"""Find out how pros fight on a map: who peeked, who held, from where, how far and how fast.

    python mine.py de_mirage

Reads the tables of download.py and writes fights, holds, trades and after to <data>/<map>/mined/.
"""
import argparse, concurrent.futures as cf, sys, time
import numpy as np
import polars as pl
import geometry
from select_demos import data_dir

STEP = 4 / 64                 # Seconds between two rows of the same player
BEFORE, AFTER = 96, 32        # Rows around the first damage of a fight: 6 s and 2 s
GUNS_NOT = {"hegrenade", "inferno", "molotov", "knife", "knife_t", "world", "planted_c4", "flashbang", "smokegrenade", "decoy", "taser", "incgrenade", "bayonet"}
NOT_READY = ["C4", "Knife", "knife", "Grenade", "Flashbang", "Molotov", "Bayonet", "Karambit", "Daggers", "Smoke", "Zeus"]
MOVING, STILL = 80, 40        # Units per second. An AK player runs 215 and walks 112
COLS = ["X", "Y", "Z", "yaw", "pitch", "duck_amount", "speed"]


class Tracks:
    """Rows of every player, placed on one time line, so that players can be compared."""

    def __init__(self, ticks):
        t0 = ticks["tick"].min()
        self.first = t0
        self.n = (ticks["tick"].max() - t0) // 4 + 1
        self.of, self.team, self.place = {}, {}, {}
        for (sid,), rows in ticks.group_by("steamid"):
            data = np.full((self.n, len(COLS)), np.nan, np.float32)
            at = ((rows["tick"] - t0) // 4).to_numpy()
            data[at] = rows.select(COLS).to_numpy()
            place = np.full(self.n, "", object)
            place[at] = rows["last_place_name"].fill_null("").to_numpy()
            team = np.zeros(self.n, np.int8)
            team[at] = rows["team_num"].to_numpy()
            self.of[sid], self.place[sid], self.team[sid] = data, place, team

    def at(self, tick):
        return (int(tick) - self.first) // 4


def in_view(g, a, b):
    """Whether either player sees the other, for rows of two players. False where one of them is dead."""
    ok = ~(np.isnan(a[:, 0]) | np.isnan(b[:, 0]))
    out = np.zeros(len(a), bool)
    if ok.any():
        p, q, cp, cq = a[ok, :3], b[ok, :3], a[ok, 5] > 0.5, b[ok, 5] > 0.5
        out[ok] = g.sees(p, q, cp, cq) | g.sees(q, p, cq, cp)
    return out


def bridge(seen, gap=2):
    """Fills short holes, such as a thin pole between two players."""
    seen = seen.copy()
    idx = np.flatnonzero(seen)
    for i, j in zip(idx[:-1], idx[1:]):
        if 1 < j - i <= gap + 1:
            seen[i:j] = True
    return seen


def turn(a, b):
    return (b - a + 180) % 360 - 180


def describe(p, prefix, me, foe, i0, end, place):
    """What one player did around the moment i0, when the two came into view."""
    lo = max(0, i0 - 8)
    hidden = lo
    # The last place where the player stood still, up to 2 s back.
    for i in range(i0 - 1, max(0, i0 - 32), -1):
        if np.isnan(me[i, 0]):
            break
        if me[i, 6] < STILL:
            hidden = i
            break
    stop = next((i for i in range(i0, end) if me[i, 6] < STILL), end - 1)
    to = np.degrees(np.arctan2(foe[i0, 1] - me[i0, 1], foe[i0, 0] - me[i0, 0]))
    for name, i in (("", i0), ("before_", lo), ("still_", hidden), ("stop_", stop)):
        p.update({f"{prefix}{name}{c}": float(me[i, k]) for k, c in enumerate("xyz")})
    p.update({f"{prefix}yaw": float(me[i0, 3]), f"{prefix}off": float(abs(turn(me[i0, 3], to))), f"{prefix}duck": bool(me[i0, 5] > 0.5),
              f"{prefix}speed": float(np.nanmax(me[max(0, i0 - 3):i0 + 2, 6])), f"{prefix}place": place[i0],
              f"{prefix}went": float(np.hypot(*(me[stop, :2] - me[i0, :2]))), f"{prefix}stop_s": (stop - i0) * STEP,
              f"{prefix}still_s": float(still_for(me, i0))})


def still_for(me, i0):
    i = i0
    while i > 0 and me[i, 6] < STILL:
        i -= 1
    return (i0 - i) * STEP


def fights(g, tracks, hurt, death, fire):
    out, after = [], []
    shots = {sid: np.sort(((rows["tick"] - tracks.first) // 4).to_numpy()) for (sid,), rows in fire.group_by("user_steamid")}
    died = {}
    for r in death.iter_rows(named=True):
        died.setdefault((r["user_steamid"], r["total_rounds_played"]), (tracks.at(r["tick"]), r["attacker_steamid"]))
    last = {}
    for r in hurt.sort("tick").iter_rows(named=True):
        a, b = r["attacker_steamid"], r["user_steamid"]
        if a not in tracks.of or b not in tracks.of or r["weapon"] in GUNS_NOT or r["attacker_team_num"] == r["user_team_num"]:
            continue
        i, pair, rnd = tracks.at(r["tick"]), tuple(sorted((a, b))), r["total_rounds_played"]
        new = i - last.get(pair, -999) > 3 / STEP
        last[pair] = i
        if not new:
            continue
        lo, hi = max(0, i - BEFORE), min(tracks.n, i + AFTER)
        A, B = tracks.of[a][lo:hi], tracks.of[b][lo:hi]
        raw = in_view(g, A, B)
        seen, k = bridge(raw), i - lo
        near = [j for j in range(max(0, k - 3), min(len(seen), k + 1)) if seen[j]]
        if not near:
            continue  # Through a wall, or the map model misses something
        i0 = near[-1]
        while i0 > 0 and seen[i0 - 1]:
            i0 -= 1
        if np.isnan(A[max(0, i0 - 8), 0]) or np.isnan(B[max(0, i0 - 8), 0]):
            continue
        end = i0
        while end < len(seen) and seen[end]:
            end += 1
        f = {"round": rnd, "at": i, "a": a, "b": b, "weapon": r["weapon"], "planted": bool(r["is_bomb_planted"]),
             "seen_s": (k - i0) * STEP, "whole": i0 == 0, "flat": float(np.hypot(*(A[i0, :2] - B[i0, :2]))),
             "a_team": int(r["attacker_team_num"]), "blind": (r["user_flash_duration"] or 0) > 0.5}
        describe(f, "a_", A, B, i0, end, tracks.place[a][lo:hi])
        describe(f, "b_", B, A, i0, end, tracks.place[b][lo:hi])
        # Earlier short looks between the same two players in the same place
        runs = np.diff(np.concatenate([[0], seen[:i0].astype(int), [0]]))
        starts, ends = np.flatnonzero(runs == 1), np.flatnonzero(runs == -1)
        f["looks"] = int(sum((e - s) * STEP < 0.8 for s, e in zip(starts, ends)))
        f["last_look_s"] = float((ends[-1] - starts[-1]) * STEP) if len(ends) else None
        for who, sid in (("a", a), ("b", b)):
            s = shots.get(sid, np.empty(0, int))
            s = s[(s >= lo + i0) & (s < lo + i0 + 48)]
            f[f"{who}_shot_s"] = float((s[0] - lo - i0) * STEP) if len(s) else None
            d = died.get((sid, rnd))
            f[f"{who}_died_s"] = float((d[0] - lo - i0) * STEP) if d and d[0] - lo - i0 <= 48 and d[1] == (b if who == "a" else a) else None
        out.append(f)
        if f["a_died_s"] is None and f["b_died_s"] is None:
            after.append(what_next(g, tracks, a, b, f, lo + end))
    return out, [x for x in after if x]


def what_next(g, tracks, a, b, f, end):
    """Both lived. Does the one that held show up again, and where?"""
    who = "a" if f["a_speed"] < STILL <= f["b_speed"] else "b" if f["b_speed"] < STILL <= f["a_speed"] else None
    if not who:
        return None
    me, foe = (tracks.of[a], tracks.of[b]) if who == "a" else (tracks.of[b], tracks.of[a])
    hi = min(tracks.n, end + 80)
    A, B = me[end:hi], foe[end:hi]
    if len(A) < 8:
        return None
    seen = in_view(g, A, B)
    again = np.flatnonzero(seen)
    home = np.array([f[f"{who}_x"], f[f"{who}_y"]])
    alive = ~np.isnan(A[:, 0])
    away = np.hypot(*(A[alive, :2] - home).T) if alive.any() else np.array([0.0])
    return {"round": f["round"], "team": f["a_team"] if who == "a" else 5 - f["a_team"], "again_s": float(again[0] * STEP) if len(again) else None,
            "again_away": float(np.hypot(*(A[again[0], :2] - home))) if len(again) else None, "most_away": float(away.max())}


def trades(g, tracks, death):
    """After a kill, when does a teammate of the victim come into view of the killer, and where was that teammate?"""
    out = []
    kills = death.sort("tick").to_dicts()
    for k in kills:
        killer, victim = k["attacker_steamid"], k["user_steamid"]
        if killer not in tracks.of or victim not in tracks.of or k["attacker_team_num"] == k["user_team_num"] or k["weapon"] in GUNS_NOT:
            continue
        i = tracks.at(k["tick"]) + 1
        hi = min(tracks.n, i + 80)
        K = tracks.of[killer][i:hi]
        for sid, track in tracks.of.items():
            if sid == victim or i >= tracks.n or tracks.team[sid][i] != k["user_team_num"]:
                continue
            seen = in_view(g, track[i:hi], K)
            was = in_view(g, track[max(0, i - 8):i], tracks.of[killer][max(0, i - 8):i]).any()
            first = np.flatnonzero(seen)
            revenge = any(x["attacker_steamid"] == sid and x["user_steamid"] == killer and 0 <= x["tick"] - k["tick"] <= 320 for x in kills)
            out.append({"round": k["total_rounds_played"], "team": k["user_team_num"], "place": k["user_last_place_name"], "in_view_before": bool(was),
                        "behind": float(np.hypot(track[i, 0] - k["user_X"], track[i, 1] - k["user_Y"])),
                        "seen_after_s": float(first[0] * STEP) if len(first) else None, "revenge": revenge,
                        "mate_x": float(track[i, 0]), "mate_y": float(track[i, 1]), "mate_z": float(track[i, 2])})
    return out


def holds(ticks):
    """Times when a player stands still with a gun and looks at one place for at least 1.5 s."""
    out = []
    ready = ~pl.any_horizontal([pl.col("active_weapon_name").fill_null("Knife").str.contains(w, literal=True) for w in NOT_READY])
    for (sid, rnd), rows in ticks.with_columns(ready=ready).sort("tick").group_by(["steamid", "total_rounds_played"]):
        d = rows.select(COLS).to_numpy()
        tick, ok = rows["tick"].to_numpy(), rows["ready"].to_numpy() & (d[:, 6] < 15)
        s = 0
        while s < len(d):
            if not ok[s]:
                s += 1
                continue
            e = s + 1
            while e < len(d) and ok[e] and tick[e] - tick[e - 1] == 4 and abs(turn(d[s, 3], d[e, 3])) < 20 and np.hypot(*(d[e, :2] - d[s, :2])) < 24:
                e += 1
            if (e - s) * STEP >= 1.5:
                m = (s + e) // 2
                out.append({"round": rnd, "steamid": sid, "team": rows["team_num"][m], "planted": rows["is_bomb_planted"][m], "place": rows["last_place_name"][m] or "",
                            "weapon": rows["active_weapon_name"][m], "seconds": (e - s) * STEP, "at_tick": int(tick[s]),
                            **{c: float(d[m, i]) for i, c in enumerate("xyz")}, "yaw": float(d[m, 3]), "pitch": float(d[m, 4]), "duck": bool(d[m, 5] > 0.5)})
            s = e
    return out


def one(folder, name):
    start = time.time()
    g = geometry.load(name)
    ticks = pl.read_parquet(folder / "ticks.parquet")
    ticks = ticks.filter(pl.col("team_num").is_in([2, 3]))
    # The parser's own velocity is too high when it skips ticks, so speed comes from the positions.
    ticks = ticks.with_columns(tick=pl.col("tick") - pl.col("tick") % 4).unique(["steamid", "tick"]).sort("steamid", "tick")
    moved = (pl.col("X").diff() ** 2 + pl.col("Y").diff() ** 2).sqrt().over("steamid")
    ticks = ticks.with_columns(speed=pl.when(pl.col("tick").diff().over("steamid") == 4).then(moved / STEP).otherwise(0.0).clip(0, 400).cast(pl.Float32))
    read = lambda e: pl.read_parquet(folder / f"{e}.parquet").filter(~pl.col("is_warmup_period"))
    hurt, death, fire = read("player_hurt"), read("player_death"), read("weapon_fire")
    tracks = Tracks(ticks)
    found, after = fights(g, tracks, hurt, death, fire)
    tables = {"fights": found, "after": after, "trades": trades(g, tracks, death), "holds": holds(ticks)}
    frames = {k: pl.DataFrame(v, infer_schema_length=None).with_columns(demo=pl.lit(folder.name)) for k, v in tables.items() if v}
    return folder.name, frames, time.time() - start


def main():
    p = argparse.ArgumentParser()
    p.add_argument("map")
    p.add_argument("--workers", type=int, default=6)
    p.add_argument("--only", type=int)
    a = p.parse_args()
    root = data_dir() / a.map
    done = sorted(f.parent for f in (root / "parsed").glob("*/ticks.parquet"))[:a.only]
    parts = {}
    with cf.ProcessPoolExecutor(a.workers) as pool:
        for f in cf.as_completed([pool.submit(one, d, a.map) for d in done]):
            name, frames, took = f.result()
            print(f"{name}: {took:.0f} s,", ", ".join(f"{len(v)} {k}" for k, v in frames.items()), flush=True)
            for k, v in frames.items():
                parts.setdefault(k, []).append(v)
    (root / "mined").mkdir(exist_ok=True)
    for k, v in parts.items():
        pl.concat(v, how="diagonal_relaxed").sort("demo").write_parquet(root / "mined" / f"{k}.parquet")


if __name__ == "__main__":
    sys.exit(main())
