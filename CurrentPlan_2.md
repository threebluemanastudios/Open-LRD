# OPEN-LRD: Current Plan 2

This file records **future work only**. Completed work, including the accepted decision checklist and the Step 9 trust path, is in `CurrentPlan.md`.

The implementation and short-running automated verification are complete through Pass 78. Passes 68-71 (2026-12-15) implemented and completed the PhysicsSim graph-lattice testbed through Phase 6, including the headless snapshot/replay/live-ring-buffer pipeline, the Desktop snapshot viewer, the default-scale benchmark record, and real OPEN-LRD subgraph import with node/edge mappings and layout coordinates. Passes 72-73, also on 2026-12-15, added the unitary `QuantumLatticeSystem` property tests and completed the approved PhysicsSim noise/emergence experiment suite (new topologies, deterministic node/edge/spatial noise, conservative emergence classification and conditional trace files, and typed sweep axes). Pass 74 implemented the simulator refinements from the plan-vs-debate review: opt-in dynamic shortcut-edge rewiring, an optional per-component saturation bound, a partition-independent parallel wave pass, quantum-lattice probability saturation, and an emergence overlay in the Desktop viewer. Pass 75 recorded the accepted PhysicsSim Phase 3 module approvals (below) and opened the `SimSkills` tool path to all PhysicsSim modules. Pass 76 implemented the physics-sim refinement review follow-ups PS-R1 through PS-R10 (complex-NLS symplectic rotation and second-order wave in the preceding follow-up; PS-R4 layout preservation, PS-R5 residual carry-forward conservation, PS-R7 force/energy-correlated shortcut selection and pruning, PS-R8 inverse-impact deflection assertion, PS-R9 wave-energy/norm diagnostics, PS-R10 direct CN solve; PS-R6 deferred). Pass 77 (2026-12-16) implemented PS-R3: explicit wave-stability rules and CFL time-step rejection at runtime and in config validation. Pass 78 (2026-12-16) implemented the interactive Live Reasoning visualizer and step interventions: shared candidate-distribution and `TokenStepSession` stepping with deterministic sampling, copy-on-write branch fork/activate/discard, Direct Prompt gate/stop/repetition parity and per-token logit bias/suppress controls; single-step `StepIntervention`/`StepTrace` layer/head/residual steering with fp32/int8/paged attention capture; Desktop live-session service API with model-exclusivity guards; Visualizer Mode 4 with Live Reasoning tab, live 3D token/candidate/history/tail layout, preview branches and inactive branch lanes, inspector summary details, intervention/branch/token-control/trace panels; and snapshot-independent Visualizer opening (eager graph snapshot load removed). Live-reasoning follow-ups are listed below. What also remains is long-running real-model execution, full-scale Visualizer work, one import cleanup, manual UI/transport verification, an optional fenced-code formatting follow-up, and the Phase 3 module implementations (spacetime first). (The HardInspector IQ/TQ/MXFP4 decoders, lookup tables, golden fixtures, and deep-scan benchmark were completed 2026-12-11.) No active item is blocked by an unresolved design decision; the planned and proposed tracks have accepted designs.

## Current verification baseline

- Default smoke suite: **667 passed, 0 failed** (Pass 78, 2026-12-16; adds 20 live-reasoning tests over the Pass 77 baseline of 647, including the PS-R7 spreading-proximity assertion).
- `--scale-gate`: **649 passed, 0 failed** was the last recorded run (Pass 77, 2026-12-16); it was not re-run in Pass 78.
- Standalone runners: `OPEN-LRD.ModelFormats.Tests` **26 passed**, `tools/ModelInspector.Tests` **25 passed**, `tools/HardInspector.Tests` **15 passed** (not re-run in Pass 78; unchanged). `RCBench`, `tools/LogitCheck`, and `tools/ModelConverter` were rebuilt clean in Pass 78.
- Desktop.Tests: **102 passed, 0 failed** via the Windows `dotnet.exe` runner (Pass 78, 2026-12-16; 6 new live-reasoning tests and updated mode/tab lifecycle checks); Desktop/Desktop.Tests build clean in Debug and Release.
- Re-measure and use the printed count. Do not hard-code an older suite count.

## Remaining work

| Area | Status | Remaining |
|---|---|---|
| Step 2 / C9-A gate | Complete; gate FAIL (Pass 61) | 200-item run: overall delta 1.0 pp, but `number` delta 6.0 pp exceeds the 2 pp per-type limit. Recorded in `Benchmark.md`. |
| Step 2 / C9-B category report | Complete (Pass 62); physics items built, run pending | 200-item run: math 14/77 baseline and template, word 20/111, 0 tool calls/errors; physics was deferred in Pass 62, then 40 sim-authored items (B26) were built (`Generator sim`, tracked in `tools/QualityGate/sim-items-seed20261203.jsonl` + `sim-configs/`, smoke-verified 580 passed). The C9-B physics category run itself has not been executed yet. Recorded in `Benchmark.md`. |
| Step 3 / C12 | Complete (Pass 63) | Framed 200-item rerun: 65 correct / 135 incorrect; all moved in the expected direction; 0 path changes; exact persistence. Full main-store copy remains optional. |
| Step 4 / C10 | Fast training path done (Pass 64); executions pending | 512-token step measured (474 s, Pass 64); run the 500-item sampling pilot, LR sweep, 2048-token measurement, full training, and evaluation. |
| Step 6 / GCIDE residual | Import and verification done | Clean up or explicitly accept the 8,058 recorded legacy webfont entity fallbacks. |
| Step 8 / Visualizer scale | Four graph modes + Mode 4 Live Reasoning done; scale work open | Full-token layer attribution beyond 64 seeds, live similarity beyond eight seeds, broader tensor-to-cluster attribution, landmarks outside the loaded snapshot, real-model/full-store performance, and live-reasoning real-model/manual validation plus the follow-ups below. |
| Live reasoning visualizer | Implemented (Pass 78) | Real `.a12` model/manual Windows UI validation and performance checks, session save/replay/export, branch merge/diff and branch-tree tooling, full-vocabulary candidate search, live sampling reconfiguration after session start, and persistent weight/LoRA edits remain future work; see the dedicated section below. |
| Step 9 / trust path | Code and automated tests done | Manual live OpenCode gateway + Windows UI run: read/stage/edit/trust, operator fallback, audit file, and fail-closed behavior when the gateway is unavailable. |
| HardInspector + shared formats | Shared library, reader migration, initial deep scan (Pass 52), safetensors deep stats (Pass 54), IQ/TQ/MXFP4/NVFP4 decoders + golden fixtures (2026-12-11) | Deep-scan benchmark recorded in `Benchmark.md` (IQ4_NL GGUF, 23.6 s warm-up-discarded). Remaining HardInspector follow-ups are the audit-deferred fused-streaming optimization and any future types; see `HardInspector.md` H1-H18. |
| Sphere-first Visualizer + collision layout | Complete (Pass 66) | S1-S8 implemented: full-store overview spheres, on-demand leaf scopes with 25,000 ceiling and Load more, 64-sphere cap by count/key, deterministic spatial-hash collision solver with diagnostics. Real-model/full-store frame-target acceptance remains under Step 8/M12. |
| Phi chat/code behavior correction | Comparison done (Pass 59) | No unwanted markers; DPO not triggered. Fenced-code compliance remains a separate residual. See `BehaviorCorrection.md`. |
| AdditionalTools Part II / coding tools | Done (Passes 56, 58, 59) | Read-only tools including directory/file info, approved EDIT/CREATE, write audit, and Desktop controls are implemented. Policy-file and shell follow-ups are not scheduled. |
| AdditionalTools Part III / RC scratchpad | Done (Pass 57) | Per-run store, next-turn snapshot, filtered enablement, Desktop/prompt wiring, and tests are implemented. |
| PhysicsSim graph-lattice testbed + noise/emergence suite + refinements | Complete (Passes 68-74) | Phases 1-6 complete: topology + Poisson-disc with layout positions, conservation/overflow residual solver, law registries, `graphlattice` config/runner/hash/metadata, analysis metrics + canonical soliton/geodesic/interferometer/4D-collision presets, JSON sweep runner + summary CSV, binary v2 snapshot/replay format (topology/layout included), `snapshots.every` headless output, live session with pause/step/resume, fixed and routing-cost spring 3D embeddings with landmark anchors, Desktop snapshot viewer (replay playback, S_min, top-flux edges, solo/mute component mask, 2D XY slice, node probe, active-node budget), Release benchmark record, and real OPEN-LRD subgraph import with deterministic node/edge mappings and existing-core or BFS fallback layout coordinates. Pass 72 added the unitary `QuantumLatticeSystem` (Strang onsite phase + Crank-Nicolson kinetic solve via CG) with 5 quantum-property smoke tests. Pass 73 added triangular/cubic/Platonic/geodesic topologies, deterministic node-state/edge-cost/spatial-correlation noise, conservative emergence classification with conditional trace CSV and metadata, and string/boolean sweep axes with emergence summary columns. Pass 74 added the plan-review refinements (below). 59 new smoke tests through Pass 74 (smoke 638 / scale-gate 640) and Desktop.Tests 96. |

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

