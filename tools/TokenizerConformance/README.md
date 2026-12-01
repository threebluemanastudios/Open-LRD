# Phi-4 tokenizer conformance

This utility extracts tokenizer data from a local BF16 GGUF without reading its tensor payload, verifies that the
selected A1.2 file contains identical tokens, merges, and special IDs, checks the A1.2 source SHA-256, and writes a
compressed test asset. The checked-in golden IDs are produced by Hugging Face `tokenizers` 0.21.1, independently of
the C# `ByteLevelTokenizer` implementation.

```sh
dotnet run --project tools/TokenizerConformance/TokenizerConformance.csproj -- \
  Phi-4-mini-reasoning-BF16.gguf Phi-4-mini-reasoning-g128.a12 \
  OPEN-LRD.SmokeTests/phi4-tokenizer-vocab.json.gz

uv run --with-requirements tools/TokenizerConformance/requirements.txt -- \
  python tools/TokenizerConformance/generate_golden.py \
  OPEN-LRD.SmokeTests/phi4-tokenizer-vocab.json.gz \
  OPEN-LRD.SmokeTests/phi4-tokenizer-golden.json
```

The GGUF and A1.2 paths above refer to the local `Phi-4-mini-reasoning-GGUF` directory. Neither file is copied into
the repository. The smoke suite consumes only the compressed tokenizer data and small golden vectors, so it runs
offline without model weights.
