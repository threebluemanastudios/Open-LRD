# OPEN-LRD: Current Plan

Scope of this pass: ReasoningLayer2 (Tracks A and B, excluding Phase 6), PhysicsSim (Phases 0 to 2 and PS-1), and the output gate. Detailed references:

- `.plans/ReasoningLayer2.md`: full RC and BP design, decisions D1 to D19
- `.plans/PhysicsSim.md`: physics engine design
- `.plans/Benchmark.md`: measurements and corrections

## Status key

- **[Done]**: implemented and tested
- **[Partial]**: part done; remainder listed
- **[In progress]**: active work
- **[Not started]**: planned, no code
- **[Blocked]**: waiting on a named dependency
- **[Deferred]**: out of scope for this pass

## Verification

```
dotnet run --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj
```

- Default run: **380 passed, 0 failed** (verified on the current tree).
- `--scale-gate` adds two tests: the 10k/100k calibration and the worst-case search benchmark.
- `OPEN-LRD.csproj` builds with `-p:EnableWindowsTargeting=true` on WSL.

## Summary

| Area | Status | Remaining |
|---|---|---|
| Stream 1: LRD_Core (BP-1, BP-2, Phase 3, Phase 4, BP-4 to BP-6, gaps 1-6) | [Done] | None |
| Stream 2: BP-3 pure math | [Done] | None |
| Stream 2: Attention kernel (A1.6 to A1.11) | [Done] with one gate miss (see below) | Fp32 16k gap accepted; post-port optimizations not started |
| Stream 2: Inference port and paged KV | [Done] | Paged attention tuning; `BatchDecoder` disk tier; disk compression |
| Stream 2: Phase 1 A1.1 BPE | [Partial] | Phi-4-mini vocabulary (C4) |
| Stream 2: Phase 1 A1.2 weight format | [Not started] | Track C, C3 |
| Stream 2: Phase 1 A1.3 to A1.5 (forward pass, sampler, `ILocalModel`) | [Done] | None |
| Stream 2: Phase 2 RC decoder (A2.1 to A2.3) | [Done] | Prompts I_R and I_S not yet constants (C7 follow-up) |
| Output gate (steps 1 to 6) | [Done] | None |
| Stream 3: PS-0 foundation | [Done] | None |
| Stream 3: PS-2 N-body | [Done] | None |
| Stream 3: PS-1 headless, graph bridge | [Done] | Limits listed under PS-1 |
| Track C: model conversion, LoRA, growth (C1 to C12) | [Not started] | All |
| Phase 5: tests | [Partial] | Real-model RC test (needs C3 and converted model) |
| Phase 6: answer promotion | [Deferred] | Design not settled |

## Stream 1: LRD_Core [Done]

Merged to main. The working tree has uncommitted changes; see Open items.

| Item | Status | Where |
|---|---|---|
| BP-1: `LinkLogits` and `LinkCosts` maps, cleanup on removal and `ResetCore()` | [Done] | `LRD_Core.cs`, `Reasoning/LinkLearning.cs` |
| BP-2: `StageLinkWeightUpdate` on transaction and batch, commit-time validation, rollback | [Done] | `LRD_Core.cs`, `CoreNodeGraphTests.cs` |
| Phase 3: partitions 13 to 16, `RcSession`, `RcTurn`, `RcStore`, persistence, merge | [Done] | `Reasoning/RcStore.cs`, `Persistence/FoundationBinarySerializer.cs` |
| Phase 3: format v4 (sorted index) | [Done] | `Persistence/PartitionedBinaryStore.cs` |
| Phase 4: `StageRcAnswer(sessionId, boxedContent)` | [Done] | `LRD_Core.cs`, `Foundations/ConversationCodec.cs` |
| BP-4 to BP-6: path search, penalties, `ApplyOutcomeFeedback` | [Done] | `LRD_Core.cs`, `Reasoning/LinkLearning.cs` |
| Gaps 1 to 6 (feedback atomicity, penalty cap, undecided semantics, dangling costs, feedback scope, worst-case search) | [Done] | See gaps list below |

Details:

