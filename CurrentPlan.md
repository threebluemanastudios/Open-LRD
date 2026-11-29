# OPEN-LRD: Current Plan

Combined plan for the first pass. Covers ReasoningLayer2 (Tracks A and B, excluding Phase 6) and PhysicsSim (Phases 0-2). Detailed references:

- `.plans/ReasoningLayer2.md` (full RC and BP design, decisions D1-D12)
- `.plans/PhysicsSim.md` (full physics engine design)
- `.plans/Benchmark.md` (RC Phase 0 measurements)

Phase 6 (answer promotion) of ReasoningLayer2 is out of scope for this pass. Its design is not settled.

## Progress

Status as of the latest pass. Tests: `dotnet run --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj`, 336 passed, 0 failed (default run; `--scale-gate` adds two tests: the 10k/100k calibration and the worst-case search benchmark, 338 total). `OPEN-LRD.csproj` builds with `-p:EnableWindowsTargeting=true` on WSL.

| Item | Status | Where |
|---|---|---|
| BP-3 pure math (path confidence, loss, logit gradients via prefix/suffix, sigmoid/logit) | Done. Finite-difference tests (T5.6) pass for lengths 1-3, near 0 and 1, and zero weights | `OPEN-LRD/Reasoning/LinkLearning.cs`, `OPEN-LRD.SmokeTests/LinkLearningTests.cs` |
| PS-0 foundation: `VecN` (3D fast path), velocity Verlet, RK4, fixed-step loop, CG, FFT (radix-2 and Bluestein) | Done. Integrator order, oscillator energy, CG, FFT vs naive DFT, FFT round-trip | `OPEN-LRD/PhysicsSim/Core`, `PhysicsSim/Numerics`, `OPEN-LRD.SmokeTests/PhysicsSimTests.cs` |
| PS-2 N-body: pair laws (gravity, Coulomb), softening, cutoff, diagnostics | Done. Two-body period, energy drift, momentum conservation, 2D/3D agreement, Coulomb sign, softening, validation | `OPEN-LRD/PhysicsSim/Laws/PairLaw.cs`, `PhysicsSim/Modules/NBody.cs` |
| A1.6-A1.10 attention kernel: native head-major KV cache, fused GQA kernel, chunked parallel attention with ordered merge, optional int8 KV, allocation-free parallel matvec | Done (scratch project) | `RCBench/Attention.cs`, `RCBench/Types.cs` |
| A1.9 numerical checks: fused fp32 and int8 vs scalar reference (tolerance 1e-5), parallel bit-identical to serial | Done. Errors at most 1.9e-7 | `RCBench/AttentionCheck.cs` (runs at every benchmark start) |
| A1.8 int8 KV quality | Measured: 0.6% relative RMS vs fp32 on random data. Output quality on real model not measured. Int8 gives no speed gain, halves KV memory only at 0.48 GB vs 1.88 GB | `.plans/Benchmark.md` |
| A1.11 16k gate (5 tok/s) | **Passes, with a smaller margin than first reported.** Earlier 8 to 9 tok/s figure used an unprimed KV cache. With primed KV: scratch fp32 about 6.8 tok/s, production int8 about 7.7, production fp32 about 5.3 (see Inference port) | `.plans/Benchmark.md` (correction and port sections) |
| Milestone 2 (A1.6-A1.9 checks pass) | Done | |
| Stream 1 BP-1: `LinkLogits` and `LinkCosts` maps, cleanup on assertion removal and `ResetCore()` | Done. `LinkCosts` persisted in Phase 3. Smoke suite 316 passed (current count) | `OPEN-LRD/LRD_Core.cs`, `Reasoning/LinkLearning.cs` (`LinkCost`) |
| Stream 1 BP-2: `StageLinkWeightUpdate` on transaction and batch, applied after links, rolled back on failure | Done. Commit-time validation, rollback tested | `OPEN-LRD/LRD_Core.cs`, `OPEN-LRD.SmokeTests/CoreNodeGraphTests.cs` |
| Stream 1 Phase 3: partitions 13 to 16 (text and symbolic conversations, `RcSessions`, `LinkCosts`), `RcSession`/`RcTurn`/`RcStore` types, persistence and eager load on open and materialize | Done. Round-trip and merge tests pass. Merge imports conversations and RC sessions by ID (identical content required, conflicts rejected) and costs per the layout merge preference. Format stays 4 (sorted index); v1 to v3 files have no partitions 13 to 16 and load empty, which resets penalties. | `OPEN-LRD/Reasoning/RcStore.cs`, `Persistence/FoundationBinarySerializer.cs`, `OPEN-LRD/LRD_Core.cs` |
| Stream 1 BP-4 to BP-6: traversable-path search, penalties, `ApplyOutcomeFeedback` | Done. Search is hop-bounded Dijkstra with Yen's algorithm (see the BP-4 to BP-6 section). Exhaustive-enumeration comparison, hop limit, tie cap, and assertion-once tested. Feedback tested for weights, penalties, decay, no-route, budget, and validation. 10k/100k gate: 61.6 ms average per search | `OPEN-LRD/LRD_Core.cs` (`FindBestLinkPath`, `ApplyOutcomeFeedback`), `Reasoning/LinkLearning.cs` (`LinkPathSelection`, `LinkLearningOptions`), `OPEN-LRD.SmokeTests/CoreNodeGraphTests.cs` |
| Stream 1 Phase 4: `StageRcAnswer(sessionId, boxedContent)` | Done. Stages symbols, words, then sentence as untrusted boxes via `ConversationCodec.StageText`; removes its own additions on failure. Reasoning and summary turns are not staged. Tested: untrusted only, no trusted growth, idempotent restage, unknown session and empty input rejected. Uses `SetUntrusted*` rather than `ReasoningWriteBatch` (see deviation) | `OPEN-LRD/LRD_Core.cs`, `Foundations/ConversationCodec.cs`, `OPEN-LRD.SmokeTests/CoreNodeGraphTests.cs` |
| Stream 1 status | Functionally complete: BP-1 to BP-2, Phase 3, Phase 4, BP-4 to BP-6. PS-1 is no longer blocked by Stream 1. Gaps 1-6 done (Stream 1 remaining-gap list complete) (see "Stream 1: Remaining gaps"). Feedback atomicity, penalty cap, all-ties update, dangling-cost warnings done this pass. | `OPEN-LRD/LRD_Core.cs` (`ApplyOutcomeFeedback`, `StoreWarnings`), `OPEN-LRD.SmokeTests/CoreNodeGraphTests.cs`, `CoreDiskStreamingTests.cs` |
| PS-1: graph bridge, law nodes, run registration, JSON config, `--sim` | Not started. Depends on Stream 1 | `OPEN-LRD/App.xaml*` |
| Phase 1: A1.3 forward pass, A1.4 sampler, A1.5 `ILocalModel` | Done (Inference port) | `OPEN-LRD/Reasoning/Inference/` |
| Phase 1: A1.1 BPE tokenizer | Algorithm done: byte-level BPE with a caller-supplied merge table, tested (`BpeTokenizer`). Phi-4-mini-reasoning vocabulary (200k) not yet loaded (Track C, C4) | `OPEN-LRD/Reasoning/Inference/BpeTokenizer.cs`, `OPEN-LRD.SmokeTests/RcDecoderTests.cs` |
| Phase 1: A1.2 versioned weight format | Not started. Now unblocked: model fixed as Phi-4-mini-reasoning (D1). See Track C, C3 | |
| Track C: model conversion, LoRA, growth | Planned (see Track C section). Not started | `.plans/ReasoningLayer2.md` |
| Phase 2 RC decoder: A2.1 loop, A2.2 config, A2.3 answer extraction | Done against `ILocalModel` and a caller-supplied tokenizer. Prompts I_R and I_S are not yet in the repo (paper Figs. 17 and 18; `pdftotext` is not installed, so they could not be extracted). Each turn re-prefills its full context; no prefix reuse yet. The decoder does not stage or store the session itself; callers use `AddRcSession` and `StageRcAnswer` | `OPEN-LRD/Reasoning/RcDecoder.cs`, `OPEN-LRD.SmokeTests/RcDecoderTests.cs` |
| Phase 5 RC and BP test suites | Done for RC decoder, BPE, and BP-3 math. Stream 1 suites are in `CoreNodeGraphTests` and `CoreDiskStreamingTests`. Remaining: a real-model test once A1.2 (Track C, C3) and the converted model exist | `OPEN-LRD.SmokeTests/RcDecoderTests.cs` |