## PhysicsSim graph-lattice testbed (in progress)

Source: the computational-model discussion at the end of `.plans/Quantum Fields Debate - Google Gemini.html.pdf`. Status: **complete through Phase 6 in Passes 68-71 (2026-12-15).** It adds a sibling simulation module to `OPEN_LRD.PhysicsSim`; it does not modify `NBodySystem`, `IPairLaw`, or `ExpressionPairLaw`, which model radial pair interactions rather than a sparse graph with per-node state and dynamic edge costs.

### Progress (Pass 68)

Implemented and verified with the smoke suite (602 passed, 0 failed), `--scale-gate` (604 passed, 0 failed), and clean Debug/Release solution builds:

- `PhysicsSim/Core/GraphLatticeTopology.cs`: unique undirected CSR topology with deterministic edge normalization and sorted adjacency; chain, ring, square/torus, and seeded random-geometric builders with connectivity repair.
- `PhysicsSim/Core/OverflowRedistributor.cs`: two-stage directional clamp at `+/-1`, canonical-channel scalar overflow only, deterministic ascending node processing, cost-ordered water-filling weighted by `1/C_ij` with capacity re-splitting, bounded-hop cascade, and signed per-tick residual reporting.
- `PhysicsSim/Modules/GraphLattice.cs`: `GraphLatticeSystem`, flat `double[]` current/next buffers, synchronous double-buffered ticks, flux contract applied antisymmetrically per edge/component, normalized `1/C_ij^2` dispersion weights, frozen costs per tick, pre-wave/post-wave cost timing, explicit inert-ballast flag (splash is the default), diagnostics, and `VecN` public accessors.
- `PhysicsSim/Laws/WaveLaw.cs` and `RoutingCostLaw.cs` plus `LawParameters.cs`: parameter schemas with defaults/bounds, JSON schema output, registries, and built-ins — wave laws `linear`, `nonlinear-local-potential`, `first-order-edge-flux`, `complex-nls`; routing-cost laws `static`, `load-compressed`, `wave-modulated`, `stateful-relaxed`.
- `PhysicsSim/Headless/SimConfig.cs`, `GraphLatticeRunConfig.cs`, `SimRunner.cs`: `"module": "graphlattice"` support with topology/lattice/law-parameter validation, seeded or explicit initial state, CSV/binary diagnostics output (10 columns), SHA-256 config hash, and `<runName>.meta.json` sidecar recording resolved laws, parameters, topology, seed, and hash; `nbody` behavior remains unchanged.
- `PhysicsSim/Bridge/SimGraphBridge.cs`: optional graph-lattice run registration (module, laws/parameters, topology, config hash, rows, final total load, file path) while preserving the existing nbody labels.
- `OPEN-LRD.SmokeTests/PhysicsSimGraphLatticeTests.cs`: 23 added tests covering topology and config validation, analytic ring wave, conservation for every wave law, directional blocking and opposite-sign acceptance, capacity splitting, lowest-cost diversion, cascade hop cap/residual, isolated/full-graph residual conservation, cost clamping/relaxation/frozen timing, splash versus inert ballast, bit-identical replay, CSV/binary output, and graph bridge registration.

### Progress (Pass 69)

Implemented and verified with the smoke suite (614 passed, 0 failed), `--scale-gate` (616 passed, 0 failed), and clean Debug/Release solution builds:

- `PhysicsSim/Core/GraphLatticeTopology.cs`: 2D/3D deterministic Bridson-style Poisson-disc topology with minimum spacing guarantee, configurable connection radius, connectivity repair, and retained deterministic layout coordinates for geometric topologies (`HasLayoutPositions`, `LayoutDimension`, `GetLayoutPosition`); `"poisson-disc"` config support with optional `connectionRadius`.
- `PhysicsSim/Experiments/GraphLatticeAnalysis.cs`: `GraphLatticeRunMetrics` and `GraphLatticeAnalysis` with common final/peak/overflow/conservation metrics, cluster lifetime, absolute-load stability overlap, FFT temporal spectrum (dominant frequency/peak power fraction), and spatial harmonic eigenmode fit.
- `PhysicsSim/Experiments/GraphLatticeExperiments.cs`: canonical reproducible presets with deterministic config hashes and outcome labels — `soliton-stability` (ring/chain/square), `geodesic-bending` (saturated cluster + passing packet, impact distance, deflection/stability), `interferometer` (two arms, detector subgraphs, optional weighted shortcut, blocked arm, phase shift, detector counts/coincidence/anti-coincidence/visibility), and `two-packet-collision` (D = 4 random-geometric cloud, collision gap, splash and cluster-count outcome); `RunPreset` dispatch for all four.
- `PhysicsSim/Headless/GraphLatticeSweep.cs`: JSON sweep harness accepting a full graphlattice `base` config plus `sweep` axes as numeric lists or `{start, stop, step}` ranges, with `wave.<param>`/`routingCost.<param>` parameter paths and dotted experiment settings, mixed-radix deterministic runs, per-run metadata/result files, a 10,000-run cap, validation, and a summary CSV row per run with axis values, hashes, all metrics, and runtime.
- `PhysicsSim/Core/GraphLatticeSnapshot.cs`, `Output/GraphLatticeSnapshotFile.cs`: immutable snapshot contract (tick/time/seed, node states, saturations, dominant components, edge costs, edge fluxes, diagnostics), streaming atomic binary writer with explicit `Complete`, and strict reader validation for magic/version/truncation/trailing bytes; `GraphLatticeSystem.CreateSnapshot` and per-step `Simulate` observer overload.
- `PhysicsSim/Headless/SimConfig.cs`, `SimRunner.cs`: `"snapshots": {"every": N}` config, `<runName>.snapshots.bin` output, snapshot interval in config hash and metadata, `SimRunResult.SnapshotPath`/`SnapshotCount`.
- `PhysicsSim/Headless/GraphLatticeLiveSession.cs`: background solver task publishing immutable snapshots through a bounded ring buffer with oldest-drop counters, pause/single-step/resume, latest/buffered reads, and worker fault capture.
- `OPEN-LRD.SmokeTests/PhysicsSimGraphLatticePhase3Tests.cs` + `PhysicsSimGraphLatticeSnapshotTests.cs`: 12 added tests covering Poisson-disc/config validation, analysis helpers, all canonical presets and dispatch, sweep expansion/validation/summary, snapshot contract, binary round-trip/corruption/abort, headless snapshot metadata/determinism, and live pause/step/resume/ring-buffer behavior.

### Progress (Pass 70)

Implemented and verified with the smoke suite (617 passed, 0 failed), `--scale-gate` (619 passed, 0 failed), Desktop.Tests (95 passed, 0 failed), and clean Debug/Release solution builds:

