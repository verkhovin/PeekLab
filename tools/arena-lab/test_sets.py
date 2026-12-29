"""No tool may lose the work of people. It needs no map data: python test_sets.py"""
import json, pathlib, sys, tempfile
import sets

PLAN = {"name": "Mirage", "author": "me", "map": "de_x"}


def main():
    failed = 0

    def check(name, now, expected):
        nonlocal failed
        failed += now != expected
        print("ok" if now == expected else "FAILED", name, "" if now == expected else f": {now}, expected {expected}")

    def stops(name, do):
        try:
            do(); stopped = False
        except SystemExit:
            stopped = True
        check(name, stopped, True)

    now = lambda file: {x["id"]: x["v"] for x in sets.read(file)["arenas"]}
    make = lambda **values: [{"id": i.replace("_", "-"), "v": v} for i, v in values.items()]
    with tempfile.TemporaryDirectory() as folder:
        folder = pathlib.Path(folder); sets.MINE, sets.HERE, sets.data_dir = folder / "mine", folder / "lab", lambda: folder / "data"
        file, test = folder / "x-hold.json", sets.test_set("de_x", "hold")
        check("a new set", (sets.add(file, PLAN, "hold", make(a=1, b=1)), now(file)), ((["a", "b"], [], []), {"a": 1, "b": 1}))
        check("one that is there stays", (sets.add(file, PLAN, "hold", make(a=2, c=2)), now(file)), ((["c"], [], ["a"]), {"a": 1, "b": 1, "c": 2}))
        check("one that is named is replaced, in its place", (sets.add(file, PLAN, "hold", make(b=3), ["b"]), list(now(file).items())), (([], ["b"], []), [("a", 1), ("b", 3), ("c", 2)]))
        text = {**sets.read(file), "name": "Mine", "extra": 1}; sets.write(file, text); sets.add(file, PLAN, "hold", make(d=1))
        check("name and other fields of the set stay", {k: v for k, v in sets.read(file).items() if k != "arenas"}, {k: v for k, v in text.items() if k != "arenas"})
        check("there is a copy from before", bool(list((folder / "data/de_x/before").glob("x-hold-*.json"))), True)
        sets.to_test(test, PLAN, "hold", make(a=1), False)
        check("test arenas have their own IDs", now(test), {"test-a": 1})
        stops("a test arena is not replaced by itself", lambda: sets.to_test(test, PLAN, "hold", make(a=5, e=5), False))
        check("but the new one arrives", now(test), {"test-a": 1, "test-e": 5})
        sets.to_test(test, PLAN, "hold", make(a=6), True)
        check("with --replace it is", now(test), {"test-a": 6, "test-e": 5})
        stops("an arena that does not exist", lambda: sets.pick(test, ["test-z"]))

        content = folder / "content/de_x/hold/x-hold.json"; sets.write(content, {**text, "arenas": make(a=1, b=1)}); sets.write(folder / "lab/plans/de_x.json", PLAN)
        sets.built_in = lambda name, mode: content
        def run(*words):
            sys.argv = ["sets.py", "de_x", "hold", *words]; sets.main()
        run("publish", "a", "test-e")
        check("publish takes the test arenas as they are, and leaves the others alone", now(content), {"a": 6, "b": 1, "e": 5})
        run("test", "b")
        check("a built-in arena can go to the test set", now(test), {"test-a": 6, "test-e": 5, "test-b": 1})
        before = content.read_bytes(); stops("publish of something that is not there", lambda: run("publish", "b", "z"))
        check("changes nothing", content.read_bytes() == before, True)
        sets.write(sets.MINE / "drafts/x-hold.json", {}); stops("unsaved changes in the editor stop it", lambda: run("publish", "b"))
        check("and change nothing", content.read_bytes() == before, True)
    print(f"{failed} failed")
    return bool(failed)


if __name__ == "__main__":
    sys.exit(main())
