# Project Audit — 2026-12-11

Scope: working tree of `OPEN-LRD` audited against `CurrentPlan.md` (with `CurrentPlan_2.md` and `Benchmark.md` as supporting records). Method: inventoried every plan claim/status, spot-verified code evidence per area, audited all five test runners (harness code, assertion patterns, exit-code behavior), re-ran the default smoke suite, and reviewed measured performance evidence in `Benchmark.md` plus current hot paths.

> **Critical context:** HEAD is `5fe5e6c` (2026-12-09, "updating project before attempted optimization"). Passes 64–66 — AVX-512 inference kernels, fast training path, sphere-first Visualizer S1–S8 — exist **only in the uncommitted working tree** (36 dirty files, 2 untracked new files). A fresh clone would not have them. All "implemented" verdicts below refer to the working tree unless stated otherwise.

## Verdict

`CurrentPlan.md` is **not fully accurate as written, in either direction**:

1. The summary table's Status/Remaining text is frequently stale point-in-time text superseded by later passes in the same file. It is not a reliable current-status source; the detail sections and `Benchmark.md` are.
2. Several `[Done]` rows mean "code + automated tests done, execution/verification still open."
3. Several `[Partial]` rows are actually finished.
4. The genuinely remaining work is accurately tracked in `CurrentPlan_2.md`.

The code through Pass 63 is broadly real and well-evidenced. Passes 64–66 are real in the working tree and passing, but uncommitted.

## What is genuinely implemented (spot-verified)

- **Core/graph/store**: `LRD_Core` streams (BP-1..BP-6, gaps 1–6), `LinkLearning` BP-3 pure math (`OPEN-LRD/Reasoning/LinkLearning.cs:334`), outcome feedback (`LRD_Core.cs:5844`), partitioned store v4 with tamper/cancellation/materialize/persisted-presentation-reuse coverage.
- **Inference**: BPE/tokenizer (`ByteLevelTokenizer.cs:14`), weight format (`WeightFile.cs:130`), `ILocalModel`/`IBatchedPrefillModel` (`ILocalModel.cs:9,36`), RC decoder (`RcDecoder.cs:124`), output gate (`Reasoning/Safety/OutputGate.cs:207`, config present), paged KV (`KvPaging.cs:221`). Honestly still absent (deferred): paged-attention tuning, `BatchDecoder` disk tier, disk compression, fp16 KV.
- **Imports**: A12 vocab/BPE importer (Pass 4), GCIDE↔A12 cross-linker (Pass 5), label exclusions (Pass 6), Desktop/CLI triggers and auto-chaining (Passes 7, 33, 34), GCIDE corpus import + cluster backfill (Passes 39–40; data evidence in `Benchmark.md` + gitignored `.Storage/` store, present locally).
- **Training tooling**: fp64 reference backward + finite-difference gradient checks (Pass 35), data manifest + AdamW (Pass 36), checkpointed backward (Pass 38), LoRA export (Pass 43), Trainer/checkpoints (Pass 44), sampling/LR-sweep/evaluation tools (Pass 45). Fast AVX2 training path (Pass 64) and AVX-512 inference kernels (Pass 65) exist in the working tree only.
- **Trust path code** (Pass 51): consensus evaluator, promotion service, dictionary tools, fail-closed policy, audit log, Desktop toggles — automated tests pass; manual live run open (below).
- **Shared model formats + HardInspector** (Passes 52, 54): `OPEN-LRD.ModelFormats` (GGUF/safetensors/A12 readers, H11 GGML decoder, streaming reads, architecture roles); ModelInspector/ModelConverter/LogitCheck migrated to it; `tools/HardInspector` deep scan with deterministic reports and exit codes 0/1/2/4.
- **Behavior correction Phase 1** (Pass 53): Phi chat framing, explicit Chat/Code templates, stop sequences/defaults, Desktop controls.
- **AdditionalTools** (Passes 56–59): read-only coding tools, approved EDIT/CREATE writes, RC scratchpad, directory/file-info read follow-ups — all with policy/audit/pin tests.
- **Real-model runs** (Passes 61–63): C9-A gate completed and **failed** on the `number` type (+6.0 pp vs 2 pp limit, McNemar p = 0.8804); C9-B category report completed (physics deferred); C12 framed rerun completed (65 correct / 135 incorrect, all moved in expected direction, exact persistence). Summaries in `Benchmark.md`; artifacts in gitignored `.Storage/`.
- **Sphere-first Visualizer S1–S8** (Pass 66, working tree only): deterministic spatial-hash `NodeCollisionSolver` with capacity pre-check and diagnostics; cached `VisualizerGraphIndex` + overview/scope/neighbor service APIs; solid/focused spheres, leaf scopes with 25,000 ceiling and Load more, 32-bound neighbor hops, 64-sphere cap by count/key. Tests passing (below).

