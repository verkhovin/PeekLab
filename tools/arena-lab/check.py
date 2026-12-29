"""Check finished arenas with the map model, and compare them with positions from somewhere else.

    python check.py ../../content/arenas/de_mirage [--compare folder]

--compare reads routes of OpenPrefirePrac (https://github.com/lengran/OpenPrefirePrac, maps/<map>/*.txt), which people made by hand.
"""
import argparse, concurrent.futures as cf, functools, json, pathlib, sys
import numpy as np
import fairness
import geometry


def feet(points):
    return np.array(points, float) + [0, 0, 1]


def problems(g, mode, a):
    you, bots = feet([a["playerSpawns"][0]["pos"]]), a["botSpots"]
    at, crouch = feet([b["pos"] for b in bots]), np.array([b["stance"] == "crouch" for b in bots])
    if not g.can_stand(you)[0]:
        yield "no room for the player"
    for b, ok, z, p in zip(bots, g.can_stand(at, crouch=False) | (crouch & g.can_stand(at, crouch=True)), g.floor(at + [0, 0, 6]), at):
        if not ok:
            yield f"{b['id']}: no room"
        if np.isnan(z) or abs(z - p[2]) > 6:
            yield f"{b['id']}: not on the floor"
    for b, seen in zip(bots, g.sees(you, at, False, crouch) | g.sees(at, you, crouch, False)):
        if seen:
            yield f"{b['id']}: in view at the start"
    for b, seen in zip(bots, g.shows(you, at, crouch, [b["yaw"] for b in bots])):
        if seen:
            yield f"{b['id']}: a part of the body is in view at the start"
    yield from unfair(g, mode, a)
    line = np.vstack([you, feet([z["pos"] for z in a["route"]])]) if a["route"] else you
    if a["route"]:
        line = np.vstack([p + (q - p) * t for p, q in zip(line[:-1], line[1:]) for t in np.linspace(0, 1, 40)])
        line[:, 2] = np.where(np.isnan(z := g.floor(line + [0, 0, 20])), line[:, 2], z)
    for b, p in zip(bots, at):
        if not b["swing"]:
            if a["route"] and not g.surely_sees(line, p, False, b["stance"] == "crouch").any():
                yield f"{b['id']}: never in view from the route"
            continue
        r = np.radians(b["yaw"] + (90 if b["swing"]["directions"][0] == "left" else -90))
        out = p + np.array([np.cos(r), np.sin(r), 0]) * np.arange(8, b["swing"]["maxDistance"] + 1, 4)[:, None]
        if not g.can_walk(p, out[-1] if abs(out[-1][2] - p[2]) < 1 else p)[0]:
            end = out[-1].copy(); end[2] = g.floor(end + [0, 0, 20])[0]
            if np.isnan(end[2]) or not g.can_walk(p, end)[0]:
                yield f"{b['id']}: the way of the swing is blocked"
        out[:, 2] = np.where(np.isnan(z := g.floor(out + [0, 0, 20])), out[:, 2], z)
        seen = g.surely_sees(np.repeat(line, len(out), 0), np.tile(out, (len(line), 1)))
        if not seen.any():
            yield f"{b['id']}: the swing never comes into view"


def never_seen(g, start, yaw, bots):
    """The bots that stay hidden on the best swing to the side: the one that brings the most of them into view."""
    best = None
    for way in range(0, 360, 15):
        if not fairness.SIDEWAYS - 2 <= abs((way - yaw + 180) % 360 - 180) <= 182 - fairness.SIDEWAYS:
            continue
        line = start + fairness.turn(way) * np.arange(0, fairness.SWING + 1, 5)[:, None]
        line = line[np.logical_and.accumulate(g.can_walk(np.broadcast_to(start, line.shape), line))]
        if not len(line):
            continue
        line = fairness.on_floor(g, line, start[2])
        hidden = {b["id"] for b in bots
                  if fairness.in_view_from(g, line, np.array(b["pos"], float), b["stance"] == "crouch", b["jitterRadius"]) is None}
        if best is None or len(hidden) < len(best):
            best = hidden
    return {b["id"] for b in bots} if best is None else best


