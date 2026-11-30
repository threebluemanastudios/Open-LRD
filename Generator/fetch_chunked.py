#!/usr/bin/env python3
"""Chunked, resumable fetch for large splits (DROP).

Each chunk of CHUNK rows is written to Generator/sources/parts/<dataset>-<config>-<split>-<start>.jsonl
with a sidecar .meta.json (row count, SHA-256). A chunk whose file and sidecar both verify is skipped on
re-run, so an interrupted run resumes without re-downloading. `combine` checks every chunk, requires the
chunks to be contiguous and to match the server's row count, then writes the joined JSONL.

Usage:
  python3 Generator/fetch_chunked.py fetch   <name>   # download missing or unverified chunks
  python3 Generator/fetch_chunked.py combine <name>   # verify all chunks and write sources/<name>.jsonl
"""
import concurrent.futures, hashlib, json, os, sys, time
import urllib.error, urllib.parse, urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
PARTS = os.path.join(HERE, "sources", "parts")
BASE = "https://datasets-server.huggingface.co"
CHUNK = 2000
PAGE = 100
JOBS = {
    "drop": ("ucinlp/drop", [("default", "train"), ("default", "validation")]),
}

def get_json(url, tries=8):
    for attempt in range(tries):
        try:
            time.sleep(0.3)
            with urllib.request.urlopen(url, timeout=60) as r:
                data = json.loads(r.read().decode("utf-8"))
            if "error" in data:
                raise RuntimeError(data["error"])
            return data
        except urllib.error.HTTPError as e:
            if attempt == tries - 1:
                raise
            time.sleep(10 * (attempt + 1) if e.code == 429 else 2 ** attempt)
        except Exception:
            if attempt == tries - 1:
                raise
            time.sleep(2 ** attempt)
    raise RuntimeError("unreachable")

def rows_page(dataset, config, split, offset):
    q = urllib.parse.urlencode({"dataset": dataset, "config": config, "split": split, "offset": offset, "length": PAGE})
    return get_json(f"{BASE}/rows?{q}")

def stem(name, config, split, start):
    return os.path.join(PARTS, f"{name}-{config}-{split}-{start:07d}")

def sha256_file(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for block in iter(lambda: f.read(1 << 20), b""):
            h.update(block)
    return h.hexdigest()

def chunk_ok(base):
    meta_path, data_path = base + ".meta.json", base + ".jsonl"
    if not (os.path.exists(meta_path) and os.path.exists(data_path)):
        return False
    with open(meta_path, encoding="utf-8") as f:
        meta = json.load(f)
    return meta["sha256"] == sha256_file(data_path) and meta["rows"] == sum(1 for _ in open(data_path, encoding="utf-8"))

def fetch_chunk(name, dataset, config, split, total, start):
    base = stem(name, config, split, start)
    if chunk_ok(base):
        return start, "skipped (verified)"
    want = min(CHUNK, total - start)
    rows = []
    for off in range(start, start + want, PAGE):
        expect = min(PAGE, start + want - off)
        page = rows_page(dataset, config, split, off).get("rows", [])
        if len(page) != expect:
            raise RuntimeError(f"{config}/{split} page {off}: {len(page)} rows, expected {expect}")
        rows.extend(page)
    tmp = base + ".jsonl.part"
    with open(tmp, "w", encoding="utf-8") as f:
        for r in rows:
            f.write(json.dumps({"config": config, "split": split, "row_idx": r["row_idx"], "row": r["row"]},
                               ensure_ascii=False) + "\n")
    os.replace(tmp, base + ".jsonl")
    meta = {"dataset": dataset, "config": config, "split": split, "start": start, "rows": len(rows),
            "sha256": sha256_file(base + ".jsonl")}
    with open(base + ".meta.json", "w", encoding="utf-8") as f:
        json.dump(meta, f)
    return start, f"fetched {len(rows)}"

def fetch(name):
    os.makedirs(PARTS, exist_ok=True)
    dataset, pairs = JOBS[name]
    for config, split in pairs:
        total = rows_page(dataset, config, split, 0).get("num_rows_total", 0)
        starts = list(range(0, total, CHUNK))
        print(f"{name} {config}/{split}: {total} rows in {len(starts)} chunks", flush=True)
        with concurrent.futures.ThreadPoolExecutor(max_workers=3) as pool:
            futs = [pool.submit(fetch_chunk, name, dataset, config, split, total, s) for s in starts]
            for fut in concurrent.futures.as_completed(futs):
                start, msg = fut.result()
                print(f"  chunk {start}: {msg}", flush=True)
    print("fetch finished", flush=True)

def combine(name):
    dataset, pairs = JOBS[name]
    out = os.path.join(HERE, "sources", f"{name}.jsonl")
    total_rows = 0
    with open(out + ".tmp", "w", encoding="utf-8") as dst:
        for config, split in pairs:
            total = rows_page(dataset, config, split, 0).get("num_rows_total", 0)
            seen = 0
            for start in range(0, total, CHUNK):
                base = stem(name, config, split, start)
                if not chunk_ok(base):
                    raise RuntimeError(f"chunk {config}/{split} at {start} missing or failed verification; run fetch again")
                with open(base + ".jsonl", encoding="utf-8") as src:
                    for line in src:
                        dst.write(line)
                        seen += 1
            if seen != total:
                raise RuntimeError(f"{config}/{split}: combined {seen} rows, server reports {total}")
            total_rows += seen
            print(f"verified {config}/{split}: {seen} rows", flush=True)
    os.replace(out + ".tmp", out)
    print(f"wrote {total_rows} rows to {out}; sha256 {sha256_file(out)}", flush=True)

if __name__ == "__main__":
    if len(sys.argv) != 3 or sys.argv[1] not in ("fetch", "combine") or sys.argv[2] not in JOBS:
        print(__doc__)
        sys.exit(2)
    (fetch if sys.argv[1] == "fetch" else combine)(sys.argv[2])
