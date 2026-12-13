# OPEN-LRD: Current Plan 2

This file records **future work only**. Completed work, including the accepted decision checklist and the Step 9 trust path, is in `CurrentPlan.md`.

The implementation and short-running automated verification are complete through Pass 67. What remains is long-running real-model execution, full-scale Visualizer work, one import cleanup, manual UI/transport verification, and an optional fenced-code formatting follow-up. (The HardInspector IQ/TQ/MXFP4 decoders, lookup tables, golden fixtures, and deep-scan benchmark were completed 2026-12-11.) No active item is blocked by an unresolved design decision; the planned and proposed tracks have accepted designs.

## Current verification baseline

- Default smoke suite: **579 passed, 0 failed**.
- `--scale-gate`: **581 passed, 0 failed** (re-run in Pass 66).
- Standalone runners: `OPEN-LRD.ModelFormats.Tests` **26 passed**, `tools/ModelInspector.Tests` **25 passed**, `tools/HardInspector.Tests` **15 passed**.
- Desktop.Tests: **91 passed, 0 failed** via the Windows `dotnet.exe` runner (Pass 66); Desktop/Desktop.Tests also compile on WSL.
- Re-measure and use the printed count. Do not hard-code an older suite count.

## Remaining work

| Area | Status | Remaining |
|---|---|---|
| Step 2 / C9-A gate | Complete; gate FAIL (Pass 61) | 200-item run: overall delta 1.0 pp, but `number` delta 6.0 pp exceeds the 2 pp per-type limit. Recorded in `Benchmark.md`. |
| Step 2 / C9-B category report | Complete (Pass 62); physics items built, run pending | 200-item run: math 14/77 baseline and template, word 20/111, 0 tool calls/errors; physics was deferred in Pass 62, then 40 sim-authored items (B26) were built (`Generator sim`, tracked in `tools/QualityGate/sim-items-seed20261203.jsonl` + `sim-configs/`, smoke-verified 580 passed). The C9-B physics category run itself has not been executed yet. Recorded in `Benchmark.md`. |
| Step 3 / C12 | Complete (Pass 63) | Framed 200-item rerun: 65 correct / 135 incorrect; all moved in the expected direction; 0 path changes; exact persistence. Full main-store copy remains optional. |
| Step 4 / C10 | Fast training path done (Pass 64); executions pending | 512-token step measured (474 s, Pass 64); run the 500-item sampling pilot, LR sweep, 2048-token measurement, full training, and evaluation. |
| Step 6 / GCIDE residual | Import and verification done | Clean up or explicitly accept the 8,058 recorded legacy webfont entity fallbacks. |
| Step 8 / Visualizer scale | Four modes done; scale work open | Full-token layer attribution beyond 64 seeds, live similarity beyond eight seeds, broader tensor-to-cluster attribution, landmarks outside the loaded snapshot, and real-model/full-store performance. |
| Step 9 / trust path | Code and automated tests done | Manual live OpenCode gateway + Windows UI run: read/stage/edit/trust, operator fallback, audit file, and fail-closed behavior when the gateway is unavailable. |
| HardInspector + shared formats | Shared library, reader migration, initial deep scan (Pass 52), safetensors deep stats (Pass 54), IQ/TQ/MXFP4/NVFP4 decoders + golden fixtures (2026-12-11) | Deep-scan benchmark recorded in `Benchmark.md` (IQ4_NL GGUF, 23.6 s warm-up-discarded). Remaining HardInspector follow-ups are the audit-deferred fused-streaming optimization and any future types; see `HardInspector.md` H1-H18. |
| Sphere-first Visualizer + collision layout | Complete (Pass 66) | S1-S8 implemented: full-store overview spheres, on-demand leaf scopes with 25,000 ceiling and Load more, 64-sphere cap by count/key, deterministic spatial-hash collision solver with diagnostics. Real-model/full-store frame-target acceptance remains under Step 8/M12. |
| Phi chat/code behavior correction | Comparison done (Pass 59) | No unwanted markers; DPO not triggered. Fenced-code compliance remains a separate residual. See `BehaviorCorrection.md`. |
| AdditionalTools Part II / coding tools | Done (Passes 56, 58, 59) | Read-only tools including directory/file info, approved EDIT/CREATE, write audit, and Desktop controls are implemented. Policy-file and shell follow-ups are not scheduled. |
| AdditionalTools Part III / RC scratchpad | Done (Pass 57) | Per-run store, next-turn snapshot, filtered enablement, Desktop/prompt wiring, and tests are implemented. |

