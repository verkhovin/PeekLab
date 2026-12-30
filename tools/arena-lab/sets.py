"""Arena sets as files. The arena in a set is the master copy, with everything that people changed in the editor: no tool replaces or
removes one that nobody named.

    python sets.py de_mirage clear test ramp            Copies a built-in arena into your test set, to change and play it there
    python sets.py de_mirage clear publish ramp short   Copies these from the test set into the built-in set, exactly as they are

Cards get into the test set with "test" of peeks.py, holds.py and clears.py.
"""
import argparse, json, pathlib, shutil, sys, time
from select_demos import data_dir

HERE = pathlib.Path(__file__).parent
MINE = pathlib.Path.home() / ".peeklab" / "data"
if not MINE.exists() and (old := pathlib.Path.home() / "PeekLab-data").exists():
    MINE = old  # Of version 0.2.0 or older. PeekLab moves it at its next start
PREFIX = "test-"  # Results are counted by arena ID, so the same arena has another ID in the test set


def read(path):
    return json.loads(pathlib.Path(path).read_text(encoding="utf8"))


def write(path, what, indent=1):
    path = pathlib.Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(what, indent=indent, ensure_ascii=False) + "\n", encoding="utf8", newline="\n")


def built_in(name, mode, content=HERE / "../../content/arenas"):
    return pathlib.Path(content) / name / mode / f"{name.split('_', 1)[1]}-{mode}.json"


def test_set(name, mode):
    return MINE / "arenas" / name / mode / f"{name.split('_', 1)[1]}-{mode}-test.json"


def add(file, plan, mode, arenas, replace=()):
    """Adds arenas to a set, and makes the set if there is none. One that is there already stays, unless its ID is in replace.
    Returns the IDs that were added, replaced and kept."""
    file = pathlib.Path(file)
    if (draft := MINE / "drafts" / f"{file.stem}.json").exists():
        sys.exit(f"{file.stem} has changes in the editor that are not saved. The person has to save or discard them first ({draft})")
    test = file.stem.endswith("-test")
    title = f"{plan['name']} {'Re-peek' if mode == 'repeek' else mode.capitalize()} test" if test else plan["name"]
    old = read(file) if file.exists() else {"formatVersion": 1, "id": file.stem, "name": title, "author": plan["author"], "map": plan["map"], "mode": mode, "arenas": []}
    there = {x["id"] for x in old["arenas"]}
    new = {x["id"]: x for x in arenas if x["id"] not in there or x["id"] in replace}
    if new:
        if file.exists():
            folder = data_dir() / plan["map"] / "before"
            folder.mkdir(parents=True, exist_ok=True)
            shutil.copy2(file, folder / f"{file.stem}-{time.strftime('%Y%m%d-%H%M%S')}.json")
        write(file, {**old, "arenas": [new.get(x["id"], x) for x in old["arenas"]] + [x for i, x in new.items() if i not in there]}, indent=2)  # Like the editor, so that a small change stays small in Git
    return [i for i in new if i not in there], [i for i in new if i in there], [x["id"] for x in arenas if x["id"] not in new]


def to_test(file, plan, mode, arenas, replace):
    """The person may have changed an arena in the test set, so it is only replaced when that was asked for."""
    arenas = [{**x, "id": PREFIX + x["id"]} for x in arenas]
    added, replaced, kept = add(file, plan, mode, arenas, [x["id"] for x in arenas] if replace else ())
    show(file, added, replaced)
    if kept:
        sys.exit(f"KEPT {' '.join(kept)}: in the test set already, maybe with changes of a person. --replace loses those")


def show(file, added, replaced):
    print(f"{pathlib.Path(file).resolve()}\n  added: {' '.join(added) or '-'}\n  replaced: {' '.join(replaced) or '-'}")


def pick(file, ids):
    there = {x["id"]: x for x in read(file)["arenas"]} if pathlib.Path(file).exists() else {}
    if missing := [i for i in ids if i not in there]:
        sys.exit(f"Not in {file}: {' '.join(missing)}. There are: {' '.join(there) or 'none'}")
    return [there[i] for i in ids]


def main():
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    a.add_argument("map"); a.add_argument("mode", choices=["repeek", "hold", "clear"]); a.add_argument("what", choices=["test", "publish"]); a.add_argument("ids", nargs="+")
    a.add_argument("--replace", action="store_true", help="test: also when the arena is in the test set already")
    a = a.parse_args(); plan = read(HERE / "plans" / f"{a.map}.json")
    if a.what == "test":
        return to_test(test_set(a.map, a.mode), plan, a.mode, pick(built_in(a.map, a.mode), a.ids), a.replace)
    arenas = [{**x, "id": x["id"].removeprefix(PREFIX)} for x in pick(test_set(a.map, a.mode), [PREFIX + i.removeprefix(PREFIX) for i in a.ids])]
    file = built_in(a.map, a.mode)
    added, replaced, _ = add(file, plan, a.mode, arenas, [x["id"] for x in arenas])
    show(file, added, replaced)


if __name__ == "__main__":
    main()