Notes from this pass:
- N-body uses a system-level velocity-Verlet loop, not `Integrators.VelocityVerletStep`. Forces couple all particles, so the single-body helper does not apply. The helper is tested on the oscillator.
- The fixed-step loop does not take a seed. Determinism comes from the caller (`System.Random(seed)` in test setup). A seeded RNG type is still to be decided for PS-1 run configs.
- With a cutoff, energy is not exactly conserved, because pairs switch on and off. No test checks conservation with a cutoff.
- Attention notes: on the earlier unprimed benchmark, int8 KV looked no faster than fp32. With primed KV, int8 is faster at 16k (see Inference port). The fused kernel runs one task per (KV head, 1024 positions). `RCBench` attention is not yet part of `OPEN-LRD/Reasoning/`; it must be ported with the Phase 1 model runtime (`Reasoning/Inference/`).
- Law expression parsing (`ExpressionParser`) is not used yet. Laws are C# objects. Graph-stored laws come with PS-1.

## Inference port (`OPEN-LRD/Reasoning/Inference/`)

Status: **implemented; int8 KV is the long-context default; prefix caching, two-tier KV storage, and paged KV with shared prefix blocks (steps 1-3), batched decoding over paged sequences, batched prefill, batched attention across tokens, and a disk tier for paged prefix blocks added.** Smoke tests: 312 passed, 0 failed in total (34 tests in `ReasoningInferenceTests.cs`). No `unsafe` code in the new files. WPF project builds.

| Item | Status |
|---|---|
| `ModelConfig`, `QMat`, `Kernels` (scalar, AVX2, parallel `MatVecEngine`, `MatMat` loop), `KvCache` (managed arrays, fp32 or int8), `Attention` (fused GQA, chunked merge, int8, scalar reference), `Decoder`, `Sampler` (xoshiro256**, temperature 0.7, top-p 0.8), `ILocalModel` | Done |
| Tests: kernels vs scalar, parallel and batch bit-identical, fused attention fp32 and int8 across chunks, KV round-trip, sampler determinism and distribution, decoder determinism and sequencing, fake `ILocalModel`, config validation, KV policy default | Done, 12 tests, all pass |
| KV precision default: int8 for long context (`KvPolicy`, threshold 4096 positions) | Done |
| Automatic prefix caching (`PrefixCache`, `Decoder.Prefill`): chained block hash over tokens, verified on every hit (tokens, parent, mode, shape) | Done. Hits are bit-identical to cold prefill (fp32 and int8) |
| Hierarchical KV tiers: tier 0 live cache, tier 1 RAM (LRU, byte budget), tier 2 disk directory. Eviction writes to disk, disk hits promote to RAM, corrupt files are misses | Done. Two tiers below tier 0. No compression. No size limit on disk |
| Prefix benchmark: 1024-token prompt, warm cache 0.01 s vs 112 s cold | Done (Benchmark.md) |
| Batched prefill through `MatMat` | Done (`PrefillBatched`, paged decoders). See the batched prefill section |
| RCBench compiles the production sources (`EnableDefaultCompileItems` off) | Done. Old scratch files kept as `*.old` for reference |
| Matvec performance parity with scratch kernels (FFN and LM) | Done, after `AggressiveOptimization` on hot kernels (JIT tiering was costing about 2x) |
| Decode performance at 16k, fp32 KV, within 5% of scratch | **Not met.** Attention kernel rewritten with array refs (no per-row spans, no bounds checks) and now at the fp32 bandwidth limit. Remaining gap in matvec under fp32 KV traffic: port median 5.3 vs scratch 6.8 tok/s (4 runs each). Session noise is high, so the gap is not settled |
| Decode performance at 16k, int8 KV | About 7.7 tok/s median. Meets the 5 tok/s gate |
| Benchmark methodology: prime KV before timing | Done. Earlier 16k figures (8 to 9 tok/s) were optimistic because the KV cache was not written. Corrected in `.plans/Benchmark.md` |
| Optimizations after the port (shared-input fusion, accumulators, balanced blocks, persistent pool) | Not started |

Decisions:
- **KV precision default (decided):** int8 for long-context RC sessions, fp32 for short context. `KvPolicy.DefaultFor(maxContext)` returns int8 when `MaxSeq >= 4096` (`KvPolicy.LongContextThreshold`). `Decoder` uses it when no `kvMode` is passed. Explicit `KvMode` still overrides. Fp32 remains for short-context and correctness testing.
- The fp32 gap at 16k (about 22%) is accepted for long context because int8 is the default there. Investigation (Benchmark.md): matvec is not slow in isolation, and serial attention does not help. At 16k both phases are DRAM-bandwidth bound, and fp32 reads about 3.9 GB per token against about 2.5 GB for int8. The gap can only be closed by moving fewer bytes, so it is accepted for explicit fp32 use only.

Earlier design notes follow.

Decisions: sampler and `ILocalModel` included now. No `unsafe` code: kernels use managed arrays with `Span`, `ref`, and `Vector256.LoadUnsafe`/`StoreUnsafe`. No `AllowUnsafeBlocks` in any csproj. Batched API signature defined now, batched path implemented in the optimization step. Benchmarks stay in `RCBench/`, which compiles the production sources. Batched decoding is accepted for Phase 6. Int8 weights are kept (D1).