## Step 2: C9 real-model runs

The `tools/QualityGate` harness, deterministic manifest, scoring, and pilot runs are complete. The manifest is 200 items with seed `20261203`; the list SHA-256 is `6c6c226eafcce2d84de0ce1cf2b4484c693673ea2160c56a9f6051751a2eefae`.

Run from a Release build against the group-32 model:

```bash
dotnet run --project tools/QualityGate -c Release -- <g32.a12> 20261203 --mode gate
dotnet run --project tools/QualityGate -c Release -- <g32.a12> 20261203 --mode category
```

C9-A acceptance remains: int8 accuracy within 2 percentage points of the dequantized-fp32 reference overall and for each answer type with at least 30 items; report per-type Wilson intervals, paired disagreements, and the exact McNemar result. **Pass 61 result:** overall 1.0 pp (pass), but `number` 6.0 pp (**fail**), so the gate failed. QualityGate now applies Phi/ChatML chat framing to the rendered prompt; without it the model emitted immediate EOS. C9-B is descriptive only: per-category accuracy, tool-call parse rate, argument validity, and tool errors. **Pass 62 result:** math baseline/template 14/77 each, word 20/111, 0 tool calls/errors, physics deferred. Sim-bound items now exist (40 items built by `Generator sim --count 40 --seed 20261203 --out tools/QualityGate`; each carries a `{sim_config}` config run through `SimRunner` for its expected answer, and the QualityGate physics cell is wired to the `physics` template + `SimSkills` tool path); executing the C9-B physics category run remains open.

Record in `Benchmark.md`: protocol, item-set hash, template IDs/hashes, accuracies and intervals, disagreement counts, McNemar p-value, runtime per model, tool-call/error counts, and the pass/pilot label.

## Step 3: C12 real-model direction run

The artifact-independent persistence round trip is complete in `CurrentPlan.md` (Pass 28), the configured scoring harness is complete (Pass 55), and the framed real-model L0/L1 rerun is complete (Pass 63). Full main-store copy materialization remains an optional cross-check:

1. ~~Add the small scoring harness that uses the C9-A single-turn protocol and answer-type scorer on the 200 non-holdout generated items.~~ **[Done, Pass 55:]** `QualityGate --mode direction` uses `C9Items.SelectTraining`, runtime scoring, and `C9Scoring`.
2. ~~Build the trusted problem/answer subgraphs with `StageTrustedText`, add one labeled problem-to-answer edge per session, and use `step` labels for reasoning text.~~ **[Done, Pass 55:]** unique `step:<item>:<reasoning>` labels at weight 0.5.
3. ~~Run both accepted configurations on a copy of the store under `.Storage/`: **L0** with label ranking off and **L1** with the `step`/`ln 2` ranking on.~~ **[Done, Pass 63:]** framed 200-item rerun; 65 correct / 135 incorrect; all moved in the expected direction; 0 path changes; exact persistence.
4. ~~Apply one feedback batch per session with `ApplyOutcomeFeedback`: λ 1.0, MaxCost 10.0, threshold 0.5, step 0.2, decay 0.5, MaxHops 4, 1,000,000 relaxations, lr 0.05, initial weight 0.5.~~ **[Done, Pass 63:]** one batch per session for both L0 and L1.
5. ~~Verify selected edge weight and path confidence move in the expected direction for correct and incorrect items; report path-change counts as expected zero.~~ **[Done, Pass 63:]** 65/65 correct moved up, 135/135 incorrect moved down, 0 path changes.
6. ~~Save, reopen in a fresh process, and confirm exact weight/penalty/`LinkCost` equality, then record the result in `Benchmark.md`.~~ **[Done, Pass 63:]** exact equality confirmed after export/reopen; recorded in `Benchmark.md`. Only the optional full main-store copy cross-check above remains.

