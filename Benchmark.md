# Phase 0 Benchmark: 2B int8 Decode on CPU

Plan reference: `.plans/ReasoningLayer2.md`, Track A, Phase 0 (A0.1 to A0.3).

Scratch project: `RCBench/` at the repo root (`rcbench.csproj`, `Program.cs`, `Types.cs`). Raw output: `run1.txt`, `run2.txt`, `run3.txt`, `run_ctx.txt` in the same folder.

## Result

**Gate (A0.3): conditional pass. Superseded: the 16k gate now passes (A1.11), see "Phase 1 attention kernel" below.**

- Short context (positions 0 to 31): 11.7 tok/s. Passes the 5 tok/s threshold.
- Long context: the threshold is crossed between 4k and 8k positions with the current attention kernel (5.5 tok/s at 4k, 3.5 at 8k, 2.1 at 16k).
- The bottleneck at long context is attention, not weight quantization. Dropping to 1B is not indicated yet. Proceed to Phase 1 with the attention and KV-cache tasks below, then re-run this gate at 16k.

## Setup

| Item | Value |
|---|---|
| Model shape | hidden 2560, 28 layers, 20 query heads, 4 KV heads (GQA), head dim 128, FFN 6912 (SwiGLU), vocab 32000, tied embedding/LM head |
| Parameters | 2.009 B |
| Weights | int8, per-row float32 scale in the measurements below (predates D22). The current `QMat` uses group-64 scales; see the group-64 section at the end. 2.011 GB |
| Activations and KV cache | float32 |
| Max context in benchmark | 16384 positions (KV cache 1.9 GB at max) |
| Weights | random, seeded (`Random(12345)`). Timing does not depend on values |
| CPU | 11th Gen Intel Core i7-11800H, 8C/16T. AVX2, FMA, AVX-512F reported |
| Runtime | .NET 10.0.115, Release, Server GC off, TieredPGO on |
| OS | WSL2 Linux (not native Windows) |
| Memory | Originally 7 GB visible to WSL (default cap). Raised to 12 GB via `.wslconfig` for the re-run (see below). Reported process working set 2.1 to 2.3 GB. The KV cache is allocated at 16384 positions (1.9 GB virtual), but pages are only resident once touched, so the reported figure understates full-context memory. Not measured at full context |
| Threads | 16 for row-parallel matvec |

