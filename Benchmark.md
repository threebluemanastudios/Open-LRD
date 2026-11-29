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
| Weights | int8, per-row float32 scale. 2.011 GB |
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