## Step 4: C10 long-running executions

C10 code and tooling are complete: data manifest, fp64 reference backward, gradient checks, AdamW, adapter export, trainer/checkpoints, rejection sampler, LR sweep, parallel hot loops, and adapter evaluation. Remaining executions:

1. Run `tools/TrainingSamples` on the 500-item pilot and record the acceptance rate. If acceptance is below 10%, apply and record the approved fallback.
2. Run `tools/Trainer --lr-sweep` over `{1e-4, 3e-4, 1e-3}` and choose the learning rate by validation loss.
3. Complete the real 2048 step measurement with `tools/TrainingMeasure`; record time, peak memory, and step delta in `Benchmark.md`. (The 512-token step was measured in Pass 64: 474.033 s, 1.36 GB step delta — see `Benchmark.md`.)
4. Run the full training job with the accepted settings: sequence 512, batch 1, gradient accumulation 8, AdamW wd 0.01, and the chosen learning rate. Use the Pass 64 fast training path. Record commit/file hashes, adapter hash, and per-step/per-epoch logs.
5. Run `tools/TrainingEval` for held-out loss and C9-A accuracy before/after the adapter on the 200-item holdout. If rank 16 does not improve over the base, run ranks 32 and 8 with the same data and schedule.
6. Record all results in `Benchmark.md`; adapter evaluation uses single-token forward because `Decoder.Prefill*` refuses an attached adapter.

## Step 6: residual GCIDE entity cleanup

The full import and verification are complete: 124,826 trusted headwords, 126,543 words, 1,569 sentences, 1,712,714 definitions, and 125 groups. The only remaining cleanup is the recorded 8,058 legacy webfont entity fallbacks. Either resolve the source entities and re-import cleanly, or record an explicit acceptance of the fallback count with the affected entries sampled. Do not re-run the full import without a fresh memory projection.

## Step 8: Visualizer full-scale work

The four modes, A12/GCIDE cluster partitions, macro overlays, and three added sliders are implemented. Remaining scale work:

- Full-token layer attribution beyond the current 64-seed budget.
- Live embedding similarity beyond the current eight-seed sample.
- Broader tensor-to-cluster attribution beyond `token_embd`-to-A12 grand clusters.
- High-value landmarks outside the loaded snapshot.
- Real-model and full-store performance against the accepted overview/zoom targets: overview frame ≤ 33 ms and zoom-in reveal ≤ 500 ms on the 16-logical-processor reference machine; no FPS gate.

Persist cluster partitions at import time, compute top-K on focus changes rather than per frame, and replace zoom-in meshes instead of accumulating them.

## Step 9: manual live trust-path verification

Automated tests cover the full path. The remaining operator run needs a live OpenCode gateway, a real model, and the Windows Desktop:

1. Start the local OpenCode server on `http://127.0.0.1:4096` and confirm both default free models from distinct families are available.
2. Enable the stage/edit and trust toggles in the NLP workbench.
3. Exercise read, stage, edit, remove, and `TrustSymbol`/`TrustWord`/`TrustSentence`/`TrustSentenceSubgraph`.
4. Confirm successful promotions append to `trust-audit.jsonl` beside the executable, sentence promotions carry the `consensus:<modelA>+<modelB>` provenance group/source, and the operator dialog is the fallback after non-conflict rejection.
5. Confirm direct conflict stays quarantined and cannot be overridden.
6. Stop the gateway and confirm trust fails closed to `UNCERTAIN`/untrusted with no promotion.
7. Record the OpenCode version, model IDs, and observed audit/provenance results. Never record API keys or authorization headers.

## HardInspector and shared model-format layer

Source: `HardInspector.md`. Status: **shared library, reader migration, initial tool (Pass 52), and safetensors deep statistics (Pass 54) are done**; only deferred decoders and the benchmark remain. All H1-H18 decisions are accepted (Option A).

