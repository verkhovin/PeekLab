"""Checks geometry.py against known places. Run: python test_geometry.py
The bot and player places come from the first arenas, which were made and tested by hand in the game."""
import json, pathlib, subprocess, sys
import numpy as np
import geometry

REPO = pathlib.Path(__file__).resolve().parents[2]
BY_HAND = "f219d07"  # The last commit that has them
failures = []


def git(*args):
    return subprocess.run(["git", "-C", str(REPO), *args], capture_output=True, text=True, check=True, encoding="utf-8").stdout


def check(name, ok):
    print("ok  " if ok else "FAIL", name)
    if not ok:
        failures.append(name)


def share(name, values, at_least=None):
    text = f"{name}: {values.sum()}/{len(values)} ({100 * values.mean():.0f}%)"
    check(text, values.mean() >= at_least) if at_least else print("    ", text)


g = geometry.load("de_mirage")
arenas = []
for path in git("ls-tree", "-r", "--name-only", BY_HAND, "content/arenas/de_mirage").split():
    pack = json.loads(git("show", f"{BY_HAND}:{path}"))
    arenas += [(pack["mode"], arena) for arena in pack["arenas"]]

if arenas:
    spots = [(mode, arena["id"], spot) for mode, arena in arenas for spot in arena["botSpots"]]
    pos = np.array([s["pos"] for _, _, s in spots], float)
    crouch = np.array([s["stance"] == "crouch" for _, _, s in spots])
    stand = np.where(crouch, g.can_stand(pos, crouch=True), g.can_stand(pos))
    drop = np.abs(g.floor(pos) - pos[:, 2])
    share("bot spots with room for the hull", stand, 0.9)
    share("bot spots with floor within 4 units", drop <= 4, 0.9)
    share("bot spots with floor within 18 units", drop <= 18)
    for (mode, arena, s), ok, d in zip(spots, stand, drop):
        if not ok or not d <= 4:
            print(f"       {mode}/{arena}/{s['id']} {s['pos']} stand={ok} floor off by {d:.1f}")
    spawns = np.array([a["playerSpawns"][0]["pos"] for _, a in arenas], float)
    share("player spawns with room and floor", g.can_stand(spawns) & (np.abs(g.floor(spawns) - spawns[:, 2]) <= 4))

    for mode in ("repeek", "hold", "clear"):
        hidden = []
        for m, arena in arenas:
            if m != mode:
                continue
            start = arena["playerSpawns"][0]["pos"]
            for s in arena["botSpots"]:
                if s["swing"] is None:
                    seen = g.sees(start, s["pos"], crouch_b=s["stance"] == "crouch")[0]
                    hidden.append(not seen)
                    if seen and mode == "repeek":
                        print(f"       seen from the start: {arena['id']}/{s['id']}")
        if hidden:
            share(f"{mode}: still bot spots hidden from the start", np.array(hidden))

t_spawn, ct_spawn = np.array([1216.0, -115, -160]), np.array([-1776.0, -1800, -260])
for p in (t_spawn, ct_spawn):
    p[2] = g.floor(p)[0]
up = np.array([0, 0, 64.0])
check("both spawns have a floor", np.isfinite([t_spawn[2], ct_spawn[2]]).all())
check("T spawn does not see CT spawn", not g.sees(t_spawn, ct_spawn)[0] and not g.sees(ct_spawn, t_spawn)[0])
check("a player sees a place 100 units away at T spawn", g.sees(t_spawn, t_spawn + [-100, 0, 0])[0])
check("nobody sees through the floor", not g.visible(t_spawn + up, t_spawn - up)[0])
check("open floor at T spawn can be walked", g.can_walk(t_spawn, t_spawn + [-100, 0, 0])[0])
check("T spawn to CT spawn is not a straight walk", not g.can_walk(t_spawn, ct_spawn)[0])
check("no standing inside the floor", not g.can_stand(t_spawn - [0, 0, 30])[0])
check("no floor high in the air", np.isnan(g.floor(t_spawn + [0, 0, 250])[0]))

print(f"{len(failures)} failed")
sys.exit(bool(failures))