- Snapshot replay format v2 (`GraphLatticeSnapshot`, `GraphLatticeSnapshotFile`): the snapshot contract and binary header now retain topology edge endpoints and layout coordinates, and chain/ring/square topologies persist deterministic layout positions so the decoupled viewer needs no solver or topology object. All snapshots round-trip topology/layout exactly and corruption/truncation/trailing-byte checks still reject malformed files.
- `PhysicsSim/Visualization/GraphLatticeVisualization.cs`: `GraphLatticeCostEmbedding` with deterministic fixed 3D projection (layout coordinates with subtle depth lift or Fibonacci sphere fallback) and bounded warm-started routing-cost spring relaxation (rest length proportional to `C_ij`, low-load landmark anchoring, weak tethering, bounded step/radius, bit-identical updates); `GraphLatticeVisualization` with S_min visibility, saturation size/opacity factors, top-flux edge selection, and component-mask effective saturation/dominant-component/flux helpers.
- Desktop viewer: `Views/Controls/GraphLatticeViewportControl.cs` renders batched node sprites (saturation-driven size/opacity, dominant-component palette and signed tint, selection ring) and top-flux edge filaments, with orbit/zoom, click node picking, 2D orthographic XY slice over the projected embedding, component-mask filtering, and a bounded active-node budget; `Views/GraphLatticeViewerWindow.xaml` + `ViewModels/Visualizer/GraphLatticeViewerViewModel.cs` provide replay loading, frame scrubbing, play/pause, single-step, tick rate, embedding-mode switching/reset, S_min, top-flux fraction, solo/mute component toggles and Show All, slice toggle, active-node budget, node probe (exact vector, saturation, dominant component, incident edge costs and flux), and load-error handling. MainWindow adds a Lattice launch button wired through `INavigationService`/`WpfNavigationService`/`App`.
- Tests: 3 new visualization smoke tests (embedding determinism/compression/bounds, threshold/top-flux/component-mask helpers, snapshot topology/layout validation), 3 Desktop ViewModel tests (replay playback/scrub/probe, embedding/settings/component filters, load failure), and 1 STA viewer-window render/pick test.
- Release `--graphlattice-bench` (warm-up discarded) recorded default outcomes/timings in `Benchmark.md`: soliton `stable` 1.5 ms; geodesic deflection -0.94° at impact 4, 21.4 ms; interferometer equal detectors visibility 0, 1.1 ms; D=4 two-packet collision `collided=false`, `splash=false`, `clusters=2`, 102.4 ms.

### Progress (Pass 71)

Implemented and verified with the smoke suite (621 passed, 0 failed), `--scale-gate` (623 passed, 0 failed), Desktop.Tests (95 passed, 0 failed), and clean Debug/Release solution builds:

- `PhysicsSim/Bridge/GraphLatticeGraphImport.cs`: `GraphLatticeImportOptions`, `GraphLatticeSubgraphImport`, `GraphLatticeImportedEdge`, `GraphLatticeImportLayoutMode`, and `GraphLatticeImportLayoutSource`.
- Deterministic bounded selection of a real OPEN-LRD `TrustedKnowledgeGraphSnapshot` subgraph: seed-node BFS with `MaxHops`/`MaxNodes`, node target-kind filters, relation-type filters, case-insensitive author filter, inclusive minimum-weight filter, and deterministic node ordering by target kind/target ID/label/node ID.
- Node mapping (`NodeIds`, `NodeKinds`, `NodeLabels`, `NodeIndexByNodeId`, `GetNodeId`, `GetNodeIndex`, `TryGetNodeIndex`); directed assertions collapse into undirected lattice edges with summed positive base weights, `MaxEdges` cap keeping highest-weight pairs deterministically, and retained assertion IDs, relation types, and labels per edge.
- Layout coordinates: `Auto`/`ExistingCoreLayout` reuses finite 3D `NodeRepresentation` positions from the source core; unavailable positions fall back to deterministic normalized 2D BFS ring coordinates (`ComputedBfsLayout`). Imported topologies carry `HasLayoutPositions` and flow through snapshots/viewer unchanged.
- 4 new smoke tests covering mapping/weights/core layout reuse, seed/hop/filter/cap behavior, deterministic fallback coordinates, and option/input validation.

The graph-lattice testbed is complete through all six phases; remaining C9-B physics work is a real-model execution/benchmark task, not implementation work.

### Core semantics

- Each node stores an internal vector `x_i` of `D` components.
- The node's signed load is `S_i = sum_d x_i,d`, with the hard bound `-1 <= S_i <= 1`.
- Saturation is directional. At `S_i = +1`, positive incoming flux is blocked and redirected; at `S_i = -1`, negative incoming flux is blocked and redirected. Opposite-sign flux can still be accepted because it moves the node away from the bound.
- Overflow is **scalar and capacity-aware**, attached to one canonical load component (see the contract below): the solver accepts only the available capacity in the incoming flux direction, then redirects the excess scalar to neighbors in deterministic ascending routing-cost (`C_ij`) order, weighted by `1 / C_ij`. Each receiving node `j` accepts at most `1 - S_j` of positive excess (respectively `-1 - S_j` for negative); the remainder is re-split among the remaining capacity-available neighbors and cascades outward up to a bounded hop count. Any unabsorbable residual is reported as a per-tick diagnostic and is never silently clamped or dropped, so total-load conservation holds exactly modulo the reported residual.
- Conservation and directional saturation live in one law-independent solver used by every wave law. Tests must verify total-load conservation and blocking behavior without depending on a particular wave or cost law.

### Overflow redistribution contract

- **Canonical load channel.** One component of the node vector `x_i` (configurable index, default the last component, e.g. `[3]` in the `D = 4` prototype) is the scalar load channel. All redirected overflow is a scalar added to that component only, so the signed sum `S_j = sum_d x_j,d` changes by exactly the transferred amount; the wave components are never modified by redistribution.
- **Splash propagation (confirmed).** Redirected load is not inert ballast: in later ticks the canonical component participates in the wave law's flux computation like any other component, so overflow visibly re-radiates as wave flux ("splash"). An inert-ballast variant, if ever wanted, must be an explicit config flag, not a silent default.
- **Capacity-aware cascade.** Each receiving node `j` accepts at most `1 - S_j` of positive excess (respectively `-1 - S_j` of negative excess). Excess beyond that is re-split among the remaining capacity-available neighbors, weighted by `1 / C_ij`, in ascending `C_ij` order; if all direct neighbors are full, the residual cascades outward up to a bounded hop/iteration cap. Unabsorbable residual is reported as a per-tick diagnostic and never silently clamped or dropped.
- **Dynamic cost, frozen per tick.** `C_ij` is computed by the routing-cost law from current node loads (rising as an endpoint approaches `+/-1`) once per tick, before the overflow pass, and held constant during the cascade so each tick stays deterministic. Costs are clamped to `[C_min, C_max]` with `C_min > 0`, so `1 / C_ij` weights stay finite. Cost-update timing (pre-wave vs. post-wave state) is a config setting recorded in the run hash.
- **Per-tick algorithm.** (1) The wave law computes proposed loads `S_i' = S_i + dS_i` into the next buffer (synchronous double buffer). (2) Each node accepts `clamp(S_i', -1, +1)`; the excess `e_i = S_i' - clamp(...)` is positive at the `+1` bound and negative at `-1` (opposite-sign flux is accepted automatically because it moves `S_i` away from the bound). (3) Out-of-bounds nodes are processed in ascending index order, redirecting `e_i` to capacity-available neighbors in ascending `C_ij` order, split by `1 / C_ij` weights, each neighbor capped at its remaining capacity. (4) Any remainder after a neighbor fills is re-split among the rest; if all direct neighbors are full, the residual cascades outward up to the bounded cap. (5) Residual left after the cap is written to the per-tick overflow-residual diagnostic; swap buffers.
- **Consequence.** Because `C_ij` rises with load, saturated regions are both capacity-limited and high-cost, so overflow naturally prefers low-load, low-cost paths — the "geodesic bending" behavior emerges from the same mechanism rather than a separate rule. The distinct weight functions are intentional: `w_ij proportional to 1 / C_ij^2` for wave dispersion and `1 / C_ij` for overflow splitting.

### Architecture