- **Phase 3 format.** `CurrentFormatVersion` is 4. Readers accept v1 to v3. Partitions 13 to 16 are optional only below format 4, so v1 to v3 files load with those partitions empty, which resets penalties once. The v3 to v4 release note is deferred until the first release. Format 4 is strict.
- **Phase 4 deviation.** `StageRcAnswer` calls the `SetUntrusted*` methods directly, not `ReasoningWriteBatch`, because batch staging promotes to trusted. It undoes its own additions on failure. Reasoning and summary turns are not staged.
- **Search.** Hop-bounded Dijkstra over `(node, hops)` states, with Yen's algorithm for up to 17 loopless paths. Ties within 1e-9, capped at 16 with a `Truncated` flag. Assertion-once is enforced by loopless paths. Validated against exhaustive enumeration (40 random graphs). 10k nodes and 100k links: 61.6 ms average per search. Worst-case tie-heavy graphs: about 30 to 33 ms.
- **Penalties.** Option A: if `y < threshold`, add `penaltyStep`; otherwise multiply by `decay`. Capped at `MaxCost`.
- **Feedback.** `LinkFeedbackResult ApplyOutcomeFeedback(sourceId, targetId, observedOutcome, learningRate, LinkLearningOptions)`. One batch, one penalty step per assertion.
- **Store performance** (`.plans/Benchmark.md`): open 3.5 s to 2.8 s at 1M senses; materialize 31.0 s to 19.3 s; merge 500k+500k 99.4 s to 35.7 s. Remaining cost is one recalculation on open and GC pauses from the large graph.

### Stream 1 gaps (all done)

1. Feedback atomicity: all values computed before any write; `LinkLogits` written after commit. Tested with `FeedbackBeforeCommitHook`.
2. Penalty overflow: saturates at `MaxCost`.
3. Undecided semantics: `learningRate == 0` leaves weights unchanged and still applies penalties. `source == target` returns an empty result.
4. Dangling `LinkCosts` on load and merge: skipped with a warning. Merge preference `LinkCostMergePreference` implemented.
5. Feedback scope: every tie is updated once per assertion. `StageRcAnswer` failure seam tested at each stage.
6. Worst-case coverage: `RunWorstCaseSearchBenchmark` under `--scale-gate`. `MaxHops` clamped to N - 1.

## Stream 2: Reasoning Cache inference

### BP-3 pure math [Done]

Path confidence, loss, and logit gradients via prefix and suffix products. Finite-difference tests (T5.6) pass for lengths 1 to 3, near 0 and 1, and zero weights. `OPEN-LRD/Reasoning/LinkLearning.cs`, `LinkLearningTests.cs`.

### Attention kernel, A1.6 to A1.11

| Item | Status | Result |
|---|---|---|
| A1.6: head-major KV cache, fused GQA kernel, chunked parallel attention with ordered merge | [Done] | `RCBench/Attention.cs` |
| A1.7: parallel attention across heads, fixed reduction order | [Done] | Chunks of 1024 positions |
| A1.8: int8 KV quality | [Done] | 0.6% relative RMS vs fp32 on random data. Quality on real model not measured |
| A1.9: numerical checks against scalar reference | [Done] | Tolerance 1e-5; max error 1.9e-7. Runs at every benchmark start |
| A1.10: allocation-free parallel matvec | [Done] | |
| A1.11: 16k gate, 5 tok/s on benchmark shape | [Done] | Primed KV: scratch fp32 about 6.8 tok/s, production int8 about 7.7, production fp32 about 5.3 |

Gate on real shape (C6): **[Not started]**. Must be re-measured at 3.5 tok/s on hidden 3072, 32 layers, 24/8 heads, FFN 8192, context 16384.

Known gap, accepted: fp32 decode at 16k is 22% below scratch (5.3 vs 6.8). Both phases are DRAM-bandwidth bound; fp32 reads about 3.9 GB per token vs 2.5 GB for int8. Accepted because int8 is the long-context default.

### Inference port (`OPEN-LRD/Reasoning/Inference/`) [Done]

Namespace `OPEN_LRD.Reasoning.Inference`. 34 tests in `ReasoningInferenceTests.cs`. No `unsafe` code; no `AllowUnsafeBlocks`.