Completed tracks (recorded in `CurrentPlan.md` Pass 52):

1. **`OPEN-LRD.ModelFormats` shared library.** `net10.0`, zero NuGet, XML docs, warnings-as-errors, in `OPEN-LRD.slnx`. Owns GGUF v2/v3 headers/tables, the H11 GGML type table and block decoder, streaming tensor reads, safetensors headers, `.a12` header/trailer verification, limits, and architecture/tensor-role mapping. It does not reference `OPEN-LRD`, Desktop, or any tool.
2. **HardInspector.** Standalone `tools/HardInspector/` and `tools/HardInspector.Tests/` projects (not in the solution), referencing only `OPEN-LRD.ModelFormats`. The opt-in `--deep` scan covers GGUF and A12 weight statistics, cross-layer drift, padding/gaps, tokenizer anomalies, and trailer/group checks; it writes a deterministic markdown report and returns exit codes 0/1/2 plus 4 for findings at or above `--fail-on`.

Remaining enhancements:

- ~~Decoders for the deferred IQ1/IQ2/IQ3/IQ4, TQ, and MXFP4 types once lookup tables and golden fixtures exist.~~ **[Done 2026-12-11:]** decoders + lookup tables + golden fixtures landed in `OPEN-LRD.ModelFormats` (including NVFP4; interleaved variants excluded as upstream-removed), cross-validated against BF16 originals; the same check fixed a pre-existing Q5_K qh-offset bug.
- ~~Record a warm-up-discarded Release deep-scan benchmark in `Benchmark.md`.~~ **[Done 2026-12-11:]** IQ4_NL GGUF deep scan 23.6 s (warm-up discarded, byte-identical repeats); see `Benchmark.md`.

Migration order (steps 1-9 complete in Pass 52; kept as the implementation record):

1. Create `OPEN-LRD.ModelFormats` and add it to `OPEN-LRD.slnx`.
2. Move GGUF/safetensors/limits code out of `tools/ModelInspector`; keep its report/CLI behavior and update its tests.
3. Add `GgmlType`/`GgmlBlockDecoder` and golden-vector tests for the H11 type set.
4. Add `GgufTensorReader` streaming reads with parity tests.
5. Add `A12HeaderReader`/`A12TrailerVerifier`, verifying the trailer before exposing fields.
6. Add `ArchitectureMap`/`TensorRole` for `phi3`, `llama`, `mistral`, and `qwen2`.
7. Switch `ModelConverter` and `LogitCheck` from `<Compile Include>` to the project reference and re-verify their existing paths.
8. Add the core static-model consumer, then build HardInspector.

HardInspector implementation follows the accepted build order: `WeightStats`, `CrossLayer`, `RegionChecks`, `AnomalyClassifier`, `HardReport`, then the two test runners. Deep statistical coverage includes tensor moments, NaN/Inf, dead/constant rows/columns, row/column norm outliers, quant-scale statistics, per-head spectral probes, embedding trigger-row outliers, and cross-layer drift. Non-weight checks cover GGUF padding/gaps, metadata/tokenizer anomalies, and `.a12` trailer/group-size mismatches. Determinism is a hard requirement: fixed seed/order/culture and byte-identical reports. Deferred decoder types (IQ1/IQ2/IQ3/IQ4, TQ, MXFP4, NVFP4) landed 2026-12-11 with lookup tables and golden fixtures; only the upstream-removed interleaved variants remain descriptor-only.

Verification: builds for `OPEN-LRD.ModelFormats`, the solution, `ModelInspector`, `ModelConverter`, `LogitCheck`, and `HardInspector`; then `OPEN-LRD.ModelFormats.Tests`, `ModelInspector.Tests`, and `HardInspector.Tests`. Record deep-scan timing in `Benchmark.md` after a discarded warm-up pass.

## Sphere-first Visualizer and collision-free layout