## Discrepancies in `CurrentPlan.md`

### Marked `[Partial]` but actually finished (stale summary text)

| Row | Stale text | Reality |
|---|---|---|
| Pass 28 (`CurrentPlan.md:113`) | "real-model run remains open" | Done in Pass 63 (detail section agrees) |
| Pass 30 (`CurrentPlan.md:115`) | "C9 harness/QualityGate and the C12 real-model run remain" | Done in Passes 61–63 |
| Pass 32 (`CurrentPlan.md:117`) | "the full gate and category runs remain" | Done in Passes 61/62 |
| Passes 37/38 (`CurrentPlan.md:122-123`) | "real 512/2048 step measurements remain" | 512-token step measured in Pass 64; only 2048 remains |
| Pass 19 (`CurrentPlan.md:104`) | "at most 8 visible Model tokens" | Code is 64 (`MaximumClusterAttributionSeeds=64`, Pass 42) |
| Attention kernel (`CurrentPlan.md:76`) | "post-port optimizations not started" | Done (detail section + Pass 65) |
| Pass 36 (`CurrentPlan.md:121`) | "LR sweep, cost measurement, trainer, and evaluation remain" | Done in Passes 44–45 |
| Passes 12/20/22 remainders | beyond-snapshot materialization / full-store traversal remains | Implemented by Pass 66 scoped loading + neighbor service |
| Pass 13 | eased framing `[Partial]` | Implemented; only M12 profiling remains |

### Marked `[Done]` but scope remains

- **Pass 45** — tooling + synthetic smoke only. Long executions (500-item pilot, full LR sweep, full training, held-out/C9-A evaluation) are pending in `CurrentPlan_2.md:62-67`.
- **Pass 51** — code/automated tests done; the manual live OpenCode gateway + Windows UI run has never been recorded (`CurrentPlan_2.md:89-95`).
- **Pass 53** — the accepted criterion "one clean fenced Python block" **failed in all modes** in the Pass 59 live comparison (`Benchmark.md`). Only the no-boilerplate criterion passed; DPO correctly not triggered.
- **Pass 50** — no detail section exists in `CurrentPlan.md` (jumps Pass 49 → 51); rests on `Remediation.md` + test files.
- **Pass 23** — Done on a single synthetic test.
- **Passes 39/61–65 real runs** — tracked evidence is `Benchmark.md` summaries + gitignored `.Storage/` artifacts; not reproducible from the tracked tree.
- All embedded suite counts in summary rows (467…577) are historical; the Phase 5 row (`CurrentPlan.md:152`) still says "final 436/438," superseded by the Pass 66 verification line (579/581).

### Genuinely still open (accurately in `CurrentPlan_2.md`)

1. **Step 4 / C10 executions** — 500-item sampling pilot, full LR sweep, **2048-token training-step measurement** (512 done), full training run, held-out/C9-A adapter evaluation. (Sub-text at `CurrentPlan_2.md:64` still lists 512 as to-do — stale.)
2. **Step 6 GCIDE residual** — clean up or explicitly accept 8,058 legacy webfont entity fallbacks (`Benchmark.md:1280`).
3. **Step 8 / M12 scale acceptance** — attribution beyond 64 seeds, similarity beyond 8 seeds, broader tensor-to-cluster attribution, landmarks outside the loaded snapshot, and real-model/full-store frame targets (overview ≤33 ms, zoom ≤500 ms) on the 16-logical-processor reference machine.
4. **Step 9 manual live trust-path run** — OpenCode gateway + Windows Desktop checklist, including fail-closed behavior with the gateway down.
5. **HardInspector follow-ups** — IQ1/IQ2/IQ3/IQ4/TQ/MXFP4 decoders (lookup tables + golden fixtures do not exist in-tree; types are descriptor-only) and a warm-up-discarded deep-scan benchmark in `Benchmark.md` (none recorded).
6. **Fenced-code follow-up** (optional) — the failed criterion above; DPO Phase 3 correctly not triggered, no `DpoMath` code exists.
7. **Deferred/unscheduled** — Phase 6 answer promotion (no code; design not settled), C9-B physics (needs sim-authored `{sim_config}` items), cold-start benchmark-reporting decision, v3→v4 penalty-reset release note, paged-attention tuning / BatchDecoder disk tier / disk compression / fp16 KV, operator policy-file and shell tools.