Files (namespace `OPEN_LRD.Reasoning.Inference`):
- `ModelConfig.cs` record (hidden, layers, heads, KV heads, head dim, FFN, vocab, max context). Tests and RCBench use the benchmark shape until the Phi-4-mini-reasoning shape is wired in (Track C, C1).
- `QMat.cs` int8 matrix with per-row scales.
- `Kernels.cs` scalar, AVX2 serial, row-parallel matvec. `MatVec(QMat, ReadOnlySpan<float>, Span<float>)` and `MatMat(QMat, ReadOnlySpan<float> X, int batch, Span<float> Y)` signatures. Reduction order per output element is fixed, so output is identical for any batch size.
- `KvCache.cs` managed arrays per (layer, KV head), fp32 or int8 with per-row scales.
- `Attention.cs` fused GQA kernel, chunked tasks, ordered merge, fp32 and int8 paths, scalar reference.
- `Decoder.cs` single-sequence forward pass.
- `Sampler.cs` in-repo seeded PRNG (xoshiro256**), temperature 0.7, top-p 0.8.
- `ILocalModel.cs` interface for `RcDecoder` testing.

Tests (`OPEN-LRD.SmokeTests/ReasoningInferenceTests.cs`): kernels vs scalar within 1e-5; parallel bit-identical to serial; fused attention vs scalar at several positions (fp32 and int8); KV write/read round-trip; sampler determinism; fake `ILocalModel` sequencing.

Build changes: `RCBench` compiles `../OPEN-LRD/Reasoning/Inference/*.cs`. The smoke csproj gets matching `Compile Include` entries. `OPEN-LRD.csproj` is not changed.

Performance gate: production kernels must stay within 5% of the RCBench numbers recorded in `.plans/Benchmark.md` (16k sweep, fused fp32). If the gap is larger, stop and report.

Optimization steps after the port, each measured and checked against the scalar reference: bandwidth ceiling test, persistent worker pool, shared-input fusion (Wq/Wk/Wv and W1/W3), multiple accumulators per row, balanced row blocks.

## Recent changes (since the last plan update)

- **Store format v4 (sorted index):** new checkpoints write each partition's index sorted by key. The loader reads it in chunks into flat arrays and binary-searches them. Formats 1 to 3 still load; their indexes are sorted at load and rejected on duplicate keys.
- **Store load performance (1M senses, `--store-bench`):** store open 3.5 s to 2.8 s. Materialize reduced from 31.0 s to 19.3 s median by running the presentation recalculation once instead of twice (`MaterializeDiskStore`). Allocation per materialize 13.0 GB to 7.9 GB.
- **Open path:** tried the same single-recalc change on `OpenDiskStore`. It saved nothing, because open already recalculates once. Reverted. The open cost is the one recalculation itself (about 15 to 18 s at 1M senses).
- **Merge path (500k + 500k senses, `--merge-bench`):** removed two redundant presentation passes. The merge's paged build no longer recalculates, and merge materialize uses an internal overload that skips its own pass. Median merge 99.4 s to 35.7 s; allocation 40.8 GB to 13.2 GB.
- **Parity tests added:** materialized, paged-open, and merged presentations are checked against the in-memory core or a recalculation fixed point (IDs, color, and label exact; size and position within 1e-9). Layout is seeded, so the fixture is reproducible.
- **Presentation recalc allocation:** `BuildNodeDerivationSnapshots`, `NodeLayoutCalculator`, and `CalculateClass` allocate much less. Layout sorts the snapshot set once instead of about eight times, and the link-clearance pass no longer re-sorts all nodes per link. Snapshot building reuses one scratch map and allocates nothing for nodes without links. At 200 nodes with links, recalc drops from 33 ms to 17 ms per call and allocation from 9.3 MB to 0.7 MB. At 50,000 nodes, allocation drops from 400 MB to 131 MB per call; time gain there is within machine noise. Output was verified bit-identical in-process against the pre-change code (temporary verifier, removed). Recorded in `.plans/Benchmark.md`.
- **Known limits:** cross-process byte comparison of presentations is not possible, because node GUIDs are generated per run. The remaining cost (open recalc, GC pauses from gen0 and gen1 promotion of the large live graph) is next on the list. Recorded in `.plans/Benchmark.md`.

- **KV precision policy:** int8 KV is the default for long-context RC sessions (`KvPolicy`, MaxSeq >= 4096). Fp32 stays for short context and explicit use.
- **fp32 gap at 16k investigated, not closed.** Matvec is not slow in isolation, and serial attention does not help. Decode at 16k is DRAM-bandwidth bound. fp32 reads about 3.9 GB per token, int8 about 2.5 GB. Recorded in Benchmark.md.
- **Automatic prefix caching and two-tier KV storage:** `PrefixCache` (RAM LRU tier and disk tier) and `Decoder.Prefill`. Hits are bit-identical to cold prefill. Warm 1024-token prompt takes 0.01 s, against 112 s cold. Tests: 291 passed.
- **Limitation found:** KV storage is one contiguous array per layer sized to MaxSeq. Prefix blocks are copies, so sessions with a shared prefix store it more than once.

## Paged KV cache and block tables (done: steps 1-3)

Goal: fixed-size physical blocks in a shared pool, a block table per sequence, copy-on-write sharing for prefixes, and fused attention that reads through the table.

Design:
- `KvBlockPool` (`OPEN-LRD/Reasoning/Inference/KvPaging.cs`): one pool per model shape and KV precision. Block size is a power of two (default 256 positions). Each block holds all layers and all KV heads for its positions. Free list plus reference count per block.
- `PagedKvSequence`: block table (list of physical block ids), length, and operations `Write`, `Fork` (shares all blocks by reference), and `Clear` (releases blocks).
- Copy-on-write: writing into a block with reference count above 1 first copies the whole block to a fresh block, then releases the old one.
- Attention: `Attention.RunPaged` reads K and V rows through the block table. Same arithmetic order as the contiguous kernel, so output should be bit-identical.
- `Decoder`: a paged constructor binds a sequence. The contiguous path is unchanged.

Tests (planned):
- Paged logits bit-identical to contiguous, fp32 and int8.
- Fork: two sequences share a prefix, then diverge through copy-on-write. Each matches its own cold run.
- Pool exhaustion throws. Release returns blocks to the free list.