| Item | Status |
|---|---|
| `ModelConfig`, `QMat`, `Kernels` (scalar, AVX2, parallel matvec, `MatMat`), `KvCache`, `Attention`, `Decoder`, `Sampler`, `ILocalModel` | [Done] |
| KV precision default: int8 when `MaxSeq >= 4096` (`KvPolicy`) | [Done] |
| Automatic prefix caching (`PrefixCache`, RAM LRU and disk tiers), hits bit-identical to cold prefill | [Done] |
| Prefix benchmark: 1024-token prompt, warm 0.01 s vs cold 112 s | [Done] |
| Paged KV: `KvBlockPool`, `PagedKvSequence`, copy-on-write, `Attention.RunPaged` | [Done] |
| `PagedPrefixIndex`: shared prefix blocks by reference, LRU eviction, disk spill tier | [Done] |
| `BatchDecoder`: B paged sequences per step; each weight read once per step | [Done] |
| Batched prefill (`PrefillBatched`, chunk 64): 512 tokens 55 s sequential vs 18 s | [Done] |
| Batched attention across tokens (`RunPagedChunk`) | [Done] |
| Disk tier for paged prefix blocks (`CaptureBlock`, `RestoreBlock`); warm 512-token prefill 0.04 s | [Done] |
| Bug fix: completed blocks indexed with `Table[p / BlockSize]` | [Done] |
| Batch decode throughput (512-position, int8): single 9.5 tok/s, batch 4 about 30, batch 8 about 35 | [Done] |
| RCBench compiles production sources | [Done] |
| Matvec parity with scratch kernels | [Done] (after `AggressiveOptimization`) |
| Post-port optimizations: shared-input fusion (Wq/Wk/Wv, W1/W3), multiple accumulators, balanced row blocks, persistent worker pool | [Not started] |
| Paged attention table-lookup tuning | [Not started] |
| Batching attention across layers or sequences | [Not started] |
| Disk tier for `BatchDecoder` | [Not started] |
| Compression of disk blocks | [Not started] |

Constraints from this area:
- Kernel reduction order is fixed per output element, so output is identical for any batch size.
- Sequences in a batch must share one pool. Pool exhaustion mid-step throws; the caller clears affected sequences.
- Int8 weights are kept (D1).

### Phase 1 A1.1 to A1.5

| Item | Status |
|---|---|
| A1.1 byte-level BPE tokenizer (caller-supplied merge table) | [Partial]: algorithm done; Phi-4-mini 200k vocabulary not loaded (C4) |
| A1.2 versioned weight format | [Not started] (C3) |
| A1.3 forward pass (RMSNorm, RoPE, GQA, SwiGLU, KV cache) | [Done] |
| A1.4 sampler (xoshiro256**, temperature 0.7, top-p 0.8) | [Done] |
| A1.5 `ILocalModel` interface | [Done] |

### Phase 2: RC decoder (`Reasoning/RcDecoder.cs`) [Done]

- A2.1 loop per paper Eqs. 5.1 to 5.2: reasoning turn, then summary turn.
- A2.2 config: T = 12, H_S = 2048, H_R = 16384. Stop on `\boxed{}`. Context budget checked; default fits 16384.
- A2.3 answer extraction: last complete `\boxed{}` in the final reasoning turn.
- Prompts I_R and I_S are supplied through the `RcPrompts` constructor (versioned). Text came from paper Appendix N (Figs. 17 and 18). **Follow-up:** move them into versioned constants and test placeholder substitution (C7).
- The decoder does not stage or store the session; callers use `AddRcSession` and `StageRcAnswer`.

### Output gate (model output safety) [Done]

Steps 1 to 6 done. Decisions: gate RC turns, `StageRcAnswer`, and any future tool or expression path. A blocked turn ends the run. Rules live in `OPEN-LRD/Config/output-gate.json`, read once at `InitializeCore`, with no reload. Init requires the caller's SHA-256 of the file; fail-closed. `ResetCore()` clears the gate. Pattern rules are defense in depth, not a security boundary. Never execute model output without a parser and an allowlist.