Also stale within `CurrentPlan_2.md` itself: Step 3 items 4–6 are unstruck imperatives completed in Pass 63 (only the optional full main-store copy remains); Behavior Phase 1 item 5 labels the calculator verification "remaining" though Pass 59 completed it (fenced-code sub-criterion failed).

**Plan-hygiene recommendation:** rewrite the summary table's Remaining column from the detail sections, reclassify Passes 45/51/53 as Partial (code done, verification/execution open), mark Passes 28/30/32 Done, then commit the Pass 64–66 working tree.

## Test-signal audit

Re-run for this audit: default smoke suite **579 passed, 0 failed, exit 0 (2m26s)**. Prior same-day evidence: `--scale-gate` **581 passed**, Desktop.Tests **91 passed** (Windows runner), ModelFormats.Tests **26**, ModelInspector.Tests **25**, HardInspector.Tests **15 passed**.

### What is trustworthy

- **Failures fail the process in all five runners.** Smoke: per-test catch/count (`OPEN-LRD.SmokeTests/Program.cs:166-179`) and `Environment.ExitCode = failed == 0 ? 0 : 1` (`Program.cs:162-163`). Desktop: `TestHarness.Run` catches and prints stack traces (`OPEN-LRD.Desktop/Tests/TestHarness.cs:16-30`), `Main` returns `Failed == 0 ? 0 : 1`. Standalone runners use the same top-level return pattern.
- **Registration is complete and manual**: all Smoke test files and all Desktop test files are registered in their `Program.cs` `RunAll` lists (verified by cross-check) — a registration mistake is a compile error, not a silent skip.
- **Assertions are predominantly behavioral and cross-checked against independent references**, e.g.:
  - C10: finite-difference gradient checks per parameter and for the full adapter loss; checkpointed ≡ full-cache; fast kernels ≡ fp64 reference; zero-adapter training logits vs. the independent runtime `Decoder`.
  - Persistence: bit-identical weight/score after save/reload; tamper-each-field-then-rehash rejection with pre-existing state survival; failed rewrites leave the store byte-identical; v3→v4 semantics; cancellation-resumable materialize.
  - Consensus/trust: stubbed `HttpMessageHandler` (no live network), request-shape and Bearer-from-env assertions, **exact retry counts**, **negative network assertions** (`Calls == 0` on fail-closed paths), quota refund, stale-candidate races, audit-log parse with credential absence, operator-cannot-override-conflict.
  - Coding tools: real temp-filesystem roots; traversal/absolute/backslash refusals; deny-globs; BOM/EOL and SHA-256 header byte-exactness on edit; refusals leave files unchanged; create never overwrites.
  - Parsers: known-answer GGML decode vectors, streaming reads across block boundaries, corrupt-trailer/bad-magic refusals; HardInspector outlier injection asserting findings *and* exit code 4.
  - Layout: exact derived size/trust values incl. `int.MaxValue` overflow edges; pairwise sphere disjointness; "virtual layout creates no synthetic nodes"; versioned + legacy payload round-trips with v2 rejection; 600-node solver pairwise separation + cross-run determinism.
- **Determinism discipline**: no unseeded `Random` in test projects; no wall-clock budget asserts in the default suite (performance baseline only prints `PERF …`).

### Holes (verified in code)