Status:
- Step 1, done: `KvBlockPool` (free list, reference counts, copy-on-write block copy) and `PagedKvSequence` (block table, `Write`, `Fork`, `Clear`) in `KvPaging.cs`. `Decoder` has a paged constructor. The contiguous path is unchanged.
- Step 2, done: `Attention.RunPaged` reads K and V rows through the block table. Output is bit-identical to the contiguous kernel.
- Step 3, done: `PagedPrefixIndex` (in `KvPaging.cs`). It maps chain hash to a physical pool block and holds one reference per entry, so prefixes are shared by reference, not copied. `Decoder.Prefill(tokens, index)` appends shared blocks with `PagedKvSequence.AppendShared`. Entries evict LRU and release their reference. `PrefixCache` (copy-based, RAM and disk) is unchanged for contiguous decoders.
- Measured: paged int8 prefill of 512 tokens takes 48.9 s against 48.0 s contiguous (within noise), and logits are identical (Benchmark.md).
- Superseded: batched decoding, batched prefill, and the disk tier for paged prefix blocks were completed in later sections. Still open: tuning the paged attention kernel (it does a table lookup per position).

Tests (smoke suite, 298 passed, 0 failed; paged tests added in steps 1-3):
- Paged logits bit-identical to contiguous, fp32 and int8, across 40 positions in 16-position blocks.
- Fork and copy-on-write: shared partial block is copied on first write, and both branches match their own cold runs.
- Pool exhaustion throws; `Clear` and `Release` return blocks to the free list.
- Shape mismatch, non-power-of-two block size, zero blocks, and copy-based prefix-cache use on paged decoders are rejected.
- Step 3: a second prompt with the same prefix reuses the same physical blocks (reference count 3: two sequences plus the index). Logits are bit-identical to cold prefill. Reuse allocates only the private partial block. Eviction releases the index reference. Clearing sequences and then the index returns every block.

Not in this step: batched decoding over paged sequences, and disk paging of pool blocks.

## Batched decoding over paged sequences (done)

Advances B paged sequences by one token per step. Each weight matrix is read once per step for all B.

- `Kernels.MatMat` and `MatVecEngine.RunBatch`: rows are the outer loop. `DotRowAvx2Group4` converts each int8 weight chunk to float once and feeds it to up to four accumulators. Each accumulator reduces in the same order as the single-sequence kernel, so output is bit-identical for any batch size.
- `BatchDecoder` (`OPEN-LRD/Reasoning/Inference/BatchDecoder.cs`): B `PagedKvSequence`s on one pool. Sequences may differ in length and may share prefix blocks. Projections use `RunBatch`. Attention runs per sequence through `RunPaged`.
- `Decoder.RmsNorm` is now `internal` so both decoders share it.
- Sequences must share one pool. Pool exhaustion mid-step throws, and the caller clears the affected sequences.

Tests (smoke suite, 302 passed, 0 failed, 4 new):
- Batched logits bit-identical to single paged decoders for three sequences of different lengths, fp32 and int8.
- Two sequences sharing prefix blocks, then continuing with different tokens, match cold runs.
- `MatMat` and `RunBatch` match single matvecs bit for bit.
- Validation: mixed pools, empty batch, wrong token count, out-of-range token, shape mismatch.

Measured (`BATCH_BENCH=1`, int8, 512-position contexts, Benchmark.md): single sequence 9.5 tok/s; batch 4 about 30 tok/s; batch 8 about 35 tok/s.

Not done: batched prefill (prompts still run one sequence at a time), batched attention across sequences, and batched decode through the disk tier.

## Batched prefill over paged sequences (done)

- `Decoder.PrefillBatched(tokens, chunk = 64, index)` (`Decoder.cs`): paged decoders only. Reuses indexed prefix blocks first, then runs the uncached suffix in chunks. Per chunk and layer, projections use `MatVecEngine.RunBatch` (each weight read once per chunk). Per token: RoPE, `Write`, and `RunPaged` at that position (causal). Logits are computed only at the prompt end and at indexed block ends.
- Output is bit-identical to sequential `Prefill` (fp32 and int8, chunk sizes 1, 7, 16, 64).
- Measured (512 tokens, int8, Benchmark.md): sequential 55 s, batched chunk 64 18 s.

Tests: 305 passed, 0 failed (3 new). Not done: batched attention across tokens (attention is per position), and batched prefill through the disk tier.

## Batched attention across tokens and disk-tier batched prefill (done)

1. **Batched attention across tokens.** `Attention.RunPagedChunk` handles all tokens of a prefill chunk in one call. Tasks are (KV head, 1024-position chunk). Each K or V row is read once per task and applied to every chunk query that can see it. Per query the arithmetic and merge order match `RunPaged`, so output is bit-identical. `Decoder.ForwardChunk` writes the chunk's K and V for a layer first, then calls it once.
2. **Disk tier for paged prefix blocks.** `PagedPrefixIndex` takes an optional spill `PrefixCache`. Evicted entries are copied out of the pool (`KvBlockPool.CaptureBlock`) and spilled. A RAM miss checks the spill store; a hit allocates a pool block, restores it (`RestoreBlock`), and re-indexes it. `PrefillBatched` uses this through `TryGet`.
3. **Bug found and fixed in `PrefillBatched`.** Completed blocks were indexed with the last allocated block (`Table[Count - 1]`). When a chunk ran past a block boundary, that was the next block, so a hash pointed at the wrong physical block. The fix uses `Table[p / BlockSize]`. Chunk sizes aligned to the block size had hidden the bug. The disk-tier test (chunk 7) caught it.

Measured (`PREFILL_BENCH=1`, 512 tokens, int8): batched chunk 64 18.6 s (previously 18.2 s, within noise, so attention was not the bottleneck). Disk tier: first prefill 18.6 s; a second prefill with both blocks restored from disk takes 0.04 s with identical logits.

Tests at that point: 307 passed, 0 failed. New: batched attention across the 1024-position boundary (fp32 and int8, plus decode afterwards); disk-tier batched prefill (fp32 and int8), with a disk hit, shared restored block, and every pool block returned.

Not done: batching attention across layers or across sequences; disk tier for `BatchDecoder`; compression of disk blocks.

## Constraints (shared)

- Pure C#, no external NuGet packages. `System.Runtime.Intrinsics` and `System.Text.Json` are allowed.
- Hardware: i7-11800H (8C/16T, AVX2), 16 GB RAM, WSL2 for benchmarks.
- Reproducibility: bit-identical output on the same machine.
- Single write path to `LRD_Core`: multi-object writes go through `ReasoningWriteBatch` or `ReasoningTransaction`.
- New code goes into new folders where possible, to limit merge conflicts.

## Shared-file hotspots

These files are touched by more than one track. Edits to them are serialized, one track at a time:

- `OPEN-LRD/LRD_Core.cs`
- `OPEN-LRD/Persistence/PartitionedBinaryStore.cs`
- `OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj`
- `OPEN-LRD.SmokeTests/Program.cs`
- `OPEN-LRD/App.xaml` and `App.xaml.cs` (PhysicsSim `--sim` path only)

## Execution order

