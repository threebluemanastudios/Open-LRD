# OPEN-LRD: HardInspector plan

Scope: a new standalone integrity-validation tool, `tools/HardInspector/`, that deep-scans model checkpoint files (GGUF, safetensors, and the engine's `.a12` A1.2 weight format) for corruption, tampering, adversarial backdoors, and steganographic payloads. It complements `tools/ModelInspector` (plan C2a), which remains the fast header-only inspector; HardInspector adds an opt-in weight-space and non-weight-region scan. Status: **planned (2026-12-04), not started.**

## Decision checklist (sign-off record)

Status: **accepted (2026-12-04).** All rows answered by the requester; this section is the sign-off record.

| ID | Question | Decision |
|---|---|---|
| H1 | Extend `tools/ModelInspector` in place or a new standalone tool? | **Accepted:** New standalone tool `tools/HardInspector/` (+ `tools/HardInspector.Tests/`), own `.csproj` files, not added to `OPEN-LRD.slnx` (matches the `tools/*` rule, B14). It `ProjectReference`s `tools/ModelInspector/ModelInspector.csproj` to reuse `GgufReader`, `SafetensorsReader`, `Limits`, and `InspectionException` (the pattern `ModelInspector.Tests` already uses). No changes to existing tools; `LogitCheck`/`ModelConverter` `<Compile Include>` of `Inspection/*.cs` is untouched. |
| H2 | Which formats? | **Accepted:** `.gguf` (v2/v3), `.safetensors`, `.a12` (A1.2). Pickle/checkpoint extensions (`.bin/.pt/.pth/.pkl/.pickle/.ckpt/.h5/.joblib`) refused, same list as ModelInspector. `.a12` support is a new minimal read-only parser inside HardInspector: magic `LRDA12\0\0`, version 1, JSON header capped at 64 MiB, exact tensor-table validation against the implied plan, SHA-256 trailer verified **before** any field is parsed (mirrors `WeightFile.ParseHeader` semantics; no OPEN-LRD reference). |
| H3 | Supervised baseline or unsupervised? | **Accepted:** Unsupervised only (outlier/anomaly). No golden stats file, no pinned baseline; detection is robust statistics within the file plus hard sanity bounds. |
| H4 | Threat model | **Accepted:** All three: (a) corruption/bit-flips, (b) adversarially modified weights (backdoors), (c) steganographic payloads in non-weight regions (padding, gaps, metadata, tokenizer). |
| H5 | Spectral granularity | **Accepted:** Both per-tensor row/column norm distributions and cross-layer comparisons (per-layer feature vectors across the 32 layers), plus per-head spectral-norm probes on attention-shaped tensors. |
| H6 | Statistical checks | **Accepted:** Any that indicate backdoors or hidden payloads: moments (mean/RMS/std/min/max/kurtosis), NaN/Inf, dead/constant rows and columns, quant-scale statistics, embedding row-norm outliers (trigger-token probe), layer-wise drift. |
| H7 | Classifier | **Accepted:** Deterministic, threshold-based, hand-rolled (zero NuGet). Robust z = (x − median) / (1.4826·MAD) per feature family plus hard bounds. Tunable `--sensitivity` (default 0.5): suspect at z > 8 − 6·sensitivity, warn at half that. Severities `info` / `warn` / `suspect`. |
| H8 | Deep scan default? | **Accepted:** Opt-in `--deep`. Default invocation is the header-only pass with ModelInspector exit semantics (0/1/2/3). |
| H9 | Exit code for integrity findings | **Accepted:** New code **4** when `--deep` produces any finding at or above `--fail-on` severity (default `suspect`). Report is always written. |
| H10 | Performance budget | **Accepted:** Unknown; design for it: one sequential streaming pass for moments/norms, power-iteration spectral estimates only on seeded sampled blocks capped by `--max-tensor-bytes` (0 = full scan). Wall-clock to stderr; benchmark recorded in `Benchmark.md` with a warm-up discard pass. |
| H11 | v1 dequantization coverage | **Accepted:** GGUF F32/F16/BF16/Q8_0 only (the real checkpoint is BF16). Other GGUF types are listed as descriptors but skipped for float statistics. safetensors: F32/F16/BF16 decoded, integer/bool as raw integer stats, unknown dtypes skipped and noted. `.a12`: int8 group-32 QMat (`w[r,c]·scale[r, c/32]`) and f32. |
| H12 | Report contents | **Accepted:** Findings table (severity, check, tensor/region, value, threshold) plus a summary histogram (counts by severity and check family). No per-tensor stats dump. |
| H13 | Determinism | **Accepted:** Hard requirement. Fixed default seed (`--seed` to override), fixed iteration orders, invariant culture, no time-based logic; two runs on the same file must produce byte-identical markdown (tested). |
| H14 | Tests | **Accepted:** `tools/HardInspector.Tests/` console runner (ModelInspector.Tests pattern): synthetic GGUF/safetensors/.a12 builders; tamper fixtures (injected outlier row, zeroed layer, non-zero GGUF padding, duplicate/control-char tokenizer token, corrupted `.a12` trailer, quant-scale spike); determinism test; exit-code tests 0/1/2/3/4. |
| H15 | Plan/docs location | **Accepted:** This file (`HardInspector.md`, repo root). At implementation time also add a `ReadMe2.md` §12 tools entry and an `AGENTS.md` test-run line. |

## CLI

```
HardInspector <model.(gguf|safetensors|a12)> [--deep] [--sensitivity 0.5] [--max-tensor-bytes N] [--seed N] [--fail-on info|warn|suspect] [--out <report.md>] [--append <file.md>]
```

- No `--deep`: header-only pass (hash, structural checks), exit 0 ok / 1 refused or invalid / 2 usage / 3 shape mismatch.
- `--deep`: adds the integrity scan; exit **4** when any finding has severity ≥ `--fail-on` (default `suspect`). `--out` writes atomically, `--append` appends, same as ModelInspector.

## Architecture (build order)

1. `tools/HardInspector/HardInspector.csproj` — `net10.0` Exe, `ProjectReference` to `../ModelInspector/ModelInspector.csproj`; `Program.cs` with arg parsing, exit codes, atomic report writing (mirror ModelInspector's `Program.cs`).
2. `A12Reader.cs` — read-only A1.2 header parser + trailer verification (H2).
3. `TensorStream.cs` — streaming, memory-capped block reader over GGUF data section / safetensors data section / `.a12` payloads; dequantizers for the H11 type set.
4. `WeightStats.cs` — per-tensor feature extraction: moments, NaN/Inf, dead/constant rows/cols, row/column norm arrays with median/MAD, seeded power-iteration spectral-norm estimate on sampled blocks, per-head spectral norms for attention shapes, quant-scale stats.
5. `CrossLayer.cs` — per-layer feature vectors grouped by tensor role (`blk.N.attn_*`, `ffn_*`, norms, embedding), robust-z layer outliers, embedding row-norm outliers.
6. `RegionChecks.cs` — non-weight regions: GGUF alignment padding bytes, unaccounted data gaps (GGUF and safetensors), metadata anomalies, tokenizer anomalies (duplicate/control-char/empty tokens, merges referencing unknown tokens), `.a12` trailer mismatch and `groupSize != 32`.
7. `AnomalyClassifier.cs` — H7 scoring, severity assignment, deterministic ordering.
8. `HardReport.cs` — findings table + summary histogram markdown (H12), deterministic rendering (H13).
9. `tools/HardInspector.Tests/` — H14 fixtures and assertions; run with `dotnet run --project tools/HardInspector.Tests/HardInspector.Tests.csproj`.

## Conventions in force

Zero NuGet packages, pure C# (`System.Runtime.Intrinsics` and `System.Text.Json` allowed), no `unsafe`/`AllowUnsafeBlocks`. Warnings are errors with mandatory XML `<summary>` docs on every public type/member. All file-derived counts/lengths/offsets are capped before allocation (extend the `Limits` pattern). The tool never writes to the input file. Build with `dotnet build tools/HardInspector/HardInspector.csproj`.
