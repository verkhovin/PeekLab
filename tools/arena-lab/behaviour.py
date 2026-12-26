"""How pros behave in a fight, as numbers for the bots.

    python behaviour.py de_mirage
"""
import sys
import polars as pl
from mine import MOVING, STILL
from select_demos import data_dir

Q = (.1, .25, .5, .75, .9)


def line(name, s):
    s = s.drop_nulls()
    print(f"{name:58} {len(s):6}  " + "  ".join(f"{s.quantile(q):7.2f}" for q in Q))


def main():
    root = data_dir() / sys.argv[1] / "mined"
    f = pl.read_parquet(root / "fights.parquet").filter(~pl.col("whole") & ~pl.col("blind"))
    sides = []
    for me, foe in (("a", "b"), ("b", "a")):
        sides.append(f.select(speed=f"{me}_speed", foe_speed=f"{foe}_speed", went=f"{me}_went", stop=f"{me}_stop_s", shot=f"{me}_shot_s", off=f"{me}_off",
                              duck=f"{me}_duck", still=f"{me}_still_s", died=f"{me}_died_s", foe_died=f"{foe}_died_s", looks="looks", look="last_look_s", flat="flat"))
    p = pl.concat(sides)
    peek, hold = p.filter((pl.col("speed") >= MOVING) & (pl.col("foe_speed") < STILL)), p.filter((pl.col("speed") < STILL) & (pl.col("foe_speed") >= MOVING))
    demos = f["demo"].n_unique()
    print(f"{demos} demos, {f.select(pl.struct('demo', 'round').n_unique()).item()} rounds, {len(f)} fights. One walks into the view of one who stands still: {len(peek)}\n")
    print(f"{'':58} {'number':>6}  " + "  ".join(f"{int(q * 100):6}%" for q in Q))
    line("Distance between the two, units", f["a_x"].is_not_null().replace_strict({True: 1}, default=1).cast(pl.Float64) * f["flat"])
    line("Peeker: goes on after coming into view, units", peek["went"])
    line("Peeker: stops after, s", peek["stop"])
    line("Peeker: first shot after, s", peek["shot"])
    line("Holder: first shot after, s", hold["shot"])
    line("Holder: crosshair away from the peeker, degrees", hold["off"])
    line("Peeker: crosshair away from the holder, degrees", peek["off"])
    line("Holder: stood still before, s", hold["still"])
    line("Short look before the fight, s", f.filter(pl.col("looks") > 0)["last_look_s"])
    print(f"\nFights after at least one short look: {(f['looks'] > 0).mean():.0%}")
    won = peek.filter(pl.col("died").is_null() != pl.col("foe_died").is_null())
    print(f"Peeker wins against a holder: {won['foe_died'].is_not_null().mean():.0%} of {len(won)}")
    print(f"Holder crouches: {hold['duck'].mean():.0%}, peeker crouches: {peek['duck'].mean():.0%}")
    t = pl.read_parquet(root / "trades.parquet").filter((pl.col("behind") < 600) & ~pl.col("in_view_before"))
    seen = t.filter(pl.col("seen_after_s") < 5)
    print(f"\nA teammate within 600 units of a victim, not in view yet: {len(t)}. In view of the killer within 5 s: {len(seen) / len(t):.0%}, kills the killer: {t['revenge'].mean():.0%}")
    line("Trade: in view after, s", seen["seen_after_s"])
    line("Trade: distance to the victim, units", seen["behind"])
    a = pl.read_parquet(root / "after.parquet")
    print(f"\nBoth live, and they lose sight of each other: {len(a)}. The holder is in view again within 5 s: {a['again_s'].is_not_null().mean():.0%}")
    line("Holder: in view again after, s", a["again_s"])
    line("Holder: then this far from the old place, units", a["again_away"])
    line("Holder: farthest from the old place within 5 s, units", a["most_away"])


if __name__ == "__main__":
    main()
