"""Download the demos in demos.json one by one, keep small tables, and delete each demo again.

    python download.py de_mirage --workers 3

Can be stopped and started again: demos that are done are skipped.
"""
import argparse, concurrent.futures as cf, json, pathlib, shutil, traceback
import polars as pl
from demoparser2 import DemoParser
from select_demos import FILES, data_dir, get

EVERY = 4  # Of 64 ticks per second. 62 ms is enough to see a peek.
FIELDS = ["X", "Y", "Z", "pitch", "yaw", "health", "is_alive", "team_num", "duck_amount",
          "active_weapon_name", "is_scoped", "flash_duration", "is_walking", "last_place_name", "total_rounds_played", "is_warmup_period",
          "is_freeze_period", "is_bomb_planted"]
EVENTS = ["player_death", "player_hurt", "weapon_fire", "round_freeze_end", "round_end", "bomb_planted", "bomb_defused"]
AT_EVENT = ["X", "Y", "Z", "pitch", "yaw", "duck_amount", "team_num", "last_place_name", "is_scoped", "flash_duration"]


def parse(demo, out):
    parser = DemoParser(str(demo))
    last = parser.parse_event("round_end")["tick"].max()
    ticks = pl.from_pandas(parser.parse_ticks(FIELDS, ticks=list(range(0, int(last) + 64, EVERY))))
    ticks = ticks.filter(pl.col("is_alive") & ~pl.col("is_warmup_period") & ~pl.col("is_freeze_period")).drop("is_alive", "is_warmup_period", "is_freeze_period")
    ticks = ticks.with_columns(pl.col(pl.Float64).cast(pl.Float32), pl.col("steamid").cast(pl.Utf8))
    ticks = ticks.with_columns(pl.col("team_num").cast(pl.UInt32), pl.col("health").cast(pl.Int32))  # Decimal numbers when a player was missing for a moment
    out.mkdir(parents=True, exist_ok=True)
    for name, table in parser.parse_events(EVENTS, player=AT_EVENT, other=["total_rounds_played", "is_warmup_period", "is_bomb_planted"]):
        pl.from_pandas(table).write_parquet(out / f"{name}.parquet")
    # Last, because this file says that the demo is done.
    ticks.write_parquet(out / "ticks.parquet")
    return len(ticks)


def one(row, root):
    name = pathlib.Path(row["file_name"]).stem
    out, demo = root / "parsed" / f"{row['match_id']}-{name}", root / "raw" / f"{row['match_id']}-{name}.dem"
    if (out / "ticks.parquet").exists():
        return f"{name}: already done"
    demo.parent.mkdir(exist_ok=True)
    try:
        if not demo.exists() or demo.stat().st_size != row["bytes"]:
            with get(FILES + row["file_name"]) as r, open(demo, "wb") as f:
                shutil.copyfileobj(r, f, 1 << 20)
        with open(demo, "rb") as f:
            if f.read(8) != b"PBDEMS2\0":
                return f"{name}: FAILED, this is not a CS2 demo"
        rows = parse(demo, out)
        demo.unlink()
        return f"{name}: {rows} rows"
    except Exception as e:
        traceback.print_exc()
        return f"{name}: FAILED, {e}"


if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("map")
    p.add_argument("--workers", type=int, default=3)
    p.add_argument("--only", type=int, help="only the first n demos")
    a = p.parse_args()
    root = data_dir() / a.map
    rows = json.loads((root / "demos.json").read_text(encoding="utf8"))[:a.only]
    with cf.ProcessPoolExecutor(a.workers) as pool:
        for i, f in enumerate(cf.as_completed([pool.submit(one, r, root) for r in rows]), 1):
            print(f"{i}/{len(rows)}", f.result(), flush=True)