```
Stream 1 (LRD_Core, serialized)     Stream 2 (independent)          Stream 3 (independent)
------------------------------      -------------------------       ----------------------
BP-1  maps and cleanup              BP-3  pure math                 PS-0  VecN, integrators,
BP-2  batch staging                 (LinkLearning.cs)                     FFT, CG solver
  |                                   |                             PS-2  N-body (needs PS-0)
  v                                   v                             
Phase 3  format v4                  A1.6-A1.11  attention kernel    
  |                                   |                             
  v                                   |                             
Phase 4  final-answer hook          Phase 2  RC decoder (needs A1.5)
  |                                   |
  v                                   |
BP-4..BP-6  path search, penalties,  |
            feedback call           |
  |                                   |
  v                                   v
PS-1  graph bridge, JSON config, --sim in App.xaml  (needs Stream 1 merged)
  |
  v
Phase 5  tests (RC and BP)
```

Rationale:
- Stream 2 and Stream 3 do not touch `LRD_Core.cs`, so they run while Stream 1 is in progress.
- BP-3 is pure math, so it is tested first, before any graph code exists.
- A1.6-A1.11 is gated on the 16k decode target (5 tok/s on the benchmark shape; 3.5 tok/s on the real shape, D14). It is the most urgent kernel work.
- PS-1 (graph bridge) waits for Stream 1, because it depends on `BeginReasoningWriteBatch` and the `LinkCosts` partition conventions.

## Stream 1: LRD_Core changes

### BP-1: Maps and cleanup
- Add `LinkLogits` (in-memory) and `LinkCosts` (persisted in v4) to `LRD_Core`.
- Clean up both maps on link removal. Verify `ShouldStoreReverse` and the removal path first.
- Clean up both maps in `ResetCore()` (D10).

### BP-2: Batch staging
- Add `StageLinkWeightUpdate` to `ReasoningTransaction` and `ReasoningWriteBatch`, with phase-1 validation.
- Commit applies weight, logit, and penalty changes, with rollback actions like existing boxes.
- `UpdateTrustedLinkWeight` writes immediately and cannot roll back. Feedback never calls it during a batch.

### Phase 3: Storage (format v4)

Status: **done.** Round-trip and merge tests cover the new partitions. No real v3 files exist to test against, so the v3 test uses a synthetic fixture (`CoreDiskStreamingTests.FormatThreeLoadResetsPenaltiesOnce`), built from a v4 store by rewriting version fields and the manifest. It also found that the loader rejected v1-v3 stores missing partitions 13-16; fixed. The release note for the v3 to v4 penalty reset is deferred until the first release, since no release has been built yet. The v4 key-sorted index is implemented and tested (`PartitionedBinaryStore.cs`, `CoreDiskStreamingTests.SortedIndexFormatIsEnforced`). Partitions 13 to 16, the `RcStore` types, persistence, and merge are implemented and tested (`CoreDiskStreamingTests.AuxiliaryPartitionsRoundTrip`, `AuxiliaryPartitionsMerge`). Formats 1 to 3 still load; their record-order indexes are sorted at load and their missing partitions load empty, which resets penalties. Measurements: `.plans/Benchmark.md`, "Store load benchmark".

Constraints from the benchmark review:
- Memory-mapped index lookup is not implemented. If it is added, store files must stay exclusively locked while a save is in progress (saves already write with `FileShare.None`). Readers that map files must be released before a save replaces the store directory.
- The index sort holds one 48-byte entry per record in memory during a write.

- Types: `RcSession`, `RcTurn` (Reasoning or Summary, text, token counts, finish reason, parent ID), `RcStore`.
- New `DiskPartition` values:

  | Partition | Value | Contents |
  |---|---|---|
  | `TextConversations` | 13 | `TextConversationDictionary` |
  | `SymbolicConversations` | 14 | `SymbolicConversationDictionary` |
  | `RcSessions` | 15 | `RcStore` sessions and turns |
  | `LinkCosts` | 16 | Per-assertion base cost and penalty |

- Bump `CurrentFormatVersion` 3 to 4. Readers accept v1-v3. New partitions load empty. Penalties reset once on upgrade. Document in release notes at first release.
- Update `StreamTrustedDictionariesToDisk`, `StreamTrustedDictionariesFromDisk`, and `OpenDiskStore`. Check whether the paged cache needs entries for the new partitions.
- `LinkLogits` is not persisted. It is re-derived from weights on load.

### Phase 4: Final-answer hook (done)
- `StageRcAnswer(sessionId, boxedContent)` stages extracted content as an untrusted `SentenceBox`. Order: symbols, words, sentence.
- Verified names: `SetUntrustedSymbol`, `SetUntrustedWord`, `SetUntrustedSentence`, and the removal methods `RemoveUntrustedSymbol/Word/Sentence`. Staging reuses `ConversationCodec`'s text path.
- Deviation: the plan said to use `ReasoningWriteBatch`. Its `StageSymbol/Word/Sentence` promote to trusted, so they cannot stage untrusted content. Staging therefore calls the `SetUntrusted*` methods directly, and undoes its own additions if a later step fails.
- Reasoning and summary turns are never staged; only the answer is.

### BP-4 to BP-6: Path search, penalties, feedback
- Traversable edges: non-structural links only. Each assertion is used at most once per simple path.
- Edge score `s(e) = log w(e) - λ · cost(e)`. Skip `w = 0`.
- Ties within 1e-9. Tie cap 16, with a `Truncated` flag.

Search design (as built, replacing the earlier depth-first enumeration):
- Edge cost `c(e) = -log w(e) + lambda * cost(e)`, nonnegative for `w` in (0, 1] and cost >= 0. Edges with `w = 0` and structural links are skipped.
- Best path: Dijkstra over `(node, hops)` states, so `MaxHops` is a hard constraint. Any walk returned is reduced to a loopless path by removing cycles. That never raises cost, and it keeps every ban that held for the walk.
- Ties and alternatives: Yen's algorithm for up to K = 17 loopless paths in cost order (TieCap + 1). Search stops early once the next path falls outside the 1e-9 tie band. Results are capped at 16 ties; `Truncated` is set when more than 16 tie.
- Assertion-once: a symmetric link gives two directed edges with one assertion. A loopless path cannot use both, so the rule holds without a separate check (tested).
- Budget: `MaxRelaxations` caps edge relaxations per search. Exceeding it throws. It never returns a partial answer.
- Verification: a randomized comparison against exhaustive simple-path enumeration (40 graphs, 6 nodes, two hop limits) agrees on best score, tie set and order, and truncation. Edge cases cover the hop limit, the zero-cost tie cap, and assertion-once.
- Benchmark (10k nodes, 100k links, seeded, `--scale-gate`, MaxHops 6, 20 searches): average 61.6 ms per search, all found, no truncation, max ties 1. Hop-2 comparison: 1.0 ms average.
- Ties are sorted by fewest hops, then lexicographic assertion IDs. The first is the selected path; at most 16 are returned.
- Effective cost `min(base + penalty, maxCost)`.
- Penalties (Option A): if `y < threshold`, add `penaltyStep` to the path; if `y ≥ threshold`, multiply by `decay`. All parameters come from a required `LinkLearningOptions` record.
- Feedback call: `LinkFeedbackResult ApplyOutcomeFeedback(Guid sourceNodeId, Guid targetNodeId, double observedOutcome, double learningRate, LinkLearningOptions options)`.
  - Validate inputs. Tie-break: fewest hops, then lexicographic assertion IDs. Return all ties.
  - Stage all weight and penalty changes in one batch. Rebuild the Skills snapshot once at commit. (As built: the batch commit suspends presentation recalculation and runs it once; the Skills graph edges are updated per link within the commit.)
  - Targets: trusted, non-structural links only.