- Add `PhysicsSim/Modules/GraphLattice.cs` with a sparse topology (CSR-style edge arrays), node state vectors, dynamic edge costs, phase/wave state, and preallocated per-step scratch buffers. Keep `VecN` as the public vector type where practical; use flat `double[]` buffers in hot loops.
- Add `IWaveLaw` in `PhysicsSim/Laws/` that produces conservative edge fluxes or state tendencies. Prefer a flux/tendency contract that is conservative by construction. Complex-valued equations (for example nonlinear Schrodinger variants) store real/imaginary pairs explicitly.
- Add `IRoutingCostLaw` with deterministic `UpdateCosts(context, dt)`, positive finite cost output clamped to `[C_min, C_max]` (`C_min > 0`), named parameters, defaults, bounds, and instantaneous or relaxed update modes; costs are frozen for the duration of a tick's overflow pass.
- Add `OverflowRedistributor` with deterministic node ordering, cost-ordered neighbor selection, capacity-aware weighted splitting on the canonical load channel, bounded cascade limits, and residual diagnostics.
- Extend `SimConfig` / `SimRunner` with a module discriminator, for example `"module": "graphlattice"`, while keeping `"nbody"` behavior unchanged. Config selects laws by name and supplies parameter overrides; unknown names or invalid parameters fail validation.
- Reuse `FixedStepLoop` for deterministic step timing, `ConjugateGradient` for implicit diffusion/projection/linearized modes, `Fft` for temporal spectra and regular-lattice spectra, `SimResultFile` for scalar diagnostics tables, and `SimGraphBridge` for optional run registration. Add a module-specific binary snapshot/replay writer for per-node state, saturation, edge costs, and flux; keep deterministic seeded topology and initial conditions.

### Visualization plan (decoupled from the headless solver)

The simulation stays headless and deterministic. Rendering consumes a stable snapshot contract and never feeds back into the solver:

```text
GraphLatticeSnapshot
  tick, time, seed
  node state vectors x_i (D components)
  saturation S_i and dominant component
  edge routing costs C_ij
  edge fluxes (or a ranked top-flux list)
  diagnostics (conservation residual, overflow, active count)
```

Two consumption modes:

- **Replay:** a headless run writes snapshots at a configurable interval; the viewer opens the file for deterministic inspection and scrubbing.
- **Live:** the solver runs on a background task and publishes snapshots through a bounded ring buffer; rendering runs at a lower cadence than physics when needed and supports pause/step/resume.

The viewer must be a separate consumer (for example a dedicated Desktop viewer surface or standalone tool reading the same snapshot format), not code inside `SimRunner`.

#### Stage 1: Emergent 3D spatial embedding

- Derive viewport positions from live routing costs `C_ij`, not a fixed coordinate grid: treat each edge as a spring with rest length proportional to `C_ij` so compressed routing costs visibly pull regions together.
- Do **not** run full stress majorization from scratch every tick for 1,500-3,000 nodes. Start with a fixed or precomputed 3D projection for the MVP; add an incremental, warm-started spring/stress relaxation at a lower cadence than the physics step, with a bounded iteration budget per frame.
- Anchor a few low-load boundary nodes as landmarks, or apply a stable reference frame/procrustes alignment, so the cloud does not drift or spin away from the camera.
- Treat the embedding as a visualization projection, not simulation state; keep it out of solver conservation and determinism tests.

#### Stage 2: Dimensional channel mapping and level of detail

- Map node saturation magnitude to size and opacity. Near-zero vacuum nodes render tiny or nearly transparent; nodes approaching `+/-1` flare into bright solid cores so self-bounded wave clusters stand out.
- Map dominant internal dimension or signed component to color/hue (for example charge on a blue-to-gold diverging scale, phase to hue rotation, load to luminance).
- Render only the top 1-5% highest-flux edges as faint directional filaments or glow, not the full idle edge set.
- Add a live minimum-saturation threshold slider `S_min` (default near `0.05`) to cull inactive vacuum nodes. Use merged/batched WPF geometry or 2D sprite/point rendering; do not create one heavy 3D model per node or per edge.
- Support a bounded active-node budget and render cadence cap so thresholded views remain responsive.

#### Stage 3: Interactive inspection and dimensional filtering

- **Node probe:** clicking a node shows its exact `D`-component vector, signed sum/saturation, dominant component, and incoming/outgoing edge flux/costs.
- **Dimensional solo/mute:** toggle individual internal components on and off so one can inspect only the routing-cost compression field, charge/phase waves, or amplitude independently.
- **2D hyperplane/slice view:** provide a 2D slice for inspecting wave interference fringes without 3D occlusion; define the slice over the projected embedding or select nodes by component bands and document which semantics are used.
- **Playback controls:** pause, single-step, scrub, and tick-rate control for replay snapshots.
- **Per-frame performance target:** keep interactive updates bounded and degrade gracefully by reducing active nodes, edge count, or embedding updates per frame rather than blocking the UI thread.

### Anti-grid initialization and 4D-to-3D prototype

- Seed topologies as random geometric graphs or n-dimensional Poisson-disc/blue-noise graphs rather than a hypercube lattice, so neighbor directions are approximately isotropic and wavefronts do not form diamond/cube artifacts.
- Normalize symmetric edge weights smoothly by inverse routing cost (`w_ij proportional to 1/C_ij^2`) so dispersion is not biased toward particular edge directions.
- Use a synchronous double-buffered tick (`current` -> `next` -> swap) so update order never biases wave propagation. The overflow redistribution stage must still use a deterministic bounded cascade so simultaneous overflows do not lose or create load.
- First prototype: `D = 4` components `[0]` wave amplitude `A`, `[1]` momentum/phase `B`, `[2]` charge/polarity `Q`, and `[3]` the canonical scalar load channel (absorbs redirected overflow and re-radiates it as wave flux), with 1,500-3,000 nodes. Dynamic routing cost `C_ij` lives on edges, not in the node vector. Start headless; add the minimal viewer after conservation and tuning diagnostics are stable.
- First visual benchmark: inject two opposing wave packets toward the center of the cloud. Verify numerically whether they bend toward each other, collide, and either lock into an orbiting/oscillating bound pair or splash into smaller self-bounded clusters. Record the outcome rather than assuming it will occur.

### Pluggable wave equations and routing-cost laws

The wave equation and routing-cost law are experimental variables and must be tunable without code edits. Initial candidates:

- Wave laws: linear conservative graph wave (baseline), nonlinear local-potential wave (self-trapping/soliton tests), first-order edge-flux wave, and complex nonlinear Schrodinger-style wave for interference tests.
- Routing-cost laws: static cost (baseline), load-compressed cost approaching saturation, wave-modulated cost, and stateful relaxed cost with its own time constant.

Expose a registry of named law factories plus JSON parameter schemas. Every run records the resolved law names, parameter values, topology seed, and a law/config hash for reproducibility.

### Tuning and experiment harness

- Add a sweep runner accepting lists or ranges of parameter values for a wave law, a routing-cost law, and experiment settings; write one summary row per run.
- Provide canonical built-in topologies and experiments from the document:
  1. Soliton stability and eigenstates on 1D ring/chain and 2D lattice graphs.
  2. Geodesic bending: dense high-saturation cluster with a passing self-bounded packet, measuring deflection versus impact distance.
  3. Interferometer and non-local shortcut: two-arm graph with detector sub-graphs and an optional low-cost shortcut edge, measuring coincidence/anti-coincidence rate, interference visibility, and the effect of blocking or phase-shifting one arm.
- Record per-run metrics: total signed and absolute load, conservation residual, peak saturation, overflow volume and residual, cluster lifetime/stability score, spectral or eigenmode fit, deflection angle, detector counts, runtime, and seed; include per-step diagnostics in the run table.
- Verification tests cover directional blocking at `+1` and `-1`, opposite-sign acceptance, capacity-aware `1 - S_j` splitting, lowest-cost neighbor diversion, cascade ordering, isolated/full-graph saturation residual reporting with conservation error equal to the reported residual, `C_min` clamping, conservation to tight tolerance, bit-identical deterministic replay from the same seed, registry/config validation, analytic linear-wave checks, and unchanged N-body tests.

### Implementation phases