1. **NaN-blind helpers**: `AssertComplexEqual` fails only if `Abs(diff) > tol` (`Program.cs:212`) and `AssertMatrixEqual` checks `maximum > tolerance` after `Math.Max` propagation (`Program.cs:228-235`) — both are false for NaN, so NaN-producing SVD/DFT bugs pass silently. `AssertEqual(double)` handles NaN correctly (`Program.cs:191-194`) and is meta-tested; these two are not. Used in linear-algebra reconstruction and DFT round-trip checks — exactly where NaN bugs would hide.
2. **Vacuous greens**: `--real-model-only` without `REAL_MODEL=1`/`REAL_MODEL_A12` prints SKIP, runs zero tests, exits 0 (`RealModelTests.cs:20-25` + exit-code logic). All `--*-bench`/`--dispatch-diag` modes bypass the harness, assert almost nothing (`LayoutBenchmark` only prints diagnostics), and exit 0. Automation passing a bench flag accidentally replaces the test run with a green no-op.
3. **Registration-factory escapes**: factory-pattern tests (`Program.Run(name, SomeTest())`) evaluate arguments before `Program.Run` is entered; a factory throw crashes with no FAIL summary (still non-zero exit, but no fault isolation).
4. **No per-test timeouts** in either harness; a hung test hangs the suite (only internal guard: GraphSync's 120 s worker-join timeout).
5. **Singleton order dependence**: everything runs sequentially in one process against `LRD_Core.Instance` (~275 `ResetCore()` calls across 21 Smoke files). Hygiene is mostly disciplined (reset-at-start helpers, `finally` cleanup in disk tests), but inconsistent — several disk-test cleanups reset without initializing, so correctness depends on every successor remembering to initialize. A test that forgets its leading reset inherits predecessor state (staged nodes, initialized output gate, ambient coding-tool scope).
6. **Smoke failure output is thin**: `Run` prints only `exception.Message`, no stack trace (`Program.cs:177`), vs. Desktop harness which prints both.
7. **Minor weak asserts**: determinism-by-self-comparison (corpus hash, decode equality, markdown equality) guards nondeterminism but not correctness; a disjunctive layout-bias assert (`A != B || B != C`); the symlink-escape coding-tool test silently no-ops where symlinks can't be created (setup `IOException`/`UnauthorizedAccessException` swallowed).
8. **Opt-in surface no default run covers**:
   - Real model (2 tests, 4.1 GB A12) — SKIP by default.
   - `--scale-gate` — exactly 2 extra tests, but holds the only enforced perf budgets.
   - Desktop/STA suite (91 tests) — Windows-only; compile-check only on Linux/WSL.
   - Live OpenCode gateway — fully stubbed in tests; manual run outstanding.
   - Full GCIDE corpus (131k entries) and real A12 import at scale — synthetic fixtures only in runners.
   - Visualizer frame-time targets — no assertions exist anywhere; manual/benchmark only.
   - Standalone runners (26 + 25 + 15) and inference tools (LogitCheck, ModelConverter, RCBench, QualityGate) — not chained by any master runner.
9. **No CI**: there is no `.github/workflows/` (or equivalent). Between the five separate commands, opt-in flags, and a Windows-only suite, it is easy for a "green" claim to silently mean less than it appears.

**Rating:** trust a green default run for the core, persistence, inference-math, consensus/trust, coding-tool, and format-parser behavior it covers — the signal there is strong. Distrust green bench/real-model flags, matrix/complex asserts anywhere, and any coverage claim for real-model, scale/perf, live-gateway, full-corpus, or Desktop behavior based on a Linux default run alone.

**Cheap test fixes:** NaN-guard `AssertMatrixEqual`/`AssertComplexEqual` (+ meta-tests in `SmokeHarnessTests`); make `--real-model-only` without env exit non-zero; print stack traces in Smoke `Run`; add a layout/perf budget assert to `--scale-gate`; chain all runners in one script/CI job (Linux smoke + standalone, Windows Desktop.Tests).

## Optimization / improvement roadmap (prioritized)

Already done — do not re-suggest: materialize single-recalc and persisted-presentation reuse, merge pass-skips, layout sort-once/scratch reuse, spatial-hash collision replacing O(N²) spacing, AVX-512 + fused int8 attention, fused QKV/gate-up, batch-1 matvec fast path. No `TODO/FIXME/HACK` markers exist in any C# source — perf debt is documented in `Benchmark.md`/`CurrentPlan_2.md` instead.

### P0

1. **Visualizer refresh double-builds the whole graph.** `RefreshSnapshotAsync` awaits `BuildGraphSnapshotAsync` then `BuildVisualizerOverviewAsync` (`VisualizerViewModel.cs:1161-1162`). Each fetches uncapped presentations+derivations+layout (`CoreEngineService.cs:2159-2164`, index build at `:2492-2496`); the snapshot path doesn't populate the index cache, so derivations+layout are computed twice per refresh, plus links are fully sorted before `Take` (`LRD_Core.cs:1174-1182`). In sphere-first overview the snapshot nodes are then hidden anyway. A third full stream (`GetPersistedClusterCountsAsync`) follows when truncated. **Fix:** build the epoch-keyed index once and derive snapshot/scope from it; skip the legacy snapshot entirely in overview mode. Magnitude on the real store is unmeasured — measure first.
2. **Paged open recalculates despite persisted presentations.** `BuildPagedIndexesAndGraph` loads presentation records (`LRD_Core.cs:6330`) then unconditionally calls `RecalculateAllNodePresentationsInternal` (`LRD_Core.cs:6337-6338`). Measured open ≈23.9 s @1M senses vs. 10.0 s materialize after the persisted-reuse fix. Apply the same skip to the open path (parity test pattern already exists for materialize).

### P1

3. **Presentation recalc per-node overhead.** Every `NodeRepresentation` getter takes the global `GraphSynchronization` lock; visualizer conversion issues ~10 locked calls/node. Derivations build a summary string per node (re-entrant lock + by-target lookup + `StringBuilder` per word). ~5 link passes per node (`Sum` duplicated between builder and weight calculator, class, neighbors, sort). Layout re-interpolates bucket-key strings per node and re-hashes the same ≤24 bucket keys 3× per node for sampling; Guid-dict lookups repeat across sampling/neighbor/clamp passes. **Fix:** precomputed prefix hashes, index-aligned arrays (`int` bucket index + parallel `Vector3[]`/`double[]`), single-pass link aggregation.
4. **Collision solver allocation/pass cost.** New hash dictionary + cell list per pass, up to 33 scans per bucket; measured 42 MB alloc/call and 32 iterations @10k nodes (`Benchmark.md`, `--layout-bench`) — it routinely burns the full budget chasing ~1e-8 residuals. **Fix:** pooled/reused hash and cell lists, cache cell coords from the build pass, array-indexed positions, reconsider the converged-exit threshold (diagnostics already report residuals honestly).
5. **Training step (474 s @512 tokens).** Backward+recompute ≈345 s (73%, inferred from the 128.6 s forward split in `Benchmark.md`). Weights are re-streamed per token via per-token matvec launches (no token-batched path, unlike inference `RunBatch`); checkpointing replays forward; LM-head logits are computed ≥2× with per-token `double[Vocab]` allocations and discarded instead of cached for backward; attention/norms remain scalar fp64. **Fix order:** token-batched matvec, cache forward logits/coefficients for backward, then profile attention before touching it.
6. **Store-open validation cost.** Every open SHA-256s all partition files and CRC-validates every record; CRC32 is bit-by-bit (8 iterations/byte, `PartitionedBinaryStore.cs:475-488`). Measured store open 2.8 s @1M senses with CRC flagged "likely hot spot, not measured in isolation." **Fix:** slicing-by-8 table CRC; consider trusting manifest SHA over per-record CRC on open (integrity tradeoff — a decision, not just code).

### P2

7. **Single-deserialize materialize.** Nodes/links are deserialized 2–3× across paged-open and materialize paths (estimated ~2 s / 1.8 GB @1M pre-reuse-fix; larger share now). Stream in one pass reusing built objects.
8. **Sampler + sequential-prefill fallbacks (AH12).** Non-greedy sampling full-sorts the 200k vocab and allocates ~2.4 MB per token (`Sampler.cs:60,69-75`); sequential `Prefill` copies full-vocab logits per prompt token (LoRA/contiguous fallback paths only — production uses `PrefillBatched`). Fix: reused buffers + partial top-p selection.
9. **Graph3D full rebuild per filter change.** `SnapshotVersion` bumps on every `ApplyFilters` (sliders/keystrokes, ~26 call sites); rebuild clears and re-freezes all geometry plus overlay, with no visible-set equality check. **Fix:** debounce/coalesce, skip rebuild when the visible id-set is unchanged.
10. **HardInspector deep scan.** Full-file SHA-256, then per-tensor row-by-row seeks with a fresh byte array per `ReadRows` call, then a second pass re-reading the same rows for quant scales. Single-threaded full scan by default, and **no baseline timing recorded** — record a warm-up-discarded Release benchmark before optimizing. Fuse scale extraction into the decode loop; reuse buffers; consider parallelism over tensors.

### P3 — process

11. **Perf gates barely exist.** Only the opt-in `--scale-gate` asserts budgets (at 10k nodes); benches print but never assert; several benches don't discard warm-up (`StoreLoadBenchmark` includes its cold first iteration). Add assert-style budgets for layout @10k, visualizer refresh on a seeded store, and materialize/open; record a HardInspector baseline.
12. **Commit the working tree.** 36 dirty files including all of Passes 64–66 and unrelated inference/training changes. Until committed, the documented project state exists only on this disk.
13. **No CI.** Chain Linux smoke + standalone runners (and Windows Desktop.Tests where available) in one master command; today forgetting a runner is silent.

### Explicitly not worth chasing

Single-stream decode sits at the measured streaming ceiling (~25 GB/s vs ~26–29 GB/s measured; `Benchmark.md`). Worker-pool and block-count variants were tried and reverted. Real remaining inference levers are byte-count projects (fp16 KV, lower-bit weights) with quality risk — not kernel tuning.

## Remediation status (same day, Pass 67)

Implemented and verified (smoke 579, `--scale-gate` 581, Desktop.Tests 91, ModelFormats 26 passed; solution build 0 warnings/errors):

- **P0 paged open** — `BuildPagedIndexesAndGraph` now retains persisted presentations (`LRD_Core.cs` `LoadNodePresentationRecords` returns whether persisted records loaded; legacy/missing-partition stores still recalculate). Parity test extended with a retaining-stage assert.
- **P0 visualizer double-build** — `BuildGraphSnapshotAsync` consumes the epoch-cached `VisualizerGraphIndex` datasets instead of refetching presentations/derivations/layout, so one refresh derives layout once for snapshot + overview; VM full-store summary prefers overview index cluster counts over a third presentation stream (falls back to the service query when the overview has no sub-cluster data).
- **P1 CRC** — table-driven CRC32 in `PartitionedBinaryStore` (same reflected polynomial/init/xorout; verified value-identical to the bitwise original and zlib; stored checksums unchanged).
- **P1 solver pooling** — spatial hash dictionary/cell lists cleared and refilled per pass: identical diagnostics/iterations, alloc 41.97 → 9.07 MB/call @10k nodes, 1.55 → 0.46 MB @500 (`Benchmark.md`).
- **Test harness** — `AssertMatrixEqual`/`AssertComplexEqual` reject NaN (matching infinities still pass; meta-tests added in `SmokeHarnessTests`); `--real-model-only` with zero tests run exits 1 (verified); Smoke failures now print stack traces.

Deliberately deferred (larger/riskier, unchanged from the roadmap above): training token-batching + logits caching; recalc micro-optimizations (lock-free getters, index-aligned layout arrays, precomputed bucket-key hashes); Graph3D rebuild coalescing; HardInspector fused streaming + baseline timing; perf gates in `--scale-gate` and CI.

Documentation cleanup (same day, after Pass 67): the stale `CurrentPlan.md` summary rows flagged in this audit were rewritten (Passes 13/20/22/28/30/32 marked Done with Pass 66/63/61–62 evidence; Passes 45/51/53 reclassified Partial for their open executions/verification; Passes 37/38 corrected to "512 measured, 2048 open"; Pass 19 corrected to the 64-token cap; Phase 5 counts marked historical), the missing Pass 50 detail section was added from `Remediation.md`, Pass 45/51/53 detail headings were aligned to Partial, and the stale `CurrentPlan_2.md` bullets were fixed (Step 3 items 4–6 struck as done in Pass 63, Step 4 item 3 reduced to the open 2048 measurement, Behavior Phase 1 verification item annotated with the Pass 59 outcome). Still open from the verdict section: committing the Pass 64–67 working tree.
