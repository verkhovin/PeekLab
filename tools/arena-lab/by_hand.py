"""What people change in the editor counts more than a card. Their work is taken over into peeks/<map>.json, or holds/<map>.json, which is in Git,
and from then on every build uses it: also when they changed the test set and the built-in set is built.
"""
import json, pathlib, shutil, time
from build import fingerprint


def read(path):
    return json.loads(pathlib.Path(path).read_text(encoding="utf8"))


def take_over(decisions, name, sets, mode="repeek"):
    """sets: (label, arena set, record of what the builder made, prefix of its arena IDs) of each set. Changes decisions["byHand"]:
    for each arena the last version of a person, or that they deleted it, and which version of each set was taken over already.
    Returns what is new, as text."""
    by_hand, found = decisions.setdefault("byHand", {}), {}
    for label, file, record, prefix in sets:
        if not pathlib.Path(file).exists():
            continue  # The whole set is gone, which says nothing about one arena
        built = {k.split("/")[2]: v for k, v in read(record).items() if k.startswith(f"{name}/{mode}/")} if pathlib.Path(record).exists() else {}
        arenas = {x["id"]: x for x in read(file)["arenas"]}
        for i in [*arenas, *(i for i in built if i not in arenas)]:
            now, base = fingerprint(arenas[i]) if i in arenas else "deleted", i.removeprefix(prefix)
            if now != built.get(i) and now != by_hand.get(base, {}).get("taken", {}).get(label):
                found.setdefault(base, []).append((label, now, {**arenas[i], "id": base} if i in arenas else None))
    for base, versions in found.items():
        if any(v[2] != versions[0][2] for v in versions):
            raise ValueError(f"{base} was changed by hand in both the test set and the built-in set, in different ways. Ask which one counts")
    for base, versions in found.items():
        entry = by_hand.setdefault(base, {"taken": {}})
        entry["arena"], entry["use"] = versions[0][2], "deleted" if versions[0][2] is None else "hand"
        entry["taken"].update({label: now for label, now, _ in versions})
    return [f"{base}: {'deleted' if v[0][2] is None else 'changed or added'} by hand in the {v[0][0]} set" for base, v in found.items()]


def arenas(decisions, made, prefix):
    """The arenas of the cards, with the work of people in their place."""
    by_hand, out = decisions.get("byHand", {}), []
    mine = lambda e: {**e["arena"], "id": prefix + e["arena"]["id"]}
    for x in made:
        e = by_hand.get(x["id"].removeprefix(prefix), {"use": "card"})
        if e["use"] != "deleted":
            out.append(mine(e) if e["use"] == "hand" else x)
    ids = {x["id"] for x in made}
    return out + [mine(e) for i, e in by_hand.items() if e["use"] == "hand" and prefix + i not in ids]


def given_up(decisions, file, label, prefix, mode="repeek"):
    """Arenas where a person asked for the card instead of their own version. Only the version that was taken over may go."""
    now = {x["id"]: fingerprint(x) for x in read(file)["arenas"]} if pathlib.Path(file).exists() else {}
    return [f"{mode}/{prefix}{i}" for i, e in decisions.get("byHand", {}).items() if e["use"] == "card" and now.get(prefix + i, "deleted") == e["taken"].get(label)]


def back_up(file, folder):
    """A copy of a set before it is written again."""
    if pathlib.Path(file).exists():
        folder.mkdir(parents=True, exist_ok=True)
        shutil.copy2(file, folder / f"{pathlib.Path(file).stem}-{time.strftime('%Y%m%d-%H%M%S')}.json")