1. **Core lattice and conservation.** **[Done, Pass 68]** `GraphLatticeSystem`, sparse CSR topology, node vectors, canonical load channel, signed-load directional saturation, capacity-aware cascade redistribution, residual diagnostics, law interfaces/registries, `StaticCost`, frozen-per-tick costs, synchronous double-buffered tick, and the linear wave are implemented with tests for conservation, directional blocking, capacity splitting, diversion, cascade, and determinism.
2. **Law library, config, and anti-grid topology.** **[Done, Pass 69]** Wave/routing-cost laws, `"graphlattice"` config/module support, random-geometric and Poisson-disc seeded topologies with layout positions and connectivity repair, inverse-cost symmetric weighting, canonical chain/ring/square topologies, metadata/hash output, and per-step diagnostics are implemented and tested.
3. **Tuning harness and 4D prototype.** **[Done, Passes 69-70]** Sweep config/runner with summary metrics, spectral/eigenmode analysis, the three canonical experiments plus the D = 4 two-packet collision benchmark are implemented as reproducible presets with deterministic hashes/outcomes and smoke coverage; default-scale Release outcomes/timings are recorded in `Benchmark.md`.
4. **Snapshot pipeline and minimal viewer.** **[Done, Passes 69-70]** Headless binary snapshot/replay output (format v2 with topology/layout), configurable `snapshots.every` interval, immutable snapshot contract, live bounded-ring-buffer session with pause/single-step/resume, and the Desktop snapshot viewer (thresholded 3D point/sprite view, saturation size/opacity, dominant-component color, top-flux edge filaments, `S_min` slider, pause/step/scrub/tick rate, node probe, fixed/precomputed projection) are implemented and tested.
5. **Advanced visualization.** **[Done, Pass 70]** Incremental warm-started routing-cost embedding with low-load landmark anchoring and weak tethering, dimensional solo/mute component filtering, 2D orthographic XY slice over the projected embedding, top-flux edge-glow filaments, bounded active-node budget, and playback-cadence control are implemented and tested in the Desktop viewer.
6. **Optional graph integration.** **[Partial, Pass 68]** Graph-lattice run summaries, resolved law names/parameters, topology, config hash, and result path are recorded through `SimGraphBridge`; importing a real OPEN-LRD subgraph as topology remains deferred until synthetic graphs are stable.

### Open modeling choices

- The exact wave update equations and routing-cost constitutive laws are not specified and require iterative tuning; the plugin boundary is designed for that. The signed-sum bound above is the working saturation contract; if per-component bounds or a different conserved quantity are later desired, add them as explicit options and tests rather than changing the default silently.
- Graph topology for the first experiments is synthetic and seeded; importing real OPEN-LRD graph slices is deferred to Phase 6.
- Actual edge rewiring is deferred: the first model keeps fixed sparse adjacency with dynamic routing costs. Rewiring can be added later if the fixed-topology model proves useful.
- Visualization embedding and viewport rendering are projections only; solver tests and conservation guarantees must never depend on a particular 3D layout or viewer cadence.

## PhysicsSim noise and emergence experiment suite (complete, Pass 73)

Status: **implemented and verified in Pass 73 (2026-12-15)**. Adds deterministic noise injection and automatic emergence classification to the graph-lattice testbed without changing existing no-noise defaults or topology weights.

### Accepted decisions

- **Final topology set:** `triangular` 2D mesh (optional `periodic`), `cubic` 3D mesh (optional `periodic`), existing `square`, and exact Platonic skeletons `octahedron`, `dodecahedron`, and `icosahedron`. Triangle-faced `octahedron` and `icosahedron` optionally accept geodesic `frequency` subdivision (`4n²+2` and `10n²+2` nodes respectively); `dodecahedron` is exact-skeleton only (`frequency` absent or 1). Deterministic 2D/3D layout coordinates are retained for all new topologies.
- **Noise scope:** node-state noise is the default noise family; immediate edge/route-cost noise and spatially correlated noise are independently opt-in. Node-state noise supports `none`, `initial`, `perStep`, and `initial+perStep` modes, interval `every`, optional component mask, uniform/Gaussian distributions, signed-load clamping, and warm-up/ramp scheduling. Edge/route-cost noise supports multiplicative or additive uniform/Gaussian perturbations applied after the routing-cost law and before wave/overflow, clamped to `[CMin, CMax]`, frozen per tick, and never mutating topology base weights. Spatial correlation uses deterministic graph-diffusion smoothing over topology adjacency. Separate deterministic random streams root at the run seed; config hash and metadata record canonical noise settings.
- **Emergence analysis:** automatic conservative classification labels `stable-structure`, `traveling-front`, `cyclic`, `mixed`, and `none` using multi-criterion thresholds (cluster size + persistence; front speed + directionality + persistence; cycle spectral concentration + autocorrelation + minimum period/cycles; multiple qualifying categories fold to `mixed`). The analyzer also reports order-parameter baseline/precursor/emergence timing, cluster metrics, cycle metrics, and front metrics.
- **Trace policy:** per-step emergence trace CSV `<runName>.emergence.csv` is written only when classification is not `none`; sweep summary rows always include the classification and all emergence metrics. Headless results expose `EmergenceClassification` and `EmergenceTracePath`; `.meta.json` records classification, categories, trace file, resolved options, and metrics; config hash includes emergence options.
- **Sweep axes:** the sweep runner supports string and boolean axes (as well as existing numeric list/range axes) so topology kinds, periodic flags, noise settings, and emergence thresholds are sweepable. Numeric `GraphLatticeSweepAxis.Values` and `GraphLatticeSweepRow.AxisValues` remain compatible; `TextValues`/`AxisTextValues` carry the invariant text form for all axis types.

### Pass 73 implementation and verification

Implemented and verified with the default smoke suite (**633 passed, 0 failed**), `--scale-gate` (**635 passed, 0 failed**), Desktop.Tests (**95 passed, 0 failed**), and clean Debug/Release solution builds (0 warnings, 0 errors):

- `PhysicsSim/Core/GraphLatticeTopology.cs`: triangular 2D and cubic 3D meshes with optional periodic wrap and unit-spacing layout coordinates; exact octahedron/icosahedron/dodecahedron skeletons; geodesic subdivision with deterministic shared-vertex deduplication and layout positions.
- `PhysicsSim/Core/GraphLatticeNoise.cs` + `PhysicsSim/Modules/GraphLattice.cs`: noise option types/validation/canonical description; deterministic node-state, edge-cost, and graph-diffusion spatial-correlation streams; component masks, clamp, schedules, and constructor-time edge-noise skip.
- `PhysicsSim/Experiments/GraphLatticeAnalysis.cs` + `GraphLatticeEmergence.cs`: extended run metrics, emergence analyzer with per-step cluster/centroid/front observation and stable two-pass order parameter, FFT/autocorrelation cycle analysis, precursor timing, and conservative classification.
- `PhysicsSim/Headless/SimConfig.cs`, `GraphLatticeRunConfig.cs`, `SimRunner.cs`: emergence/noise DTO parsing and validation, config hash/metadata coverage, analyzer lifecycle and trace writer, conditional trace emission, and result fields.
- `PhysicsSim/Headless/GraphLatticeSweep.cs`: string/boolean axis parsing/application, typed text values, extended integer-path validation, and emergence summary columns/trace paths.
- `OPEN-LRD.SmokeTests/PhysicsSimGraphLatticeEmergenceTests.cs`: 7 new smoke tests covering new topology counts/layout/config validation, node-noise determinism/schedules/masks/clamp, edge-noise opt-in/clamp/base-weight stability, spatial-correlation smoothing, synthetic stable/front/cyclic/mixed/precursor analyzer cases, conditional headless trace/metadata/config-hash behavior, and typed sweep axes/validation/summary columns.

### Pass 74 implementation and verification (simulator refinements from the debate comparison)

Implemented and verified with the default smoke suite (**638 passed, 0 failed**), `--scale-gate` (**640 passed, 0 failed**), Desktop.Tests (**96 passed, 0 failed**), and clean Debug/Release solution builds (0 warnings, 0 errors):