Source: `HardInspector.md` (accepted 2026-12-05). Status: **complete (Pass 66, 2026-12-11)**. Implemented: spatial-hash collision solver with capacity pre-check and diagnostics (`NodeCollisionSolver`, S7/S8); cached `VisualizerGraphIndex` plus `BuildVisualizerOverviewAsync`/`GetVisualizerScopeAsync`/`GetVisualizerNeighborsAsync` service APIs with epoch/`StateChanged` invalidation and stale-load cancellation; sphere-first VM navigation (solid spheres, translucent-plus-wire focused sphere, leaf scopes with the 25,000 default ceiling and Load more, on-demand 32-bound neighbor hops, 64-sphere cap by count desc/key asc with every sub-cluster in the focus list). Verification: smoke 579, `--scale-gate` 581, Desktop.Tests 91 passed; Release `--layout-bench` recorded in `Benchmark.md`. Remaining under this heading is only the Step 8/M12 reference-machine frame-target acceptance (overview ≤33 ms, zoom ≤500 ms) on real-model/full-store data.

- **S1-S2:** sphere-first overview; focused spheres use a translucent shell plus wire outline.
- **S3-S4:** reveal all nodes in a selected leaf with a configurable safety ceiling (default 25,000) and `Showing N of M`; replace the 5,000-node snapshot cap for overview/leaf with a lightweight full-store index and on-demand scope loading.
- **S5-S6:** on-demand neighbor reveal capped at 32 per hop; keep the 64-sphere render cap, fill sub-cluster slots by count/key, and keep all sub-clusters in the focus dropdown.
- **S7-S8:** deterministic spatial-hash collision solver at every scale with bucket-boundary preservation; keep link clearance separate and bounded/sampled for large leaves.

Service work: `BuildVisualizerOverviewAsync`, `GetVisualizerScopeAsync`, and `GetVisualizerNeighborsAsync`; cached overview index invalidated on `StateChanged`/Refresh; scoped leaf conversion and link fetches; cancellation of stale focus requests. Remove the `MaxNodesForQuadraticRefinement` guard around node collision resolution, retain a separate link-clearance threshold, and add layout diagnostics (overlap pairs, worst ratio, iterations).

Tests cover full-store overview counts, primary/leaf focus behavior, `Showing N of M`, 64-sphere cap ordering, on-demand neighbor growth, stale-request cancellation, and deterministic zero/bounded overlap for 500-10,000-node buckets. Benchmarks run in Release with a warm-up discard and are recorded in `Benchmark.md`.

## Behavior correction: Phi chat framing and code prompt boilerplate

Source: `BehaviorCorrection.md`. Status: **Phase 1 implemented (Pass 53), live comparison complete (Pass 59), DPO not triggered.** All accepted decisions apply: runtime suppression first, explicit Chat/Code template choice, conservative code stop sequences on by default, URL stops optional, and DPO only if runtime controls still leak. The fenced-code formatting residual is separate.

### Phase 1 (required, implemented in Pass 53)

1. **Phi chat framing.** Detects Phi tokenizer specials, formats instruction-tuned turns, keeps ChatML as fallback, and the UI option is **Use Chat Template**. Covered by Desktop formatter tests.
2. **Explicit Direct Prompt template.** Chat/Code dropdown and `PromptTemplateId` in `DirectPromptOptionsDto`; the `code` registry entry uses a free-form protocol with single-Python-code-block instructions.
3. **Stop sequences.** `StopSequenceMatcher`, optional `StopSequences` in Direct/RC options and `RcConfig`, pre-match trimming, and `StopReason = "stop-sequence"`. Default code stops: `<br`, `<blockquote`, `## Usage`, `###`; optional URL stops: `https://`, `http://`.
4. **Code-mode defaults.** Temperature 0.15, top-p 0.9, 500 max tokens, chat template on, conservative stops on, URL stops off.
5. ~~**Verification.** Run the exact calculator prompt through raw Direct Prompt, Chat template, Code template, and RC Paper.~~ **[Done, Pass 59:]** no boilerplate/README/CI/upload markers in any mode and DPO not triggered; the one-clean-Python-block criterion **failed in all modes**, which remains as the separate open fenced-code follow-up above. Correct calculator behavior and unchanged math/RC output are recorded in `Benchmark.md`.