### Stream 1: Remaining gaps

Status key: **Done** = implemented and tested. **Partial** = part done, remainder listed.

1. **Feedback atomicity (`LRD_Core.cs`, `ApplyOutcomeFeedback`).** Done. All logits, weights, and costs are computed before any write. `LinkLogits` is written only after `batch.Commit()` succeeds. The pre-commit read is non-caching (`ResolveLinkLogit`). Tested with the internal `FeedbackBeforeCommitHook` seam (`FeedbackCommitFailureLeavesState`): weights, costs, and logit cache unchanged after a failed commit.
2. **Penalty overflow.** Done. Penalty steps saturate at `options.MaxCost` (decision b). Tested: `FeedbackPenaltyCapZeroRateAndSelfPath` (cap at 0.3, then decay from the capped value to 0.15).
3. **Undecided semantics.** Done. `learningRate == 0` is allowed: weights unchanged, penalties still applied (tested). `source == target` returns an empty result with `Applied == false` (tested).
4. **Load/merge dangling-cost inconsistency.** Done. Load and merge both skip a dangling `LinkCosts` record, call `Debug.WriteLine`, and add the message to `LRD_Core.StoreWarnings` (`DanglingLinkCostsSkippedWithWarning`). Also done: `LinkCostMergePreference` (BaseWins keeps the existing cost, IncomingWins replaces it), `ConversationConflictRejectedOnMerge` (identical content accepted, different text rejected), and `FormatThreeLoadResetsPenaltiesOnce` (a synthetic format 3 store built from a format 4 store). That test found a real bug: the manifest loader rejected any store missing partitions 13 to 16, so format 1 to 3 files could not load. Fixed with `IsOptionalPartition`, which makes those partitions optional only for formats below 4. Format 4 stays strict.
5. **Feedback scope and failure seams.** Done. Feedback updates every path in `search.Ties`, each assertion once, with one penalty step per assertion (decision a). `LinkFeedbackResult` reports the best path's confidence and loss. Tests added: T5.11 (`SynonymLinkUpdatedOnce`), T5.13 (`RepeatedFeedbackReducesLoss`), T5.16 (`ResetCoreClearsFeedbackState`). `StageRcAnswer` failure seam: `ConversationCodec.StageStepHook` fires before each symbol, word, and sentence stage. `StageRcAnswerMidStageFailureRollsBack` injects a failure at each step and checks that the untrusted symbol, word, and sentence counts return to their pre-call values, and that the session is unchanged.
6. **Search worst-case coverage.** Done. `CoreNodeGraphTests.RunWorstCaseSearchBenchmark` (under `--scale-gate`) runs a tie-heavy 20x8 layered graph and a 50-node parallel-edge chain. Both truncate at the 16-tie cap in about 30 to 33 ms per search. `FindBestLinkPath` now clamps `MaxHops` to N - 1 (a loopless path cannot be longer), with results unchanged. Small default-run test: `ParallelEdgesAndHopBoundSmall`. Numbers are in `.plans/Benchmark.md`, which this pass created because it did not exist yet.

## Stream 2: Reasoning Cache inference

### BP-3: Pure math (`Reasoning/LinkLearning.cs`)
- Path confidence `c = Π wᵢ`. Prefix and suffix products give `P₋ᵢ` without division.
- Loss `L = ½(c - y)²`. Gradient `dL/dzᵢ = (c - y) · P₋ᵢ · wᵢ(1 - wᵢ)`.
- Parameterization `w = sigmoid(z)`. If stored weight disagrees, re-derive `z = logit(clamp(w, 1e-9, 1 - 1e-9))`.
- Test first (T5.6) with finite differences, before any graph code.

### A1.6 to A1.11: Attention kernel
- A1.6: contiguous per-layer KV buffer with precomputed offsets. Remove per-call `fixed` pinning. Block over positions for GQA (20/4 heads). Target about 5-8 ms per 1k positions (currently about 23).
- A1.7: parallel attention across heads with fixed reduction order.
- A1.8: KV-cache precision: int8 with per-position scales, or float16. Measure quality against float32 before adopting.
- A1.9: numerical check of vectorized and quantized attention against the scalar reference. Tolerance about 1e-5.
- A1.10: remove per-call allocations in the parallel matvec.
- A1.11: re-run the 16k gate. Pass: 3.5 tok/s at 16k on the real shape (relaxed from 5, D14, Track C C6). Record in `.plans/Benchmark.md`.
- Can proceed on the benchmark shape (hidden 2560, 28 layers, 20/4 heads, head dim 128). The gate must be re-measured on the real shape (hidden 3072, 32 layers, 24/8 heads, FFN 8192, context 16384), Track C step C6.

### Phase 1 remainder: Model runtime (`Reasoning/Inference/`)
- A1.1 byte-level BPE tokenizer (done: algorithm, merge table caller-supplied). A1.2 versioned weight format (not started; Track C, C3). A1.3 forward pass (RMSNorm, RoPE, GQA, SwiGLU, KV cache). A1.4 sampler (temperature 0.7, top-p 0.8, in-repo seeded PRNG). A1.5 `ILocalModel` interface.

### Phase 2: RC decoder (`Reasoning/`)
- A2.1 Loop per paper Eq. 5.1-5.2: reasoning turn, then summary turn. Done. Prompts I_R and I_S are supplied through `RcPrompts` (versioned) until the Figs. 17 and 18 texts are extracted into constants.
- A2.2 Config: T = 12, H_S = 2048, H_R = 16384. Stop on `\boxed{}`.
- A2.3 Answer extraction: last `\boxed{}` in the final reasoning turn.

## Track C: Model conversion, LoRA, and growth

Full detail in `.plans/ReasoningLayer2.md` (Track C, decisions D1, D13-D19). Summary:

- **Model (D1):** Phi-4-mini-reasoning, `Phi3ForCausalLM`, about 3.8B, MIT. Source `Phi-4-mini-reasoning-BF16.gguf`. Int8 group-wise weights, group 64. Tied embeddings.
- **Shape:** hidden 3072, 32 layers, 24 query heads, 8 KV heads, head dim 128, FFN 8192, vocab 200064, context 16384.
- **Engine additions (C1):** partial RoPE (0.75), LongRoPE long factors at all positions, tied LM head.
- **Gate (D14):** 16k decode relaxed to 3.5 tok/s, int8 KV.
- **Growth (D15):** fp32 LoRA rank 16 on Q, V, O, MLP down (frozen int8 base), plus learned links, weights, and penalties.
- **Training (D16):** allowed in this repo. Manually triggered. Source: live RC sessions or a fixed corpus.
- **Conversion (D17):** separate project outside this repo. Output loaded by OPEN-LRD.
- **Corpus (D18):** fixed RC corpus from a separate project.
- **Fallback (D19):** if rank 16 is poor, test ranks 32 and 8 and report all three.

Steps:
- C1 Engine shape support (partial RoPE, LongRoPE, tied head, validation).
- C2 Converter, separate project (BF16 GGUF to group-64 int8, MIT notice, source hash).
- C3 Format A1.2 reader and writer in repo, with corrupt-file tests.
- C4 Tokenizer: 200k vocab, merges, pre-tokenizer, specials, golden tests.
- C5 Logit check vs BF16 reference (reference forced to long factors). Tolerance from measured error.
- C6 Speed gate at 16k against 3.5 tok/s. Stop and report on failure, before training.
- C7 RC prompts I_R and I_S (blocked on paper text extraction).
- C8 Fixed RC corpus from the separate project.
- C9 Quality gate: math set with reference answers, int8 vs BF16.
- C10 LoRA training with gradient check, manual trigger, memory and time recorded.
- C11 Adapter save and load, bound to base checksum.
- C12 Growth test on the real model.

Order: C1 to C4 in parallel (C2 outside repo). C5 after C1 to C3. C6 gates C10.

Status: planned. Nothing implemented.

## Stream 3: PhysicsSim

Full design in `.plans/PhysicsSim.md`. Code in `OPEN-LRD/PhysicsSim/`, namespace `OPEN_LRD.PhysicsSim`.

### PS-0: Foundation (no shared-file edits)
1. `VecN` with a 3D fast path. Finite-value and dimension checks.
2. Velocity-Verlet, RK4, fixed-step loop with a deterministic seed.
3. CG linear solver and FFT (radix-2, Bluestein fallback).
4. Tests: integrator order, harmonic oscillator, FFT round-trip.

### PS-2: N-body (no shared-file edits)
5. Particles in N dimensions. Pair force from a law object. Built-in gravity and Coulomb fallbacks.
6. Softening, optional cutoff, per-step energy and momentum diagnostics.
7. Tests: two-body period, energy drift bound, momentum conservation, consistent 2D and 3D results.

### PS-1: Graph bridge, config, headless mode (needs Stream 1 merged)
8. Law nodes: `Function`-type nodes with expression string, ordered variables, and units. Loaded by label via `GetTrustedNodeByTarget`. Parsed with `ExpressionParser`.
9. Run registration: one `Source` node per run. Parameters as `Custom` links (`Origin = Reasoning`). Summaries as link labels. Weights in [0,1].
10. Result files: `<run>.csv` or `.bin` in the configured output directory. Only paths go in the graph.
11. Writes batched through `BeginReasoningWriteBatch`. No per-step graph writes.
12. JSON run config (`System.Text.Json`) with validation. Laws referenced by label only; no expression text in the config.
13. `--sim <run.json>` mode: `App.xaml` drops `StartupUri`; `App.xaml.cs` opens `MainWindow` only without `--sim`. The sim path must not create a window or need a display.

## Phase 5: Tests (`OPEN-LRD.SmokeTests`)

Register new test files in `Program.cs` and the csproj. Run with `dotnet run --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj`.

- `ReasoningTests.cs`: fake-model turn sequencing, determinism, RC and conversation-map round-trips, v3 to v4 load, hook staging and atomicity.
- `LinkLearningTests.cs`: finite differences (path lengths 1-3), search optimality vs brute force, ties and cap, zero-weight edges, structural links skipped, reverse-stored links updated once, penalty behavior, convergence, atomicity, `ResetCore()` clearing.
- `PhysicsSimTests.cs`: `VecN`, integrators, FFT, N-body checks, law round-trip, run recorded and read back, config validation errors.

## Milestones

1. BP-3 math tests pass (Stream 2).
2. A1.6-A1.9 kernel and numerical checks pass (Stream 2).
3. PS-0 and PS-2 tests pass (Stream 3).
4. BP-1 and BP-2 merged (Stream 1).
5. Phase 3 format v4 with v3 to v4 round-trip test (done).
6. Phase 4 hook and BP-4 to BP-6 with feedback tests (done).
7. PS-1 graph bridge and `--sim` mode.
8. A1.11 16k gate passed on the benchmark shape (5 tok/s, done). Must be re-measured on the real shape at 3.5 tok/s (Track C, C6). A1.3 to A1.5 and the A1.1 algorithm are done. Remaining: Track C (A1.2 format, tokenizer vocab, LoRA training, growth test), the I_R and I_S prompt texts, and a real-model RC test.
9. Phase 5 test suite complete.

## Open items

1. Model fixed (D1): Phi-4-mini-reasoning. Open: fixed RC corpus size and source, and whether it includes reference answers (D18, separate project). Track C steps C1 to C12 are planned.
2. Phase 6 (answer promotion) is out of scope; design not settled.
3. Decide whether `.plans/ReasoningCache.md` and `.plans/BackPropagation_Plan.md` are deleted or kept as history.
4. Physics Phase 3 modules (fields, rigid bodies, fluids, spacetime) need separate approval.
5. Before the first release, document the v3 to v4 penalty reset in its release notes. No release has been built yet.

## Coverage and edge-case tasks

Added from the plan review. P1 items are correctness or blocking; P2 items are important coverage or design decisions. Low-priority future tests are listed at the end.

### P1: Correctness and blocking