- **Dynamic shortcut edges (ER=EPR analog from the debate).** New `GraphLatticeRewiringOptions` (`lattice.rewiring` in config): every `every` ticks the system appends up to `addPerPass` deterministic seeded shortcut edges (bounded by `maxAddedEdges`, configured `shortcutWeight`), rebuilds the active CSR topology, remaps frozen edge costs by endpoint pair, and recreates the solver contexts. `GraphLatticeSystem.Topology` now returns the active topology, `ShortcutEdgeCount`/`IsShortcutEdge` expose shortcuts, snapshots capture the active edge set, and the emergence analyzer clusters over the active adjacency. Config hash, metadata (`rewiring.shortcutEdges`, `lattice.activeEdges`), and sweep integer paths cover the new fields. Disabled by default; base topology weights never change.
- **Optional per-component saturation bound** (`lattice.componentBound`): `OverflowRedistributor` clamps non-canonical components to the bound and moves the excess into the canonical load channel before the ±1 signed-load clamp, so total load stays exactly conserved. Null default preserves the signed-sum-only contract.
- **Parallel wave application**: `ProposeWave` now computes per-node flux deltas in CSR order (partition-independent, bit-identical serial vs. parallel) and runs on `Parallel.For` when the node count reaches `lattice.parallelWaveThreshold` (default 8192, in the config hash).
- **Quantum-lattice saturation cap**: `QuantumLatticeSystem` accepts an optional `saturationCap` on `|psi_i|^2`; after each Strang step the excess probability is redistributed capacity-proportionally, conserving the norm modulo the reported `LastSaturationResidual` (never silently dropped).
- **Viewer emergence overlay**: `GraphLatticeViewerViewModel` loads the sibling `<run>.emergence.csv` trace and `<run>.meta.json` classification when opening a `<run>.snapshots.bin` replay and shows a per-frame `emergence: <class> | clusters N | order ... | front ...` readout next to the frame status (new `EmergenceStatusText`/`EmergenceClassification` bindings in `GraphLatticeViewerWindow.xaml`).
- **Tests**: `OPEN-LRD.SmokeTests/PhysicsSimGraphLatticeRefinementTests.cs` (5 tests: rewiring determinism/bounds/conservation/snapshot/config/metadata/validation, component-bound clamp and conservation, parallel-vs-serial bit-identity, quantum saturation bounds/norm/residual/determinism, and a noise×topology emergence sweep with rewiring) plus 1 Desktop viewer overlay test. A manual 9-run sweep (square/triangular/icosahedron × noise amplitude 0/0.02/0.08, gaussian spatially correlated, nonlinear wave, rewiring on) classified the quiet runs `none`, the 0.02 runs `none` with a precursor step, and the 0.08 runs `stable-structure` with a persistent ~0.6 largest-cluster fraction and a written trace file; conservation residuals stayed at ~1e-15.

## PhysicsSim Phase 3 approvals (accepted 2026-12-15, Pass 75)

Source: `.plans/PhysicsSim.md` Phase 3 ("each needs separate approval") plus the accepted recommendations from the 2026-12-15 plan-vs-debate review. Each module gets its **own** implementation pass; nothing below is started yet.

| ID | Module | Decision | Blocks |
|---|---|---|---|
| PS3-SP | Non-linear spacetime (`module: "spacetime"`) | **Accepted — implement first.** Metric from a law-node expression via `ExpressionParser` (same pattern as `ExpressionPairLaw`), with built-in fallback labels `"Minkowski"`/`"Schwarzschild"` delegating to `CurvedSpacetime` (`SpacetimeMetric`, metrics, `ChristoffelSymbols` by finite differences, `IntegrateGeodesic`, `MetricInterval`). Test geodesics integrated inside `FixedStepLoop`. Acceptance tests: metric interval invariant along geodesics, Schwarzschild circular-orbit radius, perihelion precession vs analytic `6πGM/(c²a(1−e²))`, Kretschmann scalar at the horizon. One Release benchmark in `Benchmark.md`. | PhysicsSim Phase 3 |
| PS3-RB | Rigid bodies, 3D (`module: "rigidbody"`) | **Accepted — second.** Convex bodies only (sphere/box/capsule) with analytic inertia tensors; bounded sequential-impulse contact solver; restitution/friction as config parameters; seeded deterministic poses. Tests: angular momentum conservation without external torque, energy within restitution bound, single-sphere bounce, two-box stack settling. | PhysicsSim Phase 3 |
| PS3-GW | Grid fields/waves (`module: "gridwave"`) | **Accepted — narrow scope.** Regular 2D/3D grid spectral/finite-difference wave module as a comparison baseline to the graph lattice (not a general PDE framework); FFT diagnostics via `Fft`; periodic/Dirichlet boundary config. Tests: analytic plane-wave phase speed on the grid, per-step energy conservation. | PhysicsSim Phase 3 |
| PS3-FL | Fluids (SPH) / soft bodies | **Deferred.** Revisit after PS3-SP and PS3-RB land. If ever approved: 2D weakly-compressible SPH, few hundred particles, fixed neighbor cap, dam-break sanity test. | PhysicsSim Phase 3 |
| PS3-SK | SimSkills tool-path scope | **Accepted (Pass 75, implemented).** All PhysicsSim modules run through `SimSkills.RunSimulation`/`ReadResultSummary` — `nbody` with built-in pair laws, and `graphlattice` plus future `spacetime`/`rigidbody`/`gridwave` with registry laws. Only `graphDir` configs and nbody custom law labels are refused (host-graph protection, R-17/R-10 unchanged). Fixed output root, plain config names, and result-path containment unchanged. `Generator` sim-item guard and prompt now say "physics simulation configuration"; C9 sim-item check is module-aware. | Steps 2.2, 2.6; PS3-* |

Standing constraints pinned in every PS3 row: zero NuGet, no `unsafe`, warnings-as-errors + XML docs on public members, headless `--sim` JSON config with `SimConfig` validation, CSV/binary results via `SimResultFile`, config hash + `.meta.json`, summaries-only `SimGraphBridge` registration (store format unchanged), deterministic seeded bit-identical replay, smoke coverage via explicit `OPEN-LRD.SmokeTests.csproj` includes + `Program.cs` registration, and each module as its own sibling `Modules/*.cs` sharing only `VecN`, `Integrators`, `Solvers`, `SimConfig`/`SimRunner`, `SimGraphBridge` — `NBodySystem` and the graph lattice stay untouched.

## PhysicsSim simulator review findings (2026-12-15)

Source: a code-level comparison of the current `PhysicsSim` sources against `CurrentPlan.md`/`CurrentPlan_2.md` and the text of `.plans/Quantum Fields Debate - Google Gemini.html.pdf` (extracted locally), with numeric probes built against `OPEN-LRD`. The debate's computational-model section maps closely onto the implemented testbed (node state vectors, local saturation bound, dynamic routing cost, conservative splash, the three proposed experiments, CSR/deterministic/parallel execution, and the viewer). The findings below are where the implementation diverges from the physics intent or from its own documented behavior.