### Phase 3 (conditional)

Only build DPO if Phase 1 still leaks the pattern:

- Preference JSONL under gitignored `Generator/out/`: 200-pair pilot, 500-pair target, 1,000 only if needed; 50-100 prompts, 3-10 variants, 10% held out, 10-20% general/chat mix; mask prompt tokens; record SHA-256/source/license.
- Add `DpoMath` and `TrainingModel.SequenceLogProbability` plus `BackwardWithTokenWeights`; reference log-probs come from the frozen base.
- Extend `tools/Trainer` with `--objective sft|dpo`, `--preferences`, and `--beta 0.1`; include objective/beta in the checkpoint config hash.
- Pilot settings: rank 16, alpha 16, beta 0.1, LR 5e-7/1e-6/5e-6, 1 epoch, max-seq 512, accumulation 8, 200 pairs.
- Compare base, base + Phase 1 controls, and base + DPO adapter on unwanted-marker rate, single-code-block compliance, Python validity, calculator tests, response length, and C9 math/RC regression. Target unwanted-marker rate below about 5% with no math/RC regression and clean adapter detach.

Tests: Phi framing, code template, stop sequences, DPO finite-difference/gradient checks, preference loader/prompt masks, checkpoint objective binding, one synthetic DPO step, and Desktop coverage. Verification uses the current smoke suite and Windows Desktop tests; record new counts rather than the historical 510/512 in the source plan.

## Remaining order of work

1. C10 sampling pilot, LR sweep, 2048-token measurement, full training, and evaluation.
2. Step 8 full-scale Visualizer work.
3. Step 6 residual entity cleanup.
4. Step 9 manual live trust-path run when the gateway and Windows UI are available.
5. ~~HardInspector deferred decoders/benchmark~~ **[Done 2026-12-11]** (the shared-format migration, initial HardInspector, safetensors deep stats, IQ/TQ/MXFP4/NVFP4 decoders with golden fixtures, deep-scan benchmark, and the sphere-first Visualizer/collision layout are complete).
6. Optional code-format follow-up for fenced Python blocks; the live comparison is complete and DPO is not triggered.

C9/C10 runs should not overlap with each other or with a store-mutating import. Step 9 must not make remote calls during a C9/RC benchmark.

## Deferred / not scheduled

- **Benchmark reporting decision.** Decide whether fp32 performance gates should also report cold-start numbers; the current goal is met under the warm-up method.
- **Release note for the v3 to v4 penalty reset.** Due at the first release.
- **Phase 6 answer promotion.** Design is not settled; out of scope.
- **C9-B physics.** Sim-authored items built (40 held-out items, 7 question kinds, expected values computed by running each config; `Generator sim`, tracked under `tools/QualityGate/`). Remaining: execute the `--mode category --category physics` run and record it in `Benchmark.md`.
- **Optional inference performance work.** Paged attention tuning, `BatchDecoder` disk tier, disk compression, and fp16 KV remain accepted but unnecessary for the current gates.

## AdditionalTools.md Parts II and III

Part I (internal dictionary tools and trust path) is complete and recorded as Pass 51 in `CurrentPlan.md`. Part II Phase 1 is complete (Pass 56), Part II Phase 2 writes are complete (Pass 58), Part III is complete (Pass 57), and the safe Phase 3 read follow-ups are complete (Pass 59). The optional operator policy file is not needed under C8, and shell execution remains a separate future plan.

### Part II: read-only coding tools (C1-C9)

Source: `AdditionalTools.md` Sections 13-24, especially Section 20. Status: Phase 1 done (Pass 56); Phase 2 writes done (Pass 58); Phase 3 read tools done (Pass 59); policy-file/shell follow-ups not scheduled.

**Phase 1 (v1, read-only) [Done, Pass 56]:**