1. **RC context budget.** `RcConfig.Default` sets `H_R = 16384`, equal to the model's `MaxSeq`, so `RcDecoder.Generate` rejects every non-empty prompt (`RcDecoder.cs:196`). `.plans/ReasoningLayer2.md:39` also assumes an 18-20k context, which exceeds the 16384 limit. Define a budget that keeps prompt + generated tokens within `MaxContext` (for example reduce `H_R`, split the reasoning and summary limits, or add a sliding context), and update A2.2 and the paper-config section. Tests: prompt exactly at the limit, one token over, and a full turn that reaches `MaxContext` without throwing.
2. **Paged prefix-index collision safety.** In `KvPaging.cs:415-428`, when a RAM entry has the same hash but different tokens or parent, the disk-restore branch restores a block, `Insert` is a no-op, the fresh block is released, and the method returns `map[hash].Value.Block` (the mismatched entry). Fix the branch so a collision is either a miss or the new entry replaces the old one, and never return an unverified block. Add a test with an injected collision (internal hash seam) asserting that the returned block matches the requested tokens and parent.
3. **Feedback atomicity and numeric limits.** `ApplyOutcomeFeedback` writes `LinkLogits` before the batch commits (`LRD_Core.cs:5093-5103`), so a failed stage or commit leaves stale logits. Move the logit writes into the commit/rollback path, or re-derive them on failure. Also saturate `Penalty` at a finite cap (or reject overflow) before `new LinkCost` (`5098-5101`); decide whether `learningRate == 0` is allowed and make the plan and validation agree (`5069`); define `source == target` semantics (`5046-5047`). Tests: penalty overflow, zero learning rate, self-path, and commit-failure rollback through an internal test hook.
4. **Physics overlap and step atomicity.** `NBody.ComputeAccelerations` throws on coincident particles after positions have advanced (`NBody.cs:212-216`), leaving a half-stepped system. Validate overlaps before mutating state, or document and test the partial-state contract. Add a test that an overlap failure leaves positions, velocities, and accelerations unchanged.

### P2: Coverage and design

5. **Prefix cache collision behavior.** `PrefixCache.Lookup` returns a miss when a RAM hash matches but tokens or parent differ, without checking the disk tier (`PrefixCache.cs:207-218`). Either check the disk tier on a RAM mismatch or document the miss. Add a collision test.
6. **Physics cutoff consistency.** The potential is not shifted at the cutoff (`NBody.cs:154-166`), so `U` jumps when a pair crosses it. Shift `U` to zero at the cutoff (or smooth the force) and add an energy-drift test with a cutoff. Also add an optional consistency check that a custom `IPairLaw` satisfies `F = -dU/dr` within tolerance.
7. **Deterministic seed.** `FixedStepLoop` and `NBody` have no RNG (`Integrators.cs:93-123`), but the PS-1 config includes `seed`. Define the seeded RNG type, wire it into the run config and any stochastic module, and test that the same seed reproduces the same run.
8. **Tokenizer and generation cost/correctness.** `BpeTokenizer` stores a full byte expansion per token and rescans the sequence per merge (`BpeTokenizer.cs:33-84`); set memory and encode-time targets for the 200k vocab. `RcDecoder` re-decodes the whole output on every token to detect `\boxed{}` (`RcDecoder.cs:218-223`); make detection incremental. Add tests for escaped braces, EOS/BOS/special tokens, and the chat template (C4).
9. **Concurrency and resource limits.** Document that `KvBlockPool`, `PagedKvSequence`, `PagedPrefixIndex`, `PrefixCache`, `Decoder`, `BatchDecoder`, and `RcDecoder` are not thread-safe. Decide how Phase 6's independent passes run (serialized or locked). Add a disk-cache size/cleanup policy, cross-process file locking, and atomic disk writes. Test pool exhaustion and a disk write failure.
10. **Merge and persistence coverage.** Add a `LinkCosts` merge test for both `BaseWins` and `IncomingWins` (`AuxiliaryPartitionsMerge` currently stages no costs), a conversation-conflict rejection test, and a synthetic v3-to-v4 fixture that checks penalties reset once. Reconcile the load behavior (a dangling cost throws) with the merge behavior (a dangling cost is skipped) and test both.
11. **Missing Phase 5 tests.** Add T5.11 (a reverse-stored link is updated once), T5.13 (repeated feedback reduces loss), and T5.16 (`ResetCore` clears `LinkLogits` and `LinkCosts`). Extend gradient tests to path lengths 4-6+ and check underflow behavior. Add test seams for `ApplyOutcomeFeedback` commit failure and `StageRcAnswer` mid-stage failure.
12. **Search worst-case coverage.** The scale benchmark reports at most one tie; add a tie-heavy and parallel-edge benchmark, and validate an upper bound on `MaxHops` relative to node count. Record results in `.plans/Benchmark.md`.
13. **Adversarial file tests.** C3 covers bad magic, version, checksum, and truncation, but not headers that declare huge layer or vocab counts. Add size caps and tests for both the model format and the store partitions.
14. **LoRA training design (C10).** Specify backward through the frozen int8 base (dequantized weights versus a straight-through estimator), activation memory and checkpointing, optimizer state, and batch and sequence limits. Record the memory and time budget before implementation.
15. **PS-1 result files and config.** Specify CSV and binary format, precision, atomic write, path validation, and JSON array and size limits. Define how `--sim` is tested where WPF and Windows are unavailable.

### Low priority: possible future tests

- Test-count and file-name bookkeeping in this document (`ReasoningTests.cs` versus `RcDecoderTests.cs`).
- `source == target` zero-hop behavior once defined.
- `learningRate == 0` no-op semantics once decided.
- `ResetCore` idempotency and repeated clearing of the new maps.
- `RcSession` alternating-turn and parent-order validation from disk.
- `RcStore.Add` duplicate-session behavior.
- Sampler edge cases: `topP = 1`, all-equal logits, one logit, and extreme temperatures.
- `ModelConfig` validation for vocab and max-sequence bounds.
- N-body with more than three bodies, large N, and long-run drift with and without a cutoff.
- FFT length 1 and very large Bluestein inputs; CG on singular and non-SPD operators.
- Full-context memory measurement, an end-to-end RC run, and int8-KV quality on real model outputs (blocked on the converted model).
- Phase 6 provenance on staged RC answers (blocked on the Phase 6 design).

## Risks

- Stream 1 conflicts: serialize edits to the hotspot files listed above.
- Track C is independent of Stream 1 until C12 (growth test), which needs the BP path.
- The 16k gate passes with the corrected primed-KV figure (int8 about 7.7 tok/s, fp32 about 5.3 tok/s). The earlier 8 to 9 tok/s figure was optimistic. It was measured with random weights and 4-step samples. Re-check on the real model once the Phase 1 forward pass is in place.
- Model quality is not evaluated. Phi-4-mini-reasoning is about 3.8B, larger than the earlier 2B placeholder, so the speed budget is tighter. The 3.5 tok/s gate at 16k must be measured on the real shape (C6). Fp32 KV at 16k is expected to miss it (about 4.3 GB KV per sequence).
- Reference mismatch: the logit check must force the BF16 reference to LongRoPE long factors, or results differ for reasons unrelated to quantization (C5).
- Training memory: backward through 32 layers needs stored activations. Training is limited to short sessions, and the budget is set by measurement (C10).
- Dimension-generic physics costs speed. The 3D fast path is required.
- Graph writes are globally locked. Physics writes only summaries to the graph.
- Verify `ShouldStoreReverse`, the link removal path, and untrusted staging method names before writing code that depends on them.