| ID | Finding | Evidence | Severity | Status |
|---|---|---|---|---|
| PS-R1 | `complex-nls` applied the Laplacian gradient to re and im independently; no Schrodinger-like phase coupling | A purely real ring state stayed exactly real after a step (max \|im\| = 0) instead of developing a phase | High | **Fixed 2026-12-15:** flux now realizes `d re/dt = +L im`, `d im/dt = -L re`; new analytic ring-dispersion smoke test (one-step response, 200-step rotation, O(dt^2) phase error) |
| PS-R2 | The graph-lattice "wave" laws are first-order gradient flows, not oscillatory waves; there is no velocity/conjugate-momentum state | Linear-law squared norm on an 8-ring decays 1.0 -> 0.458 -> 0.305 -> 0.241 -> 0.206 over 40 steps | High | **Fixed 2026-12-15:** new `second-order` wave law with (u, v) component pairs and position-Verlet `v' = v - dt L (u + dt v / 2)`, `u' = u + dt (v + v') / 2`; a new `ILocalUpdateWaveLaw` stage lets the solver apply the position half after the edge transfers, and a mean-velocity gauge keeps every component sum exact. Ring test checks the one-step response, the exact 20-step discrete solution, the conserved invariant `V^2 + omegaD^2 U^2`, and O(dt^2) convergence against the exact solution |
| PS-R3 | No stability/CFL bound on `dt` | `dt = 2.0` on a ring grows squared norm 1e-4 -> 3.776 in 15 steps; config only checks `dt > 0` | High | **Fixed 2026-12-16:** `IWaveStabilityLaw` declares per-law CFL rules (linear `dt*rate*lambdaMax<2`, second-order `dt*sqrt(rate*lambdaMax)<2`, nonlinear/NLS/first-order state-dependent mobility bounds); `GraphLatticeStability` estimates the normalized weighted Laplacian spectral radius by deterministic power iteration (fast Gershgorin shortcut bound 2 for steps safely inside the limit). `GraphLatticeSystem.Step`/`Simulate` reject unstable steps with `SimulationException` before state changes and revalidate dynamic weights; `SimConfig.Parse` rejects unstable configs with `SimConfigException`. Tests cover ring/linear boundary, triangle tight spectral radius, second-order, nonlinear, NLS, and config validation |
| PS-R4 | Rewiring drops layout coordinates | Layout dimension 2 -> 0 after one rewiring pass, snapshot layout dimension 0; no test covers it | Medium | **Fixed 2026-12-15:** topology rebuilds during rewiring and shortcut pruning retain `LayoutDimension` and cloned layout positions; regression test checks active topology and snapshot layout after rewiring |
| PS-R5 | Overflow can lose load at the cascade cap or when the graph is full | Residual is reported but not conserved (already documented as the accepted limitation) | Medium | **Fixed 2026-12-15:** `OverflowRedistributor` stores unabsorbable residual per origin node in a pending accumulator, reports it via `OverflowStats.PendingResidual`/`PendingResidual`, and re-injects it into available capacity before the next redistribution; surviving topology rebuilds copy pending residual. `ConservationError` now measures state plus pending residual; diagnostics add `pendingResidual`. Regression tests cover hop-cap carry, absorption after capacity frees, and a saturated triangle |
| PS-R6 | `QuantumLatticeSystem` is not wired into config/headless and has no multi-particle state | Referenced only by tests; `SimConfig` accepts `nbody`/`graphlattice`; Born sampling has no collapse or entanglement | Medium | Open: add a quantum module path and a two-site tensor state for entanglement experiments (deferred for this pass) |
| PS-R7 | Rewiring is uniform-random and irreversible | Random node pairs, no pruning, no correlation with wave or entanglement structure | Medium | **Fixed 2026-12-15 (spreading proximity corrected 2026-12-16):** `ShortcutAffinity { Mode, Strength }` on `IWaveLaw`/`IRoutingCostLaw` (neutral default); `lattice.rewiring.correlation` (`uniform`/`cluster`/`spread`), `forceWeight`, `energyWeight`, `pruneThreshold`, `maxAgeTicks`; clustering links high-energy/force pairs, spreading links high-energy nodes to **nearby low-energy** nodes using normalized energy plus distance, uniform preserves the prior seeded sequence; age-averaged flux and age pruning free slots without touching base edges; config hash, metadata, and determinism covered by tests |
| PS-R8 | Geodesic deflection scaling is not asserted | Test only checks a finite angle and that a different impact distance changes the outcome label | Low | **Fixed 2026-12-15:** geodesic-bending preset seeds a right-moving velocity partner for `SecondOrderWaveLaw` packets; `TestGeodesicExperiment` asserts nonzero deflection, smaller deflection at larger impact (6 vs 8), and inverse-impact scaling (`deflection * impact` within 10%) |
| PS-R9 | No quadratic-energy/norm diagnostic; conservation is measured on the signed total load only | A zero-sum dipole can lose all its energy while `TotalLoad` stays exactly zero | Medium | **Fixed 2026-12-15:** `IWaveEnergyLaw` provides full discrete energy and per-node shares (linear, nonlinear-local-potential, complex-nls, second-order); `GraphLatticeDiagnostics` adds `NormSquared` (always) and `WaveEnergy` (NaN when the law defines none), plus `pendingResidual`; diagnostics CSV columns, metrics (`FinalNormSquared`, `FinalWaveEnergy`, `MaxAbsolutePendingResidual`), and snapshot-read norm are wired and tested |
| PS-R10 | CG solves the squared normal equations unpreconditioned | Condition number squared; failure throws; iteration cap is a heuristic | Low | **Fixed 2026-12-15:** quantum Crank-Nicolson solves the real 2N block system directly with new `BiConjugateGradientStabilized` (BiCGSTAB) instead of squared normal equations; solver and quantum unitarity/convergence tests added |

Deliberate deviations retained (not defects): dispersion weights use `1/C^2` while overflow splitting uses `1/C` (documented as intentional), and the saturation bound is the signed sum with an optional per-component bound. `NBodySystem` was not flagged (velocity Verlet, energy/momentum diagnostics, cutoff modes). The Phase 3 modules above stay approved but unimplemented; nothing in this review changes those designs.

### Review refinement implementation and verification (2026-12-15/16)

Implemented PS-R3 through PS-R10 with PS-R6 deferred for this pass; verified with the default smoke suite (**647 passed, 0 failed**), `--scale-gate` (**649 passed, 0 failed**), Desktop.Tests (**96 passed, 0 failed**), and clean Debug/Release solution builds (0 warnings, 0 errors).

- PS-R3 (2026-12-16): `IWaveStabilityLaw` plus `GraphLatticeStability` spectral-radius estimator/validation in `PhysicsSim/Laws/WaveLaw.cs`; per-step validation in `GraphLatticeSystem.Step`/`Simulate` and config validation in `SimConfig.Parse`; new `TestStabilityBound` smoke test.

- `PhysicsSim/Core/GraphLatticeRewiring.cs`: `GraphLatticeShortcutMode`, `ShortcutAffinity`, and correlation/pruning fields on `GraphLatticeRewiringOptions`.
- `PhysicsSim/Laws/WaveLaw.cs` + `RoutingCostLaw.cs`: neutral `ShortcutAffinity` on the law interfaces, `IWaveEnergyLaw`, and full discrete wave energy for linear, nonlinear-local-potential, complex-nls, and second-order laws.
- `PhysicsSim/Modules/GraphLattice.cs`: layout-preserving topology rebuilds, force/energy-correlated shortcut selection with layout or BFS distances, age-averaged flux and age pruning, pending residual carried through topology rebuilds, and `NormSquared`/`WaveEnergy`/`PendingResidual` diagnostics.
- `PhysicsSim/Core/OverflowRedistributor.cs`: per-node pending residual carry-forward and absorption into available capacity on the next pass.
- `PhysicsSim/Numerics/Solvers.cs` + `Modules/QuantumLattice.cs`: direct real 2N block CN solve via `BiConjugateGradientStabilized`.
- `PhysicsSim/Experiments/GraphLatticeExperiments.cs` + `Headless/SimConfig.cs` + `GraphLatticeRunConfig.cs` + `SimRunner.cs` + `Analysis`: correlated-rewiring config/hash/metadata, energy/norm CSV columns and metrics, second-order packet velocity seeding, and snapshot-read norm.
- Tests in `PhysicsSimGraphLatticeRefinementTests.cs` (layout preservation, residual carry conservation, correlated shortcuts/pruning/config, energy/norm diagnostics, direct solver/unitarity) and `PhysicsSimGraphLatticePhase3Tests.cs` (inverse-impact deflection scaling).

### PS-R7 shortcut-correlation design (proposed 2026-12-15)

Grounded in what the graph lattice already computes: the active laws produce a per-node net wave force `F_i = sum_j w_ij (x_j - x_i) = -(L x)_i` and the PS-R9 diagnostic will expose per-node energy density (second-order `0.5 v^2` kinetic plus `0.5 sum_j w_ij (u_i - u_j)^2` potential; linear/nonlinear/NLS component or pair norms). The recommendation is to derive shortcut propensity from that force term and give each acting law a signed affinity (clustering = gravity-like, spreading = radiation-pressure-like):