- `OutputGate.cs`: strict JSON, unknown fields rejected, unbounded quantifiers rejected, regex timeout is an error, rules whose match bound exceeds the 256-token window are rejected at load.
- `InitializeCore(string expectedOutputGateSha256)`. The parameterless overload is kept for tests; RC refuses to run without a gate.
- Tests in `OutputGateTests.cs` and `RcDecoderTests.cs`, including per-rule positive and negative cases and a split-token match.

## Track C: Model conversion, LoRA, growth [Not started]

Full detail in `.plans/ReasoningLayer2.md`. Nothing implemented.

- **Model (D1):** Phi-4-mini-reasoning, `Phi3ForCausalLM`, about 3.8B, MIT. Source `Phi-4-mini-reasoning-BF16.gguf`. Int8 group-wise, group 64. Tied embeddings.
- **Shape:** hidden 3072, 32 layers, 24 query and 8 KV heads, head dim 128, FFN 8192, vocab 200064, context 16384.
- **Gate (D14):** 16k decode at 3.5 tok/s with int8 KV.
- **Growth (D15):** fp32 LoRA rank 16 on Q, V, O, MLP down (frozen int8 base), plus learned links, weights, and penalties. Fallback (D19): test ranks 32 and 8 if rank 16 is poor.
- **Training (D16):** manually triggered, in this repo.
- **Conversion (D17):** separate project outside this repo.
- **Corpus (D18):** fixed RC corpus from the separate project.

| Step | Status | Notes |
|---|---|---|
| C1 engine shape support (partial RoPE 0.75, LongRoPE, tied head, validation) | [Not started] | |
| C2 converter (BF16 GGUF to group-64 int8, MIT notice, source hash) | [Not started] | Separate project |
| C3 format A1.2 reader and writer, corrupt-file tests | [Not started] | Blocks C5, C11, real-model test |
| C4 tokenizer: 200k vocab, merges, pre-tokenizer, specials, golden tests | [Not started] | |
| C5 logit check vs BF16 reference | [Blocked] | C1 to C3 |
| C6 speed gate at 16k, 3.5 tok/s | [Not started] | Gates C10 |
| C7 RC prompts I_R and I_S | [Partial] | Text obtained; constants and substitution test not done |
| C8 fixed RC corpus | [Not started] | Separate project |
| C9 quality gate: math set, int8 vs BF16 | [Not started] | |
| C10 LoRA training with gradient check | [Blocked] | C6 |
| C11 adapter save and load, bound to base checksum | [Not started] | |
| C12 growth test on real model | [Blocked] | C10, C11 |

Order: C1 to C4 in parallel (C2 outside repo). C5 after C1 to C3. C6 gates C10.

## Stream 3: PhysicsSim

Code in `OPEN-LRD/PhysicsSim/`, namespace `OPEN_LRD.PhysicsSim`.

### PS-0 foundation [Done]

`VecN` with 3D fast path; velocity Verlet, RK4, fixed-step loop; CG solver; FFT (radix-2 and Bluestein). Tests: integrator order, oscillator energy, CG, FFT vs naive DFT, round-trip. Fixed-step loop takes no seed; determinism comes from the caller.

### PS-2 N-body [Done]

Pair laws (gravity, Coulomb), softening, optional cutoff, energy and momentum diagnostics. Tests: two-body period, energy drift, momentum conservation, 2D and 3D agreement, Coulomb sign, softening, validation.

Notes:
- N-body uses a system-level velocity-Verlet loop, not `Integrators.VelocityVerletStep`, because forces couple all particles.
- With a cutoff, energy is not exactly conserved. No test checks this.

### PS-1 headless and graph bridge [Done]

| Item | Status | Where |
|---|---|---|
| 7. Law nodes: `Function` nodes, label `law|name|force|potential`, loaded by label | [Done] | `Bridge/SimGraphBridge.cs` |
| 8. Run registration: `Source` node per run, parameters as `Custom` links, weights in [0,1] | [Done] | `Bridge/SimGraphBridge.cs` |
| 9. Result files (CSV or binary) with atomic write and read-back; only paths in the graph | [Done] | `Output/` |
| 10. Writes batched through `BeginReasoningWriteBatch` | [Done] | |
| 11. JSON run config with validation and limits, laws referenced by label only | [Done] | `Headless/SimConfig.cs` |
| 12. `--sim <run.json>` mode; no window, no display needed | [Done] | `SimEntry.cs`, `App.xaml`, `App.xaml.cs` |