def unfair(g, mode, a):
    """What a player who moves would notice. See fairness.py."""
    up = [0, 0, 1]
    start, bots = np.array(a["playerSpawns"][0]["pos"], float), a["botSpots"]
    at = lambda b: np.array(b["pos"], float)
    given_away = lambda b, places: g.shows(places + up, np.broadcast_to(at(b) + up, places.shape), b["stance"] == "crouch", b["yaw"]).any()
    if mode == "hold":
        places = fairness.area(g, start, a["overrides"].get("areaRadius", 150))
        for b in bots:
            if given_away(b, places):
                yield f"{b['id']}: can be seen from the area before it swings"
    if mode == "repeek":
        # The edge of the cover is near the crosshair, so only one side has to be open.
        eye, yaw = start + [0, 0, geometry.EYE], a["playerSpawns"][0]["yaw"]
        ahead = lambda side: np.array([fairness.turn(yaw + side * o) for o in (10, 20, 30)]) * (fairness.OPEN_LEAST - 10)
        if not any(g.visible(np.broadcast_to(eye, (3, 3)), eye + ahead(side)).sum() >= 2 for side in (1, -1)):
            yield "the player looks at a wall at the start"
        hidden = never_seen(g, start, a["playerSpawns"][0]["yaw"], bots)
        for b in bots:
            if b["id"] in hidden:
                yield f"{b['id']}: not in view on the swing that shows the most bots"
            if np.hypot(*(at(b) - start)[:2]) < fairness.NEAREST:
                yield f"{b['id']}: too close"
    if mode == "clear":
        corners = np.vstack([start, [z["pos"] for z in a["route"]]])
        length = np.hypot(*np.diff(corners, axis=0)[:, :2].T)
        reach = np.cumsum(length)
        along = np.arange(0, reach[-1], 10)
        line = fairness.on_floor(g, np.column_stack([np.interp(along, [0, *reach], corners[:, k]) for k in range(3)]))
        walk, by_id = fairness.beside(g, line), {b["id"]: b for b in bots}
        for m, zone in zip(reach, a["route"]):
            called = [by_id[i] for i in zone["activates"] if by_id[i]["swing"]]
            for b in called:
                # Only those with the same waits come together, and then the one with the shorter way starts later.
                longest = max(c["swing"]["maxDistance"] for c in called if all(c["swing"][k] == b["swing"][k] for k in ("minDelayMs", "maxDelayMs")))
                before = along <= fairness.walked_before(m, b["swing"]["maxDelayMs"], longest - b["swing"]["maxDistance"])
                if given_away(b, walk[:, before].reshape(-1, 3)):
                    yield f"{b['id']}: can be seen from the route before it swings"
        seen = {b["id"]: v for b in bots if not b["swing"] and (v := fairness.first_view(g, line, along, at(b), b["stance"] == "crouch"))}
        if (n := fairness.crowd([v[0] for v in seen.values()])) > fairness.CROWD + (0 < a["overrides"].get("botCount", 0) < len(bots)):  # When only some of them play, one more is fine
            yield f"{n} standing bots come into view within {fairness.WINDOW} units"
        for i, v in seen.items():
            if not fairness.covered(g, at(by_id[i]), by_id[i]["stance"] == "crouch", v[1]):
                yield f"{i}: stands in the open"


@functools.cache
def loaded(name):
    return geometry.load(name)


def look_at(job):
    name, mode, arena = job
    return mode, arena, list(problems(loaded(name), mode, arena))


def by_hand(folder):
    out = []
    for f in pathlib.Path(folder).glob("*.txt"):
        for row in f.read_text(encoding="utf8").splitlines():
            v = row.split()
            if len(v) >= 7 and v[6] in ("True", "False"):
                out.append([float(x) for x in v[:3]])
    return np.array(out)


def main():
    p = argparse.ArgumentParser()
    p.add_argument("folder"); p.add_argument("--compare")
    a = p.parse_args()
    folder, bad, total, still = pathlib.Path(a.folder), 0, 0, []
    sets = [json.loads(f.read_text(encoding="utf8")) for f in sorted(folder.rglob("*.json"))]
    loaded(folder.name)  # Exports the map when it is missing, once
    with cf.ProcessPoolExecutor(6) as pool:
        for mode, arena, found in pool.map(look_at, [(folder.name, s["mode"], x) for s in sets for x in s["arenas"]]):
            total += len(arena["botSpots"]); bad += len(found)
            still += [b["pos"] for b in arena["botSpots"] if not b["swing"]]
            for x in found:
                print(f"{mode}/{arena['id']}: {x}")
    print(f"{total} bots, {bad} problems")
    if a.compare:
        hand, still = by_hand(a.compare), np.array(still)
        gap = lambda one, many: np.array([np.hypot(*(many - q)[np.abs(many[:, 2] - q[2]) < 50][:, :2].T).min(initial=1e9) for q in one])
        for name, d in (("our standing bots near one placed by hand", gap(still, hand)), ("bots placed by hand near one of ours", gap(hand, still))):
            print(f"{name}: within 60 units {np.mean(d < 60):.0%}, within 120 units {np.mean(d < 120):.0%} of {len(d)}")
    return bad > 0


if __name__ == "__main__":
    sys.exit(main())