1. **Signed affinity on the acting law.** Add a small shared descriptor `ShortcutAffinity { Mode: Uniform | Clustering | Spreading, Strength }` to `IWaveLaw` and `IRoutingCostLaw` (reusable by `PairLaw` in N-body later). Built-ins default to neutral/uniform so existing outputs are bit-identical; config override `rewiring.correlation` (`uniform`/`cluster`/`spread`) plus `forceWeight`/`energyWeight` makes the behavior testable without waiting for a new law.
2. **Clustering selection (affinity > 0).** Pick seed `a` with probability proportional to energy/force among active nodes; link to the unlinked node `b` maximizing endpoint-energy overlap and proximity (`min(E_a, E_b) * proximity`, layout distance when available else graph distance). Shortcuts bind hot neighborhoods into high-energy clusters.
3. **Spreading selection (affinity < 0).** Pick seed `a` weighted by energy/load; link to a nearby unlinked node `b` with low energy, scoring normalized energy plus normalized distance (so a nearby low-energy node beats a distant zero-energy node). The shortcut gives excess pressure a local low-resistance escape path and flattens the distribution.
4. **Neutral (affinity = 0).** Keep the current uniform seeded draw, preserving the existing rewiring sequence and tests.
5. **Decay/pruning.** Each shortcut tracks an age-averaged activity (flux magnitude or endpoint energy). Before adding each pass, expire shortcuts below `pruneThreshold` or older than `maxAgeTicks` and free their slots; base edges are never removed, the cap stays enforced, and the base layout is preserved (PS-R4).
6. **Determinism and integration.** Use the existing seeded `rewiringRandom` for weighted sampling and tie-breaks only; node/edge order is deterministic; config hash, metadata, and snapshots cover the new correlation/pruning fields.
7. **Acceptance tests.** Cluster rule links high-energy pairs and raises linked-pair energy / largest-cluster fraction over the uniform baseline; spread rule links high-to-low nearby pairs (not the most distant low-energy node) and lowers load/energy variance (or Gini) over uniform; neutral reproduces the previous seeded edge sequence; pruning removes inactive shortcuts and respects the cap; replay is bit-identical; rewiring does not perturb conservation or the energy diagnostic except through changed dynamics.

## Live reasoning visualizer (Pass 78 complete; follow-ups open)

Pass 78 (2026-12-16) completed the interactive live reasoning visualizer through four slices: shared candidate-distribution math and `TokenStepSession` stepping/branching (deterministic seed+history sampling, forced commits, copy-on-write KV fork/activate/discard, OutputGate/stop/repetition/context-full parity, pool-capacity precheck, per-token logit bias and suppression controls with one-step or persistent consumption); single-step `StepIntervention`/`StepTrace` hooks (attention/MLP layer scales, per-query-head gates, post-attention/post-MLP residual vectors, normalized embedding-row directions, residual/head norms, and opt-in per-head attention top-position/entropy capture for contiguous fp32/int8 and paged caches); Desktop live-session DTO/service API with model-exclusivity and maintenance guards; and Visualizer Mode 4 with the Live Reasoning tab (prompt/settings, stepping, candidate force/preview, probability controls, branch controls, intervention controls, trace rows), live 3D layout (prompt/current token, history chain, candidate ring sized by probability, tail node, preview styling, inactive branch lanes), inspector summary details, and snapshot-independent opening. Verification: smoke **667 passed**, Desktop.Tests **102 passed**; Debug/Release solution builds and the standalone `RCBench`/`LogitCheck`/`ModelConverter` builds are clean; `--scale-gate` was not re-run.

Remaining follow-ups (not yet implemented or not yet verified):

1. **Real-model and full-store validation.** No automated test runs live stepping against a real `.a12` model (Desktop live sessions use mocks; engine tests use small synthetic models), and no manual Windows UI pass has exercised Mode 4 with the real model or a loaded large `.Storage` store. Measure per-token latency, prefill responsiveness, and software-renderer UI frame behavior, especially with long prompts and contexts.
2. **Manual UI acceptance at real model dimensions.** Exercise the layer selector, head-gate list (Phi-4-mini has 32 layers × 24 query heads), residual-token controls, attention capture, and trace rows on real dimensions; long-context attention-capture cost is diagnostic and only one layer is captured per step, but offline timing is unmeasured.
3. **Session persistence and replay.** Live reasoning state is memory-only; closing the Visualizer discards the session, and there is no export/import of prompts, branches, committed tokens, staged interventions, token controls, per-step traces, or a deterministic replay artifact.
4. **Branch tooling beyond current limits.** The UI exposes fork/activate/discard, preview/adopt/discard, and inactive branch lanes capped at 8 rendered lanes (default session branch limit 16). Branch merge/diff views, a full branch-tree navigator, undo/backtrack beyond copy-and-switch preview, and configurable lane/branch budgets remain open.
5. **Candidate distribution search and live sampling reconfiguration.** The service snapshot exposes top-K candidates for the panel and 3D view; a searchable or paged full-vocabulary ranked candidate list is not yet surfaced in the UI. Temperature/top-p/top-K values are read when starting or resetting a session; the engine session has `ConfigureSampling` (rebuilds from stored logits without a forward pass), but live service/UI reconfiguration after session start is not wired.
6. **Persistent weight/LoRA edits.** Implemented controls are step-scoped: per-token logit bias/suppression, attention/MLP layer scales, per-query-head gates, and residual steering vectors applied to one forward pass (or persistent until cleared for interventions/token controls). Permanent int8 `QMat`/embedding edits, saved LoRA adapters, or cross-layer weight-path editing remain future work.
7. **Real tokenizer/template/gate combinations.** OutputGate, stop-token/stop-sequence, repetition, and context-full behavior are covered at engine level with small models and via service wiring; real tokenizer/template combinations and OutputGate interactions in manual UI runs remain to be exercised.

## Remaining order of work

1. C10 sampling pilot, LR sweep, 2048-token measurement, full training, and evaluation.
2. Step 8 full-scale Visualizer work (including live-reasoning real-model/manual validation and the follow-ups above).
3. Step 6 residual entity cleanup.
4. Step 9 manual live trust-path run when the gateway and Windows UI are available.
5. ~~HardInspector deferred decoders/benchmark~~ **[Done 2026-12-11]** (the shared-format migration, initial HardInspector, safetensors deep stats, IQ/TQ/MXFP4/NVFP4 decoders with golden fixtures, deep-scan benchmark, and the sphere-first Visualizer/collision layout are complete).
6. Optional code-format follow-up for fenced Python blocks; the live comparison is complete and DPO is not triggered.
7. ~~PhysicsSim graph-lattice optional Phase 6 real-graph topology import~~ **[Done, Pass 71]** (all graph-lattice phases, viewer/visualization, benchmark record, and real-graph import are complete).
8. PhysicsSim Phase 3 modules in accepted order: **PS3-SP spacetime → PS3-RB rigid bodies → PS3-GW grid waves**; PS3-FL fluids deferred (designs accepted in Pass 75, above).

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
| GL1-GL2 | Graph-lattice core and Phase 2 | Complete in Passes 68-69: topology/layout positions, conservative wave/routing laws, directional overflow cascade/residual diagnostics, graphlattice config/runner/hash/metadata, random-geometric/Poisson-disc/canonical topologies, graph-bridge registration; 35 new smoke tests total (smoke 614 / scale-gate 616) |
| GL3 | Graph-lattice tuning/experiments and 4D prototype | Complete in Passes 69-70: analysis metrics, FFT spectrum/eigenmode fit, four canonical presets incl. D=4 two-packet collision, JSON sweep runner + summary CSV, and Release default-scale outcomes/timings recorded in `Benchmark.md` |
| GL4-GL5 | Snapshot viewer and advanced visualization | Complete in Passes 69-70: headless binary v2 snapshot/replay + live ring buffer; Desktop viewer with replay playback/scrub/probe, S_min, top-flux edges, fixed and routing-cost spring embedding + landmark anchors, solo/mute component mask, 2D XY slice, active-node budget, tick-rate control; smoke 617 / scale-gate 619 / Desktop.Tests 95 |
| GL6 | Optional real-graph topology import | Complete in Pass 71: bounded deterministic real OPEN-LRD subgraph import with node/edge mapping, filters/caps, summed edge weights/provenance, and existing-core or deterministic BFS fallback layout coordinates; smoke 621 / scale-gate 623 / Desktop.Tests 95 |
| GL7 | Noise and emergence experiment suite | Complete in Pass 73: triangular/cubic/Platonic/geodesic topologies, deterministic node/edge/spatial noise, emergence classification/traces/metadata, and typed string/boolean sweep axes; 7 new smoke tests (smoke 633 / scale-gate 635 / Desktop.Tests 95) |
| GL8 | Simulator refinements from the debate comparison | Complete in Pass 74: dynamic shortcut-edge rewiring, optional component-bound saturation, parallel wave pass (bit-identical), quantum saturation cap, viewer emergence overlay; 5 new smoke tests + 1 Desktop test (smoke 638 / scale-gate 640 / Desktop.Tests 96) |
| PS3 | PhysicsSim Phase 3 modules | Designs accepted in Pass 75 (spacetime first, rigid bodies second, narrow grid-wave, fluids deferred; SimSkills opened to all modules); implementation not started — next PhysicsSim work |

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