Decisions:
- **Law storage (Option A):** law text lives in a labeled graph node's label. Long labels verified (200,000 characters, multi-byte, surrogate pairs). A label over 1 MiB fails on save, and a failed save leaves the previous store intact.
- **Law text format:** two lines, force then potential, variables `r`, `m1`, `m2`. Negative force means attractive.
- **`--sim` startup:** `App.xaml` has no `StartupUri` and build action `Page`; `App.xaml.cs` supplies `Main`.

Limits:
- No command to register laws. `RegisterLaw` is internal and used by tests. Expression laws reach a run only through a store that already contains them.
- Each graph run rewrites the whole store and materializes it first. Cost grows with store size; not measured.
- The `--sim` path is tested in-process, not as an executable. A WinExe build writes to the console only if one is attached.
- Law text is parsed with `ExpressionPairLaw.Parse` at registration (`SimGraphBridge`) and at run time (`SimRunner`). It does not call `Foundations/ExpressionParser` directly.

## Phase 5: Tests [Partial]

- [Done] RC decoder, BPE, BP-3 math, Stream 1 suites (`CoreNodeGraphTests`, `CoreDiskStreamingTests`), inference suite, output gate, PS-0, PS-1, PS-2.
- [Not started] Real-model RC test. Needs C3 and the converted model.
- [Not started] Prompt placeholder substitution test. Part of C7.

## Constraints (shared)

- Pure C#, no external NuGet packages. `System.Runtime.Intrinsics` and `System.Text.Json` allowed.
- Hardware: i7-11800H (8C/16T, AVX2), 16 GB RAM, WSL2 for benchmarks.
- Reproducibility: bit-identical output on the same machine.
- Single write path to `LRD_Core`: multi-object writes go through `ReasoningWriteBatch` or `ReasoningTransaction`.
- New code goes into new folders where possible.

Shared-file hotspots (edits serialized): `LRD_Core.cs`, `Persistence/PartitionedBinaryStore.cs`, `OPEN-LRD.SmokeTests.csproj`, `OPEN-LRD.SmokeTests/Program.cs`, `App.xaml`, `App.xaml.cs`.

## Milestones

| # | Milestone | Status |
|---|---|---|
| 1 | BP-3 math tests pass | [Done] |
| 2 | A1.6 to A1.9 kernel and numerical checks pass | [Done] |
| 3 | PS-0 and PS-2 tests pass | [Done] |
| 4 | BP-1 and BP-2 merged | [Done] |
| 5 | Phase 3 format v4 with v3 to v4 round-trip | [Done] |
| 6 | Phase 4 hook, BP-4 to BP-6, feedback tests | [Done] |
| 7 | PS-1 headless and graph bridge | [Done] |
| 8 | A1.11 gate on benchmark shape (5 tok/s) | [Done] |
| 9 | A1.11 gate on real shape (3.5 tok/s, C6) | [Not started] |
| 10 | Track C: A1.2 format, tokenizer vocabulary, LoRA training, growth test | [Not started] |
| 11 | RC prompt constants (C7 follow-up) | [Partial] |
| 12 | Real-model RC test | [Blocked] on milestone 10 |

## Open items

1. **Uncommitted work.** About 20 modified and about 10 untracked paths (including `OPEN-LRD/Config/`, `Reasoning/Safety/`, `PhysicsSim/Headless/`, `PhysicsSim/Bridge/`) are not committed, although the status above marks them done. Commit or stash before relying on this status.
2. **Real-shape gate.** Milestone 9 is the next measurable target. Requires C3 (weight format) and C1 (shape support).
3. **RC corpus** size, source, and whether it includes reference answers (D18, separate project).
4. **Phase 6** (answer promotion): design not settled. Out of scope.
5. **Release note** for the v3 to v4 penalty reset, due at first release.