1. `CodingToolPolicy`, `CodingPathResolver`, and an `AsyncLocal` run scope with fail-closed defaults: one operator-picked workspace root, no model-selected roots, canonical workspace-relative `/` paths only, containment checks, reparse-point refusal, and deny globs for safety artifacts, secrets, stores, build output, and model files.
2. `CodingSkills.Read`, `CodingSkills.Grep`, and `CodingSkills.Glob` with bounded file/line/match/scan/time limits, binary and invalid-UTF-8 refusal, deterministic ordering, and untrusted-data labels.
3. `CodingToolAudit` ring buffer plus optional append-only log; every call records the relative path, argument hash, and outcome.
4. Dispatcher registration, allowlist entries, three hash pins, and the smoke pin check.
5. `CodingToolInstruction` appended only when coding tools are enabled; existing prompt-template hashes stay stable.
6. Desktop workspace folder picker, root validation, opt-in toggle, and XAML wiring; Direct Single-Turn stays tool-free.
7. Tests for policy/path traversal, symlink escape, deny globs, secret handling, regex DoS, result caps, quotas, and integration. Update `ReadMe.md` and the allowlist hash after the change.

**Phase 2 (writes) [Done, Pass 58]:**

- `CodingSkills.Edit` and `CodingSkills.Create` with read-before-edit SHA-256, exact unique replacement unless `replaceAll`, atomic replace, per-path lock, backup, bounded diff, and write audit.
- `ICodingWriteApproval` Desktop modal and headless deny; writes remain off by default.
- Revisit the 8 KB tool-call block before promising whole-file writes.

**Phase 3 (optional) [read tools done, Pass 59]:** directory-listing/file-info tools are implemented. The hash-pinned operator policy file is not needed under C8; shell/command execution remains a separate future plan.

### Part III: RC scratchpad working memory (S1-S7)

Source: `AdditionalTools.md` Sections 25-32. Status: done (Pass 57).

1. **Store and tool:** add an ephemeral per-`RcDecoder.Run` store and `ScratchpadSkills.Stage`; register the dispatcher, add the allowlist entry, install a run-scope guard, and test registry/discovery, insert/count/ID order, duplicate normalization, and empty/overlong/`\boxed`/33rd-entry refusals.
2. **Decoder integration:** inject `Staged answers: N` plus bounded entries into the next reasoning turn through `{curr_summary}`; keep `{existing_summary}` pure; ignore tool-call blocks during boxed detection/extraction; clear the store after success and exception; test sequential-run isolation and truncation.
3. **Desktop and prompt:** add `EnableScratchpadTool` (default off), filtered tool loading (knowledge-only, scratchpad-only, or both), `ScratchpadToolInstruction` appended only when enabled, XAML binding, and option flow to `RcRunOptionsDto`; Direct Single-Turn and QualityGate keep it disabled.
4. **Release:** update the three allowlist hash pins together, run smoke/Desktop/QualityGate verification, and record the printed counts.

Limits: 32 entries/run, 1,000 characters/entry, 4,000-character snapshot, 32 `Stage` calls/run, 8 calls/turn. Missing store, disabled toggle, or absent allowlist entry fails closed. No dictionary, graph, trust, store, or session persistence side effects.

## Remaining milestones

