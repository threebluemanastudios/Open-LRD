#!/usr/bin/env python3
"""Generate C4 golden vectors with Hugging Face tokenizers 0.21.1."""

import gzip
import json
import random
import sys

from tokenizers import AddedToken, Regex, Tokenizer, decoders, models, pre_tokenizers


PRETOKENIZER_PATTERN = (
    r"[^\r\n\p{L}\p{N}]?[\p{Lu}\p{Lt}\p{Lm}\p{Lo}\p{M}]*"
    r"[\p{Ll}\p{Lm}\p{Lo}\p{M}]+(?i:'s|'t|'re|'ve|'m|'ll|'d)?"
    r"|[^\r\n\p{L}\p{N}]?[\p{Lu}\p{Lt}\p{Lm}\p{Lo}\p{M}]+"
    r"[\p{Ll}\p{Lm}\p{Lo}\p{M}]*(?i:'s|'t|'re|'ve|'m|'ll|'d)?"
    r"|\p{N}{1,3}| ?[^\s\p{L}\p{N}]+[\r\n/]*|\s*[\r\n]+|\s+(?!\S)|\s+"
)
RANDOM_SEED = 4401


def curated_texts():
    return [
        "How to solve 3*x^2+4*x+5=1?",
        "",
        " leading and trailing \t\n",
        "We're testing contractions: don't, I've, she'll, they'd.",
        "1234567890 3.1415926535 -0.0001 1e-100",
        "héllo 世界 🙂 café — e\u0301",
        "line one\r\nline two\n\tline three",
        "<|endoftext|><|assistant|>answer<|end|>",
        "<|user|>What is 2 + 2?<|end|><|assistant|>",
        "<|tool_call|>{\"name\":\"lookup\"}<|/tool_call|>",
        "<|assistant and friends are ordinary text",
        "x<|assistant|suffix>y <|not a special|>",
        "emoji sequences: 👩‍🔬 🏳️‍🌈",
        "Math: ∑_{i=1}^{n} i = n(n+1)/2; pi≈3.14159.",
        "tabs\tspaces   and nonbreaking\u00a0space",
        "!@#$%^&*()_+-=[]{};':\",./<>?\\|`~",
        "abcdefghijklmnopqrstuvwxyz ABCDEFGHIJKLMNOPQRSTUVWXYZ",
        "token " * 40,
        "A" * 120,
        "Ω≈ç√∫˜µ≤≥÷",
        "Привет, мир! Добро пожаловать.",
        "مرحبا بالعالم ١٢٣",
        "नमस्ते दुनिया",
        "こんにちは世界。今日は晴れです。",
        "안녕하세요 세계",
        "combining: a\u0301 o\u0308 n\u0303",
        "Tiếng Việt: Trường học ở Việt Nam.",
        "def f(x):\n    return x * 2  # comment\n",
        "{\"escaped\":\"a\\nb\",\"array\":[1,2,3],\"ok\":true}",
        "<root attr=\"value\"><child/>text &amp; more</root>",
        "https://example.com/a?x=1&y=two#frag",
        r"C:\Users\three\source\repos\OPEN-LRD",
        "# Header\n- first\n- second\n> quote\n",
        " \t\r\n\v\f  ",
        "\x00\x01\x02 control bytes\x7f",
        "<|system|>You are helpful.<|end|><|assistant|>",
        "<|tool|>python<|/tool|><|tool_response|>ok<|end|>",
        "Lookalikes: < |assistant|> <<|assistant|> <|assistant |> <|assistant|x>",
        "12 123 1234 12345 12345678901234567890",
        "'$ 's 't 're 've 'm 'll 'd n't 'S 'RE",
        "€£¥$¢₹ 50% + 20 = 70; 1/3 ≈ 0.333333",
        "zero-width: A\u200bB; joiner: 👩\u200d💻; variation: ☀️",
        "Quotes: 'single' \"double\" ‘curly’ “smart”",
    ]


def load_vocab(path):
    with gzip.open(path, "rt", encoding="utf-8") as source:
        return json.load(source)


def main(vocab_path, output_path):
    data = load_vocab(vocab_path)
    if data["ggufPreTokenizer"] != "gpt-4o":
        raise ValueError(f"Expected gpt-4o pre-tokenizer, got {data['ggufPreTokenizer']!r}")

    vocab = {token: index for index, token in enumerate(data["tokens"])}
    merges = [tuple(pair.split(" ", 1)) for pair in data["merges"]]
    synthetic = sorted({left + right for left, right in merges if left + right not in vocab})
    expanded_vocab = dict(vocab)
    for token in synthetic:
        expanded_vocab[token] = len(expanded_vocab)

    tokenizer = Tokenizer(models.BPE(
        vocab=expanded_vocab,
        merges=merges,
        unk_token=data["tokens"][data["unk"]],
    ))
    tokenizer.pre_tokenizer = pre_tokenizers.Sequence([
        pre_tokenizers.Split(Regex(PRETOKENIZER_PATTERN), behavior="isolated"),
        pre_tokenizers.ByteLevel(add_prefix_space=False, use_regex=False),
    ])
    tokenizer.decoder = decoders.ByteLevel()
    tokenizer.add_special_tokens([
        AddedToken(token, single_word=False, lstrip=False, rstrip=False, normalized=False, special=True)
        for token in data["tokens"]
        if token.startswith("<|") and token.endswith("|>") and 1 <= len(token[2:-2]) <= 64 and
        "|" not in token[2:-2] and
        "<" not in token[2:-2] and ">" not in token[2:-2] and not any(ch.isspace() for ch in token)
    ])

    cases = []
    texts = curated_texts()
    atoms = [
        "the", "answer", "42", "x^2", "", " ", "\n", "\t", "é", "世界", "🙂", "<|assistant|>",
        "don't", "3.14159", "/path/file", "{}[]", "—", "\u00a0", "\u0301", "abcXYZ", "١٢٣",
    ]
    rng = random.Random(RANDOM_SEED)
    for _ in range(64):
        texts.append("".join(rng.choice(atoms) for _ in range(rng.randint(1, 10))))

    for index, text in enumerate(texts):
        raw_ids = tokenizer.encode(text, add_special_tokens=False).ids
        decoded = tokenizer.decode(raw_ids, skip_special_tokens=False)
        if decoded != text:
            raise ValueError(f"Reference round-trip failed for item {index}: {decoded!r} != {text!r}")

        ids = []
        for token_id in raw_ids:
            if token_id < len(data["tokens"]):
                ids.append(token_id)
            else:
                token = tokenizer.id_to_token(token_id)
                ids.extend(vocab[char] for char in token)
        cases.append({"name": f"case-{index:03d}", "text": text, "ids": ids})

    result = {
        "reference": "Hugging Face tokenizers 0.21.1 (Rust BPE, ByteLevel, gpt-4o pre-tokenizer)",
        "sourceSha256": data["sourceSha256"],
        "syntheticMergeOutputsByteFallback": synthetic,
        "randomSeed": RANDOM_SEED,
        "cases": cases,
    }
    with open(output_path, "w", encoding="utf-8", newline="\n") as output:
        json.dump(result, output, ensure_ascii=False, indent=2)
        output.write("\n")
    print(f"Generated {len(cases)} golden vectors from {data['sourceFile']} ({data['sourceSha256']}).")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        raise SystemExit("Usage: generate_golden.py <vocab.json.gz> <golden.json>")
    main(sys.argv[1], sys.argv[2])
