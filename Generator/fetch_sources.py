#!/usr/bin/env python3
"""Downloads the approved published sources (D18) as raw JSONL into Generator/sources/.

Uses the Hugging Face datasets-server JSON API (pages of up to 100 rows), so no parquet library is needed.
Raw third-party text is written only to Generator/sources/, which is gitignored.
Usage: python3 Generator/fetch_sources.py [gsm8k math arc drop]   (default: all)
"""
import concurrent.futures, json, os, sys, time, urllib.error, urllib.parse, urllib.request

BASE = "https://datasets-server.huggingface.co"
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "sources")

# name -> (dataset, [(config, split), ...])
SOURCES = {
    "gsm8k": ("openai/gsm8k", [("main", "train"), ("main", "test")]),
    "math": ("EleutherAI/hendrycks_math", [
        (c, s) for c in ["algebra", "counting_and_probability", "geometry", "intermediate_algebra",
                         "number_theory", "prealgebra", "precalculus"] for s in ["train", "test"]]),
    "arc": ("allenai/ai2_arc", [(c, s) for c in ["ARC-Challenge", "ARC-Easy"]
                                for s in ["train", "validation", "test"]]),
    "drop": ("ucinlp/drop", [("default", "train"), ("default", "validation")]),
}

def get(url, tries=8):
    for attempt in range(tries):
        try:
            time.sleep(0.4)  # stay under the datasets-server rate limit
            with urllib.request.urlopen(url, timeout=60) as r:
                body = r.read().decode("utf-8")
            data = json.loads(body)   # a non-JSON error page raises here and is retried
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

def page_rows(dataset, config, split, offset):
    q = urllib.parse.urlencode({"dataset": dataset, "config": config, "split": split,
                                "offset": offset, "length": 100})
    return get(f"{BASE}/rows?{q}")

def fetch_split(dataset, config, split, handle, workers=4):
    first = page_rows(dataset, config, split, 0)
    total = first.get("num_rows_total", 0)
    offsets = list(range(0, total, 100))
    results = {0: first.get("rows", [])}
    # Remaining pages in parallel. Every page is length-checked below, so a short page is an error.
    with concurrent.futures.ThreadPoolExecutor(max_workers=workers) as pool:
        futures = {pool.submit(page_rows, dataset, config, split, o): o for o in offsets[1:]}
        for fut in concurrent.futures.as_completed(futures):
            results[futures[fut]] = fut.result().get("rows", [])
    rows = []
    for o in offsets:
        expect = min(100, total - o)
        if len(results[o]) != expect:
            raise RuntimeError(f"{dataset} {config}/{split}: page at {o} has {len(results[o])} rows, expected {expect}")
        rows.extend(results[o])
    for r in rows:
        handle.write(json.dumps({"config": config, "split": split, "row_idx": r["row_idx"], "row": r["row"]},
                                ensure_ascii=False) + "\n")
    return len(rows)

def main():
    os.makedirs(OUT, exist_ok=True)
    wanted = sys.argv[1:] or list(SOURCES)
    for name in wanted:
        dataset, pairs = SOURCES[name]
        path = os.path.join(OUT, f"{name}.jsonl")
        n = 0
        with open(path, "w", encoding="utf-8") as h:
            for config, split in pairs:
                got = fetch_split(dataset, config, split, h)
                print(f"{name} {config}/{split}: {got}", flush=True)
                n += got
        print(f"wrote {n} rows to {path}", flush=True)
    return 0

if __name__ == "__main__":
    sys.exit(main())