| # | Milestone | Done when |
|---|---|---|
| M3 | C9-A gate result recorded | Complete in Pass 61: full 200-item result recorded; gate **FAIL** on the `number` per-type delta |
| M3b | C9-B category report recorded | Complete in Pass 62: math/word results are in `Benchmark.md`; physics items built (40 sim-authored, smoke-verified), physics category run pending |
| M4 | C12 real-model feedback-direction run | Complete in Pass 63: framed 200-item L0/L1 run, 65/135 split, all moved in the expected direction, zero path changes, exact persistence |
| M6 | First training run and evaluation | Sampling pilot, sweep, full run, adapter hash, and held-out/C9-A evaluation are recorded |
| M12 follow-up | Visualizer full-scale acceptance | Full-store/real-model performance and the listed attribution/similarity/landmark limits are measured |
| M13 follow-up | Manual trust-path verification | The live OpenCode/Windows UI checklist above is completed and recorded |
| H1-H18 / HardInspector | Shared formats and integrity scanner | Shared library, migration, GGUF/A12/safetensors deep scans, deterministic report/exit-code tests, ModelFormats/ModelInspector/HardInspector runners, IQ/TQ/MXFP4/NVFP4 decoders with golden fixtures, and the deep-scan benchmark are complete (2026-12-11) |
| S1-S8 | Sphere-first Visualizer | Complete in Pass 66: full-store overview/scope loading, leaf reveal with ceiling + Load more, 64-sphere cap, deterministic spatial-hash collision layout with diagnostics, and scoped API/VM tests pass (smoke 579, scale-gate 581, Desktop.Tests 91) |
| BC Phase 1 | Phi chat/code behavior correction | Phi framing, explicit Chat/Code template, default code stops, and live comparison are complete; no boilerplate markers, fenced-code residual remains |
| BC Phase 3 (conditional) | DPO behavior correction | Not triggered: the live comparison showed no remaining boilerplate marker leak |
| AT-II Phase 1 | Read-only coding tools | Complete in Pass 56: workspace policy/path safety, READ/GREP/GLOB, audit, prompt/Desktop enablement, allowlist pins, and tests pass |
| AT-II Phase 2 | Coding writes | Complete in Pass 58: EDIT/CREATE, approval sink, atomic replace, bounded diffs, write audit, and tests |
| AT-II Phase 3 | Optional read follow-ups | Directory/file-info tools complete in Pass 59; policy-file and shell execution remain optional/unscheduled |
| AT-III | RC scratchpad | Complete in Pass 57: per-run store/tool, next-turn snapshot, boxed safety, Desktop/prompt enablement, and limits/tests pass |

## Risks affecting the remaining work

- **C9 statistical power.** The 200-item set gives roughly a ±6 to ±7 point Wilson half-width; the 2-point gate is descriptive, so rely on McNemar for significance. C9-B cells are thin and remain non-gating.
- **Physics template vs available data.** Do not claim a physics capability until sim-authored items with `{sim_config}` and expected values exist.
- **C12 topology.** The direct problem-to-answer pair gives one path per session, so path-change counts stay zero; report the direction of edge weight and path confidence instead.
- **C10 time and memory.** The Pass 64 fast path brings a 512-token training step to 474 s (1.36 GB step delta) versus the earlier multi-hour reference estimate. Sampling and evaluation remain long; keep the int8 base and do not start the full run unless the fast/reference smoke test and gradient check pass on the same code version.
- **Visualizer scale.** Keep `ClusterNodeBudget` bounded, reuse persisted partitions, and measure on the reference machine; do not add an FPS gate.
- **Trust-path privacy and credentials.** Model IDs and verdicts may be audited; prompts may leave the machine. Keys and authorization headers must never appear in prompts, logs, audit records, manifests, graph data, or tool results.
- **HardInspector memory and time.** Deep scans stream and sample; enforce `--max-tensor-bytes`, cancellation, and file-derived allocation caps. Record warm-up-discarded Release timings.
- **Shared format-layer churn.** The migration touches ModelInspector, ModelConverter, LogitCheck, and the solution; keep behavior-preserving tests green before adding HardInspector features.
- **Sphere-first scope loading.** Full-store overview must not materialize every node; load leaves on demand, cancel stale requests, and keep the 32-neighbor hop cap.
- **Behavior-correction regression.** Phase 1 must leave math/RC output unchanged. DPO data must include a general/chat mix and held-out preference validation to avoid degrading normal behavior.
- **Coding-tool path and secret exposure.** Enforce the relative-only resolver, canonical containment, reparse-point refusal, deny globs, and bounded results; never let the model choose or widen the root.
- **Scratchpad leakage and boxed confusion.** Keep the store memory-only and per run, keep `{existing_summary}` pure, refuse `\boxed` staged content, and ignore tool-call text during boxed detection.
- **Truthful completion records.** Record a run as done only after the command output and result files exist; use `PILOT` when a full item set was not run.
