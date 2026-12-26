"""Choose recent pro demos of one map from an open dataset on Hugging Face.

    python select_demos.py de_mirage --count 40 --events "IEM Rio 2026,PGL Bucharest 2026"

Writes demos.json, with the size of every file, before anything large is downloaded.
"""
import argparse, concurrent.futures as cf, json, os, pathlib, urllib.request
import pyarrow.parquet as pq

REPO = "blanchon/opencs2_dataset_demo"
API, FILES = f"https://huggingface.co/api/datasets/{REPO}", f"https://huggingface.co/datasets/{REPO}/resolve/main/"
COLUMNS = ["file_name", "match_id", "event", "team1", "team2", "match_date", "map_name", "patch_version", "rounds_played"]


def data_dir():
    return pathlib.Path(os.environ.get("ARENA_LAB_DATA", pathlib.Path.home() / "arena-lab-data"))


def get(url, timeout=60):
    return urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "arena-lab"}), timeout=timeout)


def size(name):
    return int(urllib.request.urlopen(urllib.request.Request(FILES + name, method="HEAD", headers={"User-Agent": "arena-lab"}), timeout=60).headers["Content-Length"])


def main():
    p = argparse.ArgumentParser()
    p.add_argument("map")
    p.add_argument("--count", type=int, default=24)
    p.add_argument("--events", default="", help="only these events, separated by commas. Without it, most demos are from small events")
    p.add_argument("--per-team", type=int, default=5, help="most demos with the same team, so that no team decides the result")
    a = p.parse_args()
    out = data_dir() / a.map
    (out / "index").mkdir(parents=True, exist_ok=True)
    with get(API) as r:
        names = [f["rfilename"] for f in json.load(r)["siblings"] if f["rfilename"].startswith("data/") and f["rfilename"].endswith(".parquet")]

    def index(name):
        path = out / "index" / pathlib.Path(name).name
        if not path.exists():
            with get(FILES + name) as r:
                path.write_bytes(r.read())
        return pq.read_table(path, columns=COLUMNS).to_pylist()

    with cf.ThreadPoolExecutor(8) as pool:
        rows = [r for part in pool.map(index, names) for r in part if r["map_name"] == a.map]
    rows = list({r["file_name"]: r for r in rows}.values())
    events = {e.strip().lower() for e in a.events.split(",") if e.strip()}
    if events:
        rows = [r for r in rows if r["event"].lower() in events]
    rows.sort(key=lambda r: r["match_date"], reverse=True)
    chosen, used = [], {}
    for r in rows:
        if len(chosen) == a.count or max(used.get(r["team1"], 0), used.get(r["team2"], 0)) >= a.per_team:
            continue
        for t in (r["team1"], r["team2"]):
            used[t] = used.get(t, 0) + 1
        chosen.append(r)
    with cf.ThreadPoolExecutor(8) as pool:
        for r, n in zip(chosen, pool.map(size, [r["file_name"] for r in chosen])):
            r["bytes"], r["match_date"] = n, str(r["match_date"])
    (out / "demos.json").write_text(json.dumps(chosen, indent=1), encoding="utf8")
    (out / "all.json").write_text(json.dumps([{**r, "match_date": str(r["match_date"])} for r in rows]), encoding="utf8")
    for r in chosen:
        print(r["match_date"][:10], r["patch_version"], f"{r['bytes'] / 1e6:5.0f} MB", r["event"], "|", r["team1"], "-", r["team2"])
    print(f"{len(rows)} demos of {a.map}, {len(chosen)} chosen, {sum(r['bytes'] for r in chosen) / 1e9:.1f} GB")


if __name__ == "__main__":
    main()
