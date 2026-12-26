"""Check finished arenas with the map model, and compare them with positions from somewhere else.

    python check.py ../../content/arenas/de_mirage [--compare folder]

--compare reads routes of OpenPrefirePrac (https://github.com/lengran/OpenPrefirePrac, maps/<map>/*.txt), which people made by hand.
"""
import argparse, json, pathlib, sys
import numpy as np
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
    g = geometry.load(folder.name)
    for f in sorted(folder.rglob("*.json")):
        s = json.loads(f.read_text(encoding="utf8"))
        for arena in s["arenas"]:
            found = list(problems(g, s["mode"], arena))
            total += len(arena["botSpots"]); bad += len(found)
            still += [b["pos"] for b in arena["botSpots"] if not b["swing"]]
            for x in found:
                print(f"{s['mode']}/{arena['id']}: {x}")
    print(f"{total} bots, {bad} problems")
    if a.compare:
        hand, still = by_hand(a.compare), np.array(still)
        gap = lambda one, many: np.array([np.hypot(*(many - q)[np.abs(many[:, 2] - q[2]) < 50][:, :2].T).min(initial=1e9) for q in one])
        for name, d in (("our standing bots near one placed by hand", gap(still, hand)), ("bots placed by hand near one of ours", gap(hand, still))):
            print(f"{name}: within 60 units {np.mean(d < 60):.0%}, within 120 units {np.mean(d < 120):.0%} of {len(d)}")
    return bad > 0


if __name__ == "__main__":
    sys.exit(main())
