#!/usr/bin/env python3
"""Converts the approved published sources (D18) into the corpus item format.

Input:  Generator/sources/{gsm8k,math,arc,drop}.jsonl   (written by fetch_sources.py / fetch_chunked.py)
Output: Generator/out/published.jsonl, Generator/out/published-manifest.json

Answer extraction (reference answers come from each dataset, not from the model):
  gsm8k : text after the final "####", commas removed. type number.
  math  : last \\boxed{...} in the solution (balanced braces). type number if it parses, else text.
  arc   : answer letter from answerKey, with its choice text in the problem. type choice.
  drop  : first span with type number or span. type number when the span parses, else span.
Items with no extractable answer are dropped and counted in the manifest.
"""
import hashlib, json, os, re, sys
from collections import Counter

HERE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.join(HERE, "sources")
OUT = os.path.join(HERE, "out")
LICENSE = {
    "gsm8k": "MIT (openai/gsm8k)",
    "math": "MIT (EleutherAI/hendrycks_math)",
    "arc": "CC BY-SA 4.0 (allenai/ai2_arc), share-alike",
    "drop": "CC BY-SA 4.0 (ucinlp/drop), share-alike",
}

NUM = re.compile(r"^-?\d+(\.\d+)?$")

def is_number(s):
    s = s.replace(",", "").replace("$", "").strip()
    return bool(NUM.match(s)) or bool(re.match(r"^-?\d+/\d+$", s))

def last_boxed(text):
    i = text.rfind("\\boxed{")
    if i < 0:
        return None
    j, depth = i + len("\\boxed{"), 1
    start = j
    while j < len(text) and depth:
        if text[j] == "{": depth += 1
        elif text[j] == "}": depth -= 1
        j += 1
    return text[start:j - 1].strip() if depth == 0 else None

def heldout(item_id):
    return int(hashlib.sha256(item_id.encode()).hexdigest(), 16) % 50 == 0

def convert(name, rec, idx):
    row = rec["row"]
    if name == "gsm8k":
        ans = row["answer"].split("####")[-1].strip().replace(",", "") if "####" in row["answer"] else None
        if not ans: return None
        return row["question"], ans, "number"
    if name == "math":
        ans = last_boxed(row["solution"])
        if not ans: return None
        typ = "number" if is_number(ans) else "text"
        return row["problem"], ans, typ
    if name == "arc":
        labels = row["choices"]["label"]
        if row["answerKey"] not in labels: return None
        opts = "  ".join(f"{l}) {t}" for l, t in zip(labels, row["choices"]["text"]))
        return f'{row["question"]}\nOptions: {opts}', row["answerKey"], "choice"
    if name == "drop":
        spans = row["answers_spans"]["spans"]
        types = row["answers_spans"]["types"]
        if not spans: return None
        ans = spans[0].strip()
        if not ans: return None
        typ = "number" if is_number(ans) else "span"
        return f'{row["passage"]}\n\nQuestion: {row["question"]}', ans, typ
    return None

def main():
    os.makedirs(OUT, exist_ok=True)
    out_path = os.path.join(OUT, "published.jsonl")
    counts, dropped, types = Counter(), Counter(), Counter()
    with open(out_path + ".tmp", "w", encoding="utf-8") as dst:
        for name in ["gsm8k", "math", "arc", "drop"]:
            path = os.path.join(SRC, f"{name}.jsonl")
            if not os.path.exists(path):
                print(f"missing {path}; run the fetch step first", file=sys.stderr)
                return 1
            with open(path, encoding="utf-8") as f:
                for n, line in enumerate(f):
                    rec = json.loads(line)
                    conv = convert(name, rec, n)
                    if conv is None:
                        dropped[name] += 1
                        continue
                    problem, answer, typ = conv
                    item_id = f'pub-{name}-{rec["config"]}-{rec["split"]}-{rec["row_idx"]}'
                    item = {"Id": item_id, "Source": name, "License": LICENSE[name], "Problem": problem,
                            "Answer": answer, "AnswerType": typ, "Heldout": heldout(item_id)}
                    dst.write(json.dumps(item, ensure_ascii=False) + "\n")
                    counts[name] += 1
                    types[typ] += 1
    os.replace(out_path + ".tmp", out_path)
    with open(out_path, "rb") as f:
        sha = hashlib.sha256(f.read()).hexdigest()
    held = 0
    with open(out_path, encoding="utf-8") as f:
        for line in f:
            if json.loads(line)["Heldout"]: held += 1
    manifest = {"Tool": "RcCorpus published importer 1", "Items": sum(counts.values()),
                "PerSource": dict(counts), "Dropped": dict(dropped), "PerAnswerType": dict(types),
                "HeldOut": held, "JsonlFile": "published.jsonl", "JsonlSha256": sha,
                "Licenses": LICENSE}
    with open(out_path.replace("published.jsonl", "published-manifest.json"), "w", encoding="utf-8") as f:
        json.dump(manifest, f, indent=2)
    print(json.dumps(manifest, indent=2))
    return 0

if __name__ == "__main__":
    sys.exit(main())
