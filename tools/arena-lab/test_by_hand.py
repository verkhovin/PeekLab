"""The work of people in the editor must survive every build. It needs no map data: python test_by_hand.py"""
import json, pathlib, sys, tempfile
import build, by_hand


class World:
    """A test set and a built-in set, built the way peeks.py does it."""
    def __init__(self, folder):
        f = pathlib.Path(folder)
        self.sets = {"built-in": (f / "in.json", f / "in-record.json", ""), "test": (f / "test.json", f / "test-record.json", "test-")}
        self.decisions, self.cards = {"peeks": []}, {}

    def take(self):
        return by_hand.take_over(self.decisions, "m", [(k, *v) for k, v in self.sets.items()])

    def build(self, label):
        file, record, prefix = self.sets[label]
        self.take()
        made = by_hand.arenas(self.decisions, [{"id": prefix + i, "v": v} for i, v in self.cards.items()], prefix)
        made = build.keep_work_of_people(file, "m", "repeek", made, by_hand.given_up(self.decisions, file, label, prefix), record)
        file.write_text(json.dumps({"arenas": made}))
        return self.now(label)

    def now(self, label):
        return {x["id"].removeprefix(self.sets[label][2]): x["v"] for x in json.loads(self.sets[label][0].read_text())["arenas"]}

    def edit(self, label, **values):
        """What a person does in the editor. None deletes an arena."""
        file, _, prefix = self.sets[label]
        file.write_text(json.dumps({"arenas": [{"id": prefix + i, "v": v} for i, v in {**self.now(label), **values}.items() if v is not None]}))


def main():
    failed = 0

    def check(name, now, expected):
        nonlocal failed
        failed += now != expected
        print("ok" if now == expected else "FAILED", name, "" if now == expected else f": {now}, expected {expected}")

    with tempfile.TemporaryDirectory() as folder:
        w = World(folder); w.cards = {"a": 1, "b": 1, "c": 1}
        check("cards become arenas", w.build("test"), {"a": 1, "b": 1, "c": 1})
        check("nothing to take over", w.take(), [])
        w.edit("test", a=2, b=None, mine=5); w.cards["c"] = 9
        check("a change, a deletion and a new arena stay, and a new card arrives", w.build("test"), {"a": 2, "c": 9, "mine": 5})
        check("they reach the built-in set", w.build("built-in"), {"a": 2, "c": 9, "mine": 5})
        w.cards = {"a": 7, "b": 7, "c": 7}
        check("new cards do not replace them", (w.build("built-in"), w.build("test")), ({"a": 2, "c": 7, "mine": 5},) * 2)
        w.edit("test", a=3)
        check("a second change counts too", (w.build("test")["a"], w.build("built-in")["a"]), (3, 3))
        w.sets["test"][0].unlink()
        check("a lost test set comes back with the changes", w.build("test"), {"a": 3, "c": 7, "mine": 5})
        w.edit("built-in", c=8)
        check("a change in the built-in set stays, and reaches the test set", (w.build("built-in")["c"], w.build("test")["c"]), (8, 8))
        del w.cards["a"]; w.cards["d"] = 1
        check("a dropped card does not take the work with it", w.build("built-in"), {"d": 1, "c": 8, "a": 3, "mine": 5})
        w.edit("built-in", c=10); w.edit("test", c=11)
        try:
            w.take(); stopped = False
        except ValueError:
            stopped = True
        check("two different changes of one arena stop the build", stopped, True)
    with tempfile.TemporaryDirectory() as folder:
        w = World(folder); w.cards = {"a": 1, "b": 1}
        w.build("test"); w.edit("test", a=2, b=None); w.take()
        for e in w.decisions["byHand"].values():
            e["use"] = "card"
        check("a person can ask for the card again", w.build("test"), {"a": 1, "b": 1})
        w.edit("test", a=4)
        check("and change it again", (w.build("test"), w.build("built-in")), ({"a": 4, "b": 1},) * 2)
        del w.cards["b"]; w.build("test"); w.cards["b"] = 1
        check("what the builder took away itself can come back", w.build("test"), {"a": 4, "b": 1})
    print(f"{failed} failed")
    return bool(failed)


if __name__ == "__main__":
    sys.exit(main())