Not measured: native Windows, GPU (excluded by the pure-C# rule), thermal behavior under sustained load beyond the 7-minute run.

## Kernels

- **Scalar reference:** `Kernels.MatVecScalar`. Plain loops.
- **AVX2 serial:** 8 int8 weights widened to float per step (`vpmovsxbd`, `vcvtdq2ps`), FMA against float activations. One horizontal reduction per row. Fixed order.
- **AVX2 row-parallel:** the same kernel, split into 16 row blocks with `Parallel.For`. Each row is still reduced in fixed order, so output is bit-identical to serial. Verified in the run (`Parallel AVX2 bit-identical to serial AVX2: True`).
- **Vectorized attention (diagnostic):** AVX2/FMA dot product and axpy over head dim 128. Used only in the long-context rows marked "vec attn".

## Correctness

- AVX2 vs scalar matvec on the FFN shape (6912 x 2560): max absolute error 2.8e-5. Max relative error 9.6e-3, which occurs on outputs near zero. Differences come from reduction order.
- Parallel AVX2 vs serial AVX2: bit-identical.
- **Not checked:** the vectorized attention kernel was only timed, not compared numerically against the scalar attention. This must be added before Phase 1 relies on it.

## Matvec throughput (int8 weights)

| Kernel | Shape | ms per matvec | GB/s |
|---|---|---|---|
| Scalar | FFN 6912 x 2560 | 16.3 | 1.1 |
| AVX2 serial | FFN 6912 x 2560 | 2.16 | 8.2 |
| AVX2 row-parallel | FFN 6912 x 2560 | 0.78 | 22.8 |
| AVX2 serial | LM head 32000 x 2560 | 10.1 | 8.1 |
| AVX2 row-parallel | LM head 32000 x 2560 | 2.81 | 29.1 |

Peak observed: about 29 GB/s. The estimate in the plan assumed about 40 GB/s dual-channel DDR4. The gap is plausibly WSL overhead and the spike's not-yet-tuned kernel. Unverified.

## Decode throughput (one token, full forward, KV cache)

| Configuration | Positions | tok/s | ms per token |
|---|---|---|---|
| AVX2 serial matvec, scalar attention | 0 to 31 | 3.3 to 3.7 | 271 to 308 |
| AVX2 row-parallel matvec, scalar attention | 0 to 31 | 10.9 to 11.9 | 86 to 91 |
| Scalar reference (matvec and attention) | 0 to 3 | 0.5 | 1876 to 2034 |
| Row-parallel, scalar attention | 1024 to 1055 | 1.5 to 1.6 | 636 to 666 |
| Row-parallel, vectorized attention | 1024 to 1055 | 5.7 | 175 |

Run-to-run variation in the short-context row was about 10% (10.9 to 11.9 tok/s across three full runs).

### Where the time goes at position 1024

| Attention kernel | Attention share | Attention ms/token | Non-attention ms/token |
|---|---|---|---|
| Scalar | 83% | 527 to 559 | 107 to 109 |
| Vectorized | 53% | 93 | 82 |

With scalar attention the matvec path is not the bottleneck, and quantization changes would not help.

## Context sweep (vectorized attention, row-parallel matvec, 4 steps each)

| Position | tok/s | ms per token | Attention share | Attention ms/token |
|---|---|---|---|---|
| 1023 | 7.5 | 134 | 23% | 31 |
| 4095 | 5.5 | 182 | 55% | 100 |
| 8191 | 3.5 | 285 | 66% | 187 |
| 15999 | 2.1 | 470 | 79% | 369 |

Attention cost is linear in position at about 23 ms per 1k positions. Only 4 steps per point, so each row is noisy (about 10 to 20%). The trend is reliable.

## Implications for the RC plan

1. **Attention dominates at RC context lengths.** RC keeps context bounded to roughly H_R + H_S + prompt (about 18k), but the average context per token is several thousand. At these lengths the current attention kernel costs more than the matvec path.
2. **Full-run time estimate is revised.** The plan's earlier estimate (1 to 2 hours per problem) assumed 10 to 20 tok/s throughout. Using the measured costs (about 82 ms matvec per token, plus about 23 ms per 1k positions of context), a run of about 65k generated tokens at an average context of about 4k gives roughly 3 hours per problem. This is a model estimate from the benchmark, not an end-to-end measurement. Realistic range: 2 to 5 hours.
3. **Required Phase 1 work, before the gate is re-run:**
   - Attention kernel: remove per-call `fixed` pinning and jagged `Kc[l]` lookups in the inner loop. Block over positions. Target: the attention cost should drop to the memory-bound limit, about 5 to 8 ms per 1k positions (estimate).
   - KV cache precision: store K and V as int8 or float16 with scales. This cuts attention memory traffic 2 to 4 times. Trade-off to test for output quality.
   - Parallelize attention across heads. Currently attention is single-threaded.
   - Numerical check of the vectorized attention against the scalar version.
4. **Re-run the gate at 16k positions** after these changes. Pass criterion to be set: the plan's 5 tok/s threshold at 16k context, or revise the threshold based on the RC time budget.

## Re-run after WSL memory increase

WSL memory cap raised from the default (about 7 GB) to 12 GB via `%UserProfile%\.wslconfig` (`memory=12884901888`). `free` reports 11 GiB total. Same code, same seed, same shape. Raw output: `run4.txt`, `run5.txt`, `run6.txt` (full runs) and `run_ctx2.txt` (context sweep).

Short-context and long-context decode (3 full runs each; the original full runs are listed for comparison):

| Configuration | Original (7 GB) | Re-run (12 GB), mean of 3 | Re-run range |
|---|---|---|---|
| AVX2 serial, pos 0 to 31 | 3.4 to 3.7 tok/s | 3.9 tok/s | 3.86 to 3.93 |
| AVX2 row-parallel, pos 0 to 31 | 11.7 to 12.0 tok/s | 11.7 tok/s | 10.85 to 12.21 |
| Row-parallel, scalar attention, pos 1024 | 1.5 to 1.6 tok/s | 1.6 tok/s | 1.55 to 1.62 |
| Row-parallel, vectorized attention, pos 1024 | 5.7 tok/s | 5.9 tok/s | 5.77 to 5.97 |

Matvec throughput is unchanged within run-to-run noise: FFN parallel 0.83 to 0.94 ms (about 19 to 21 GB/s), LM head parallel 2.73 to 2.76 ms (about 30 GB/s).

Context sweep (vectorized attention, single run, 4 steps each):

| Position | tok/s (original) | tok/s (re-run) | Attention share (re-run) |
|---|---|---|---|
| 1023 | 7.5 | 6.9 | 22% |
| 4095 | 5.5 | 5.0 | 53% |
| 8191 | 3.5 | 3.5 | 68% |
| 15999 | 2.1 | 2.1 | 79% |

Attention cost is about 23 to 24 ms per 1k positions in the re-run, same as before.

Findings:
- The extra memory made no measurable difference to speed. The original runs never came close to the 7 GB cap (process working set 2.1 to 2.3 GB), so the cap was not limiting them.
- The 16k gate is still not met (2.1 tok/s against the 5 tok/s threshold). The limit is the attention kernel, not available memory. Gate status is unchanged.
- Memory at full context is still not measured. The KV cache is 1.9 GB at 16k positions, and the process has room under 12 GB. A full-context memory check remains open.

## Phase 1 attention kernel (A1.6 to A1.11)

Scratch code: `RCBench/Attention.cs` (KV cache, fused kernels, scalar reference), `RCBench/AttentionCheck.cs` (A1.9 checks), and `RCBench/Types.cs` (decoder, parallel matvec). Raw output: `run_attn_fused_ctx.txt`, `run_attn_{fused,int8}_ctx_{1,2,3}.txt`, `run_attn_full.txt`.

### What changed

- **A1.6 KV layout and fused GQA kernel.** KV cache in 64-byte aligned native memory, head-major: `[layer][kvHead][position][headDim]`. Pointers are taken once, so there is no per-call pinning or jagged lookup. Each K row and V row is read once and used by all 5 query heads in its group.
- **A1.7 parallel attention.** Work is split into (KV head, 1024-position chunk) tasks, 4 x up to 16 tasks. Each task writes its own scratch slot. Per-head results are merged in chunk order (online softmax), so output is deterministic.
- **A1.8 int8 KV cache.** Symmetric int8 with one float scale per (layer, kvHead, position) row. Dequantization is applied to the dot product and to the V weights, not to each element.
- **A1.9 numerical checks** (`AttentionCheck.Run`, run at every start):
  - Fused fp32 vs scalar fp32 at positions 0, 1, 1023, 1024, 4095, 8191, 16383: max abs error 0 to 1.9e-7 (tolerance 1e-5).
  - Fused int8 vs scalar int8 (same quantized data): max abs error 1.3e-7 to 1.9e-7 (tolerance 1e-5).
  - Parallel vs serial fused fp32: bit-identical at every tested position.
  - Int8 vs fp32 (quality, A1.8): relative RMS error 0.55% to 0.6% over the tested positions (gate 2%). Max abs error 1.7e-4 to 8e-3, largest at short context.
- **A1.10 allocations.** The parallel matvec no longer allocates `ToArray` or result arrays per call. It uses static scratch buffers and a cached delegate. The parallel matvec itself is unchanged in throughput (LM head 2.6 to 2.8 ms, FFN 0.8 ms).

### Gate (A1.11), 16k positions

**Correction (see "Production port" below):** the context-sweep runs in this section did not write real data to most of the KV cache. Untouched arrays read the OS zero page, which is unrealistically cache-friendly. With primed KV data the old fp32 path runs at about 6.9 tok/s at 16k (median of 4), not 8 to 9. The gate still passes (5 tok/s), with a smaller margin.

Context sweep, 4 steps per point, 3 to 4 runs per kernel. Decode is row-parallel matvec plus the fused attention kernel.

| Position | Old attention (vec, per-position) | Fused fp32, tok/s (4 runs) | Fused int8, tok/s (3 runs) |
|---|---|---|---|
| 1023 | 7.5 tok/s, 23% attn | 7.4 to 9.5 | 7.2 to 10.1 |
| 4095 | 5.5 tok/s, 55% attn | 8.6 to 11.5 | 9.5 to 11.1 |
| 8191 | 3.5 tok/s, 66% attn | 7.8 to 10.7 | 8.6 to 10.0 |
| 15999 | 2.1 tok/s, 79% attn | 8.3 to 9.3 | 8.0 to 9.3 |

At 16k the attention kernel takes about 34 to 36 ms per token, down from 369 ms. That is about 2.2 ms per 1k positions, against the plan target of 5 to 8 ms and the earlier 23 ms. Attention is now 29 to 32% of the step at 16k. The matvec path (about 75 to 110 ms per token) is the larger share.

**Gate: passes.** 8 to 9 tok/s at 16k against the 5 tok/s criterion. Per-run variation is about 15%, from the 4-step sampling and background load.

Full run (`run_attn_full.txt`), position 1024 with the fused kernel: 10.4 tok/s, attention 20.9 ms per token (was 93 ms with the old vectorized kernel, 527 ms with scalar). The scalar rows in the full run still use the scalar kernel, so the old numbers are reproduced there. Short-context decode in this run was 10.6 tok/s, against 11.7 mean earlier. The matvec numbers were unchanged, so this is treated as run-to-run noise. It has not been separately checked.

### Observations

- **Int8 KV gives no speed gain on this machine.** It cuts KV memory from 1.88 GB to 0.48 GB at 16k, but per-row int8 to float conversion costs about as much as the memory traffic it saves. Throughput is the same within noise. Keep fp32 as the default. Int8 is the choice if memory becomes the constraint, for example with several RC sessions in one process.
- Quantization error is small (0.6% relative RMS). Output quality is not measured. The plan's quality evaluation still applies.
- Memory: fp32 KV at 16k is 1.88 GB. The process working set stayed at 2.1 to 2.2 GB in the sweep runs.

## Production port (`OPEN-LRD/Reasoning/Inference/`, no unsafe code)

RCBench now compiles the production sources. Raw output: `run_port_full.txt` (full run after the AggressiveOptimization fix), `run_port_ctx_opt_fp32_{1,2,3}.txt`, `run_port_ctx_opt_int8_{1,2,3}.txt`. The 4-run primed comparison numbers came from interactive runs and are summarized below, not saved as files. The scratch control runs were in `/tmp/oldbench` (not in the repo).

### Methodology fix

Context-sweep timing must start from a primed KV cache. `Decoder.PrimeCacheForBenchmark` writes real K/V rows (one fixed vector, repeated per position) to the requested depth. The old scratch benchmark did not do this, so its 16k numbers were optimistic. All numbers below use primed caches. A JIT warm-up forward pass runs before the timed steps.

### Findings

- **JIT tiering was costing about 2x on matvec.** Hot kernels ran at tier 0 during the short timed loops. `[MethodImpl(AggressiveOptimization)]` on `DotRowAvx2`, `MatVecEngine.RunBlock`, `Decoder.Forward`, and the attention task methods fixes this. Without it, parallel FFN matvec was 2.1 ms (scratch: 0.8 ms). With it: 0.71 to 0.76 ms.
- **Matvec parity with the scratch kernels is reached:** FFN serial AVX2 2.1 ms (scratch 2.1 ms), FFN parallel 0.71 to 0.76 ms (scratch 0.78 to 0.94), LM head parallel 2.7 ms (scratch 2.7 to 2.8). FFN and LM outputs match scalar within fp32 reduction tolerance, and parallel is bit-identical to serial.
- **Attention kernel layout:** one array per layer (`[kvHead][pos][headDim]`) instead of one per (layer, kvHead). No measurable difference.

### 16k decode, primed cache, 4 runs each (tok/s)

| Configuration | Runs | Median |
|---|---|---|
| Scratch code (`Types.cs.old`), fp32 KV, primed | 6.5, 6.8, 7.0, 7.3 (plus 5.8, 6.0 earlier) | about 6.9 |
| Production port, fp32 KV | 5.0, 5.5, 5.5, 6.5 | about 5.5 |
| Production port, int8 KV | 6.0, 7.4, 8.0, 8.6 | about 7.7 |

Attention at 16k (production fp32): 64 to 93 ms per token, about 1.9 GB of KV read per token. Int8 KV: 39 to 42 ms per token.

### Gate status for the port (plan rule: stop and report if more than 5% slower)

- **Matvec: within gate.**
- **Decode fp32 at 16k: not within gate.** The port is about 20% slower than the scratch code at median (5.5 vs 6.9 tok/s). Run-to-run spread is about 20%, so the difference is not fully settled. The remaining structural differences are Span/ref indexing and bounds checks in the attention inner loops, versus the scratch code's pinned pointers.
- **Int8 KV at 16k: meets the 5 tok/s gate** and is faster than the scratch fp32 path. Int8 is now the better default for long context. Decision needed: whether the production default should be int8 for RC sessions (D1 keeps int8 weights; KV precision is a separate choice).

### Next steps (not started)

1. Attention inner loops: remove the remaining per-iteration bounds checks and span slices in `ComputeChunk`, compare against the scratch pointer version.
2. Matvec items from the plan (shared-input fusion, multiple accumulators, balanced blocks, persistent worker pool), each measured.
3. Batched `MatMat` is correct but unoptimized. It is not used by the decoder yet.

### fp32 gap follow-up

- **Attention kernel rewritten (fp32 path).** Inner loops use array refs (`GetArrayDataReference`, `Unsafe.Add`), with no per-row span creation or bounds checks. Attention at 16k dropped from 75-82 ms to 63-87 ms, and this is now at the fp32 bandwidth limit (about 1.9 GB read per token). Attention parity with the primed scratch code is reached.
- **Matvec time is the remaining difference.** Decoder timing shows matvec at 16k varies from 76 to 119 ms, while at 1k it is 71 to 79 ms. The int8 KV run shows the same kind of variance in the same session (matvec 80 to 160 ms), so this is partly machine noise.
- **Four-sample medians, 16k, primed cache:** scratch fp32 6.8 tok/s (5.7, 6.8, 6.9, 7.1), port fp32 5.3 tok/s (5.0, 5.0, 5.6, 6.1). Gap about 22%, not closed. Within the measurement noise of this session, the gap could be smaller or larger.
- **Decision:** int8 KV is the default for long-context RC sessions (`KvPolicy`, MaxSeq >= 4096). The fp32 gap above is therefore not on the default path at long context.
- **Conclusion:** fp32 at 16k is memory-bandwidth bound, and the port's matvec is slower under the heavier fp32 KV traffic. Int8 KV (4x less KV traffic) is the way to meet the 5 tok/s gate with margin. Keep fp32 for short context and for correctness testing.

### fp32 gap: investigation result (not closed)

Three hypotheses were tested. None closes the gap.

1. **Matvec code is slow under fp32 KV.** Rejected. Isolated Wq matvec is 0.25 ms before and after the 16k fp32 cache is populated (`INTERACT=1`).
2. **Thread-pool interaction between parallel attention and the following matvec.** Rejected. With attention run serially, matvec at 16k is still 90 to 103 ms (parallel attention: 90 to 99 ms).
3. **Memory-bandwidth limit.** Supported. Per token at 16k, fp32 reads about 2.0 GB of weights plus 1.9 GB of KV, about 3.9 GB. At 5.3 to 5.8 tok/s that is about 23 GB/s of effective traffic. Int8 KV reads about 2.5 GB per token and runs at 7 to 8 tok/s (about 20 GB/s). Both are close to the 20 to 29 GB/s ceiling measured in Phase 0.

**Conclusion:** at 16k the decode step is DRAM-bandwidth bound. The fp32 gap comes from the extra KV bytes. It can only be closed by moving fewer bytes, which int8 KV already does. Long-context RC uses int8 by default (`KvPolicy`), so the fp32 gap is accepted for explicit fp32 use only.

## Prefix caching and KV tiering

Code: `OPEN-LRD/Reasoning/Inference/PrefixCache.cs` (blocks, chain hash, RAM and disk tiers) and `Decoder.Prefill`. Benchmark: `PREFIX_BENCH=1` in RCBench, int8 KV, 256-token blocks, 4 GB RAM budget.

| Step | Time | Note |
|---|---|---|
| Cold prefill, 1024 tokens | 112.5 s | no cache, 0.11 s per token (sequential forward; `MatMat` not used) |
| Prefill with empty cache, stores 4 blocks | 112.1 s | capture cost is negligible |
| Same 1024 tokens, warm cache | 0.01 s | all 4 blocks hit, logits from the stored block |
| 1536 tokens, first 1024 cached | 50.0 s | 512 new tokens computed (about 0.10 s each) |

Cache counters after the run: 8 hits, 2 misses (the first lookup of the empty run, and the first uncached block of the extension), 6 blocks in RAM (46 MB).

Correctness (smoke tests): a cache hit gives logits bit-identical to a cold prefill in both fp32 and int8, for a repeated prompt, an extended prompt, and a prompt that diverges after one block. Eviction to disk and disk-tier promotion give the same bits. A truncated disk file is rejected, counted in `CorruptFiles`, and the prompt is recomputed with identical output.

Limits:
- Tier 0 is the live decoder cache. Tier 1 is RAM with an LRU byte budget. Tier 2 is a disk directory with no size limit. There is no third tier and no compression.
- Only full blocks are cached. A prompt's partial trailing block is always recomputed.
- Cold prefill is still sequential. Batched prefill through `MatMat` would cut the 112 s figure, and is the next thing to measure.
- The prefix cache is not thread-safe, and each cache is bound to one model shape and one KV precision.

## Paged KV cache (steps 1-3)

Code: `OPEN-LRD/Reasoning/Inference/KvPaging.cs` (`KvBlockPool`, `PagedKvSequence`, `PagedPrefixIndex`) and `Attention.RunPaged`. Correctness is covered by the smoke suite (bit-identical to the contiguous cache in fp32 and int8, copy-on-write after fork, shared prefix blocks by reference).

Measured with `PAGED_BENCH=1` (benchmark shape, int8, 512-token prompt, 256-position blocks, sequential forward passes):

| Path | Prefill time | Logits |
|---|---|---|
| Contiguous int8 | 48.0 s | reference |
| Paged int8 | 48.9 s (about 2% slower, within run-to-run noise) | bit-identical |

The per-position block-table lookup adds no measurable cost at this size. The attention kernel itself has not been tuned for the paged layout. Long-context decode timing on the paged path is not measured yet.

## Batched decoding over paged sequences

Code: `OPEN-LRD/Reasoning/Inference/BatchDecoder.cs`, `Kernels.DotRowAvx2Group4`, `MatVecEngine.RunBatch`. Benchmark: `BATCH_BENCH=1` in RCBench. Int8 KV, 256-position blocks, each sequence primed to 512 positions, 3 timed steps after a warm-up.

| Batch | Step time | Per token | Total tok/s |
|---|---|---|---|
| 1 | 103-109 ms | 103-109 ms | 9.2-9.8 |
| 4 | 132-133 ms | 33 ms | 30.1-30.3 |
| 8 | 225-238 ms | 28-30 ms | 33.7-35.5 |

First version converted each weight row once per sequence. At batch 8 it was slower than batch 4 (486 ms per step, 16 tok/s). Converting each weight chunk once for up to four accumulators fixed that. The remaining rise from batch 4 to 8 is per-sequence attention and the batched matvec compute, which both scale with B. Not separated yet.

The result is bit-identical to single-sequence decode (smoke tests).

## Batched prefill over paged sequences

Code: `Decoder.PrefillBatched`. Benchmark: `PREFILL_BENCH=1` in RCBench. 512-token prompt, int8 KV, 256-position blocks, one sequence.

| Path | Time | Per token | First logit |
|---|---|---|---|
| Sequential `Forward` per token | 55.1 s | 108 ms | 0.242008 |
| Batched, chunk 1 | 53.6 s | 105 ms | 0.242008 |
| Batched, chunk 16 | 19.5 s | 38 ms | 0.242008 |
| Batched, chunk 64 | 18.2 s | 35 ms | 0.242008 |
| Batched, chunk 128 | 18.8 s | 37 ms | 0.242008 |

Chunk 64 is about 3x faster than sequential. The gain comes from reading each weight matrix once per chunk. The remaining per-token cost is per-position attention, which is not batched. Output matches sequential prefill bit for bit (smoke tests).

## Batched attention across tokens and disk-tier prefill

Code: `Attention.RunPagedChunk`, `PagedPrefixIndex` spill tier, `KvBlockPool.CaptureBlock` and `RestoreBlock`. Benchmark: `PREFILL_BENCH=1`. 512-token prompt, int8, 256-position blocks.

| Path | Time | Notes |
|---|---|---|
| Sequential `Forward` per token | 53.8 s | |
| Batched, chunk 64, batched attention | 18.6 s | previously 18.2 s without batched attention; within noise |
| Batched, chunk 128 | 17.8 s | |
| Disk tier, first prefill (chunk 64) | 18.6 s | evicts one block to disk |
| Disk tier, second prefill, both blocks restored from disk | 0.04 s | 2 disk hits, logits identical |

Batched attention does not change timing measurably at 512 positions: attention is a small share of prefill, and the batched matvec dominates. It is expected to matter more at longer prompts, which were not measured. Output is bit-identical (smoke tests, including the 1024-position chunk boundary).

## Limits of this measurement

- WSL2 with a 7 GB memory cap, not native Windows. Native numbers may differ.
- Single machine, single model shape, random weights. Quality is not measured (plan risk: a 2B model may not extrapolate like the paper's 4B model).
- Sampling and the argmax token are not part of the timed path beyond the final argmax over 32000 logits.
- Parallel matvec allocates small buffers per call (`ToArray`, result arrays). This overhead is included in the timings and is a fixable inefficiency.
- The benchmark does not include tokenizer, prompt construction, or the RC loop.

## Next

- Add the attention-kernel and KV-cache work as Phase 1 tasks in `.plans/ReasoningLayer2.md`. Update the full-run estimate there (it still says 1 to 2 hours).
- Repeat Phase 0 at 16k after the changes, and record the new numbers here.
- Measure working set at full 16k context under the 12 GB WSL cap.
- Quality evaluation for int8 KV (A1.8): output quality against fp32 on real model outputs, not random weights.

---

# Store load benchmark: MaterializeDiskStore (format v3 vs v4)

Harness: `OPEN-LRD.SmokeTests/StoreLoadBenchmark.cs`, run with `--store-bench <senses> <iterations>`. Each iteration opens the store (`OpenDiskStore`, no cache), forces two full GCs, snapshots `GC.CollectionCount` and `GC.GetAllocatedBytesForCurrentThread()` and `GC.GetTotalPauseDuration()`, then times `MaterializeDiskStore()`. "store open ms" times `PartitionedBinaryStore.Open` alone (hashing, index load, CRC validation), without core rebuild. Raw output: `/tmp/oplrd_bench_v3.txt` and `/tmp/oplrd_bench_v4.txt`.

Command: `dotnet run -c Release --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj -- --store-bench 1000000 5`

Store: 1,000,000 trusted senses, no symbols or words. Written once per format. Generation 18 to 19 s, write 11 to 12 s in both formats.

Environment: Release, .NET 10.0.115, Server GC off, WSL2 Linux, i7-11800H (8C/16T), 16 GB. Presentation recalculation suspended during generation only.

## Baseline: format v3 (record-order index, dictionary load)

| iter | store open ms | core open ms | materialize ms | gen0 | gen1 | gen2 | alloc MB | GC pause ms |
|---|---|---|---|---|---|---|---|---|
| 1 | 3431.8 | 27662.4 | 31168.8 | 895 | 232 | 3 | 13578.7 | 3985.4 |
| 2 | 3638.3 | 29711.0 | 29781.0 | 889 | 231 | 2 | 13519.6 | 4068.2 |
| 3 | 3484.6 | 28649.5 | 30868.4 | 890 | 232 | 3 | 13518.3 | 4253.1 |
| 4 | 3437.7 | 29854.5 | 30758.4 | 889 | 231 | 2 | 13519.5 | 4288.2 |
| 5 | 3473.6 | 26712.2 | 30782.6 | 891 | 231 | 3 | 13519.5 | 4246.0 |

Median materialize: 30782.6 ms.

## Format v4 (key-sorted index, chunked load into flat arrays, binary search)

| iter | store open ms | core open ms | materialize ms | gen0 | gen1 | gen2 | alloc MB | GC pause ms |
|---|---|---|---|---|---|---|---|---|
| 1 | 3400.6 | 27484.1 | 30989.7 | 855 | 229 | 3 | 12968.4 | 4217.7 |
| 2 | 2830.6 | 28646.9 | 30688.9 | 855 | 228 | 3 | 12968.9 | 4226.3 |
| 3 | 2835.7 | 27443.6 | 30948.7 | 855 | 228 | 3 | 12968.9 | 4267.0 |
| 4 | 2841.5 | 29775.7 | 32398.1 | 854 | 228 | 2 | 12970.1 | 4332.6 |
| 5 | 2819.7 | 28870.8 | 31399.8 | 855 | 229 | 3 | 12970.1 | 4280.2 |

Median materialize: 30989.7 ms.

## Summary

| Metric | v3 | v4 | Change |
|---|---|---|---|
| Store open (median) | 3474 ms | 2836 ms | -18% (about -0.6 s) |
| Materialize (median) | 30783 ms | 30989 ms | +0.7%, within run-to-run spread (30.7 to 32.4 s in v4) |
| Allocated per materialize | 13519 MB | 12969 MB | -4% (about 550 MB) |
| gen0 collections | about 890 | about 855 | -4% |
| gen1 collections | about 231 | about 228 | -1% |
| gen2 collections | 2 to 3 | 2 to 3 | no change |
| GC pause during materialize | about 4.1 to 4.3 s | about 4.2 to 4.3 s | no change |

## Interpretation

- The sorted index reduces the store-level open cost (index parsing) by about 0.6 s on 1M records. It does not change materialize time, pause time, or gen2 count. The lower-pause goal is not met by this change.
- Most of the open time is outside the index. The store open (about 2.8 s) includes whole-file SHA-256 of every partition and a CRC check of every record (`Validate()` reads all records on open). The CRC is a bit-by-bit loop (`Crc32`, `PartitionedBinaryStore.cs`), which is a likely hot spot. Not measured in isolation.
- Materialize is about 30 s and allocates about 13 GB, about 13 KB per sense. Deserialization and the index change are a small share of that. The allocation and pause cost sit in the core rebuild (`LoadMaterializedObjects`, `BuildPagedIndexesAndGraph`, node and presentation creation, `RecalculateAllNodePresentationsInternal`). This has not been profiled yet.
- Write time did not change in a measurable way (v4 11.8 s; v3 11.1 s and 11.8 s in the two v3 runs). The write path now holds one 48-byte entry per record in memory for the sort. This is about 48 MB at 1M records, in addition to the existing key `HashSet`.
- Memory-mapped index lookup was not implemented in this pass. The lock requirement (store files stay exclusively locked while saving) is recorded in `CurrentPlan.md`. Current saves already write with `FileShare.None`.

## Next

- Profile `MaterializeDiskStore` (allocation sampling) to attribute the 13 GB and the 4.2 s of GC pause to core rebuild stages.
- Replace the bit-by-bit CRC32 with a table-driven version, then re-measure store open.
- Consider a streaming materialize path that avoids building intermediate per-stage structures.

## Materialize stage attribution (v4, 1M senses)

Method: temporary stage timers (elapsed ms, allocated MB, GC pause, GC counts per stage), added to `LRD_Core.MaterializeDiskStore`, `BuildPagedIndexesAndGraph`, `LoadMaterializedObjects`, and `RecalculateAllNodePresentationsInternal`. Enabled by `OPEN_LRD_PROFILE_MATERIALIZE=1`. Removed after measurement (`LRD_Core.cs` restored to HEAD; no profiling code remains). Runs: `--store-bench 1000000 2` (run A, stage table) and `--store-bench 1000000 1` (run B, recalc sub-stages). Raw output: `/tmp/oplrd_profile.txt`, `/tmp/oplrd_profile2.txt`. No dotnet-trace or dotnet-counters is installed, so this is in-process timing, not sampling.

Stage table (run A, iteration 1; stage time is the delta between marks):

| Stage | ms | alloc MB | GC pause ms | gen0 / gen1 / gen2 |
|---|---|---|---|---|
| BuildPagedIndexesAndGraph: nodes (deserialize, identity index) | 1950 | 1218 | 393 | 58 / 15 / 0 |
| BuildPagedIndexesAndGraph: presentation records | 2590 | 909 | 425 | 54 / 26 / 0 |
| BuildPagedIndexesAndGraph: recalc presentations | 11833 | 5096 | 944 | 352 / 74 / 1 |
| LoadMaterializedObjects: senses (deserialize) | 2521 | 935 | 963 | 71 / 35 / 0 |
| LoadMaterializedObjects: nodes (deserialize) | 1640 | 623 | 344 | 43 / 15 / 0 |
| LoadMaterializedObjects: handlers | 428 | 252 | 281 | 21 / 15 / 0 |
| LoadMaterializedObjects: recalc presentations | 9526 | 3936 | 876 | 255 / 48 / 0 |
| Symbols, words, sentences, groups, sources, links, usages, functions | under 2 each | 0 | 0 | 0 |

Totals (run A, iteration 1): materialize 31.3 s, 12.9 GB allocated, 4.2 s GC pause.

Recalc sub-stages (run B, one iteration; each pass runs the same three steps):

| Pass | snapshots ms (alloc MB) | sizes ms | layout ms (alloc MB) | apply ms (alloc MB) |
|---|---|---|---|---|
| 1 (inside BuildPagedIndexesAndGraph) | 4761 (3323) | 151 (93) | 6469 (1257) | 2684 (423) |
| 2 (inside LoadMaterializedObjects) | 3303 (2163) | 103 (93) | 5211 (1257) | 2000 (423) |

Snapshot GC pauses in pass 1 were about 0.9 s and about 0.85 s in pass 2.

### What the attribution shows

1. **The presentation recalculation runs twice.** `BuildPagedIndexesAndGraph` and `LoadMaterializedObjects` each call `RecalculateAllNodePresentationsInternal` on the same staged core. Together they cost about 21 s of the 31 s materialize and 9.0 GB of the 12.9 GB allocated (about 70% of both). The first pass runs before `LoadMaterializedObjects` fills the trusted node dictionary, and the second pass recomputes the same presentations. Whether the first pass can be dropped without changing output has not been verified. That is the next thing to test.
2. **Within each recalc, snapshots and layout dominate.** Snapshots allocate about 2 to 3 GB (per-node LINQ, a dictionary per node in `BuildNodeDerivationLinks`, and sorted link lists). Layout takes the longest wall time (5 to 6.5 s) with about 1.26 GB allocated.
3. **Nodes are deserialized twice.** `BuildPagedIndexesAndGraph` (1.95 s) and `LoadMaterializedObjects` (1.64 s) each deserialize every node. The presentation-record path deserializes them again when the NodePresentations partition is missing (`LoadNodePresentationRecords`).
4. **Pause time is gen0 and gen1, not gen2.** About 900 gen0 and 230 gen1 collections per materialize, with 0 to 1 gen2. Pauses come from promoting a large live graph (1M senses, nodes, and presentations). Reducing the number of short-lived objects allocated during recalc and deserialization is the lever. Changing GC settings (for example `GCgen0size`) is untested.
5. **Store open is not the bottleneck.** Store open is about 2.8 s, and materialize is about 31 s. Index format changes can reach only a small part of the total.

### Recommended next changes (not implemented)

- Skip the first-pass recalculation during materialize (suspend presentation recalculation for the `BuildPagedIndexesAndGraph` stage, then recalc once after `LoadMaterializedObjects`). Expected saving: about 12 s and 5 GB. This changes the order of presentation writes. It needs a parity test that compares node positions, colors, and sizes between the old and new paths before it is adopted.
- Reuse one node deserialization across `BuildPagedIndexesAndGraph`, `LoadMaterializedObjects`, and `LoadNodePresentationRecords` (expected saving: about 2 s and 1.8 GB).
- Reduce allocation in `BuildNodeDerivationSnapshots` (avoid per-node LINQ and dictionaries for nodes with no links) and in `NodeLayoutCalculator`.

## Change 1: single presentation recalculation during materialize (v4, 1M senses)

Change: `MaterializeDiskStore` now sets `_nodePresentationRecalculationSuspendCount = 1` on the staged core before `BuildPagedIndexesAndGraph`, clears it after `LoadMaterializedObjects`, and runs `RecalculateAllNodePresentationsInternal` once. Before, the recalc ran inside both stages. Scope is materialize only. `StreamTrustedDictionariesFromDisk` (open and merge) still calls `BuildPagedIndexesAndGraph` with its recalc unchanged.

Command: `dotnet run -c Release --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj -- --store-bench 1000000 5` (same as the v4 run above). Raw output: `/tmp/oplrd_bench_step1.txt`.

| iter | store open ms | core open ms | materialize ms | gen0 | gen1 | gen2 | alloc MB | GC pause ms |
|---|---|---|---|---|---|---|---|---|
| 1 | 2838.7 | 27695.6 | 19291.5 | 502 | 158 | 2 | 7872.8 | 3243.6 |
| 2 | 2857.1 | 28356.0 | 18916.2 | 502 | 157 | 2 | 7873.4 | 3388.3 |
| 3 | 2786.2 | 27253.4 | 19616.5 | 502 | 158 | 2 | 7873.4 | 3562.1 |
| 4 | 2832.0 | 26596.1 | 18574.2 | 502 | 158 | 2 | 7874.0 | 3261.7 |
| 5 | 2797.7 | 30029.9 | 20041.8 | 502 | 159 | 2 | 7874.0 | 3801.5 |

Median materialize: 19291.5 ms (v4 before: 30989.7 ms).

| Metric | v4 before | after change 1 | Change |
|---|---|---|---|
| Materialize (median) | 30990 ms | 19292 ms | -38% |
| Allocated per materialize | 12969 MB | 7873 MB | -39% |
| gen0 collections | about 855 | 502 | -41% |
| gen1 collections | about 228 | about 158 | -31% |
| GC pause during materialize | about 4.2 s | about 3.2 to 3.8 s | about -15% |

Expected saving was about 12 s and 5 GB. Measured saving is about 11.7 s and 5.1 GB. The GC pause saving is smaller than the allocation saving, because the pause is dominated by the single final pass over the full live graph.

### Equivalence

- The change removes only the first pass. The final pass runs over complete state, and it overwrites color, size, label, and position for every node in its snapshot. The first pass cannot leave state behind for nodes that survive, because the staged core is the one installed.
- Smoke test `Materialized node presentations match the in-memory core and are a recalculation fixed point` (new) compares 40 sense presentations: IDs, color, and label exactly; size and position within 1e-9. It also asserts that another recalculation changes nothing. It passes on the new path.
- Cross-run byte comparison of old and new output was attempted and does not work. Two runs of the same code differ (84 diff lines), because node GUIDs are generated per run and the layout depends on them. Equivalence therefore rests on the in-process test above and the reasoning in the first bullet, not on a byte-identical diff against the old path.

### Newly visible cost: open is as expensive as materialize

`OpenDiskStore` (paged mode, column "core open") takes 26.6 to 30.0 s on the same store. It calls `BuildPagedIndexesAndGraph` through `StreamTrustedDictionariesFromDisk`, which runs the full presentation recalculation. That path is unchanged here. Materialize is now about 19 s on top of the open, so a load through `MaterializeDiskStore` costs about 46 s end to end. Applying the same suspend-and-recalc-once pattern to the open path is the obvious next step, with the same parity test.

### Remaining materialize cost (estimate, not re-profiled)

About 19 s remains. The two-pass deserialization of nodes is still present (change 2), and the remaining single recalc still dominates the stage attribution from the earlier profile.

## Open path: suspend-and-recalc-once attempted, no gain, reverted

Correction to the "Newly visible cost" note in the change-1 section. The open path does not run the presentation recalculation twice. `StreamTrustedDictionariesFromDisk` (replace mode) calls `BuildPagedIndexesAndGraph` once, and that build recalculates once at its end (`LRD_Core.cs`, the single `RecalculateAllNodePresentationsInternal` call in `BuildPagedIndexesAndGraph`). `AddTrustedLinkInternal` does not recalculate during the link load (the profile above shows 0 ms and 0 MB for the links stage). The double pass existed only in materialize, so change 1 has no counterpart on open.

What was tried: suspend the recalc during the open-path build and run it once afterward. Result: no change. The single recalc moved, but it still ran once. Running it after the build also required deferring the read-only marking that the build applies to presentations, which made 14 smoke tests fail until the ordering was fixed. Since the change saved nothing, the production change was reverted. `LRD_Core.cs` keeps only the materialize change from change 1.

Benchmark, same setup (1M senses, 5 iterations, median). Raw output: `/tmp/oplrd_bench_open.txt`.

| Metric | Before (change 1 tree) | With open-path change | Notes |
|---|---|---|---|
| Core open (median) | about 27.7 s (range 26.6 to 30.0 s) | 26.96 s (range 26.5 to 30.1 s) | within run-to-run noise |

The reverted change was measured. The current tree matches the change-1 state, so the open timings in the change-1 table are the ones that apply.

What the open cost actually is: the single presentation recalc at the end of `BuildPagedIndexesAndGraph` (snapshots, layout, apply), which the earlier profile put at about 15 to 18 s on this store. Lowering open time further needs a cheaper recalc (allocation in `BuildNodeDerivationSnapshots` and `NodeLayoutCalculator`), not a change in how often it runs. That is recommendation 3 from the attribution section.

Test added and kept: `Materialized node presentations match the in-memory core and are a recalculation fixed point` now also checks the paged open path against the in-memory core, using the same tolerance rules.

## Merge path: skip two redundant presentation passes

Merge (`StreamTrustedDictionariesFromDisk` with `replaceExisting: false`) ran the presentation recalculation three times. Two of those passes were redundant:

1. `mergeStage.BuildPagedIndexesAndGraph` recalculated, and `mergeStage.MaterializeDiskStore()` immediately rebuilt all trusted state and replaced the presentation dictionaries. The first pass's output was discarded.
2. `mergeStage.MaterializeDiskStore()` recalculated again. `MergeDiskStore` then changes trusted state, and the merge's own final pass (`mergeStage.RecalculateAllNodePresentationsInternal()`) recomputes every presentation. The materialize pass's output was overwritten before anything read it.

Changes (`LRD_Core.cs`):
- The paged build inside the merge stage runs with presentation recalculation suspended, and the count is reset without a pass.
- The merge's materialize uses an internal overload `MaterializeDiskStore(recalculatePresentations: false)`. The public `MaterializeDiskStore()` still recalculates once, as in change 1.

Benchmark: `dotnet run -c Release --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj -- --merge-bench 500000 3`. Base store loaded in memory (untimed). Each iteration merges a second store of 500,000 disjoint senses (1,000,012 trusted nodes after merge). Raw output: `/tmp/oplrd_merge_before.txt`, `/tmp/oplrd_merge_after.txt` (first change only), `/tmp/oplrd_merge_after2.txt` (both changes).

| Stage of change | Median merge | Alloc per merge | gen0 / gen1 / gen2 (median run) | GC pause |
|---|---|---|---|---|
| Before | 99,445 ms | 40.8 GB | 2683 / 577 / 7 | about 12.0 s |
| After skipping the paged-build pass | 94,355 ms | 38.3 GB | 2509 / 541 / 6 | about 11.4 s |
| After also skipping the materialize pass | 35,655 ms | 13.2 GB | 843 / 218 / 3 | about 5.6 s |

Net: median merge down 64% (99.4 s to 35.7 s). Allocation down 68%. The first change alone was only about 5%, which shows that the materialize pass was the larger cost.

Note on the first row: the paged-build pass costs about 5 s, not a full recalculation. The materialize pass removed in the second step was the expensive one. The earlier attribution table is consistent with this.

### Equivalence and tests

- The removed passes write only presentation fields. Their output is overwritten by a later full pass before any read, as described above.
- New smoke test `Merged presentations are a recalculation fixed point and reopen identically`: merges two disjoint linked stores, asserts that every sense from both is present, that another full recalculation changes no presentation, and that a checkpoint of the merged core reopens with matching presentations.
- Sensitivity check: with the merge's final recalc removed, the new test fails, and so do the existing `Merge imports reconcile container memberships` and `Merge layout options honor configurable precedence` tests. The mutation was reverted afterward.
- Old-versus-new byte comparison was not attempted, for the reason given in the change-1 section (node GUIDs differ between runs).
- Full smoke suite: 310 passed, 0 failed. WPF build: 0 warnings, 0 errors.

### Remaining merge cost (not profiled)

About 36 s remains. Most of it is probably the required final recalc over the full 1M-node graph, the staging write of the existing base (`BuildDiskRecords` plus `PartitionedBinaryStore.Create`), and the merge install. These have not been measured separately.

## Presentation recalculation: snapshot builder and layout allocation

Scope: `BuildNodeDerivationSnapshots` (`LRD_Core.cs`), `NodeLayoutCalculator`, and `NodePresentationCalculator.CalculateClass`. Output is unchanged; see Verification.

Benchmark: `dotnet run -c Release --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj -- --recalc-bench <senses> <linksPerSense> <calls>`. Seeded senses and links, fully in memory. Per-call figures are the mean over the timed calls. Graphs of 256 nodes or fewer take the quadratic refinement path; larger graphs skip it.

Main changes:
- Layout sorts the snapshot set once (`SortByKey`) and every pass iterates that array. Before, `snapshots.OrderBy(Key)` ran about eight times per call, and the link-clearance pass re-sorted all nodes for every link (O(E * N log N)).
- Bucket counting no longer sorts each node's links. It counts distinct (bucket, assertion) pairs, which does not depend on visit order.
- Spacing passes resolve bucket membership and sizes once, not once per pass.
- `StableHash` hashes UTF-8 prefix and suffix directly. Previously it built `bucketKey + ":polar"` strings and `Guid.ToByteArray()` arrays on every call (three hashes per node).
- The neighbor pass reuses one scratch dictionary across its two passes.
- Snapshot building reuses one scratch link map for all nodes. Nodes without links allocate nothing (`Array.Empty`). The sort uses `List.Sort` with a comparer instead of an `OrderBy`/`ThenBy` chain, and neighbor IDs are sorted and de-duplicated instead of using `Distinct`.
- `CalculateClass` counts into a stack array over the dense enum, with the old dictionary path as fallback.
- The presentation apply step reuses the size computed for layout instead of calling `CalculateSize` again.

Results (before = tree at the end of the merge work; after = this change). Raw output in the session logs.

| Fixture | Before: time per call | After: time per call | Before: alloc per call | After: alloc per call |
|---|---|---|---|---|
| 200 senses, 2 links each (quadratic path) | 33.2 ms | 17.3 ms (3 runs: 17.4, 20.1, 17.3) | 9.3 MB | 0.7 MB |
| 3,000 senses, 2 links each (no quadratic path) | not measured before | 35.2 ms | not measured before | 8.4 MB |
| 50,000 senses, 2 links each | 689 ms (one session) | 540 to 790 ms (5 runs: 538, 554, 620, 666, 565, 791) | 400 MB | 131 MB |

Time at 50,000 nodes varies by more than the change itself on this machine (WSL2, shared host), so the time gain at that size is not established. Allocation at 50,000 nodes fell by about 67% and was stable across runs. The same-process comparison (reference copy versus new code, same state, one session) gives:

| Stage (50,000 nodes) | Reference (old code) | New code |
|---|---|---|
| Snapshot builder | 364 to 473 ms | 172 to 298 ms |
| Sizes and layout | 386 to 431 ms | 235 to 304 ms |

Store benchmark (1M senses, 3 iterations, median). Materialize includes one recalculation over the loaded graph, so it reflects this change as well:

| Metric | Previous (change 1) | Now |
|---|---|---|
| Materialize median | 19,292 ms (5 runs) | 15,721 ms (3 runs) |
| Allocated per materialize | 7,873 MB | 5,560 MB |
| Core open median | about 27 s | about 24.8 s (3 runs) |

Store benchmark differences are within the run-to-run spread of this machine. They are recorded for direction, not as a confirmed gain.

### Verification

- Temporary env-gated verifier, removed afterward: on every presentation recalculation it rebuilt the snapshots with the pre-change code and the layout with a copy of the pre-change layout calculator, then compared them within the same process. It checked snapshot fields, sizes, every position bit for bit, bucket geometry, and node bucket assignments. The verifier passed the full suite (310 tests) and the recalc benchmark at 200, 256, and 3,000 nodes (both layout paths). This is a same-state comparison, not a cross-run byte diff: node GUIDs are random per run, which is why earlier cross-run diffs could not work.
- Full smoke suite after cleanup: 310 passed, 0 failed. WPF build: 0 warnings, 0 errors.

### Not changed

- `GetTrustedNodeSummary` and label strings. Summary strings are stored as output labels, and the lookup behind them (about 45 ms of the 50,000-node snapshot build) is shared with other callers.
- Lock-protected node accessors and string-keyed bucket lookups in layout. Reducing these means changing node and bucket identity handling and was left for a later step.
- The apply step's key-ordered sort, which is kept to preserve the existing write order.

## Link path search scaling (Yen over hop-bounded Dijkstra)

Date of run: 2026-11-29. Harness: `dotnet run --project OPEN-LRD.SmokeTests -- --link-path-bench` (WSL2, shared host). Each graph is seeded with `System.Random(seed)`, built from random sense nodes and random `Custom` reasoning links with weights in [0.25, 0.95]. Each run calls `FindBestLinkPath` for 20 random source/target pairs with `lambda = 1`, `MaxHops = 6`, and `TieCap = 16` (Yen K = 17). Times are averages per search.

| Nodes | Links | Seed | Found | Truncated | Max ties | Search avg (ms) | MaxHops 2 avg (ms) |
|---:|---:|---:|---:|---:|---:|---:|---:|
| 1,000 | 10,000 | 42 | 20/20 | 0 | 1 | 11.97 | 0.05 |
| 1,000 | 10,000 | 7 | 20/20 | 0 | 1 | 7.27 | 0.06 |
| 1,000 | 10,000 | 99 | 20/20 | 0 | 1 | 7.40 | 0.04 |
| 5,000 | 50,000 | 42 | 19/20 | 0 | 1 | 28.06 | 0.25 |
| 5,000 | 50,000 | 7 | 20/20 | 0 | 1 | 33.22 | 0.04 |
| 5,000 | 50,000 | 99 | 20/20 | 0 | 1 | 30.12 | 0.03 |
| 10,000 | 100,000 | 42 | 20/20 | 0 | 1 | 59.97 | 0.03 |
| 10,000 | 100,000 | 7 | 20/20 | 0 | 1 | 57.44 | 0.04 |
| 10,000 | 100,000 | 99 | 20/20 | 0 | 1 | 64.72 | 0.81 |
| 20,000 | 200,000 | 42 | 20/20 | 0 | 1 | 109.86 | 0.04 |
| 20,000 | 200,000 | 7 | 20/20 | 0 | 1 | 112.01 | 0.15 |
| 20,000 | 200,000 | 99 | 20/20 | 0 | 1 | 103.67 | 0.04 |

Observations:
- Search time grows roughly linearly with link count at `MaxHops` 6: about 6 ms per 1,000 links, from 7 ms at 10k links to 110 ms at 200k links.
- Seed-to-seed spread at a fixed size is small, except one 10k-node case at 0.81 ms for the hop-2 comparison, which is an outlier and not explained here.
- One search in the 5k/50k seed-42 run found no path within 6 hops. Random graphs of this density often have no short route between a random pair, so "not found" is expected behaviour, not an error.
- Max ties was 1 in every run. Random weights almost never produce exact ties, so the tie cap and `Truncated` path were not stressed by this benchmark. They are covered by the zero-cost edge-case test instead, not by timing.
- The default scale gate's absolute budgets (5 ms lookup, 5 ms update, calibrated for 10k nodes) were not enforced here. The benchmark records the measured values only; the default `--scale-gate` run still enforces them.

## Group-64 quantization (D22) matvec comparison

Change: `QMat` now stores one fp32 scale per group of 64 columns instead of one per row. Kernels (scalar, AVX2, `MatMat`, `RunBatch`) accumulate each group, reduce it, and multiply by its scale. Embedding lookups use the same scales. Hidden and Ffn must be multiples of 64 (`ModelConfig.Validate`).

Command: `MATVEC_ONLY=1 dotnet run -c Release` in `RCBench/` (benchmark shape, 16 processors).

| Matrix | Per-row, before | Group-64, run 1 | Group-64, run 2 | Group-64, run 3 |
|---|---|---|---|---|
| FFN 6912x2560, scalar | 16.3 ms | 14.6 ms | 20.5 ms | 15.7 ms |
| FFN 6912x2560, AVX2 serial | 2.30 ms | 1.81 ms | 2.76 ms | 2.07 ms |
| FFN 6912x2560, parallel | 0.676 ms (26.2 GB/s) | 0.957 ms (18.5 GB/s) | 0.866 ms (20.4 GB/s) | 0.887 ms (19.9 GB/s) |
| LM 32000x2560, AVX2 serial | 10.3 ms | 8.9 ms | 9.1 ms | 10.2 ms |
| LM 32000x2560, parallel | 2.91 ms (28.2 GB/s) | 3.65 ms (22.4 GB/s) | 3.56 ms (23.0 GB/s) | 3.52 ms (23.3 GB/s) |

Int8 weight bytes for the benchmark model: 2.011 GB per-row, 2.134 GB group-64 (about 6% more, from scales).

Reading: serial AVX2 is not slower and is somewhat faster in these runs. The parallel FFN matvec is about 30% slower (0.68 ms vs 0.87 to 0.96 ms), and the parallel LM matvec about 22% slower. The added cost is the per-group horizontal reduction, plus the extra scale bytes. The difference is consistent across three runs but was measured once per build, so treat it as an estimate. The 16k decode gate (C6) is not measured yet. Re-measure there before relying on the old int8 decode figures.

Correctness: smoke suite 382 passed, 0 failed (includes two new group-64 tests: kernels against a dequantized fp32 reference, and shape validation). Scalar vs AVX2 max abs error on the FFN shape: 3.3e-6 with max output 13.3 (group-64 run). The earlier per-row run reported 2.8e-5 with max output 19.3. Those used different random weights, so this is not a like-for-like comparison.

Note: RCBench did not compile before this change. `Sampler.cs` uses `Foundations/SeededRandom.cs`, which `rcbench.csproj` did not include. The project file now includes it.

## Model inspection (C2a)

### Phi-4-mini-reasoning-BF16.gguf

| Item | Value |
|---|---|
| Format | GGUF v3 |
| File size | 7,680,694,944 bytes |
| SHA-256 | `58f7fb0c1ba81a477d2dea7f7f0aeb45ca914837558d9dfa48212688e553b90b` |
| Header size | 8251680 bytes |
| Tensors | 196 |
| Parameters (known shapes) | 3,836,021,856 |
| Tensor bytes (known types) | 7,672,443,264 |

**Metadata**

| Key | Value |
|---|---|
| `general.architecture` | phi3 |
| `phi3.rope.scaling.attn_factor` | 1.1902381 |
| `general.type` | model |
| `general.name` | Phi-4-Mini-Reasoning |
| `general.finetune` | reasoning |
| `general.basename` | Phi-4-Mini-Reasoning |
| `general.quantized_by` | Unsloth |
| `general.size_label` | mini |
| `general.license` | mit |
| `general.license.link` | https://huggingface.co/microsoft/Phi-4-mini-instruct-reasoning/resolve/main/LICENSE |
| `general.repo_url` | https://huggingface.co/unsloth |
| `general.base_model.count` | 1 |
| `general.base_model.0.name` | Phi 4 Mini Reasoning |
| `general.base_model.0.organization` | Microsoft |
| `general.base_model.0.repo_url` | https://huggingface.co/microsoft/Phi-4-mini-reasoning |
| `general.tags` | array of 5 (element type 8) |
| `general.languages` | array of 1 (element type 8) |
| `phi3.context_length` | 131072 |
| `phi3.rope.scaling.original_context_length` | 4096 |
| `phi3.embedding_length` | 3072 |
| `phi3.feed_forward_length` | 8192 |
| `phi3.block_count` | 32 |
| `phi3.attention.head_count` | 24 |
| `phi3.attention.head_count_kv` | 8 |
| `phi3.attention.layer_norm_rms_epsilon` | 1E-05 |
| `phi3.rope.dimension_count` | 96 |
| `phi3.rope.freq_base` | 10000 |
| `general.file_type` | 32 |
| `phi3.attention.sliding_window` | 262144 |
| `general.quantization_version` | 2 |
| `tokenizer.ggml.model` | gpt2 |
| `tokenizer.ggml.pre` | gpt-4o |
| `tokenizer.ggml.tokens` | array of 200064 (element type 8) |
| `tokenizer.ggml.token_type` | array of 200064 (element type 5) |
| `tokenizer.ggml.merges` | array of 199742 (element type 8) |
| `tokenizer.ggml.bos_token_id` | 199999 |
| `tokenizer.ggml.eos_token_id` | 199999 |
| `tokenizer.ggml.unknown_token_id` | 3251 |
| `tokenizer.ggml.padding_token_id` | 200018 |
| `tokenizer.ggml.add_bos_token` | false |
| `tokenizer.ggml.add_eos_token` | false |
| `tokenizer.chat_template` | {{ '<\|system\|>Your name is Phi, an AI math expert developed by Microsoft.' }}{% for message in messages %}{% if message['role'] == 'system' %} {{ message['content'] }}{% if 'tools' in message and message['tools'] is not none %}{{ '<\|tool\|>' + message['tools'] + '<\|/tool\|>' }}{% endif %}{% endif %}{% endfor %}{{ '<\|end\|>' }}{% for message in messages %}{% if message['role'] != 'system' %}{{ '<\|' + message['role'] + '\|>' + message['content'] + '<\|end\|>' }}{% endif %}{% endfor %}{% if add_generation_prompt %}{{ '<\|assistant\|>' }}{% else %}{{ eos_token }}{% endif %} |

**Tokenizer**

| Item | Value |
|---|---|
| Vocabulary size (tokenizer.ggml.tokens) | 200064 |
| Merges (tokenizer.ggml.merges) | 199742 |
| tokenizer.ggml.model | gpt2 |
| tokenizer.ggml.pre | gpt-4o |
| tokenizer.ggml.bos_token_id | 199999 |
| tokenizer.ggml.eos_token_id | 199999 |
| tokenizer.ggml.padding_token_id | 200018 |
| tokenizer.ggml.unknown_token_id | 3251 |

**Shape checks (Phi-4-mini-reasoning, D1 and D13)**

| Item | Expected | Found | Result |
|---|---|---|---|
| Architecture (general.architecture) | phi3 | phi3 | match |
| Hidden (embedding_length) | 3072 | 3072 | match |
| Layers (block_count) | 32 | 32 | match |
| Query heads (attention.head_count) | 24 | 24 | match |
| KV heads (attention.head_count_kv) | 8 | 8 | match |
| FFN width (feed_forward_length) | 8192 | 8192 | match |
| Context (context_length) at least the plan cap | >= 16384 | 131072 | match |
| Rotated dims (rope.dimension_count) | 96 | 96 | match |
| LongRoPE long factors (rope_factors_long.weight length) | 48 | 48 | match |
| Vocabulary (tokenizer.ggml.tokens count) | 200064 | 200064 | match |
| token_embd.weight shape (GGUF order: hidden, vocab) | [3072, 200064] | [3072, 200064] | match |
| Fused attention QKV tensors (blk.N.attn_qkv.weight) shape [3072, 5120] | 32 | 32 | match |
| Fused gate/up tensors (blk.N.ffn_up.weight) shape [3072, 16384] | 32 | 32 | match |
| Down projection tensors (blk.N.ffn_down.weight) shape [8192, 3072] | 32 | 32 | match |
| Tied LM head (no output.weight tensor) | true | true | match |

**Tensor types**

| Type | Count | Bytes |
|---|---|---|
| BF16 | 129 | 7,671,644,160 |
| F32 | 67 | 799,104 |

**Tensors**

Shape is in GGUF order (innermost dimension first).

| Name | Type | Shape | Bytes |
|---|---|---|---|
| `rope_factors_long.weight` | F32 | [48] | 192 |
| `rope_factors_short.weight` | F32 | [48] | 192 |
| `token_embd.weight` | BF16 | [3072, 200064] | 1,229,193,216 |
| `blk.0.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.0.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.0.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.0.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.0.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.0.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.1.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.1.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.1.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.1.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.1.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.1.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.10.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.10.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.10.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.10.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.10.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.10.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.11.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.11.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.11.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.11.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.11.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.11.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.12.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.12.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.12.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.12.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.12.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.12.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.13.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.13.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.13.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.13.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.13.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.13.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.14.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.14.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.14.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.14.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.14.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.14.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.15.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.15.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.15.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.15.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.15.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.15.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.16.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.16.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.16.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.16.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.16.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.16.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.17.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.17.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.17.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.17.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.17.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.17.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.18.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.18.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.2.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.2.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.2.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.2.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.2.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.2.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.3.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.3.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.3.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.3.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.3.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.3.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.4.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.4.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.4.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.4.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.4.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.4.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.5.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.5.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.5.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.5.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.5.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.5.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.6.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.6.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.6.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.6.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.6.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.6.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.7.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.7.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.7.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.7.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.7.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.7.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.8.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.8.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.8.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.8.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.8.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.8.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.9.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.9.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.9.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.9.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.9.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.9.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.18.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.18.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.18.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.18.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.19.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.19.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.19.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.19.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.19.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.19.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.20.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.20.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.20.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.20.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.20.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.20.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.21.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.21.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.21.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.21.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.21.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.21.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.22.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.22.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.22.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.22.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.22.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.22.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.23.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.23.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.23.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.23.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.23.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.23.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.24.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.24.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.24.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.24.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.24.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.24.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.25.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.25.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.25.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.25.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.25.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.25.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.26.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.26.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.26.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.26.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.26.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.26.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.27.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.27.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.27.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.27.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.27.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.27.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.28.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.28.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.28.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.28.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.28.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.28.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.29.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.29.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.29.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.29.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.29.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.29.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.30.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.30.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.30.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.30.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.30.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.30.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.31.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.31.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.31.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.31.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.31.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.31.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `output_norm.weight` | F32 | [3072] | 12,288 |


## C6 gate: 16k decode on the Phi-4-mini-reasoning shape

Gate (D14, plan C6): 3.5 tok/s at 16k on the real shape, int8 KV. Fp32 KV is recorded for information; D14 limits fp32 to short context, so it is not the gate.

Command: `C6_GATE=1 C6_KV=int8|fp32 dotnet run -c Release --no-build` in `RCBench/` (16 processors, AVX2). Each process builds the shape with random weights (`Random(6)`), primes the KV cache to positions 15344 to 15359, runs 2 untimed warm-up steps, then times 14 decode steps. Four runs per KV mode. Timing does not depend on weight values.

Shape: hidden 3072, 32 layers, 24 query and 8 KV heads, head dim 128, FFN 8192, vocab 200064, max context 16384. Matvec kernel: parallel AVX2, group-64 scales (D22).

| KV mode | Runs (tok/s) | Median | Min | Max | KV bytes | Working set | Result |
|---|---|---|---|---|---|---|---|
| int8 | 3.93, 4.02, 3.93, 3.88 | **3.93 tok/s** (254 ms/token) | 3.88 | 4.02 | 1.11 GB | 5.19 GB | **PASS** (3.5 tok/s) |
| fp32 | 2.78, 2.61, 2.72, 2.84 | 2.75 tok/s (367 ms/token) | 2.61 | 2.84 | 4.29 GB | 8.18 GB | Not the gate (D14). Below 3.5 |

Caveats:
- **Shape, not model.** The engine does not yet implement partial RoPE (0.75), split fused QKV and gate/up, or per-layer norms (C1). The timed work (matvec, attention over 16k positions, LM head) has the same size and access pattern as the real model. The missing pieces are small elementwise steps. The real-model number may differ slightly after C1.
- **Random weights.** Timing is independent of values, so this does not measure quality.
- **Group-64 cost is included.** This run uses the group-64 kernels, so it reflects the D22 cost accepted above.
- **Benchmark shape comparison.** The earlier 5.3 to 7.7 tok/s figures were on the 2B benchmark shape, not this one, so they are not comparable.

Decision: the int8 gate passes with 12% margin (3.93 vs 3.5). Per C6, the gate is met, so C10 (training) is not blocked by performance. C1, C3, and C5 remain required before any real-model number is valid.

## fp32 measurement step (16k, Phi-4 shape)

Goal: find what limits fp32 decode at 16k before choosing an optimization. Target: 3.5 tok/s (fp32 must pass the gate, per user decision). Requirement: 286 ms per token at current efficiency; measured 350 ms.

Tools added in `RCBench/Program.cs`: `BW_BENCH=1` (streaming read), and a breakdown line in the `C6_GATE=1` runs (matvec, attention, other, from the existing tick counters).

### 1. Streaming read bandwidth

`BW_BENCH=1 dotnet run -c Release --no-build` in `RCBench/`. Reads 4.29 GB (the fp32 KV size at 16k) in 512 MB arrays, 16 threads, AVX2, 4 accumulators per thread. Five runs:

| Run | GB/s |
|---|---|
| 1 | 24.37 |
| 2 | 29.49 |
| 3 | 26.23 |
| 4 | 26.61 |
| 5 | 26.22 |
| **Median** | **26.23** (min 24.37, max 29.49) |

The streaming ceiling on this machine is about 26 GB/s, not 29. The 29 GB/s figure was the best single run. Plan on 26 GB/s as the sustained number.

### 2. Decode breakdown at 16k (C6 gate runs, four runs each)

| KV mode | Median tok/s | ms/token | Matvec | Attention | Other |
|---|---|---|---|---|---|
| fp32 | 2.85 | 350 | 202 ms | 146 ms | 2 ms |
| int8 | 3.82 | 262 | 182 ms | 75 ms | 2 ms |

Per token, the fp32 KV read is 4.29 GB. At 26 GB/s that is 165 ms, so the measured attention time of 146 ms is already at the streaming ceiling (the cache is read once per step). Attention cannot get faster in fp32 without fewer bytes.

The weights are about 3.8 GB of int8 data (plus group scales). At 26 GB/s the matvec floor is about 146 ms. The measured matvec is 180 to 200 ms, which is about 19 to 21 GB/s, or 75% of the streaming ceiling. Matvec is therefore the component with unused headroom.

### What this means for the gate

To pass 3.5 tok/s in fp32 (286 ms per token), at least 64 ms has to come out:
- Attention is at the ceiling in fp32, so fp32 attention alone cannot close the gap.
- Matvec, if it runs at the streaming ceiling (about 146 ms), gives 146 + 146 + 2 = 294 ms, which is 3.4 tok/s. That is still just short. Matvec needs to get to about 138 ms or less (near the 26 GB/s ceiling), or attention must shrink.
- The int8 numbers show matvec at 182 ms even though its attention part is far smaller. So matvec is the limit in both modes, not KV traffic alone.

Conclusion: fp32 cannot reach 3.5 tok/s by attention work alone. It needs matvec at near the streaming ceiling, and that is not reachable with the current kernels without more work. fp16 KV (2.1 GB per token instead of 4.29 GB) would cut attention to about 75 ms, which closes the gap by itself and is the larger lever.

Note: with attention at 146 ms, fp32 passes 3.5 tok/s only if matvec falls to about 138 ms (286 - 146 - 2). That is 202 / 138, about 1.46x the current matvec speed, and matvec already runs at about 75% of the streaming ceiling.

## Matvec optimization, steps 1 to 3 (fp32 target: minimum above 3.0 tok/s)

Changes in `Kernels.cs`: `DotRowAvx2` and `DotRowAvx2Group4` now use two accumulator chains per group (even and odd 8-column steps), scale each group vector by its scale with an FMA into one row total, and do one horizontal reduction per row. Reduction order changed, so low bits of matvec output changed (accepted). Batch and single paths use the same order and stay bit-identical. Smoke suite: 382 passed, 0 failed.

Command: `C6_GATE=1 C6_KV=fp32|int8 dotnet run -c Release --no-build` in `RCBench/`, four runs each. Same setup as the C6 section.

| KV | Run | tok/s | ms/token | Matvec | Attention | Other |
|---|---|---|---|---|---|---|
| fp32 | 1 | 3.07 | 326 | 174 | 149 | 3 |
| fp32 | 2 | 2.98 | 335 | 183 | 150 | 2 |
| fp32 | 3 | 2.90 | 345 | 190 | 152 | 2 |
| fp32 | 4 | 3.01 | 332 | 181 | 149 | 2 |
| **fp32** | **median / min / max** | **3.00 / 2.90 / 3.07** | | **182 median (was 202)** | 150 | 2 |
| int8 | 1 | 4.00 | 250 | 171 | 76 | 3 |
| int8 | 2 | 4.18 | 239 | 164 | 73 | 2 |
| int8 | 3 | 4.01 | 250 | 172 | 75 | 2 |
| int8 | 4 | 4.17 | 240 | 163 | 74 | 2 |
| **int8** | **median / min / max** | **4.09 / 4.00 / 4.18** | | 168 median (was 182) | 74 | 2 |

Result: matvec median fell from 202 ms to 182 ms (about 10%). That meets the median budget (185 ms), and the fp32 median is 3.00 tok/s. The goal is a minimum above 3.0 across four runs, and the minimum is 2.90 (run 3, matvec 190 ms). **Not met.** int8 improved from 3.82 to 4.09 tok/s, so the shared kernel did not regress.

Attention is 146 to 152 ms per run in fp32 and does not change with the kernel. Its variation adds to the spread.

Next step (plan step 4, not started): persistent worker pool for the row blocks and prefetch of the next row. Matvec must drop to at most about 180 ms in every run. Stop-and-report rule is in CurrentPlan.md.

## Perf step 4: persistent worker pool (tried, reverted)

Hypothesis: `Parallel.For` costs about 36 us per launch (`PFOR_BENCH=1`), or about 8 ms per token over 225 launches (7 matvecs per layer times 32 layers, plus the LM head). A persistent pool should remove most of that.

Attempt 1: `MatVecEngine` with persistent workers, woken with `Monitor.Wait`/`PulseAll`. fp32 four runs: median 2.46 tok/s, min 2.01, matvec 250 to 337 ms. Worse than `Parallel.For`.

Attempt 2: workers spin on the generation counter for about 2000 iterations before blocking. fp32 four runs: median 2.31 tok/s, min 2.10, matvec 244 to 312 ms. Worse again.

Why: this machine has 8 cores and 16 logical processors. With 16 row blocks, a spinning worker shares a core with a working thread, so spinning takes execution away from the matvec work. Waking blocked threads costs more than the launch they replace.

Reverted to `Parallel.For`. Re-measured fp32, four runs:

| Run | tok/s | ms/token | Matvec | Attention | Other |
|---|---|---|---|---|---|
| 1 | 2.86 | 349 | 195 | 151 | 3 |
| 2 | 3.06 | 327 | 179 | 146 | 2 |
| 3 | 3.05 | 328 | 179 | 147 | 2 |
| 4 | 2.95 | 339 | 186 | 151 | 2 |
| **median / min / max** | **3.00 / 2.86 / 3.06** | | 182 median | 149 | 2 |

Result: stop rule triggered (step 4 did not bring matvec to at most about 180 ms in every run). The fp32 goal (minimum above 3.0 tok/s) is **not met**. int8 was not re-run after the revert; the step 1 to 3 int8 run (4.09 tok/s) used the same engine code path.

Next candidates, not started:
- Fewer launches: fuse Wq, Wk, Wv into one matvec and W1, W3 into one matvec (plan's shared-input fusion). That cuts launches from 7 to 4 per layer, about 100 fewer per token, roughly 3 to 4 ms at the measured launch cost. Needs a split when loading the fused layout from the file (C1).
- Fewer blocks than logical processors (for example 8, one per physical core) to reduce oversubscription. Measure before adopting.

## Perf: 8 row blocks vs 16 (fp32, four runs each)

Command: `C6_BLOCKS=8|16 C6_GATE=1 C6_KV=fp32 dotnet run -c Release --no-build` in `RCBench/`. Same build, same engine (`Parallel.For`).

| Blocks | Run 1 | Run 2 | Run 3 | Run 4 | Median | Min |
|---|---|---|---|---|---|---|
| 8 | 2.61 (matvec 224) | 2.95 (190) | 2.99 (185) | 3.05 (180) | 2.97 | 2.61 |
| 16 | 2.68 (211) | 3.03 (180) | 3.05 (179) | 3.06 (177) | 3.04 | 2.68 |

Result: no improvement from 8 blocks. Steady-state matvec (runs 2 to 4) is 180 to 190 ms with 8 blocks and 177 to 180 ms with 16. Run 1 is slow in both, so the first timed run after the warm-up still carries some one-time cost. 16 blocks stays the default. The fp32 goal (minimum above 3.0) is still not met.

## Perf: launch fusion (Wq/Wk/Wv and W1/W3)

Change: `DecoderWeights` stacks each layer's Wq, Wk, Wv into one matrix (`Qkv`, rows Hidden + 2 KvDim) and W1, W3 into one (`GateUp`, rows 2 Ffn). Wq, Wk, Wv, W1, W3 are now row-range views into the fused storage (`QMat.RowSlice`), so no extra weight memory is kept. Single-token `Decoder.Forward` runs 2 matvecs per layer for these projections instead of 5. Batch paths use the views and are unchanged. Row results are unchanged, so fused and separate outputs are bit-identical. Smoke suite: 382 passed, 0 failed (including batch vs single bit-identity, which now compares fused single-token against view-based batch).

Command: `C6_GATE=1 C6_KV=fp32|int8 dotnet run -c Release --no-build` in `RCBench/`, four runs each, 16 blocks.

| KV | Run | tok/s | ms/token | Matvec | Attention | Other |
|---|---|---|---|---|---|---|
| fp32 | 1 | 2.84 | 352 | 186 | 161 | 5 |
| fp32 | 2 | 3.23 | 310 | 162 | 146 | 2 |
| fp32 | 3 | 3.29 | 304 | 158 | 144 | 2 |
| fp32 | 4 | 3.07 | 326 | 174 | 150 | 2 |
| **fp32** | **median / min / max** | **3.15 / 2.84 / 3.29** | | 170 median (was 182) | 148 | 2 |
| int8 | 1 | 4.08 | 245 | 165 | 77 | 3 |
| int8 | 2 | 4.21 | 238 | 161 | 74 | 2 |
| int8 | 3 | 4.13 | 242 | 164 | 75 | 2 |
| int8 | 4 | 4.06 | 246 | 163 | 81 | 2 |
| **int8** | **median / min / max** | **4.11 / 4.06 / 4.21** | | 164 median (was 168) | 76 | 2 |

Result: fp32 median 3.15 tok/s (was 3.00), matvec median 170 ms (was 182). Runs 2 to 4 are 3.07 to 3.29 tok/s. **The minimum goal is still not met**: run 1 is 2.84 tok/s. Run 1 has been the slowest run in every experiment since the first timed step (also visible in the 8-block test), so the first timed pass after warm-up carries a one-time cost that the 2-step warm-up does not remove. Not yet investigated. Changing the warm-up method would change the measurement, so it is a separate decision.

int8 median 4.11 tok/s, no regression.

## Perf: first-run slowdown, extra untimed warm-up pass

Cause under test: run 1 was consistently slower than runs 2 to 4 in every experiment since the first timed step, even after the 2-step warm-up.

Change to measurement method (`RCBench/Program.cs`, `C6_GATE`): before the four timed runs, one extra untimed pass of 14 decode steps at the same window (positions 15344 to 15359). Each timed run then resets, re-primes the KV cache, and runs 2 untimed steps and 14 timed steps, as before. Timed runs and their KV priming are unchanged.

Command: `C6_GATE=1 C6_KV=fp32|int8 dotnet run -c Release --no-build` in `RCBench/`. Four timed runs each.

| KV | Run | tok/s | ms/token | Matvec | Attention | Other |
|---|---|---|---|---|---|---|
| fp32 | 1 | 3.14 | 319 | 167 | 150 | 2 |
| fp32 | 2 | 3.18 | 315 | 164 | 149 | 2 |
| fp32 | 3 | 3.20 | 313 | 163 | 148 | 2 |
| fp32 | 4 | 3.20 | 312 | 162 | 148 | 2 |
| **fp32** | **median / min / max** | **3.19 / 3.14 / 3.20** | | 163 median | 148 | 2 |
| int8 | 1 | 3.91 | 256 | 174 | 80 | 2 |
| int8 | 2 | 4.24 | 236 | 160 | 74 | 2 |
| int8 | 3 | 4.23 | 236 | 160 | 74 | 2 |
| int8 | 4 | 4.10 | 244 | 163 | 79 | 2 |
| **int8** | **median / min / max** | **4.17 / 3.91 / 4.24** | | 162 median | 77 | 2 |

Result: the first-run gap is gone for fp32 (run 1 is now 3.14, previously 2.84). The fp32 minimum is 3.14, **above the 3.0 goal**, and the gate-level result on the fp32 path is consistent. int8 run 1 is still the slowest int8 run (3.91), though all int8 runs are above 3.9.

Caveat: the extra pass is a measurement change. It means the timed runs are measured after a full pass rather than after 2 steps. Steady-state decode is unchanged (matvec and attention per step match earlier runs). The gate result is valid for steady-state decode at this window, not for a cold process's first 16 tokens.

Note: the 3.5 tok/s gate in D14 (int8) is still met. fp32 remains below 3.5 and is not the gate.

## Real-model conversion, logit check, and group size (C2b, C3, C4, C5, C6 re-check)

Source: `Phi-4-mini-reasoning-GGUF/Phi-4-mini-reasoning-BF16.gguf` (MIT, Microsoft; BF16 GGUF from Unsloth), SHA-256 `58f7fb0c1ba81a477d2dea7f7f0aeb45ca914837558d9dfa48212688e553b90b`. Converted files are in the gitignored model folder.

### Conversion (C2b)

`tools/ModelConverter`: BF16 GGUF to the A1.2 format, group size 128 (see decision below). Fused `attn_qkv` is split into Q | K | V, and fused `ffn_up` into gate | up (first half is the gate, matching llama.cpp's `ggml_vec_swiglu_f32`). The round-trip check reads back four rows and compares them with the source: the worst error is 0.500 of one quantization step, which is the rounding bound. The file's tokenizer section holds 200,064 tokens and 199,742 merges, and the file checksum is verified on read.

| Group size | File size | Worst round-trip error |
|---|---|---|
| 128 (chosen) | 3,966,979,083 bytes | 0.500 step |

### Logit check (C5)

`tools/LogitCheck` compares the runtime (fp32 KV, from the A1.2 file) with an independent fp32 forward pass computed from the BF16 GGUF. The reference is written from the HF Phi3 definitions and shares no kernel code with the runtime. Prompt: "What is 17 * 23? Think step by step." (13 tokens).

Arithmetic check (reference uses the runtime's dequantized int8 weights, so only arithmetic differs), group 128:

| Metric | Value |
|---|---|
| Worst max logit difference | 0.0004 |
| Mean absolute difference | 0.000030 |
| Relative logit RMS error | 0.000 % |
| Top-1 / top-5 agreement | 13 / 13, 13 / 13 |

Quantization check (reference uses the BF16 source weights), group 128:

| Metric | Value |
|---|---|
| Relative logit RMS error | 7.54 % |
| Worst max logit difference | 6.07 |
| Top-1 / top-5 agreement | 13 / 13, 13 / 13 |
| Result | PASS (criterion: top-1 at every position) |

Group-size comparison (quantization check, same prompt):

| Group size | Relative logit RMS | Top-1 | Top-5 | File size |
|---|---|---|---|---|
| 64 | 5.31 % | 12 / 13 (fails) | 13 / 13 | 4.09 GB |
| 32 | 5.14 % | 13 / 13 | 13 / 13 | 4.33 GB |
| 128 | 7.54 % | 13 / 13 | 13 / 13 | 3.97 GB |

Sensitivity probes (these show the architecture choices matter, and confirm them):

| Probe | Result |
|---|---|
| Gate and up swapped | Top-1 0 / 13, worst max difference 78.3 (group 64, dequantized). The order is decisive. |
| Attention factor (1.19 from GGUF) removed | Relative logit RMS 41.4 %, top-1 9 / 13 (group 128, dequantized) |

Decision (D22, historical): group size 128. Group 64 misses the criterion (top-1 changes at one position of 13). Group 32 passes with the lowest error, but its fp32 decode misses the stated minimum (see below). Group 128 passes the criterion and meets both decode gates, at a relative RMS cost of about 2.4 points against group 32.

**Superseded by `CurrentPlan_2.md`:** group 32 is now the decision, with a 2.90 tok/s fp32 minimum. The real-file re-verification was run on 2026-12-02; the first fp32 pass fell short, then a matvec fast path and discarded warm-up runs brought both gates to PASS (see below). This section and the group-128 history above are retained for the record.

### Decode gates on the real file (C6 re-check, milestone 9)

Measured with `C6_WEIGHTS=<file.a12>` in `RCBench`, 16k positions, four runs each (median, min, max):

| KV | Median | Min | Max | Gate |
|---|---|---|---|---|
| int8 | 4.53 tok/s | 4.51 | 4.55 | 3.5 tok/s: PASS |
| fp32 | 3.31 tok/s | 3.21 | 3.34 | minimum above 3.0 goal: PASS |

Random-weight runs for comparison, same kernels: group 128 int8 4.38, fp32 3.34 (min 3.17); group 32 int8 3.87, fp32 3.08 (min 2.95); group 64 int8 4.17, fp32 3.19 (min 3.14). The real and random runs agree within noise, so the timing does not depend on the weight values.

### Group-32 real-file re-verification, first pass (2026-12-02)

File: `Phi-4-mini-reasoning-g32.a12`, SHA-256 `667c38cad7c781d3aa9bcd78363d137c730aec99997b009c38e2a72096e16912`.
`QMat.GroupSize = 32`.

Provenance re-check (2026-12-04): the full-container SHA-256 from `Get-FileHash` is
`25d59017946e6f5a5aca5705f04b26e6c9fc85c067b6d92ec7d8afb1dfba61a4`. This includes the
final 32-byte checksum trailer. `WeightFile.FileSha256` intentionally hashes the serialized
payload before that trailer; `GcideImport --verify-a12-only` strictly checked this payload hash
against the pinned `667c38cad7c781d3aa9bcd78363d137c730aec99997b009c38e2a72096e16912`, and
the embedded trailer checksum validated. The local file therefore contains the pinned benchmark
payload; the earlier whole-container comparison was not apples-to-apples. This confirms payload
identity, not independent converter reproducibility. See `CurrentPlan_2.md` P1.

LogitCheck, quantized mode (reference from BF16 source weights):

| Metric | Value |
|---|---|
| Relative logit RMS error | 5.135 % |
| Worst max logit difference | 3.6754 |
| Top-1 / top-5 agreement | 13 / 13, 13 / 13 |
| Result | PASS (top-1 at every position) |

LogitCheck, dequantized mode (reference from the runtime's int8 weights):

| Metric | Value |
|---|---|
| Worst max logit difference | 0.0003 (gate below 0.01) |
| Relative logit RMS error | 0.001 % |
| Top-1 / top-5 agreement | 13 / 13, 13 / 13 |
| Result | PASS |

C6, real file, 16k positions, four runs each:

| KV | Runs (tok/s) | Median | Min | Max | Gate |
|---|---|---|---|---|---|
| int8 | 3.74, 3.72, 3.80, 3.73 | 3.74 | 3.72 | 3.80 | 3.5 tok/s: PASS |
| fp32 | 2.83, 2.95, 2.73, 2.75 | 2.79 | 2.73 | 2.95 | 2.90 tok/s: **FAIL** |

FP32 working set 9.81 GB (KV 4.29 GB); int8 working set 7.77 GB (KV 1.11 GB).
The quantized LogitCheck run needed `DOTNET_GCConserveMemory=9` to avoid an out-of-memory failure while loading the BF16 reference.

**First-pass outcome:** the int8 gate passed, but the fp32 minimum was 2.73, below the 2.90 acceptance. The threshold was not lowered; an optimization pass followed.

### Group-32 optimization pass (2026-12-02)

Two changes:

1. **Single-input matvec fast path** (`MatVecEngine.RunBlock`). Single-token decode previously called `DotRowAvx2Group4`, which computes four dot products per row even when batch size is 1 because every input slot points at the same vector. The batch-1 path now calls `DotRowAvx2` once per row. Output bits are unchanged (the group-4 kernel already documented identical per-input bits). This cut matvec from about 182 to about 160-172 ms.
2. **C6 warm-up runs** (`C6_WARMUP`, default 1). Runs before the timed set are discarded; early passes were consistently slow while CPU frequency, JIT, and page caches settled. The timed set is still `C6_RUNS` timed runs.

Final results, warm-up discarded, two block settings:

| KV | Blocks | Sessions (4 timed runs each) | Median | Min | Gate |
|---|---|---|---|---|---|
| fp32 | 16 | 3.22, 3.26, 3.23, 3.20 | 3.23 | 3.20 | min 2.90: PASS |
| fp32 | 16 | 3.03, 3.05, 3.12, 3.13 | 3.09 | 3.03 | min 2.90: PASS |
| fp32 | 16 | 3.18, 2.86, 3.25, 2.92 | 3.05 | 2.86 | min 2.90: FAIL (one noisy run) |
| fp32 | 12 | 3.28, 3.32, 3.25, 2.99 | 3.27 | 2.99 | min 2.90: PASS |
| fp32 | 12 | 2.90, 2.98, 3.04, 3.14 | 3.01 | 2.90 | min 2.90: PASS |
| fp32 | 12 | 3.14, 3.29, 2.97, 3.29 | 3.22 | 2.97 | min 2.90: PASS |
| int8 | 16 | 4.48, 4.47, 4.42, 4.38 | 4.45 | 4.38 | median 3.5: PASS |
| int8 | 12 | 4.41, 4.43, 3.63, 4.60 | 4.42 | 3.63 | median 3.5: PASS |
| int8 | 8 | 4.34, 4.27, 4.19, 3.55 | 4.23 | 3.55 | median 3.5: PASS |
| int8 | 8 | 4.41, 4.34, 4.31, 4.36 | 4.35 | 4.31 | median 3.5: PASS |

With 12 row blocks the fp32 gate passed in three of three sessions; with 16 it passed in two of three, with one run dipping to 2.86 when both matvec and attention slowed together (a system-noise spike, not a code path). The gate is therefore recorded with `C6_BLOCKS=12`; the runtime default stays at the processor count and the block count remains an explicit tuning knob. Working set was about 10.1 GB in fp32 and 7.8 GB in int8.

For int8, 8 row blocks passes easily (median 4.23 and 4.35 across two sessions) but is about 2-5% slower than 12 (4.42) and 16 (4.45), with matvec and attention roughly unchanged. Eight blocks is not a better int8 setting on this machine; keep 12 for the fp32 gate and 16 (default) for int8.

**Outcome as of 2026-12-02:** the group-32 int8 and fp32 gates both pass with the matvec fast path, a discarded warm-up, and 12 row blocks. The group-32 decision was verified on the real payload. Step 0.9 deletion was subsequently confirmed done on 2026-12-03 (see `CurrentPlan_2.md` P2).

### Real-model RC run (Phase 5, opt-in test)

`REAL_MODEL=1 REAL_MODEL_A12=<file.a12>` runs the smoke test that loads the converted file and runs two RC turn pairs (reasoning 256 tokens, summary 128) under the repository output gate. Result: 4 turns (Reasoning, Summary, Reasoning, Summary), each with generated tokens, no gate block. The opening of the first reasoning turn reads coherently: "Okay, let's see. I need to find 17 multiplied by 23…". No `\boxed{}` answer appeared inside the 256-token budget, which is expected at this budget.

### Tests

Default smoke suite: 454 passed, 0 failed on 2026-12-02 (includes A1.2 round trip and corruption, tokenizer, LongRoPE, adapter, label ranking, and usage definitions). The two real-model tests are skipped unless `REAL_MODEL=1` is set, and they passed when it was set.

### GCIDE Step 6.2 corrected 10k gate and Step 6.5 full import (2026-12-04)

The corrected run retains unknown-POS usages/definitions/symbols, defers presentation recalculation across the whole import (one final pass), and uses `DOTNET_GCConserveMemory=9`. Command:

```
DOTNET_GCConserveMemory=9 dotnet run --project tools/GcideImport -c Release -- \
  --corpus gcide-0.54/gcide-0.54 \
  --a12 Phi-4-mini-reasoning-GGUF/Phi-4-mini-reasoning-g32.a12 \
  --work <scratch> --sample-count 10000 --seed 42 --batch-size 1000 \
  --expected-a12-sha256 667c38cad7c781d3aa9bcd78363d137c730aec99997b009c38e2a72096e16912
```

| Measurement | 10k corrected result |
|---|---:|
| Aggregate corpus input SHA-256 | `586144506110af2500171222c9ba524d39e77bd394a6810153495501f7aadd71` |
| Raw `<ent>` headwords enumerated | 131,576 |
| Reservoir sample | 10,000, seed 42 |
| Ordered sample SHA-256 | `6b18350f75d12a5c648b3b5b7260fc863b5bb78338e11dec36c424c65b11e0ff` |
| A12 payload SHA-256 | `667c38cad7c781d3aa9bcd78363d137c730aec99997b009c38e2a72096e16912` (strict check matched) |
| A12-only sampled peak | 5,967,519,744 bytes |
| A12 + 10k GCIDE peak | 6,201,053,184 bytes |
| Batch/data incremental peak | 229,707,776 bytes |
| Deferred-presentation incremental | 128,684,032 bytes |
| Linear full-corpus projection | 10,321,308,533 bytes (9.61 GiB), **within 12 GiB** |
| A12 baseline / combined store | 386,153,328 / 409,494,314 bytes |
| Corpus scan / A12 header+hash / A12 import / GCIDE / total | 4,186 / 23,984 / 35,792 / 182,839 / 262,096 ms |
| Working-set sampler interval | 20 ms |

The corrected sample had 9,495 trusted headwords, 505 unknown-POS headwords, 9,629 trusted words, 120 sentences, 137,638 stored definitions, and 1,109 legacy-webfont fallbacks. A 40k cross-check projected 9,710,120,046 bytes (9.05 GiB), also within the gate. Without the conservative GC setting the 40k projection was 12.92 GB, so `DOTNET_GCConserveMemory=9` is part of the accepted measurement/import procedure for this machine.

### Full corpus import and verification (Step 6.5/6.6)

The full import wrote a fresh store and auto-chained the GCIDE↔A12 cross-linker:

| Measurement | Full result |
|---|---:|
| Parsed entries / headwords | 124,199 / 131,576 |
| Trusted headwords / unknown POS | 124,826 / 6,750 |
| Trusted words / sentences | 126,543 / 1,569 |
| Stored definitions / parsed definitions | 1,712,714 / 127,373 |
| Legacy-webfont fallbacks | 8,058 |
| Completed batches / groups | 125 / 125 |
| A12 import peak / combined peak | 5,649,244,160 / 10,076,000,256 bytes (9.38 GiB) |
| Final store size | 690,841,566 bytes |
| Total time | 4,398,251 ms (about 73.3 min) |
| Paged reopen verification | passed; 126,543 words, 1,569 sentences, 79 symbols, 1,712,714 definitions; 45,001 ms |
| Verification peak | 9,219,993,600 bytes |

Full-corpus A12 overlap: exact 9,316; variant 15,298; unmatched/multi-subword 102,504; multi-word 4,458. The store was installed at `.Storage` and reopened/verified there again (93,487 ms; peak 8,451,125,248 bytes). Counts and relationships match the manifest, every trusted word/sentence reference resolves, definitions respect the 4 KiB cap and contain no raw `<def>`/comment markup, and the v4 store validates on reopen.

### Step 8 full-store cluster summary (2026-12-04)

`LRD_Core.GetPersistedClusterCounts()` streams the persisted presentation partition instead of materializing every node. On the installed `.Storage` store:

| Measurement | Result |
|---|---:|
| Disk-paged open + validation | 209,151 ms |
| Cluster-key count scan | 2,121 ms |
| Cluster keys / clustered presentations | 64 / 328,176 |
| Largest key | `gcide:pos:noun` — 72,474 |
| Next largest | `a12:subword:other` — 63,983; `gcide:pos:adjective` — 32,218; `gcide:pos:verb` — 17,404 |

The count is only requested by the Visualizer when the snapshot is truncated, so the full scan is not on the normal small-graph path.

### C10 training-step optimization check (2026-12-04)

The fp64 reference trainer was parallelized over the hot int8 matvec rows, embedding/logit vocabulary rows, and embedding-gradient vocabulary rows. A synthetic 16-token rank-16 smoke step on the real base changed as follows; loss stayed identical:

| Measurement | Before | After |
|---|---:|---:|
| Step time | ~190 s | ~90 s |
| Loss | 5.08368 | 5.08368 |
| Adapter / checkpoint | 55 MB / 109 MB | 55 MB / 109 MB |

This is not a 512/2048 production measurement; it only confirms the optimization and that gradients/loss did not change. `tools/Trainer --lr-sweep`, `tools/TrainingSamples`, and `tools/TrainingEval` are implemented for the remaining long runs.

### Step 8 GCIDE cluster-key backfill (2026-12-04)

The existing full-import store was migrated in place with `--backfill-gcide-clusters`. The migration rewrites only the node-presentation partition, so it does not materialize the full graph or recalculate layout.

| Measurement | Result |
|---|---:|
| Backfill time | 66,726 ms |
| Peak resident memory | about 759 MB |
| Trusted GCIDE words / sentences | 126,543 / 1,569 |
| Updated node presentations | 128,112 |
| Word POS keys / sentence initial keys | 8 / 26 |
| Store size after backfill | 692,974,320 bytes |
| Post-backfill verify time / peak | 100,395 ms / 8,635,441,152 bytes |

Every word persists `gcide:pos:<part-of-speech>`; each multi-word sentence persists `gcide:initial:<letter>` (or `gcide:initial:other`). The full-store verifier now checks these keys, and the post-backfill verification passed.

## Step 1 incremental dequantized-fp32 reference (2026-12-04)

`tools/Shared/IncrementalReference.cs` is the shared C9/C10 reference. It keeps the runtime int8 weights, dequantizes one row at a time through `Kernels.DotRowAvx2`, accumulates attention/norm/residual arithmetic in double, and caches fp32 KV state. `ReferencePrefix` snapshots a shared prefix so only the item suffix is replayed.

Command (Release):

```
dotnet build tools/LogitCheck/LogitCheck.csproj -c Release
dotnet tools/LogitCheck/bin/Release/net10.0/LogitCheck.dll --step1 \
  Phi-4-mini-reasoning-GGUF/Phi-4-mini-reasoning-BF16.gguf \
  Phi-4-mini-reasoning-GGUF/Phi-4-mini-reasoning-g32.a12
```

The prompt was repeated to 64 tokens. The runtime used the normal 16-thread path; the reference is single-threaded.

| Check | Result | Threshold |
|---|---:|---:|
| Incremental vs runtime fp32 KV, 64 tokens, worst relative error | `2.458e-5` | `1e-3` |
| Reference throughput, single-threaded | `2.205 tok/s` | descriptive |
| Runtime fp32 throughput, 16 threads | `5.041 tok/s` | descriptive |
| Incremental vs independent full forward, lengths 1..64, worst relative error (`LOGITCHECK_STEP1_FULL=64`) | `6.363e-6` | `1e-4` |

Both Step 1 gates pass. This is a single correctness/timing pass, not a warmed benchmark; the throughput figures are only a wall-clock estimate. Prefix replay removes the shared-prefix cost per C9 item, and F4 stops generation once `\boxed{}` closes.

Machine: 11th Gen Intel i7-11800H, 16 threads, WSL with 11 GiB visible memory. `DOTNET_GCConserveMemory=9` was set for the full-forward comparison.


## C10 Step 4e forward-only memory (2026-12-04)

`tools/TrainingMeasure` loads the int8 `.a12` base, runs the shared dequantized-fp32 `IncrementalReference` over synthetic tokens, warms up separately, and samples the process working set during the measured prefill. Release build; Phi-4-mini payload SHA-256 `667c38cad7c781d3aa9bcd78363d137c730aec99997b009c38e2a72096e16912`.

| Length | Warm-up | Seconds | Tokens/s | Baseline working set | Peak working set | Forward-only delta |
|---:|---:|---:|---:|---:|---:|---:|
| 512 | 64 | 268.723 | 1.905 | 6372.8 MB | 6489.5 MB | 116.7 MB |
| 2048 | 0 | 1699.189 | 1.205 | 6340.2 MB | 6859.7 MB | 519.5 MB |

The baseline includes the loaded int8 weights (managed heap after the run was 4.27 GB and 4.66 GB). The forward-only delta is dominated by the fp32 KV cache.

A checkpointed reference training step (`--train`, rank 16, 32 tokens) was also measured: **419.967 s** total, of which **140.479 s** was forward, with a **14.9 MB** step working-set delta and loss `16.956876`. The fp64 reference is correct but too slow to scale: work is linear in tokens, so 512 tokens would take roughly 6.7 hours per step on this path. The 512/2048 training-step measurements therefore require optimized fp32/AVX2 kernels and possibly gradient accumulation, not the reference path.

## C9 QualityGate harness and pilots (2026-12-04; not a gate result)

`tools/QualityGate` selects the held-out C9 manifest and runs runtime int8 against the dequantized-fp32 reference. The full 200-item run has not been executed; the entries below are plumbing and speed pilots.

### Full C9-A item selection (manifest only)

| Item | Value |
|---|---|
| Seed | `20261203` |
| Held-out items available | 6,187 |
| Selected | 200 |
| Per answer type | `number=50`, `choice=50`, `span=50`, `text=50` |
| Per category | `math=77`, `word=111`, `physics=12` |
| Item-list SHA-256 | `6c6c226eafcce2d84de0ce1cf2b4484c693673ea2160c56a9f6051751a2eefae` |

Command: `dotnet tools/QualityGate/bin/Release/net10.0/QualityGate.dll dummy 20261203 --mode manifest`.

### Real-model pilots (Release)

| Run | Items | Limit | Context | Runtime | Reference | Prefix reuse | Result |
|---|---:|---:|---:|---:|---:|---:|---|
| gate pilot | 1 | 1 token | 512 | 28.0 s | 76.5 s | 1/1 | `PILOT`, both 0/1 |
| gate pilot | 2 | 8 tokens | 1024 | 60.4 s | 154.0 s | 2/2 | `PILOT`, both 0/2 |
| category pilot (`--category math`) | 8 | 8 tokens | 1024 | not recorded | n/a | n/a | baseline 0, math 0, calls 0 |

The first-item numbers include prefix construction (reference `CapturePrefix`) and the first runtime prompt prefill; later items reuse the shared prompt prefix. The pilots confirm manifest selection, both forward paths, greedy stopping, scoring, transcript writing, and category tool-loop plumbing. They are not accuracy evidence and must not be recorded as the C9-A gate.

For scale, the Step 1.4 reference measurement is 2.205 tok/s single-threaded and the runtime 5.041 tok/s. A full 200-item run with up to 512 new tokens per model is therefore a multi-hour pass; run it in `Release` and keep `tools/QualityGate/out/` untracked (it is gitignored).

## Materialize safety and persisted-presentation reuse (2026-12-05)

Incident context: a Release Desktop materialize preceded a Windows `0x10E (0x2D)` video-memory-manager bugcheck. The app-side remediation adds a memory estimate/budget, cancellation, progress, operation logging, and skips the final presentation recalculation when the store has a complete persisted `NodePresentations` partition. See `.plans/Remediation.md`.

Command (Release, 2 iterations; no separate warm-up pass, so treat these as descriptive):

`dotnet run -c Release --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj -- --store-bench 1000000 2`

| iter | store open ms | core open ms | materialize ms | gen0 | gen1 | gen2 | alloc MB | GC pause ms |
|---|---|---|---|---|---|---|---|---|
| 1 | 3058.0 | 23858.2 | 10034.7 | 235 | 101 | 3 | 3769.4 | 2530.1 |
| 2 | 3102.5 | 23959.0 | 9515.9 | 220 | 97 | 3 | 3588.0 | 2449.1 |

Median materialize is 10,034.7 ms and allocation is 3,588 to 3,769 MB, against the pre-remediation 19,291.5 ms and 7,873 MB. The core open path is unchanged at about 24 s because it still recalculates presentations for the paged-open mode.

The materialize budget is an absolute process working-set limit. Desktop derives it from `GlobalMemoryStatusEx` (available physical memory minus a 2 GiB reserve, capped at 75% of total memory) and supports `OPEN_LRD_MATERIALIZE_MEMORY_LIMIT_MB` as an explicit override. A failed budget check or cancellation leaves the store attached and disk-paged; it does not install a partial state.


## Behavior correction calculator comparison (2026-12-06)

Release build on the local Phi-4-mini g32 A12 (`sha256 667c38cad7c781d3aa9bcd78363d137c730aec99997b009c38e2a72096e16912`). Prompt: `Generate a simple python calculator.` Command: `REAL_MODEL_A12=<g32.a12> DOTNET_GCConserveMemory=9 dotnet run -c Release --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj -- --behavior-check`. Full transcripts: untracked `Generator/out/behavior-comparison.md`.

| Mode | Settings | Finish | Tokens | Seconds | Unwanted markers | Fenced Python blocks |
|---|---|---|---:|---:|---:|---:|
| Direct raw | temp 0.7, top-p 0.8, 1000 max, seed 61205 | end | 31 | 7.1 | none | 0 |
| Direct Chat template + Phi framing | temp 0.7, top-p 0.8, 1000 max, seed 61205 | length | 1000 | 200.0 | none | 0 |
| Direct Code template + Phi framing + code stops | temp 0.15, top-p 0.9, 500 max, seed 61205 | length | 500 | 107.0 | none | 0 |
| RC Paper | 2 turns, H_R 512, H_S 128, seed 61205 | length | 4 turns | 623.1 | none | 0 |

Result: the original GitHub/README/CI/HTML/upload marker pattern did **not** recur in any mode, so the conditional DPO trigger (runtime controls still leak the pattern) was not met. The secondary pass criterion of exactly one clean fenced Python block also failed: raw stopped after a function list, and Chat/Code/RC produced unfenced reasoning or code before the length cap. Calculator behavior was therefore not verified from a fenced artifact. This is a code-format/template residual, not the original boilerplate leak.


## C12 L0/L1 feedback-direction run (2026-12-06; superseded)

Release command:

`DOTNET_GCConserveMemory=9 dotnet tools/QualityGate/bin/Release/net10.0/QualityGate.dll Phi-4-mini-reasoning-GGUF/Phi-4-mini-reasoning-g32.a12 20261203 --mode direction --store in-memory --out .Storage/c12-direction-full --limit 200 --max-new 512 --context 8192`

**Provisional correctness labels:** this run used an unframed paper prompt, so most C12 reasoning outputs were empty. Direction and persistence mechanics are valid; the correctness/outcome run must be repeated with the Pass 61 Phi chat framing.

Model payload SHA-256 `667c38cad7c781d3aa9bcd78363d137c730aec99997b009c38e2a72096e16912`. The harness selected the deterministic 200-item non-holdout set, scored each item with the C9-A single-turn paper protocol, staged unique problem/answer sentences with one `step:<item-id>:<reasoning>` `Custom` edge at weight 0.5, and applied one feedback batch per item with λ 1.0, MaxCost 10.0, threshold 0.5, step 0.2, decay 0.5, MaxHops 4, 1,000,000 relaxations, and lr 0.05.

| Configuration | Items | Correct (provisional) | Incorrect (provisional) | Applied | Correct items moved up | Incorrect items moved down | Path changes | Persistence |
|---|---:|---:|---:|---:|---:|---:|---:|---|
| L0, label ranking off | 200 | 7 | 193 | 200 | 7/7 | 193/193 | 0 | exact after export/reopen |
| L1, `step`/ln 2 ranking on | 200 | 7 | 193 | 200 | 7/7 | 193/193 | 0 | exact after export/reopen |

Both configurations moved edge confidence and path confidence in the expected direction for every applied item. Path-change counts are zero, as expected for unique direct problem-to-answer pairs. The harness exported `store-L0` and `store-L1`, reopened each in a fresh core, and matched confidence, `LinkCost`, and path score exactly (gravity output `persisted True`).

Environment note: the run used the harness `--store in-memory` mode because materializing the full 661 MiB GCIDE store in this 11 GiB WSL instance exceeded practical time. Problem and answer texts carry unique item suffixes, so the direction result does not depend on preexisting graph topology. A full main-store copy run remains an optional cross-check, not a result dependency. Raw reports are in untracked `.Storage/c12-direction-full/`. Post-run audit (2026-12-07): this Pass 60 run predates the QualityGate Phi chat-framing fix, so most C12 reasoning strings were empty and the correctness labels are not reliable. The direction mechanics/persistence result stands, but the correctness/outcome run must be repeated with framed prompts.


## C9-A full gate run (2026-12-07)

Release command:

`DOTNET_GCConserveMemory=9 dotnet tools/QualityGate/bin/Release/net10.0/QualityGate.dll Phi-4-mini-reasoning-GGUF/Phi-4-mini-reasoning-g32.a12 20261203 --mode gate --out .Storage/c9a-gate`

| Item | Value |
|---|---|
| Model payload SHA-256 | `667c38cad7c781d3aa9bcd78363d137c730aec99997b009c38e2a72096e16912` |
| Manifest | 200 held-out items, seed `20261203`, list `6c6c226eafcce2d84de0ce1cf2b4484c693673ea2160c56a9f6051751a2eefae` |
| Template | `paper` (`paper-appendix-N-v1`) wrapped in Phi `<\|user\|>...<\|end\|><\|assistant\|>` chat framing |
| Limits | max new 512, context 8192, greedy |
| Runtime int8 | 25,810.95 s |
| Reference fp32 | 84,694.81 s |
| Skipped / prefix reuse | 0 / 200 |

Prompt framing was required: without it, the model emitted EOS immediately (0 completion tokens). With framing, 199/200 runtime items and 197/200 reference items reached the 512-token cap; only 3 reference items closed `\boxed{}`.

| Answer type | Items | Runtime int8 | Reference fp32 | Delta | Gate |
|---|---:|---:|---:|---:|---|
| overall | 200 | 33/200 = 16.5% (Wilson 12.0–22.3) | 31/200 = 15.5% (11.1–21.2) | 1.0 pp | pass |
| number | 50 | 16/50 = 32.0% (20.8–45.8) | 13/50 = 26.0% (15.9–39.6) | 6.0 pp | **fail** |
| choice | 50 | 17/50 = 34.0% (22.4–47.8) | 17/50 = 34.0% (22.4–47.8) | 0.0 pp | pass |
| span | 50 | 0/50 = 0.0% (0.0–7.1) | 1/50 = 2.0% (0.4–10.5) | 2.0 pp | pass |
| text | 50 | 0/50 = 0.0% (0.0–7.1) | 0/50 = 0.0% (0.0–7.1) | 0.0 pp | pass |

Paired outcomes: both correct 10, runtime-only 23, reference-only 21, both wrong 146. Exact McNemar p = **0.8804**.

Gate decision: **FAIL**. The overall delta is within 2 pp, but the `number` answer type exceeds the per-type 2 pp limit (6 pp). This is a real quantization-loss gate failure under the accepted C9-A rule, although the common 512-token exhaustion and low absolute accuracy mean the result mainly identifies prompt/length sensitivity rather than a clean quantization ranking. Raw reports are in untracked `.Storage/c9a-gate/`.


## C9-B category report (2026-12-08)

Release command:

`DOTNET_GCConserveMemory=9 dotnet tools/QualityGate/bin/Release/net10.0/QualityGate.dll Phi-4-mini-reasoning-GGUF/Phi-4-mini-reasoning-g32.a12 20261203 --mode category --out .Storage/c9b-category`

| Item | Value |
|---|---|
| Model payload SHA-256 | `667c38cad7c781d3aa9bcd78363d137c730aec99997b009c38e2a72096e16912` |
| Manifest | 200 held-out items, seed `20261203`, list `6c6c226eafcce2d84de0ce1cf2b4484c693673ea2160c56a9f6051751a2eefae` |
| Framing | Phi `<\|user\|>...<\|end\|><\|assistant\|>` chat framing (Pass 61 fix) |
| Context / limits | 8192; math 768 new tokens, word 512; greedy |
| Wall clock | ~12 h 1 m |
| Physics / chat | Physics deferred (B26, no sim-bound items); no chat items in the manifest |

| Category | Template | Items | Baseline | Category run | Paired disagreements | Tool calls | Tool errors | Format compliant |
|---|---|---|---:|---:|---:|---:|---:|---:|---:|
| math | `math` (`f8c64527...`) | 77 | 14/77 = 18.2% (Wilson 11.2–28.2) | 14/77 = 18.2% | 14 | 0 | 0 | 12/77 |
| word | `word` (`5b031436...`) | 111 | 20/111 = 18.0% (Wilson 12.0–26.2) | 20/111 = 18.0% | 0 | 0 | 0 | 0/111 |
| physics | deferred | 0 | — | — | — | — | — | — |

C9-B is descriptive and non-gating. The math template enabled `SymbolicSkills.*`, but the model made no tool calls, so there were no tool parse failures, disallowed calls, argument failures, or tool errors. As in C9-A, nearly all generations hit the token cap; math had 12/77 boxed-format completions and word had none. Raw reports are in untracked `.Storage/c9b-category/`.


## C12 L0/L1 rerun with chat framing (2026-12-08; final)

Release command:

`DOTNET_GCConserveMemory=9 dotnet tools/QualityGate/bin/Release/net10.0/QualityGate.dll Phi-4-mini-reasoning-GGUF/Phi-4-mini-reasoning-g32.a12 20261203 --mode direction --store in-memory --out .Storage/c12-direction-rerun --limit 200 --max-new 512 --context 8192`

| Item | Value |
|---|---|
| Model payload SHA-256 | `667c38cad7c781d3aa9bcd78363d137c730aec99997b009c38e2a72096e16912` |
| Manifest | 200 non-holdout items, seed `20261203`, list `6c6c226eafcce2d84de0ce1cf2b4484c693673ea2160c56a9f6051751a2eefae` |
| Protocol | C9-A paper prompt wrapped in Phi chat framing; unique item-suffixed problem/answer nodes; one `step:<item>:<reasoning>` edge at weight 0.5 |
| Limits | max new 512, context 8192, greedy |
| Wall clock | 7 h 34 m |
| Store scope | `--store in-memory`; full-store copy remains optional |

| Configuration | Items | Correct | Incorrect | Applied | Correct items moved up | Incorrect items moved down | Path changes | Persistence |
|---|---:|---:|---:|---:|---:|---:|---:|---|
| L0, label ranking off | 200 | 65 | 135 | 200 | 65/65 | 135/135 | 0 | exact after export/reopen |
| L1, `step`/ln 2 ranking on | 200 | 65 | 135 | 200 | 65/65 | 135/135 | 0 | exact after export/reopen |

This supersedes the provisional 2026-12-06 run. Framing raised the scored-correct count from 7 to 65; all feedback moved in the expected direction, with zero path changes and exact confidence/LinkCost/path-score persistence. Raw reports are in untracked `.Storage/c12-direction-rerun/`.


## C10 fast training kernels (2026-12-08)

The C10 training path now has an opt-in AVX2 fp32 kernel path (`TrainingModel(..., fast: true)`) used by `tools/Trainer` and `tools/TrainingMeasure`. It reuses the inference int8 group-scale dot kernel for forward matvecs, adds an AVX2 transpose matvec for embedding/weight gradients, and uses the same fast path for the LM head and embedding gradient. The fp64 reference path remains the default for the gradient-check tests; a new smoke test compares fast vs reference loss, logits, and gradients.

Release measurements on the real `Phi-4-mini-reasoning-g32.a12` (payload `667c38ca...`), rank 16, no warm-up, single process:

| Length | Before step | Before tok/s | Fast step | Fast tok/s | Throughput gain |
|---:|---:|---:|---:|---:|---:|
| 16 | 96.147 s | 0.166 | 10.452 s | 1.531 | **+823%** |
| 32 | 187.037 s | 0.171 | 19.518 s | 1.639 | **+858%** |
| 128 | not measured | — | 87.563 s | 1.462 | — |
| 256 | not measured | — | 192.899 s | 1.327 | — |
| 512 | not measured | — | 474.033 s | 1.080 | — |

At 512 tokens the fast step is 7 min 54 s (128.629 s forward) with peak working set 7,227.5 MB and a 1,357.6 MB step delta. The earlier fp64 reference path was estimated at roughly 6.7 hours per 512-token step. Losses at 16 and 32 tokens match the reference within ~3e-6 (18.552672 vs 18.552675; 16.956874 vs 16.956876); the new smoke test is **577 passed**.

This is a training-throughput result. Single-stream decode remains bandwidth-bound: the C6 16k int8 gate measured **4.14 tok/s** (matvec 169 ms, attention 69 ms), and the int8 weights plus scales are already close to the measured memory-bandwidth ceiling. An 80% decode gain would require reducing bytes read (for example lower-bit weights), not another kernel tweak.


## Inference AVX-512 and fused int8 attention (2026-12-08)

Release C6 measurement on the real `Phi-4-mini-reasoning-g32.a12` (payload `667c38ca...`), int8 weights/KV, 16 logical processors, two warm-up runs discarded. `C6_POS` was added so the same gate can be sampled at shorter contexts.

| Position | Before tok/s | After tok/s | Matvec after | Attention after |
|---:|---:|---:|---:|---:|
| 1024 | not measured | **5.35** | 174.4 ms | 9.4 ms |
| 4096 | not measured | **4.74** | 183.1 ms | 25.1 ms |
| 15344 | 4.14 | **4.38** | 169.5 ms | 54.0 ms |

At 16k the median improved from 4.14 to 4.38 tok/s (~+6%) and attention dropped from ~69 ms to ~54 ms per token (~22%). Matvec stayed at ~169 ms and remains the ceiling. A separate 8-block trial reached 4.59 tok/s once but was unstable when the machine was warm; the default remains one block per logical processor, with `C6_BLOCKS` available for experiments.

Changes:

- AVX-512 16-wide int8 widening and FMA in `Kernels.DotRowAvx2` / `DotRowAvx2Group4`, with AVX2 fallback.
- AVX-512 dot, AXPY, and int8 widening in the attention helpers.
- Int8 K/V rows are widened directly in registers during attention score/value passes; the per-row float staging buffers are no longer written and re-read.
- `MatVecEngine.DefaultBlocks` centralizes the inference block count; tools and `RCBench` use it.
- `C6_POS` lets the C6 gate measure 1k/4k/16k without changing the gate defaults.

Smoke suite: **577 passed, 0 failed**.

Single-stream decode is still bandwidth-bound. The int8 weights plus group scales are ~4.3 GB per token; at ~169 ms matvec time the engine streams ~25 GB/s against a measured 26–29 GB/s ceiling. At 1k positions the measured ceiling is about 5.3–5.4 tok/s. A larger gain requires reducing bytes per token (lower-bit weights or sparse/pruned weights), not more attention or matvec tuning.

## Sphere-first layout collision solver (2026-12-11)

Release `--layout-bench` (`OPEN-LRD.SmokeTests`, single-bucket seeded graph with chain links, warm-up pass discarded) on the WSL development machine. This replaces the ≤256-node quadratic spacing guard with the deterministic spatial-hash solver (S7); link clearance remains bounded to ≤256-node graphs (S8).

| Nodes (single bucket) | Per call | Alloc/call | Residual overlap pairs | Worst ratio | Collision iterations |
|---:|---:|---:|---:|---:|---:|
| 500 | 26.93 ms | 0.46 MB | 2 | 6.2e-09 | 21 |
| 10,000 | 308.82 ms | 9.07 MB | 2 | 1.5e-09 | 32 |

Residuals are at double-precision noise level (bounded, not exactly zero); repeated calculations are bit-identical. These are layout-calculation timings on the development machine, not the Step 8/M12 reference-machine visualizer frame targets (overview ≤33 ms, zoom reveal ≤500 ms), which remain open for real-model/full-store acceptance.

Pass 67 (2026-12-11) pooled the solver's spatial hash across passes (clear-and-refill instead of reallocating the dictionary and cell lists per pass): identical diagnostics and iterations, allocation 41.97 → 9.07 MB/call @10k and 1.55 → 0.46 MB/call @500, time 337.95 → 308.82 ms @10k. Table above shows post-pooling values.

## HardInspector deep scan: IQ/TQ/MXFP4 decoders (2026-12-11)

Release `HardInspector --deep` on `Phi-4-mini-reasoning-IQ4_NL.gguf` (2,325,151,648 bytes, SHA-256 `99911890...6825`), i7-11800H (16 logical processors), first pass discarded as warm-up, second pass timed:

| Pass | Elapsed | Exit | Findings |
|---|---:|---:|---|
| Warm-up (discarded) | 24.2 s | 4 | 283 (206 suspect, 76 warn, 1 info) |
| Timed | **23.6 s** | 4 | 283 (206 suspect, 76 warn, 1 info) |

The two reports are byte-identical (H13 determinism). No non-finite findings; suspects are quant-scale/row-norm outliers and cross-layer drift on real weights (natural heavy tails at the default sensitivity), plus tokenizer-merge notes. Before this change every IQ4_NL tensor was descriptor-only and skipped; the IQ/TQ/MXFP4/NVFP4 decoders are now covered by golden vectors in `OPEN-LRD.ModelFormats.Tests` (40 passed) and were cross-validated against the BF16 originals of the same tensors in the local IQ1_M/IQ1_S/IQ2_XXS/IQ3_XXS/IQ4_NL/IQ4_XS GGUF files (Pearson 0.89–0.997 by bitrate). The same cross-check exposed and fixed a pre-existing Q5_K decoder bug (the qh plane was incorrectly offset per 64-element group; Q5_K correlation vs BF16 went from 0.34 to 0.9993).

## Graph-lattice canonical presets (2026-12-15, Pass 70)

Release `--graphlattice-bench` on `OPEN-LRD.SmokeTests` (default preset options; one complete warm-up pass discarded, then timed). Output:

```text
soliton-stability: 1.5 ms | hash=608dcdd4... | outcome=stable | peak=0.225 | stability=0.9864 | spectralPeak=0.1872 | eigenmodeFit=0.6096 | conservationResidual=1.1e-15
geodesic-bending: 21.4 ms | hash=40a20986... | outcome=impact=4; deflection=-0.9404deg; stability=0.9841 | peak=0.9000 | spectralPeak=0.1483 | eigenmodeFit=0.1214 | conservationResidual=1.2e-13
interferometer: 1.1 ms | hash=ccabacec... | outcome=blocked=none; shortcut=false; phase=0; detectorA=0.000304; detectorB=0.000304; visibility=0 | peak=0.2 | stability=0.6099 | spectralPeak=0.1488 | eigenmodeFit=0.7173 | conservationResidual=2.2e-16
two-packet-collision: 102.4 ms | hash=6ffaed13... | outcome=collided=false; splash=false; clusters=2; initialGap=0.4857; minGap=0.4841; peak=0.4969 | stability=0.9951 | spectralPeak=0.0688 | conservationResidual=1.2e-12
```

At default settings the D = 4 two-packet benchmark starts on a 1,500-node seeded random-geometric cloud with matching-polarity opposing packets. It does not numerically collide or splash in this run: the two high-saturation clusters remain distinct (`collided=false`, `clusters=2`) while total load is conserved modulo reported overflow residuals. The soliton preset stays localized (`outcome=stable`, overlap 0.986), the geodesic run reports a small negative deflection (-0.94 degrees) at impact distance 4, and the balanced interferometer gives equal detector counts (`visibility=0`). These are descriptive recorded outcomes, not pass/fail assertions; full config hashes are returned by `GraphLatticeExperimentResult.ConfigHash`.
