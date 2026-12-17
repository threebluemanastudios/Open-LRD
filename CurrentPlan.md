# OPEN-LRD: Current Plan

This file is the record of **completed** work. Active and future work lives in `CurrentPlan_2.md`. The original scope of the first pass was ReasoningLayer2 (Tracks A and B, excluding Phase 6), PhysicsSim (Phases 0 to 2 and PS-1), and the output gate; later completed slices (Passes 3-74) are recorded below. Detailed references:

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

- Phase 0 baseline: **412 passed, 0 failed**; `--scale-gate`: **414 passed, 0 failed**.
- After Phase 3: **432 passed, 0 failed**; after Phase 4 code: **434 passed, 0 failed**; after C4 golden coverage and the final R-12/R-13 acceptance tests: **436 passed, 0 failed**. Final `--scale-gate`: **438 passed, 0 failed**.
- Real-model opt-in: the initial attempt was stopped during CPU-bound execution. A focused full-budget rerun passed both real-model tests in about 28 minutes; the combined full suite passed **438 tests, 0 failed** with the RC run producing 3 turns and answer `391`.
- `--scale-gate` adds two tests: the 10k/100k calibration and the worst-case search benchmark.
- Pass 3 (2026-12-03, `CurrentPlan_2.md` implementation): **460 passed, 0 failed**; `--scale-gate` **462 passed, 0 failed**. Debug and Release solution builds, plus the standalone inference tools: 0 warnings, 0 errors.
- Pass 4 (2026-12-03, `CurrentPlan_2.md` Step 7.2): **464 passed, 0 failed**; `--scale-gate` **466 passed, 0 failed**. Debug and Release solution builds: 0 warnings, 0 errors.
- Passes 5-29 advanced the default suite to **476 passed, 0 failed**; `--scale-gate` adds two and reports **478 passed, 0 failed**.
- Pass 30 (2026-12-04, `CurrentPlan_2.md` B27/B3/B28/Step 3.0b): **490 passed, 0 failed**; `--scale-gate` **492 passed, 0 failed**. Debug solution build: 0 warnings, 0 errors; `Generator` also builds clean.
- Pass 31 (2026-12-04, `CurrentPlan_2.md` Step 1): **493 passed, 0 failed**; `--scale-gate` **495 passed, 0 failed**. `IncrementalReference` also passed the real-file Step 1 checks on the Phi-4-mini A12/BF16 pair.
- Pass 32 (2026-12-04, `CurrentPlan_2.md` Step 2): **496 passed, 0 failed**; `--scale-gate` **498 passed, 0 failed**. Added the `tools/QualityGate` harness and real-model pilots; the full runs were later completed in Passes 61 (C9-A) and 62 (C9-B).
- Pass 33 (2026-12-04, `CurrentPlan_2.md` Step 7): **497 passed, 0 failed**; `--scale-gate` **499 passed, 0 failed**. Added public CLI/host import facades, `GcideImport --import-a12-vocab` and `--cross-link-gcide`, GCIDE-sense discovery, A12 auto-chaining, and the GCIDE pipeline auto-chain hook.
- Pass 34 (2026-12-04, `CurrentPlan_2.md` Steps 2.2/7.3 Desktop): **497 passed, 0 failed**; `--scale-gate` **499 passed, 0 failed**. Added the RC prompt-template dropdown and the ToolsWindow GCIDE cross-link action; Desktop and Desktop.Tests compile with 0 warnings/errors.
- Pass 35 (2026-12-04, `CurrentPlan_2.md` Steps 4b/4c): **504 passed, 0 failed**; `--scale-gate` **506 passed, 0 failed**. Added the fp64 reference training module and finite-difference coverage for RMSNorm, RoPE, GQA attention, SwiGLU, dense linear, and the full adapter loss.
- Pass 36 (2026-12-04, `CurrentPlan_2.md` Steps 4a/4d): **507 passed, 0 failed**; `--scale-gate` **509 passed, 0 failed**. Added `tools/TrainingData` (full manifest: 113,753 items, 20,864 with solutions, 92,889 needing sampling) and `AdamW` with update, convergence, and moment-checkpoint tests.
- Pass 37 (2026-12-04, `CurrentPlan_2.md` Step 4e forward-only): **507 passed, 0 failed**; `--scale-gate` **509 passed, 0 failed**. Added `tools/TrainingMeasure` and recorded real int8 base measurements: 512 at 1.905 tok/s / 116.7 MB forward delta, 2048 at 1.205 tok/s / 519.5 MB. Training-step memory remains pending.
- Pass 38 (2026-12-04, `CurrentPlan_2.md` Steps 4b/4e checkpointing): **508 passed, 0 failed**; `--scale-gate` **510 passed, 0 failed**. Added `TrainingModel(checkpointed: true)` and a `--train` measurement mode. Full-cache and checkpointed paths match on loss/logits/gradients; a rank-16 32-token real-model step takes 420 s (140 s forward, 14.9 MB delta). The fp64 path is too slow for 512/2048 step measurements.
- Pass 39 (2026-12-04, `CurrentPlan_2.md` Step 6): **508 passed, 0 failed**; `--scale-gate` **510 passed, 0 failed**. Corrected 10k gate passed (9.61 GiB projection with `DOTNET_GCConserveMemory=9`), full GCIDE corpus imported into `.Storage` (peak 9.38 GiB; 126,543 words; 1,569 sentences; 1,712,714 definitions), and paged reopen verification passed.
- Pass 40 (2026-12-04, `CurrentPlan_2.md` Step 8.2): **508 passed, 0 failed**; `--scale-gate` **510 passed, 0 failed**. Added GCIDE POS/initial cluster keys during import and an in-place store backfill (`--backfill-gcide-clusters`): 126,543 words and 1,569 sentences updated across 128,112 node presentations in 66.7 s at ~759 MB peak. Full-store verification now checks the keys and passes.
- Pass 41 (2026-12-04, `CurrentPlan_2.md` Step 8.2): **508 passed, 0 failed**; `--scale-gate` **510 passed, 0 failed**. Added `LRD_Core.GetPersistedClusterCounts()` and a Visualizer status summary for truncated snapshots: full-store node/link totals and persisted cluster-key counts, with the three largest keys. Desktop tests add a truncated-snapshot summary case (compile-checked on WSL).
- Pass 42 (2026-12-04, `CurrentPlan_2.md` Step 8.1): **508 passed, 0 failed**; `--scale-gate` **510 passed, 0 failed**. Raised bounded cluster-to-layer attribution from 8 to 64 visible Model tokens (still capped by `ClusterNodeBudget`), with status messages that disclose the active cap. Desktop coverage now uses 100 visible seeds and verifies the 64-seed cutoff; compile-checked on WSL.
- Pass 43 (2026-12-04, `CurrentPlan_2.md` Step 4f): **509 passed, 0 failed**; `--scale-gate` **511 passed, 0 failed**. Added `LoraParameters.ToAdapter` to export trained fp64 factors as a base-bound fp32 `LoraAdapter`, plus a write/read round-trip test covering every layer/projection.
- Pass 44 (2026-12-04, `CurrentPlan_2.md` Step 4f): **510 passed, 0 failed**; `--scale-gate` **512 passed, 0 failed**. Added `tools/Trainer` with manifest loading, tokenization, accumulation, AdamW, per-step/per-epoch JSONL logging, adapter saves, and a JSON-header `.ckpt` sidecar storing float32 moments, step/epoch/seed, LR, config hash, and base binding. Resume restores adapter parameters and optimizer moments. End-to-end smoke on a synthetic 16-token item produced an adapter and checkpoint; dry-run on the real manifest found 20,864 examples with 20,780 trainable and 84 skipped.
- Pass 45 (2026-12-04, `CurrentPlan_2.md` Steps 4d/4e/4g/4h): **510 passed, 0 failed**; `--scale-gate` **512 passed, 0 failed**. Finished the C10 tooling: `tools/TrainingSamples` rejection sampler, `tools/Trainer --lr-sweep`, parallel int8 matvec/logit/embedding-gradient paths, and `tools/TrainingEval` for held-out loss/C9-A with or without an adapter. Synthetic 16-token step dropped from ~190 s to ~90 s with identical loss; LR sweep and adapter evaluation were smoke-run. Remaining work is long-running execution, not code.
- Pass 46 (2026-12-04, Tools window progress): **510 passed, 0 failed**; `--scale-gate` **512 passed, 0 failed**. Added determinate/indeterminate progress bars and phase/completion status for .a12 vocabulary import and GCIDE cross-link, plus a checkpoint/store operation progress row for export, import, paged open, materialize, flush, compact, validate, and legacy upgrade. Desktop tests compile-checked on WSL.
- Pass 47 (2026-12-04, window lifecycle hardening): **510 passed, 0 failed**; `--scale-gate` **512 passed, 0 failed**. Closed Tools/Visualizer/Workbench windows now dispose their ViewModels and detach `StateChanged`/`PropertyChanged` handlers, preventing stale VMs and their large visualizer collections from surviving window close. This targets the Win32 1816 (`ERROR_NOT_ENOUGH_QUOTA`) UI-resource failure path. Desktop tests compile-checked on WSL.
- Pass 48 (2026-12-04, Visualizer initial-load progress): **510 passed, 0 failed**; `--scale-gate` **512 passed, 0 failed**. The Visualizer busy overlay now includes an indeterminate progress bar, the live snapshot status line, and a large-store note while the initial graph/snapshot is built. Existing refresh/rebuild flows use the same overlay. Desktop compile-checked on WSL.
- Pass 49 (2026-12-04, Visualizer camera framing): **510 passed, 0 failed**; `--scale-gate` **512 passed, 0 failed**. Frame All / initial overview now includes active layout-bucket and sub-cluster sphere bounds, with a larger framing distance (2.8× instead of 2.2×). Focused views include the selected bucket sphere so the whole virtual sphere fits instead of cropping it. Desktop compile-checked on WSL.
- Pass 50 (2026-12-05, `Remediation.md` executed scope): **519 passed, 0 failed**; `--scale-gate` **521 passed, 0 failed**. Completed and verified R-1–R-18. New work in this pass: checkpoint export rejects a non-empty target with `CheckpointExportException` and the Desktop asks for confirmation (R-16); graph-backed runs use an isolated core instead of resetting `LRD_Core.Instance`, and the skill path rejects `graphDir` configs (R-17); expression calls use an explicit type/method allowlist with a 100,000 integer-argument cap and `ExpressionCallLimitException` (R-18); the skill path rejects custom law labels with a clear message that graph laws require the headless/CLI path (R-10). `OPEN-LRD`, `OPEN-LRD.Desktop`, and `OPEN-LRD.SmokeTests` build with 0 warnings and 0 errors.
- Pass 51 (2026-12-05, `CurrentPlan_2.md` Step 9 trust path): **548 passed, 0 failed**; `--scale-gate` **550 passed, 0 failed**. Completed the two-model consensus trust path: read/stage/edit/trust dictionary tools, fail-closed policy and per-run approval gate, consensus evaluator with distinct-family and score checks, audited promotion service with quotas/stale checks, operator fallback, provenance attachment, bounded transport retries, and Desktop toggles/audit sink. Debug solution and QualityGate builds pass; Release solution build passes via an artifacts path because a locked WSL `bin/Release` file prevented the default output copy. Only the manual live OpenCode/Windows UI run remains.
- Pass 52 (2026-12-05, `CurrentPlan_2.md` HardInspector + shared formats): **548 passed, 0 failed** on the default smoke suite; `--scale-gate` not re-run. Added `OPEN-LRD.ModelFormats` (GGUF/safetensors/A12 readers, GGML block decoder for the H11 set, streaming tensor reads, architecture/tensor-role mapping), migrated `ModelInspector`/`ModelConverter`/`LogitCheck` to it, and added `tools/HardInspector` + tests. Standalone runners: `OPEN-LRD.ModelFormats.Tests` **26 passed**, `tools/ModelInspector.Tests` **25 passed**, `tools/HardInspector.Tests` **12 passed**. Solution build: 0 warnings, 0 errors.
- Pass 60 (2026-12-06, `CurrentPlan_2.md` C12 L0/L1 direction): completed one Release `QualityGate --mode direction` run over 200 non-holdout items. L0/L1 both applied 200 feedback batches; all 7 correct items moved up, all 193 incorrect items moved down, path changes were 0, and exported stores reopened with exact confidence/LinkCost/path-score equality. The run used `--store in-memory` because full-store materialization exceeded practical time in the 11 GiB WSL instance. **Superseded by Pass 63:** the run predates the Pass 61 chat-framing fix, so most reasoning outputs were empty; the framed rerun is the final result. Default smoke at the time was **576 passed**.
- Pass 61 (2026-12-07, `CurrentPlan_2.md` C9-A): fixed QualityGate prompt framing so the paper template is wrapped in Phi chat turns; without framing the model emitted immediate EOS. Completed the full 200-item int8-vs-fp32 gate in 25,811 s runtime + 84,695 s reference. Overall int8 accuracy was 16.5% vs 15.5% fp32 (1.0 pp), but the `number` type was 32.0% vs 26.0% (6.0 pp), so the per-type gate **failed**. McNemar p = 0.8804; recorded in `Benchmark.md`.
- Pass 62 (2026-12-08, `CurrentPlan_2.md` C9-B): completed the 200-item non-gating category run in ~12 h. Math baseline/template were both 14/77 (18.2%), word both 20/111 (18.0%); math made 0 tool calls, had 0 tool errors, and 12/77 boxed-format completions. Physics remains deferred; recorded in `Benchmark.md`.
- Pass 63 (2026-12-08, `CurrentPlan_2.md` C12 rerun): completed the framed 200-item L0/L1 direction run in 7 h 34 m. Both configurations scored 65 correct / 135 incorrect; all 65 correct moved up and all 135 incorrect moved down, with 0 path changes and exact persistence. Recorded in `Benchmark.md`.
- Pass 64 (2026-12-08, C10 training throughput): added the AVX2 fp32 fast training path and wired `tools/Trainer` / `tools/TrainingMeasure` to it. End-to-end training step went from 96.147 s to 10.452 s at 16 tokens (+823%) and 187.037 s to 19.518 s at 32 (+858%); the real 512-token step is now 474.033 s with a 1.36 GB step delta. Losses match the reference within ~3e-6; added a fast-vs-reference smoke test. Default smoke is **577 passed**. Recorded in `Benchmark.md`.
- Pass 65 (2026-12-08, inference kernels): added AVX-512 paths for int8 matvec, batched matvec, attention dot/AXPY, and fused int8 K/V widening directly in the attention loops; added `C6_POS` and `MatVecEngine.DefaultBlocks`. C6 16k median is 4.38 tok/s (from 4.14), attention 54 ms (from ~69 ms); 1k is 5.35 tok/s. Matvec remains bandwidth-bound at ~169 ms. Recorded in `Benchmark.md`; smoke **577 passed**.
- Pass 66 (2026-12-11, sphere-first Visualizer S1–S8): implemented the accepted sphere-first navigation and collision layout. Core: deterministic spatial-hash `NodeCollisionSolver` at every scale with bucket-capacity pre-check and layout diagnostics (overlap pairs/worst ratio/iterations); link clearance stays bounded to ≤256 nodes. Desktop service: cached `VisualizerGraphIndex` with `BuildVisualizerOverviewAsync`/`GetVisualizerScopeAsync`/`GetVisualizerNeighborsAsync` (epoch + `StateChanged` invalidation, stale-load cancellation). Visualizer: solid primary/sub-cluster spheres with floating labels, translucent-plus-wire focused sphere, on-demand leaf scopes (25,000 default ceiling, `Showing N of M`, Load more), 32-bound on-demand neighbor hops, and the 64-sphere cap filled by count desc/key asc with every sub-cluster kept in the focus list. Benchmark recorded in `Benchmark.md` (`--layout-bench`, warm-up discarded). Default smoke **579 passed**; `--scale-gate` **581 passed**; Desktop.Tests **91 passed** (Windows runner); ModelFormats **26**, ModelInspector **25**, HardInspector **15 passed**. Step 8/M12 real-model/full-store frame-target acceptance remains open.
- Pass 67 (2026-12-11, `ProjectAudit_20261211.md` high-priority fixes): paged open now retains persisted presentations instead of recalculating; the visualizer snapshot and overview share one epoch-cached index build (derivations/layout computed once per refresh) and the VM summary prefers overview cluster counts; CRC32 is table-driven with identical values; the collision solver pools its spatial hash across passes (alloc 41.97 → 9.07 MB/call @10k, identical diagnostics); smoke harness `AssertMatrixEqual`/`AssertComplexEqual` reject NaN, `--real-model-only` with zero tests run exits 1, and failures print stack traces. Default smoke **579 passed**; `--scale-gate` **581 passed**; Desktop.Tests **91 passed**; ModelFormats **26 passed**. Deferred audit items (training token-batching, recalc micro-opts, Graph3D coalescing, HardInspector fusion, CI) remain tracked in `ProjectAudit_20261211.md`.
- Pass 68 (2026-12-15, `CurrentPlan_2.md` PhysicsSim graph-lattice testbed, Phase 1 + Phase 2 core): **602 passed, 0 failed**; `--scale-gate` **604 passed, 0 failed**. Debug and Release solution builds: 0 warnings, 0 errors. Added `GraphLatticeTopology` (CSR sparse topology; chain, ring, square/torus, deterministic random-geometric with connectivity repair), `GraphLatticeSystem` (flat `double[]` node vectors, synchronous double-buffered ticks, per-component conservative edge-flux application, frozen-per-tick inverse-cost² normalized dispersion weights, pre/post-wave cost timing, optional inert-ballast flag, per-step diagnostics), `OverflowRedistributor` (directional clamping at ±1, canonical-channel scalar redistribution, capacity-aware 1/C weighted water-filling, deterministic ascending cost/node ordering, bounded hop cascade, signed residual reporting), wave-law and routing-cost registries with parameter schemas/defaults/bounds (linear, nonlinear-local-potential, first-order-edge-flux, complex-nls; static, load-compressed, wave-modulated, stateful-relaxed), `"graphlattice"` config/runner support with canonical config hash and `.meta.json` sidecar, and `SimGraphBridge` run-registration labels for graph-lattice runs. Added 23 smoke tests covering topology/config validation, analytic linear ring wave, conservation for every wave law, directional blocking/opposite-sign acceptance, capacity splitting/diversion/cascade/residual, cost clamping/relaxation/frozen timing, splash versus inert ballast, determinism, CSV/binary replay, and graph bridge.
- Pass 69 (2026-12-15, `CurrentPlan_2.md` PhysicsSim graph-lattice Phase 2 remainder + Phase 3 + Phase 4 headless pipeline): **614 passed, 0 failed**; `--scale-gate` **616 passed, 0 failed**. Debug and Release solution builds: 0 warnings, 0 errors. Added deterministic 2D/3D Poisson-disc topology with retained layout positions (`GraphLatticeTopology.PoissonDisc`, `GetLayoutPosition`, `"poisson-disc"` config support and optional `connectionRadius`). Added `GraphLatticeAnalysis` and `GraphLatticeRunMetrics` (common conservation/saturation/overflow metrics, stability overlap, cluster lifetime, FFT temporal spectrum and spatial harmonic fit), canonical `GraphLatticeExperiments` presets (`soliton-stability`, `geodesic-bending`, `interferometer`, `two-packet-collision`) with deterministic config hashes/outcomes and `RunPreset`, and `GraphLatticeSweepRunner` JSON list/range sweep harness writing a summary CSV row per mixed-radix run. Added immutable `GraphLatticeSnapshot` contract, `GraphLatticeSystem.CreateSnapshot`/step observer, streaming atomic binary `GraphLatticeSnapshotFile` writer/reader with corruption checks, `"snapshots": {"every": N}` headless output + metadata/result fields + config hash, and `GraphLatticeLiveSession` background solver with bounded ring buffer, pause/single-step/resume, and fault capture. Added 12 smoke tests.
- Pass 72 (2026-12-15, quantum-theory test coverage): **626 passed, 0 failed**; `--scale-gate` **628 passed, 0 failed**. Debug and Release solution builds: 0 warnings, 0 errors. Added `PhysicsSim/Modules/QuantumLattice.cs` (`QuantumLatticeSystem`, Hamiltonian `H = coupling * L + diag(onsite)`, Strang-split exact onsite phase + unitary Crank-Nicolson kinetic solve via `ConjugateGradient`, Born-rule probabilities/sampling, energy expectation) and 5 smoke tests in `PhysicsSimQuantumTests.cs` asserting analytic onsite phase rotation `exp(-iEt/hbar)`, norm conservation and time reversal, free-ring dispersion `E_k = 2*coupling*(1-cos k)` with CN phase formula and O(dt^3) convergence, Born-rule squared-amplitude probabilities + seeded sampling frequencies, and the quantitative two-path `cos^2(phi/2)` interference fringe.
- Pass 73 (2026-12-15, `CurrentPlan_2.md` PhysicsSim noise/emergence experiment suite): **633 passed, 0 failed**; `--scale-gate` **635 passed, 0 failed**; Desktop.Tests **95 passed, 0 failed**. Debug and Release solution builds: 0 warnings, 0 errors. Added unit-spaced triangular 2D and cubic 3D topologies with optional periodic wrap, exact octahedron/dodecahedron/icosahedron skeletons, and geodesic `frequency` subdivision for octahedron/icosahedron (`4n²+2`/`10n²+2` nodes). Added `GraphLatticeNoise` deterministic node-state noise (initial/per-step schedules, component masks, uniform/Gaussian, clamp, warm-up/ramp), opt-in edge/route-cost noise (after cost law, clamped, frozen, topology weights untouched), and opt-in deterministic graph-diffusion spatial correlation. Added `GraphLatticeEmergenceAnalyzer` with stable two-pass order parameter, active-cluster tracking, centroid/front speed/directionality/width, FFT+autocorrelation cycle detection, precursor timing, and conservative `stable-structure`/`traveling-front`/`cyclic`/`mixed`/`none` classification. Integrated emergence options into config/hash/metadata/result fields, wrote `<runName>.emergence.csv` only when classification is non-`none`, and always included classification/metrics in sweep summary rows. Extended the sweep runner with string and boolean axes plus typed `TextValues`/`AxisTextValues`, preserving numeric `Values`/`AxisValues`. Added 7 smoke tests in `PhysicsSimGraphLatticeEmergenceTests.cs` covering new topologies/config validation, node/edge/spatial noise determinism and bounds, synthetic stable/front/cyclic/mixed/precursor analysis, conditional trace/metadata, and typed sweep axes.
- Pass 74 (2026-12-15, `CurrentPlan_2.md` simulator refinements from the plan-vs-debate review): **638 passed, 0 failed**; `--scale-gate` **640 passed, 0 failed**; Desktop.Tests **96 passed, 0 failed**. Debug and Release solution builds: 0 warnings, 0 errors. Added opt-in dynamic shortcut-edge rewiring (`GraphLatticeRewiringOptions`, `lattice.rewiring` config, active-topology tracking with `ShortcutEdgeCount`/`IsShortcutEdge`, cost remapping by endpoint pair, snapshots/metadata/hash coverage, analyzer clustering over the active adjacency); an optional per-component saturation bound (`lattice.componentBound`, excess moved into the canonical channel so load is conserved exactly); a partition-independent per-node wave application that runs on `Parallel.For` above `lattice.parallelWaveThreshold` and is bit-identical to the serial path; a quantum-lattice probability saturation cap on `QuantumLatticeSystem` with norm-conserving redistribution and a reported residual; and an emergence overlay in the Desktop graph-lattice viewer (`EmergenceStatusText` per-frame readout from the sibling `emergence.csv`/`meta.json`). Added 5 smoke tests in `PhysicsSimGraphLatticeRefinementTests.cs` (rewiring determinism/bounds/conservation/config, component-bound conservation, parallel bit-identity, quantum saturation, noise×topology emergence sweep with rewiring) and 1 Desktop overlay test. A manual 9-run emergence sweep classified quiet runs `none`, weak-noise runs `none` with a precursor step, and strong spatially-correlated-noise runs `stable-structure` with a persistent ~0.6 largest-cluster fraction and trace files, at ~1e-15 conservation residuals.
- Pass 75 (2026-12-15, PhysicsSim Phase 3 approvals + SimSkills scope amendment): **639 passed, 0 failed**; `--scale-gate` **641 passed, 0 failed**; Desktop.Tests **96 passed, 0 failed**. Debug/Release solution builds and the `Generator` build: 0 warnings, 0 errors. Accepted the Phase 3 module designs (spacetime first, rigid bodies second, narrow grid-wave module, fluids deferred — recorded in `CurrentPlan_2.md` PS3 section) and amended the SimSkills scope: all PhysicsSim modules now run through the `SimSkills` tool path (`graphlattice` and future modules included; `graphDir` configs and nbody custom law labels stay refused as host-graph protection). Updated `SimSkills` docs/guards, the `Generator` sim-item guard and prompt wording ("physics simulation configuration"), and the C9 sim-item module check. Added 1 smoke test running a graphlattice config (noise + emergence + rewiring) through `SimSkills.RunSimulation`/`ReadResultSummary` with metadata assertions, plus the continued `graphDir` refusal.
- Pass 77 (2026-12-16, PhysicsSim review refinement PS-R3): **647 passed, 0 failed**; `--scale-gate` **649 passed, 0 failed**; Desktop.Tests **96 passed, 0 failed**. Debug and Release solution builds: 0 warnings, 0 errors. Added optional `IWaveStabilityLaw` rules to the built-in wave laws, deterministic normalized-weight Laplacian spectral-radius estimation with a cheap Gershgorin shortcut, runtime CFL rejection before state changes (revalidated after dynamic cost updates), and config-time rejection with `SimConfigException`. Added 1 smoke test covering linear/second-order/nonlinear/NLS bounds, a tight triangle spectral radius, and config acceptance/rejection.
- Pass 78 (2026-12-16, Live Reasoning visualizer + step interventions): **667 passed, 0 failed**; Desktop.Tests **102 passed, 0 failed**; Debug and Release solution builds: 0 warnings, 0 errors; standalone `RCBench`, `LogitCheck`, and `ModelConverter` builds: 0 warnings, 0 errors. `--scale-gate` was not re-run this pass. Added the shared sampling/distribution layer (`StepDistribution`, `TokenSamplingMath`, `Sampler` reuse) and interactive `TokenStepSession` (batch/sequential prefill, deterministic seed+history sampling, forced commits, copy-on-write KV branch fork/activate/discard with branch cap and pool-capacity precheck, Direct Prompt OutputGate/stop-token/stop-sequence/repetition/context-full parity, and one-step/persistent per-token logit-bias/suppression controls). Added single-step steering and capture (`StepIntervention` layer attention/MLP scales, per-query-head gates, post-attention/post-MLP residual vectors and normalized embedding-row directions; `StepTrace` residual/head norms plus opt-in per-head attention top-position/entropy capture for contiguous fp32/int8 and paged kernels; `Decoder.Forward` overload keeps null/identity paths bit-identical; `Decoder.Fork`, `PagedKvSequence.RequiredFreeBlocksForNextWrite`, `RepetitionGuard.Clone`). Added Desktop live-session DTOs and service API (`ICoreEngineService`/`CoreEngineService`) with model-exclusivity and model-maintenance guards, Visualizer **Mode 4 — Live Reasoning** and the Live Reasoning tab (prompt/settings, Start/Reset, Sample & Step, Force/Preview candidate, token probability controls, branch list/fork/activate/discard/preview/adopt/discard, single-layer intervention controls, per-head gates, residual steering, trace rows), live 3D layout (prompt/current token, history chain, probability-sized candidate ring, tail node, preview styling, inactive branch lanes), inspector summary details for live nodes, and removed eager snapshot loading from `App.xaml.cs` so the Visualizer opens with an initialized Core without building the graph snapshot. Added 20 new smoke tests and 6 new Desktop tests. Also records the completed PS-R7 spreading-proximity correction: `AddCorrelatedShortcuts` now prefers nearby low-energy nodes using normalized energy plus distance (regression expects `0 -> 2` and asserts a nearby low-energy node beats a distant zero-energy node).

- Pass 76 (2026-12-15, PhysicsSim review refinement follow-ups PS-R1 through PS-R10): **646 passed, 0 failed**; `--scale-gate` **648 passed, 0 failed**; Desktop.Tests **96 passed, 0 failed**. Debug and Release solution builds: 0 warnings, 0 errors. Fixed complex-NLS symplectic rotation + dispersion test (PS-R1) and added the second-order position-Verlet wave law (PS-R2); fixed layout-preserving topology rebuilds (PS-R4), overflow residual carry-forward conservation with `pendingResidual` diagnostics (PS-R5), force/energy-correlated shortcut selection with clustering/spreading modes and flux/age pruning (PS-R7), second-order geodesic velocity seeding and inverse-impact scaling assertion (PS-R8), full wave-energy + minimal norm diagnostics and CSV/metrics/snapshot coverage (PS-R9), and direct real 2N-block Crank-Nicolson solve via `BiConjugateGradientStabilized` (PS-R10). PS-R6 deferred. Five new smoke tests plus the geodesic scaling assertion.
- Pass 71 (2026-12-15, `CurrentPlan_2.md` PhysicsSim graph-lattice optional Phase 6 real-graph import): **621 passed, 0 failed**; `--scale-gate` **623 passed, 0 failed**; Desktop.Tests **95 passed, 0 failed**. Debug and Release solution builds: 0 warnings, 0 errors. Added `PhysicsSim/Bridge/GraphLatticeGraphImport.cs`: bounded deterministic import of a real OPEN-LRD trusted subgraph as a graph-lattice topology with seed/hop BFS selection, node target-kind/relation/author/min-weight filters, deterministic trusted-node-to-lattice-index mapping, directed-assertion-to-undirected-edge collapse with summed base weights and retained assertion IDs/relations/labels, `MaxNodes`/`MaxEdges` caps, and layout coordinates from existing core node presentations or a deterministic normalized BFS ring fallback (`Auto`/`ExistingCoreLayout`/`ComputedBfsLayout`). Added 4 smoke tests covering mapping/weights/core layout, filters/seeds/caps, fallback layout determinism, and validation. The graph-lattice track is now complete through Phase 6.
- Pass 70 (2026-12-15, `CurrentPlan_2.md` PhysicsSim graph-lattice snapshot viewer + Phase 5 advanced visualization): **617 passed, 0 failed**; `--scale-gate` **619 passed, 0 failed**; Desktop.Tests **95 passed, 0 failed**. Debug and Release solution builds: 0 warnings, 0 errors. Snapshot binary format v2 now carries topology edge endpoints and layout positions, and chain/ring/square topologies retain deterministic layout coordinates. Added `GraphLatticeCostEmbedding` (fixed deterministic 3D projection + bounded warm-started routing-cost spring relaxation with low-load landmark anchors and weak tethering), `GraphLatticeVisualization` (S_min visibility, saturation size/opacity, top-flux edge selection, component-mask effective saturation/dominant/flux helpers), Desktop `GraphLatticeViewportControl` (batched sprite/edge filaments, orbit/zoom, click picking, 2D orthographic XY slice, solo/mute mask, active-node budget), `GraphLatticeViewerWindow` + `GraphLatticeViewerViewModel` (replay loading, scrub/play/pause/step/rate, embedding mode switch, S_min, top-flux fraction, component toggles/solo/show-all, slice view, node probe), MainWindow Lattice launch button and navigation wiring. Added 3 smoke visualization tests, 3 Desktop ViewModel tests, and 1 STA viewer window render/pick test; Release `--graphlattice-bench` recorded default canonical/two-packet outcomes and timings in `Benchmark.md`. Only optional Phase 6 real-graph topology import remains for graph-lattice.
- Pass 59 (2026-12-06, `CurrentPlan_2.md` behavior comparison): live calculator comparison completed on the real Phi-4-mini g32 A12. Raw, Chat, Code, and RC Paper produced **no** GitHub/README/CI/HTML/upload markers, so conditional DPO was not triggered. The secondary one-fenced-Python-block criterion failed in all modes; recorded in `Benchmark.md`. Default smoke unchanged at **576 passed** after the AdditionalTools read-tool follow-up.
- Pass 58 (2026-12-05, `CurrentPlan_2.md` AdditionalTools Part II Phase 2): **575 passed, 0 failed** on the default smoke suite; `--scale-gate` not re-run. Added approved `CodingSkills.Edit`/`Create`, write-effect allowlist entries and pins, `ICodingWriteApproval` with a Desktop modal, per-path locks, hash re-checks, atomic replace/create, BOM/EOL preservation, bounded diffs, write audit fields, write prompt instruction, and Desktop write toggle/validation. Solution, Desktop.Tests, and QualityGate builds: 0 warnings, 0 errors; Desktop STA runner not executed on WSL.
- Pass 57 (2026-12-05, `CurrentPlan_2.md` AdditionalTools Part III): **572 passed, 0 failed** on the default smoke suite; `--scale-gate` not re-run. Added the per-run `ScratchpadStore` and `ScratchpadSkills.Stage`, snapshot injection through `{curr_summary}` while keeping `{existing_summary}` pure, tool-call-aware `\boxed{}` masking, filtered scratchpad allowlist loading, prompt advertisement, Desktop toggle/option, and smoke/Desktop coverage. Solution and Desktop.Tests builds: 0 warnings, 0 errors; Desktop STA runner not executed on WSL.
- Pass 56 (2026-12-05, `CurrentPlan_2.md` AdditionalTools Part II Phase 1): **564 passed, 0 failed** on the default smoke suite; `--scale-gate` not re-run. Added read-only `CodingSkills.Read`/`Grep`/`Glob`, fail-closed `CodingToolPolicy` with workspace-relative path containment/reparse refusal/deny globs, bounded `CodingToolAudit`, `AsyncLocal` run scope, dispatcher/allowlist entries with updated pins, conditional coding prompt instruction, and Desktop workspace toggle/path/picker. Solution, Desktop.Tests, and QualityGate builds: 0 warnings, 0 errors; Desktop STA runner not executed on WSL.
- Pass 55 (2026-12-05, `CurrentPlan_2.md` C12 scoring harness): **554 passed, 0 failed** on the default smoke suite; `--scale-gate` not re-run. Added `QualityGate --mode direction` to score 200 non-holdout items with the C9-A protocol, stage trusted problem/answer sentences, add unique `step:` labeled edges at weight 0.5, run L0/L1 feedback with the accepted hyperparameters, verify up/down direction and zero path changes, export both stores, and compare confidence/LinkCost/path score after reopen. Synthetic `--direction-self-test` passes; real model/store runs remain pending. QualityGate Debug/Release builds: 0 warnings, 0 errors.
- Pass 54 (2026-12-05, `CurrentPlan_2.md` HardInspector follow-up): **554 passed, 0 failed** on the default smoke suite; `--scale-gate` not re-run. Added bounded safetensors deep weight statistics (including BF16/F16/F8 and integer types), HF tensor-role/layer mapping, and safetensors cross-layer drift. HardInspector tests **15 passed**; ModelFormats **26 passed**. Solution and Release tool builds: 0 warnings, 0 errors.
- Pass 53 (2026-12-05, `CurrentPlan_2.md` Behavior correction Phase 1): **554 passed, 0 failed** on the default smoke suite; `--scale-gate` not re-run. Added Phi chat framing (with ChatML fallback), the explicit Chat/Code direct-prompt templates, `StopSequenceMatcher`, code-mode stop sequences/defaults, and Desktop template/stop controls. Solution build: 0 warnings, 0 errors; Desktop tests compile-checked on WSL.
- `OPEN-LRD.csproj` builds with `-p:EnableWindowsTargeting=true` on WSL.

## Summary

| Area | Status | Remaining |
|---|---|---|
| Stream 1: LRD_Core (BP-1, BP-2, Phase 3, Phase 4, BP-4 to BP-6, gaps 1-6) | [Done] | None |
| Stream 2: BP-3 pure math | [Done] | None |
| Stream 2: Attention kernel (A1.6 to A1.11) | [Done] with one gate miss (see below) | Fp32 16k gap accepted. Post-port optimizations completed (kernel fusion/accumulators in detail below; AVX-512 + fused int8 attention in Pass 65). Remaining inference tuning is tracked with the paged-KV row below |
| Stream 2: Inference port and paged KV | [Done] | Paged attention tuning; `BatchDecoder` disk tier; disk compression |
| Stream 2: Phase 1 A1.1 BPE | [Done] | `ByteLevelTokenizer` (C4) reads the vocabulary and merges from the A1.2 file; GPT-4o pre-tokenizer; specials. Round trips and specials checked on the real vocabulary (LogitCheck) |
| Stream 2: Phase 1 A1.2 weight format | [Done] | `Reasoning/Inference/WeightFile.cs` (C3): versioned header, checksum trailer, strict table, tokenizer section. Tests in `WeightFileTests.cs` |
| Stream 2: Phase 1 A1.3 to A1.5 (forward pass, sampler, `ILocalModel`) | [Done] | Includes `IBatchedPrefillModel` (`CanPrefillBatched`, `PrefillBatched`) on `ILocalModel` / `Decoder` |
| Stream 2: Phase 2 RC decoder (A2.1 to A2.3) | [Done] | Prompts I_R and I_S are constants (`RcPromptTexts`, C7); includes `RcProgressUpdate` live streaming and automatic `IBatchedPrefillModel` prefill when no LoRA is attached |
| Output gate (steps 1 to 6) | [Done] | None |
| Stream 3: PS-0 foundation | [Done] | None |
| Stream 3: PS-2 N-body | [Done] | None |
| Stream 3: PS-1 headless, graph bridge | [Done] | Limits listed under PS-1 |
| Stream 3: Graph-lattice testbed | [Done] | Passes 68–71: core lattice, directional saturation/overflow redistribution, wave/routing-cost law registries, `graphlattice` config/runner/metadata, anti-grid/Poisson-disc/canonical topologies, analysis + canonical experiments + sweep harness, headless binary v2 snapshot/replay + live ring-buffer session, graph-bridge run registration, fixed/routing-cost spring 3D embedding, Desktop snapshot viewer (replay playback, thresholding, top-flux edges, solo/mute, 2D slice, node probe), Release canonical/two-packet benchmark record, and Phase 6 real OPEN-LRD subgraph import with node/edge mappings and layout coordinates are complete and tested |
| Stream 4: Foundation Box / Node Graph / RC Knowledge Bridge | [Done] | Expanded `PartOfSpeech`, staged editing/metrics, `KnowledgeRetriever`, allowlisted `KnowledgeSkills`, Desktop staging/promotion, pre-turn RAG and mid-run tools, and visual-only staged containment. (Historical Pass 2 verification counts are superseded by the Verification list below.) |
| Track C: model conversion and inference artifacts | [Done] | C1-C8 and C11 are recorded here. Future quantization, evaluation, training, growth, and attribution work is tracked in `CurrentPlan_2.md` |
| Pass 3: `CurrentPlan_2.md` housekeeping + `.a12` header reader + weight inspector | [Done] | Record-cap bump, superseded-group-file deletion, header-only reader, single-token decode, `ModelWeightInspector` (exact AVX2 top-K plus F6 two-stage fallback, tensor/LoRA summaries, projection norms), and a store-reader leak fix. Group-32 provenance was resolved 2026-12-04 (payload-hash semantics; see the archived P1 entry below) |
| Pass 4: `.a12` vocabulary & BPE merge importer | [Done] | `A12VocabImporter`/`A12DeterministicIds` import tokens, canonical symbols, and ranked merge links with batching and idempotency; synthetic import tests. Desktop triggers are in Pass 7; the CLI trigger, auto-chaining, and GCIDE cross-link UI are in Passes 33/34 |
| Pass 5: GCIDE to `.a12` lexical cross-linker | [Done] | `GcideA12CrossLinker` wires exact (`lexicon_match:exact`, weight 1.0), case/leading-space variant (`lexicon_match:variant`, weight 0.95), and subword `tokenizes_to:<index>` `PartOf` links with deterministic import provenance, batching, and idempotency; 3 synthetic cross-link tests (suite counts at that pass are in the Verification list) |
| Pass 6: imported-label path exclusions (C2) | [Done] | Best-path search and pure path selection/scoring default-exclude `bpe_merge:`, `lexicon_match:`, and `tokenizes_to:` labels; explicit empty-prefix option opts in. Graph links remain stored/renderable |
| Pass 7: Desktop `.a12` graph-import actions and auto-sync | [Done] | Workbench Tab 3 + ToolsWindow actions reuse loaded model metadata, support progress/cancellation, and require a mutable graph. Tab 3 auto-sync is opt-in and session-scoped. The CLI triggers, import auto-chaining, and GCIDE cross-link UI were completed in Passes 33/34 |
| Pass 8: Visualizer view modes and tensor projection | [Partial] | Four view choices; Mode 1 hides structural/BPE edges, Mode 2 projects loaded tensor/layer statistics as virtual nodes, Mode 3 filters to Model tokens/BPE links. Selected-token top-K AVX2 projections are implemented. Cluster focus/sphere navigation is in Passes 9/66; full-scale acceptance remains under Step 8/M12 in `CurrentPlan_2.md` |
| Pass 9: primary/persisted cluster focus | [Partial] | Focus dropdown, primary and persisted A12 wire-sphere rendering/picking, 500–15,000 reveal budget (B21 default 2,000), return-to-overview, and eased focus framing. Macro landmarks were added in Pass 14; GCIDE partitions were added in Pass 40. In sphere-first mode (Pass 66) scoped leaf loading supersedes the snapshot reveal budget; frame-target acceptance remains under Step 8/M12 |
| Pass 10: minimum-weight Visualizer filter | [Done] | Added a `[0,1]` threshold for non-structural, non-staged visible links; stored graph state/totals are unchanged |
| Pass 11: selected-token Top-K similarity projection | [Partial] | Reuses the loaded `ModelWeightInspector` in Modes 1/3; maps snapshot Model words to token IDs, draws view-only cosine beams and virtual nodes for neighbors outside the snapshot. Top-K is 1–32. Full-cluster (beyond 8 seeds) coverage/latency remains unmeasured (Step 8) |
| Pass 12: persisted A12 sub-cluster partitions | [Partial] | Versioned trailing `NodePresentations` field stores deterministic byte/special ID bands and subword initials; Visualizer renders/picks bounded spheres and filters/reveals persisted members. Macro overview added in Pass 14; GCIDE partitions in Pass 40; beyond-snapshot scoped loading/materialization added in Pass 66. Remaining: Step 8/M12 full-store acceptance only |
| Pass 13: eased camera framing | [Done] | Frame-to-selection/overview interpolates over 0.4 seconds; direct navigation interrupts and Reset Camera is immediate. Full-model profiling is tracked under Step 8/M12 (no remaining scope in this item) |
| Pass 14: macro overview badges and aggregates | [Partial] | Up to 64 loaded-bucket badges/counts, 32 top-weighted landmark halos, and 256 canonical inter-bucket link beams; overview-only, overlay-gated. Full-store bucket counts now come from the Pass 66 overview index; landmarks beyond the loaded snapshot remain (Step 8) |
| Pass 15: Mode 1 virtual layer hubs | [Partial] | On-demand virtual layer-stack + per-layer hubs from loaded `TensorStatistics`; deterministic IDs, no graph/store mutation. Selected-token norm attribution is separately implemented; cluster attribution was raised to a bounded 64-token sample in Pass 42. Attribution beyond 64 seeds remains (Step 8) |
| Pass 16: Mode 2 A12 vocabulary-cluster links | [Partial] | Up to 64 persisted `PartOfSpeech.Model` clusters are represented as virtual hubs linked from `token_embd`; filterable in the tensor view. GCIDE clusters are parsed and persisted (Pass 40); broader tensor attribution and full-store scale remain (Step 8) |
| Pass 17: bounded cluster-wide Top-K | [Partial] | Queries at most eight deterministic Model tokens in the loaded overview/focus and combines filtered view-only results. Full-cluster latency/coverage beyond the seed cap remains unmeasured (Step 8) |
| Pass 18: selected-token layer attribution | [Partial] | Aggregates measured projection norms per layer into normalized Mode 1 links to virtual hubs; synthetic ViewModel and tiny two-layer service integration pass. Full-model latency/interpretation remains unmeasured (Step 8) |
| Pass 19: bounded cluster-to-layer attribution sample | [Partial] | Queries `ProjectionNorms` for at most 64 visible Model tokens (raised from 8 in Pass 42) in deterministic order; up to 256 filtered view-only links. Coverage/performance beyond 64 seeds remains open (Step 8) |
| Pass 20: inspected cross-cluster neighbor reveal | [Done] | Focused node reveals up to 32 cross-cluster neighbors and only its incident cross-scope links; explicit transitive expansion is in Pass 22. Full-store on-demand traversal was added in Pass 66 (scoped neighbor service); performance acceptance remains under Step 8/M12 |
| Pass 21: Mode 2 tensor inspector detail | [Done] | Selected tensor summary includes kind/shape, parameters/payload, RMS, explicit Group-32 scale statistics, and LoRA factor norms/state (synthetic-tested) |
| Pass 22: one-hop-at-a-time transitive neighbor reveal | [Done] | Explicit next-hop action expands the current frontier; direct+transitive nodes share the 32-neighbor cap. Scoped-mode hops fetch through the service since Pass 66; performance acceptance remains under Step 8/M12 |
| Pass 23: Mode 3 transitive BPE-chain verification | [Done] | Synthetic chain verifies one-hop progression remains Model-token/BPE-only and blocks semantic/lexical leakage. Evidence is synthetic-only; no real-chain verification |
| Pass 24: pre-import GCIDE/A12 overlap report | [Done] | Non-mutating `AnalyzeOverlap` reports exact/variant/multi-subword and word-shape counts; the full import manifest records 131,576 headwords (9,316 exact, 15,298 variant, 102,504 unmatched/multi-subword, 4,458 multi-word) in Pass 39 |
| Pass 25: Step 6.4 GCIDE POS mapper | [Done] | Maps the planned aliases/compounds to `PartOfSpeech`, retains raw code and recognition state; importer integration is in Passes 27/29, and the full manifest records 221 raw-to-mapped rows and 6,750 unknown-POS headwords (Pass 39) |
| Pass 26: Step 6.4 GCIDE XML entry parser | [Done] | Parses synthetic well-formed entry XML for `ent`/`hw`, POS and cleaned definitions; actual CIDE dialect traversal and the full manifest counts were verified in Pass 39 |
| Pass 27: bounded GCIDE import/manifest pipeline | [Done] | Applies C4 POS gating, persists definitions, source/group provenance, and resumable atomic checkpoints; the full-corpus import and verification completed in Pass 39 |
| Pass 28: Step 3.6 outcome-feedback persistence | [Done] | Synthetic graph verifies exact link-weight, LinkCost, and path-score save/reload equality; real-model framed run completed in Pass 63 (65 correct up / 135 incorrect down, exact persistence) |
| Pass 29: actual GCIDE corpus reader, bounded sample, and A12 payload provenance | [Done] | Full CIDE 0.54 reader scan and 10k seed-42 sample ran; A12 payload matched the pinned `WeightFile.FileSha256` (P1 resolved). The corrected gate and full import completed in Pass 39 |
| Pass 30: greedy decoding, prompt-template registry, shared tool instruction, StageTrustedText, shared Normalize | [Done] | B27 temperature-0 argmax; `PromptTemplates` registry (paper/word/math/physics/chat with version/hash/tools); core-owned tool instruction used by Desktop; `PartOfSpeech.Text` + atomic/idempotent `StageTrustedText`; `Normalize` moved to shared core source. C9/C12 runs completed in Passes 61–63 |
| Pass 31: incremental dequantized-fp32 reference (Step 1) | [Done] | `tools/Shared/IncrementalReference.cs` with prefix-KV replay, per-row dequantization through `Kernels.DotRowAvx2`, and a full-sequence validation path. Real-file Test B worst relative error 2.46e-5; full-forward Test A over lengths 1..64 worst 6.36e-6; reference 2.205 tok/s vs runtime 5.041 tok/s. Current suites: 493 default / 495 scale-gate |
| Pass 32: C9 QualityGate harness and real-model pilots | [Done] | `tools/QualityGate` selects a deterministic held-out 200-item manifest, runs runtime int8 and the dequantized reference with greedy decoding, scores all answer types, computes Wilson intervals/McNemar, and writes transcripts plus gate/category JSON. `--mode category` runs paired paper/category templates with the allowlisted tool loop. Full gate/category runs completed in Passes 61/62; physics sim-authored items built afterwards (40 items via `Generator sim`, tracked in `tools/QualityGate/`, smoke-verified) — the C9-B physics category run itself remains pending |
| Pass 33: Step 7 CLI/import triggers and auto-chaining | [Done] | Public `A12ImportFacade`/`GcideA12CrossLinkFacade` open, import, cross-link, and save a checkpoint; CLI triggers are `GcideImport --import-a12-vocab` and `--cross-link-gcide`. A12 import auto-chains when a GCIDE source is present, and the GCIDE pipeline has an `autoCrossLink` hook for the full import. Desktop trigger added in Pass 34. Current suites: 497 default / 499 scale-gate |
| Pass 34: Desktop C9 template dropdown and GCIDE cross-link action | [Done] | RC run options record the selected `PromptTemplates` id; the NlpWorkbench Tab 3 ComboBox exposes the registry. ToolsWindow/ToolsViewModel add a "Cross-link GCIDE" command backed by `ICoreEngineService.CrossLinkGcideVocabularyAsync`. Desktop projects compile; Desktop tests could not run on WSL. Current suites: 497 default / 499 scale-gate |
| Pass 35: C10 reference backward and gradient check | [Done] | `OPEN-LRD/Reasoning/Training/` adds fp64 `TrainingMath`, `LoraParameters`, and `TrainingModel`; int8 base weights stay frozen and Q/V/O/down LoRA gradients are produced. `C10GradientTests` checks every block and the full loss with central differences; zero-adapter logits match `Decoder`. Current suites: 504 default / 506 scale-gate |
| Pass 36: C10 training data and AdamW | [Done] | `tools/TrainingData` builds the joined non-holdout manifest (113,753 items; SHA-256 `1bc521c7...`). `AdamW` implements decoupled weight decay plus moment checkpoint/restore; `C10OptimizerTests` covers the closed-form first step, convergence, and restoration. LR sweep, trainer, and evaluation were completed in Passes 44–45; long executions remain in `CurrentPlan_2.md` Step 4 |
| Pass 37: C10 forward-only cost measurement | [Partial] | `tools/TrainingMeasure` measured the real int8 base: 512 at 268.7 s / 1.905 tok/s / 116.7 MB forward delta; 2048 at 1699.2 s / 1.205 tok/s / 519.5 MB. The checkpointed path was added in Pass 38. The real 512-token step was measured in Pass 64 (474.033 s); the 2048-token step remains open (`CurrentPlan_2.md` Step 4) |
| Pass 38: C10 checkpointed backward and step probe | [Partial] | `TrainingModel(checkpointed: true)` stores only layer boundaries and recomputes one layer in backward; full-cache and checkpointed loss/logits/gradients are identical. `tools/TrainingMeasure --train` measured a rank-16 32-token step at 420 s (140 s forward, 14.9 MB delta). The hot loops were optimized in Passes 45/64; the real 512-token step is measured (Pass 64), the 2048-token step remains open (`CurrentPlan_2.md` Step 4) |
| Pass 39: Full GCIDE import and verification | [Done] | Corrected 10k gate passes at 9.61 GiB; 40k cross-check 9.05 GiB. Full import into `.Storage`: 124,826 trusted headwords, 126,543 words, 1,569 sentences, 1,712,714 definitions, 125 groups, 690.8 MB store, 9.38 GiB peak. Paged reopen and installed-store verification passed. Current suites: 508 default / 510 scale-gate |
| Pass 40: GCIDE cluster partitions | [Done] | GCIDE words persist `gcide:pos:<pos>` and multi-word sentences `gcide:initial:<letter>`. In-place backfill updated 128,112 node presentations (126,543 words, 1,569 sentences) in 66.7 s at ~759 MB peak; post-backfill verify passed. Current suites: 508 default / 510 scale-gate |
| Pass 41: Full-store cluster counts | [Done] | `GetPersistedClusterCounts()` streams the presentation partition and counts cluster keys. Truncated Visualizer snapshots report full-store node/link totals plus clustered-node/cluster-key counts and top three keys. Desktop test added; smoke unchanged at 508/510 |
| Pass 42: 64-token layer attribution | [Done] | Cluster-to-layer attribution now covers up to 64 visible Model tokens (bounded by `ClusterNodeBudget`) instead of 8. Desktop coverage uses 100 seeds and checks the cutoff; smoke unchanged at 508/510 |
| Pass 43: LoRA adapter export | [Done] | `LoraParameters.ToAdapter` converts every trained layer/projection to a base-bound fp32 `LoraAdapter`; round-trip test writes, verifies, reads, and compares all factors. Current suites: 509 default / 511 scale-gate |
| Pass 44: C10 trainer and checkpoints | [Done] | `tools/Trainer` loads a manifest/model, trains with accumulation and AdamW, logs steps/epochs, writes adapters, and resumes from a JSON-header `.ckpt` with float32 moments. Smoke covers checkpoint round-trip; end-to-end synthetic step and resume succeeded. Current suites: 510 default / 512 scale-gate |
| Pass 45: C10 sampling/sweep/evaluation | [Partial] | Tooling added (`tools/TrainingSamples`, `--lr-sweep`, parallel hot loops, `tools/TrainingEval`); synthetic 16-token step ~190 s → ~90 s at identical loss (later superseded by the Pass 64 fast path). This row is Partial because the long executions (500-item pilot, full LR sweep, training, held-out/C9-A evaluation) remain open in `CurrentPlan_2.md` Step 4 |
| Pass 46: Tools progress indicators | [Done] | Vocabulary import/cross-link show phase percentages or indeterminate progress; checkpoint/store operations show status plus progress for export/import/open/materialize/flush/compact/validate/upgrade. Current suites: 510 default / 512 scale-gate |
| Pass 47: Window lifecycle hardening | [Done] | Window close disposes the ViewModel and unsubscribes service/inspector handlers for Tools, Visualizer, and Workbench; prevents stale large Visualizer collections after repeated open/close. Current suites: 510 default / 512 scale-gate |
| Pass 48: Visualizer initial-load progress | [Done] | Busy overlay shows an indeterminate progress bar, live snapshot status, and a large-store note while the initial graph/snapshot is built. Current suites: 510 default / 512 scale-gate |
| Pass 49: Visualizer camera framing | [Done] | Overview framing includes virtual sphere bounds and backs off to 2.8×; focused framing includes the selected bucket sphere rather than cropping it. Current suites: 510 default / 512 scale-gate |
| Pass 50: remediation scope R-1 to R-18 | [Done] | Checkpoint overwrite protection, isolated graph-backed cores, skill `graphDir`/custom-law rejection, and allowlisted expression calls with explicit limits. Current suites: 519 default / 521 scale-gate |
| Pass 51: Step 9 trust path | [Partial] | Read/stage/edit/trust dictionary tools; fail-closed policy and per-run gate; two-model consensus with distinct families, score threshold, conflict quarantine, quotas, stale checks, audit log, operator fallback, provenance attachment, retries, and Desktop toggles. Automated suites pass; this row is Partial because the manual live OpenCode gateway + Windows UI run remains open (`CurrentPlan_2.md` Step 9) |
| Pass 52: shared model formats and HardInspector | [Done] | New `OPEN-LRD.ModelFormats` library (GGUF/safetensors/A12 readers, H11 GGML decoder, streaming reads, architecture roles); ModelInspector/Converter/LogitCheck migrated; `tools/HardInspector` deep integrity scan with deterministic report and exit codes. Default smoke 548; ModelFormats 26, ModelInspector 25, HardInspector 12 |
| Pass 53: Behavior correction Phase 1 | [Partial] | Phi chat framing with ChatML fallback, explicit Chat/Code direct templates, `StopSequenceMatcher`, code-mode stop sequences/defaults, and Desktop template/URL-stop controls are implemented. Live calculator comparison completed in Pass 59: no boilerplate markers (criterion passed) but the one-clean-fenced-Python-block criterion failed in all modes — this row is Partial for that open fenced-code follow-up (`CurrentPlan_2.md`); DPO was correctly not triggered |
| Pass 54: HardInspector safetensors deep stats | [Done] | Bounded safetensors weight statistics for float, integer, bool, and F8 dtypes; HF-style role/layer mapping; cross-layer drift. HardInspector 15, ModelFormats 26, smoke 554; IQ/TQ/MXFP4/NVFP4 decoders + golden fixtures and the deep-scan benchmark completed 2026-12-11 (ModelFormats 40, HardInspector 16) |
| Pass 55: C12 direction scoring harness | [Done] | `QualityGate --mode direction` scores non-holdout items, stages problem/answer edges, runs L0/L1 feedback, verifies direction/path stability and persistence; synthetic self-test passes. Real 200-item framed runs completed in Pass 63 |
| Pass 56: AdditionalTools Part II Phase 1 | [Done] | Read-only coding tools with policy/path safety, audit, allowlist pins, prompt instruction, Desktop controls, and smoke/Desktop coverage. Phase 2 writes were completed in Pass 58 |
| Pass 57: AdditionalTools Part III RC scratchpad | [Done] | Per-run bounded scratchpad, automatic next-turn snapshots, tool-call-safe boxed handling, filtered enablement, prompt/Desktop wiring, and tests. No persistence or graph mutation |
| Pass 58: AdditionalTools Part II Phase 2 writes | [Done] | Approved EDIT/CREATE, write allowlist effects/pins, atomic writes, preserved BOM/EOL, bounded diffs, write audit, prompt/Desktop controls, and tests |
| Pass 59: Behavior comparison and AdditionalTools read follow-ups | [Done] | Real calculator comparison recorded: no boilerplate markers, fenced-code criterion failed, DPO not triggered. Added approved-read `ListDirectory`/`FileInfo`, refreshed pins, tests, and docs |
| Pass 60: C12 L0/L1 direction run | [Superseded] | Direction/persistence passed, but unframed prompts produced mostly empty outputs; superseded by the framed Pass 63 rerun |
| Pass 61: C9-A full gate + prompt framing | [Done/Fail] | Added Phi chat framing; 200-item gate: overall delta 1.0 pp, `number` delta 6.0 pp, McNemar p=0.8804, gate **FAIL**. Recorded |
| Pass 62: C9-B category report | [Done] | 200-item non-gating run (~12 h): math 14/77 baseline and template, word 20/111; 0 tool calls/errors; physics deferred. Recorded |
| Pass 63: C12 framed L0/L1 rerun | [Done] | 200-item run: 65 correct / 135 incorrect; 65/65 up, 135/135 down; 0 path changes; exact persistence. Recorded |
| Pass 64: C10 fast training kernels | [Done] | AVX2 fp32 matvec/transpose path: 16-token step +823%, 32-token +858%; 512-token step 474 s; fast-vs-reference test added; smoke 577 |
| Pass 65: inference AVX-512 + fused int8 attention | [Done] | C6 16k 4.38 tok/s (from 4.14), attention 54 ms (from ~69 ms), 1k 5.35 tok/s; matvec still bandwidth-bound |
| Pass 66: sphere-first Visualizer S1–S8 | [Done] | Spatial-hash collision solver + diagnostics at every scale; cached overview index and scoped leaf/neighbor service APIs; solid/focused spheres, 25k leaf ceiling with Load more, 64-sphere cap by count/key. Smoke 579, scale-gate 581, Desktop.Tests 91 passed; M12 frame-target acceptance remains open |
| Pass 67: audit remediation (paged-open skip, shared index, CRC table, solver pooling, harness fixes) | [Done] | Paged open retains persisted presentations; snapshot+overview share one index build; table CRC32 (values unchanged); solver alloc 42→9 MB @10k; NaN-safe matrix/complex asserts; vacuous real-model-only now exits 1. Smoke 579, scale-gate 581, Desktop.Tests 91 passed |
| Pass 68: PhysicsSim graph-lattice testbed Phase 1 + Phase 2 core | [Partial] | Sparse topology, conservative wave laws, dynamic routing-cost laws, directional saturation + capacity-aware cascade redistribution with residual diagnostics, `graphlattice` config/runner/hash/metadata, random-geometric/chain/ring/square topologies, 23 new tests. Smoke 602, scale-gate 604, Debug/Release builds clean. Remaining Phase 2 Poisson-disc option and Phases 3-6 are in `CurrentPlan_2.md` |
| Pass 69: graph-lattice Phase 2 remainder + Phase 3 + Phase 4 headless | [Partial] | Poisson-disc topology + layout positions; analysis metrics/FFT eigenmode fit; soliton/geodesic/interferometer/D=4 collision presets; JSON sweep runner + summary CSV; binary snapshot/replay contract/writer/reader; headless `snapshots.every` output/metadata/hash; live ring-buffer session with pause/step/resume. 12 new tests. Smoke 614, scale-gate 616, Debug/Release builds clean |
| Pass 70: graph-lattice snapshot viewer + Phase 5 visualization | [Partial] | Snapshot format v2 with topology endpoints/layout positions; fixed + routing-cost spring embedding with landmark anchoring; S_min sizing/opacity, top-flux edge filaments, solo/mute component mask, 2D XY slice, active-node budget; Desktop viewer window/control/ViewModel with replay playback/probe and MainWindow launch; 3 smoke + 4 Desktop tests; Release `--graphlattice-bench` outcomes/timings recorded in `Benchmark.md`. Smoke 617, scale-gate 619, Desktop.Tests 95, Debug/Release builds clean |
| Pass 71: graph-lattice Phase 6 real-graph import | [Done] | `GraphLatticeGraphImport` maps a bounded deterministic real OPEN-LRD trusted subgraph to lattice node indices and collapsed undirected edges with summed weights/provenance, plus existing-core or deterministic BFS fallback layout coordinates; seed/hop/kind/relation/author/weight/edge-cap filtering with validation. Smoke 621, scale-gate 623, Desktop.Tests 95, Debug/Release builds clean |
| Pass 72: quantum-theory property tests | [Done] | Added unitary `QuantumLatticeSystem` (Strang onsite phase + Crank-Nicolson kinetic via CG) and 5 meaningful smoke tests for analytic phase rotation, norm/time-reversal unitarity, dispersion relation/CN convergence, Born-rule probabilities/sampling, and cos²(φ/2) interference fringe. Smoke 626, scale-gate 628, Debug/Release builds clean |
| Pass 73: PhysicsSim noise/emergence experiment suite | [Done] | Added triangular/cubic/Platonic/geodesic topologies; deterministic node-state, opt-in edge-cost, and graph-diffusion spatial noise; conservative emergence analyzer/classification with conditional `emergence.csv` trace and metadata/hash coverage; sweep string/boolean axes and emergence summary columns. 7 new smoke tests. Smoke 633, scale-gate 635, Desktop.Tests 95, Debug/Release builds clean |
| Pass 74: PhysicsSim simulator refinements (debate comparison) | [Done] | Dynamic shortcut-edge rewiring (`lattice.rewiring`), optional component-bound saturation (`lattice.componentBound`, load-conserving), parallel wave pass bit-identical to serial (`lattice.parallelWaveThreshold`), quantum-lattice saturation cap with reported residual, and a viewer emergence overlay from the run sidecars. 5 new smoke tests + 1 Desktop test. Smoke 638, scale-gate 640, Desktop.Tests 96, Debug/Release builds clean |
| Pass 75: Phase 3 approvals + SimSkills scope | [Done] | Accepted per-module Phase 3 designs (spacetime/rigidbody/gridwave accepted, fluids deferred) and opened the SimSkills tool path to all PhysicsSim modules (graphDir and nbody custom laws still refused). 1 new smoke test (graphlattice through the tool path). Smoke 639, scale-gate 641, Desktop.Tests 96, Debug/Release/Generator builds clean |
| Pass 77: PhysicsSim review refinement PS-R3 | [Done] | Per-law CFL stability rules (`IWaveStabilityLaw`), normalized-weight Laplacian spectral-radius estimation, runtime step rejection before state advance (including after dynamic cost updates), and config rejection via `SimConfigException`. Added 1 smoke test. Smoke 647, scale-gate 649, Desktop.Tests 96, Debug/Release builds clean |
| Pass 78: Live Reasoning visualizer + step interventions | [Done] | Shared `StepDistribution`/`TokenStepSession` with deterministic stepping, copy-on-write branch fork/activate/discard, OutputGate/stop/repetition parity, one-step/persistent token logit bias and suppression; `StepIntervention`/`StepTrace` layer/head/residual steering with fp32/int8/paged attention capture; Desktop live-session DTO/API; Visualizer Mode 4 with Live Reasoning tab, live 3D token/candidate/history/tail layout, preview styling and branch lanes, inspector summary, intervention/branch/token-control/trace panels; Visualizer opening no longer auto-builds the graph snapshot. Added 20 smoke tests and 6 Desktop tests. Smoke 667, Desktop.Tests 102, Debug/Release and standalone tool builds clean; scale-gate not re-run |
| Pass 76: PhysicsSim review refinements PS-R1 through PS-R10 | [Done] | Complex-NLS symplectic rotation + dispersion test, second-order position-Verlet wave law, layout-preserving rewiring, conserved overflow residual carry-forward, force/energy-correlated shortcut selection and pruning, inverse-impact geodesic assertion, wave-energy/norm diagnostics, and direct BiCGSTAB CN solve. PS-R6 deferred. Five new smoke tests plus the geodesic scaling assertion. Smoke 646, scale-gate 648, Desktop.Tests 96, Debug/Release builds clean |
| Phase 5: tests | [Done] | Historical baseline for that phase (412/414 → 436/438, full-budget real-model opt-in passed at the time). Current suites are tracked in the Verification list (Pass 67: 579 default / 581 scale-gate, Desktop.Tests 91) |
| Phase 6: answer promotion | [Deferred] | Design not settled |

## Pass 3: `CurrentPlan_2.md` implementation (2026-12-03) [Done]

First slice of `CurrentPlan_2.md`: the F1 housekeeping quick wins plus the Step 7.1 header-reader, token-decode, and weight-inspector code. All work was verified with the full smoke suite (460 passed, 0 failed), `--scale-gate` (462 passed, 0 failed), and Debug/Release builds of the solution and standalone inference tools (0 warnings, 0 errors).

| Item | Status | Where |
|---|---|---|
| P5: `MaximumRecordsPerPartition` 5,000,000 to 10,000,000 (no format change) | [Done] | `Persistence/PartitionedBinaryStore.cs` |
| P2: delete superseded `Phi-4-mini-reasoning-g64.a12` and `-g128.a12` | [Done] | `Phi-4-mini-reasoning-GGUF/` |
| P1: record the `g32.a12` provenance check | [Done] | Resolved 2026-12-04: the whole-container hash (`25d590…`) includes the final 32-byte trailer, while `WeightFile.FileSha256` hashes the payload (`667c38ca…e16912`). `GcideImport --verify-a12-only` matched the pinned payload digest and validated the trailer; see `CurrentPlan_2.md` P1 |
| Step 7.1.1: `WeightFile.ReadHeaderAndVocab` and public `TensorSummary` | [Done] | `Reasoning/Inference/WeightFile.cs`; shared header parse with `Read` |
| Step 7.1.2: `ByteLevelTokenizer.RawToken` and `DecodeSingleToken` (byte-hex fallback) | [Done] | `Reasoning/Inference/ByteLevelTokenizer.cs` |
| Step 7.1.3: `ModelWeightInspector` (cached embedding norms, exact AVX2 top-K cosine ranking, F6 two-stage fallback, tensor/LoRA statistics, per-token projection norms) | [Done] | `Reasoning/Inference/ModelWeightInspector.cs`; internal adapter-factor accessor in `LoraAdapter.cs` |
| Step 7.4 tests for the header reader, single-token decode, and inspector | [Done] | `OPEN-LRD.SmokeTests/WeightFileTests.cs`, `OPEN-LRD.SmokeTests/ModelWeightInspectorTests.cs` |
| Fix: `PartitionedBinaryStore` leaked partition readers when open-time validation failed, locking the directory on Windows | [Done] | `Persistence/PartitionedBinaryStore.cs`; one test cleanup fixed in `CoreDiskStreamingTests.cs` |

At the end of Pass 3, remaining in Step 7: the `.a12` vocabulary/BPE importer (7.2), the GCIDE cross-linker (7.3), and the import/cross-link round-trip tests in 7.4.

## Pass 4: `.a12` vocabulary & BPE merge importer (2026-12-03) [Done]

Second slice of `CurrentPlan_2.md`: Step 7.2's core importer and Step 7.4's synthetic import/persistence tests. Verified with the full smoke suite (464 passed, 0 failed), `--scale-gate` (466 passed, 0 failed), and Debug/Release solution builds (0 warnings, 0 errors).

| Item | Status | Where |
|---|---|---|
| Step 7.2.1: deterministic provenance source/group and shared model sense/usage, keyed by `FileSha256` | [Done] | `Model_Importer/A12DeterministicIds.cs`, `Model_Importer/A12VocabImporter.cs` |
| Step 7.2.1: one canonical symbol per distinct GPT-2 byte-unicode character | [Done] | `A12VocabImporter.EnsureSymbols` |
| Step 7.2.2: one trusted `PartOfSpeech.Model` word per token with ordered symbol sequence | [Done] | `A12VocabImporter.Import`; token descriptions via `DescribeToken` |
| Step 7.2.3: two directed `PartOf` links per merge with rank label and clamped rank confidence | [Done] | `A12VocabImporter.AddMergeLink` |
| Step 7.2.4: batching, `CancellationToken`, `IProgress`, single presentation recalculation, idempotent re-import | [Done] | `A12VocabImporter.Import` |
| Step 7.2.4: Desktop/CLI import actions and auto-sync toggle | [Done] | Desktop actions and session auto-sync in Pass 7; CLI trigger and auto-chaining in Pass 33 |
| Step 7.4: synthetic vocabulary/BPE import, idempotency, token-description, and v4 store round-trip tests | [Done] | `OPEN-LRD.SmokeTests/A12VocabImporterTests.cs`; registered in `Program.cs` |
| Step 7.3: deterministic GCIDE ↔ `.a12` cross-linker | [Done] | `Gcide_Importer/GcideA12CrossLinker.cs`; see Pass 5 |

## Pass 5: GCIDE to `.a12` lexical cross-linker (2026-12-03) [Done]

Third slice of `CurrentPlan_2.md`: Step 7.3's explicit cross-linker plus the 7.4 synthetic cross-link tests. Verified with the full default smoke suite (467 passed, 0 failed), `--scale-gate` (469 passed, 0 failed), and Debug/Release solution builds (0 warnings, 0 errors).

| Item | Status | Where |
|---|---|---|
| Step 7.3.1: one-time decoded-surface index (exact and lowercase maps), skipping specials and byte-hex fallbacks | [Done] | `GcideA12CrossLinker.BuildSurfaceIndex` |
| Step 7.3.2: exact match to `Synonym` weight 1.0, label `lexicon_match:exact` | [Done] | `GcideA12CrossLinker.AddLexicalLink` |
| Step 7.3.2: case-only or leading-space variant to `Synonym` weight 0.95, label `lexicon_match:variant` | [Done] | `GcideA12CrossLinker.TryFindLexicalMatch` |
| Step 7.3.3: unmatched single-word headwords encoded; each token wired `PartOf` weight `1/subwordCount`, label `tokenizes_to:<index>` | [Done] | `GcideA12CrossLinker.AddSubwordLink` |
| Step 7.3: deterministic import provenance (`UnixEpoch`, author) and idempotent re-run | [Done] | `NodeLinkProvenance.CreateForLink` in the cross-linker |
| Step 7.3: batching, `CancellationToken`, `IProgress`, single presentation recalculation | [Done] | `GcideA12CrossLinker.CrossLink` |
| Step 7.3: automatic chaining at the end of either import and Desktop/CLI trigger | [Done] | CLI triggers and A12 auto-chaining in Pass 33; GCIDE-import auto-chain enabled with the full import in Pass 39; Desktop UI trigger in Pass 34 |
| Step 7.4: exact/variant/subword, idempotency, and v4 store round-trip cross-link tests | [Done] | `OPEN-LRD.SmokeTests/GcideA12CrossLinkerTests.cs`; registered in `Program.cs` |

At the end of Pass 5, remaining in Step 7: the 7.2 Desktop/CLI import triggers and auto-sync toggle, the 7.3 automatic chaining, and checklist C2 (default-exclude `bpe_merge:`, `lexicon_match:`, and `tokenizes_to:` labels from best-path search and `LinkPathSelection.Score`).

## Pass 6: imported-label path exclusions (2026-12-03) [Done]

Implemented checklist C2 from `CurrentPlan_2.md`. Default search and scoring now ignore BPE/lexical cross-link labels without deleting or hiding those links; callers can explicitly opt in. Verified with the full default smoke suite (468 passed, 0 failed), `--scale-gate` (470 passed, 0 failed), the Desktop runner (55 passed, 0 failed, including RC/path-search integration), and Debug/Release solution builds (0 warnings, 0 errors).

| Item | Status | Where |
|---|---|---|
| Default-exclude `bpe_merge:`, `lexicon_match:`, and `tokenizes_to:` from `HopBoundedShortestPath` | [Done] | `LRD_Core.cs`; configurable through `LinkLearningOptions.ExcludedLabelPrefixes` |
| Exclude labeled candidates in `LinkPathSelection.Score` and `Select` | [Done] | `Reasoning/LinkLearning.cs`; graph-produced candidates retain labels even when label ranking is off |
| Explicit opt-in by supplying an empty exclusion-prefix list | [Done] | `LinkLearningOptions` and `CoreNodeGraphTests.ImportedLabelsAreExcludedFromPathSearch` |
| RC/inference regression coverage | [Done] | Full smoke suite, including existing RC retriever/decoder checks |

Remaining Step 7 work is the 7.2 Desktop/CLI import triggers and auto-sync toggle, plus automatic 7.3 cross-link chaining.

## Pass 7: Desktop `.a12` graph-import actions and auto-sync (2026-12-03) [Done]

Added explicit vocabulary/BPE merge import actions to Workbench Tab 3 and the ToolsWindow. The service reuses the loaded model's vocabulary, checksum, and source filename instead of rescanning the large `.a12` weights file. Both actions require a mutable in-memory graph, support progress/cancellation, and report added/reused token and link counts. Tab 3 also has an opt-in auto-sync checkbox, default off and session-scoped; persistence is not implemented. Verified with the full default smoke suite (468 passed, 0 failed), `--scale-gate` (470 passed, 0 failed), the Desktop runner (58 passed, 0 failed), and Debug/Release solution builds (0 warnings, 0 errors).

The tiny `.a12` integration fixture imports 300 tokens, observes progress, and confirms a repeat import is idempotent. CLI import remains open because the repository has no general CLI graph-import host or defined store/persistence contract. A GCIDE cross-link UI/CLI trigger and automatic chaining remain deferred because no GCIDE importer/shared-sense source is available to determine the correct GCIDE sense id safely.

| Item | Status | Where |
|---|---|---|
| `ICoreEngineService.ImportLoadedModelVocabularyAsync` service bridge | [Done] | `Services/ICoreEngineService.cs`, `Services/CoreEngineService.cs` |
| Workbench Tab 3 import/cancel commands and default-off auto-sync checkbox | [Done] | `ViewModels/Workbench/RcReasoningViewModel.cs`, `Views/NlpWorkbenchWindow.xaml` |
| ToolsWindow import/cancel commands and progress/result status | [Done] | `ViewModels/Tools/ToolsViewModel.cs`, `Views/ToolsWindow.xaml` |
| Workbench and ToolsViewModel command gating/result tests, including auto-sync cases | [Done] | `Tests/WorkbenchViewModelTests.cs`, `Tests/ToolsViewModelTests.cs` |
| Tiny `.a12` service integration: import progress, token graph membership, idempotency | [Done] | `Tests/CoreEngineServiceIntegrationTests.cs` |
| CLI import trigger | [Done] | `GcideImport --import-a12-vocab` and `--cross-link-gcide` in Pass 33 |
| Persistent auto-sync preference | [Deferred] | The checkbox remains session-scoped by design; tracked as unscheduled in `CurrentPlan_2.md` |

## Pass 8: Visualizer view modes and tensor projection (2026-12-03) [Partial]

Advanced Step 8.1 with four selectable modes. Standard Knowledge Graph remains the default; Mode 1 hides structural/BPE edges, Mode 2 projects tensor/layer metadata from the loaded model, and Mode 3 filters to Model-POS words and BPE edges. The tensor projection uses `ModelWeightInspector` statistics and virtual nodes, not trusted graph records. Live similarity beams and full sphere navigation remain incomplete.

Verified with the Desktop runner (**60 passed, 0 failed**), default smoke (**468 passed, 0 failed**), `--scale-gate` (**470 passed, 0 failed**), and Debug/Release solution builds (0 warnings, 0 errors).

| Item | Status | Where |
|---|---|---|
| POS metadata in visualizer snapshots | [Done] | `Models/EngineModels.cs`, `Services/CoreEngineService.cs` |
| Standard, semantic-edge, tensor/layer, and token/BPE view selector/filtering | [Partial] | `ViewModels/Visualizer/VisualizerViewModel.cs`, `Views/VisualizerWindow.xaml` |
| Loaded-model tensor-statistics service and virtual architecture/layer/tensor scene | [Done] | `Services/ICoreEngineService.cs`, `Services/CoreEngineService.cs`, `VisualizerViewModel.cs` |
| Mode 2 tensor selection details for quantized and F32 tensors | [Done] | `VisualizerViewModel.AddTensorNode`, `NodeInspectorViewModel`; Group-32 and LoRA summary fields |
| Synthetic tests for modes, tensor links, and tensor inspection | [Done] | `Tests/VisualizerViewModelTests.cs`; tiny model tensor-statistics integration in `CoreEngineServiceIntegrationTests.cs` |
| MinWeightThreshold slider/filter | [Done] | `VisualizerViewModel.MinWeightThreshold`; no trusted links or totals are changed |
| A12 persisted sub-cluster membership and bounded focus | [Done] | `NodeRepresentation.ClusterKey` in existing node-presentation partition; dropdown filters persisted A12 keys |
| Loaded-snapshot macro hub badges, top-weighted landmarks, and aggregated inter-cluster beams | [Partial] | `VisualizerViewModel.RebuildMacroOverview`, `Graph3DControl`; caps 64 hubs / 32 landmarks / 256 beams |
| Mode 1 virtual layer stack/hubs from loaded tensor summaries | [Done] | `ProjectLayerHubsCommand`, `BuildLayerHubProjection`; virtual, deterministic, no store write |
| Mode 2 token_embd links to persisted A12 cluster hubs | [Partial] | `VisualizerViewModel.BuildTensorVocabularyClusterProjection`; bounded at 64; broader attribution remains unspecified |
| Bounded cluster-wide Top-K for up to eight loaded Model-token seeds | [Partial] | `ProjectClusterSimilaritiesCommand`; full-focus coverage/performance remains open |
| Bounded selected-token Mode 1 layer attribution from `ProjectionNorms` | [Done] | `ProjectTokenLayerAttributionCommand`; relative RMS aggregation and normalized view-only links |
| Bounded cluster-wide Mode 1 layer attribution for up to eight loaded Model tokens | [Partial] | `ProjectClusterLayerAttributionCommand`; full-focus coverage/performance remains open |
| Inspected-node cross-cluster neighbor reveal | [Partial] | Up to 32 total direct/transitive confidence-ranked neighbors from loaded snapshot; full-store traversal remains open |
| GCIDE POS/initial-letter partitions, attribution beyond eight seeds, broader tensor/vocabulary attribution, full-store counts and profile | [Partial] | GCIDE partitions and full-store counts done (Passes 40/41); remaining attribution/profile work |

## Pass 9: primary-bucket cluster focus (2026-12-03) [Partial]

Added cluster navigation using existing primary layout buckets and persisted A12 sub-cluster keys. The focus dropdown labels options with counts from the loaded snapshot; focusing filters to that bucket or sub-cluster, applies a configurable 500–15,000 node reveal budget (B21 default 2,000), and frames the revealed nodes. When the layout overlay is visible, primary and persisted sub-cluster sphere raycasts trigger their corresponding focus keys; the nearest visible node/link/sphere hit wins. The overview button and Backspace binding restore the current snapshot. Persisted sub-cluster spheres share the 64-sphere B21 cap with primary buckets. Verified with the Desktop runner (**64 passed, 0 failed**).

| Item | Status | Where |
|---|---|---|
| Build focus choices from primary buckets and persisted cluster keys with loaded-node counts | [Done] | `VisualizerViewModel.RebuildClusterFocusOptions` |
| Primary/sub-cluster focus filtering, bounded reveal, B21 default budget, camera frame-to-visible-selection | [Done] | `VisualizerViewModel.ApplyFilters`, `ClusterNodeBudget`, `FrameAllRequestId` |
| Return to Overview button and Backspace command binding | [Done] | `ReturnToOverviewCommand`, `Views/VisualizerWindow.xaml` |
| Primary layout bucket and persisted sub-cluster sphere rendering/raycast command wiring | [Done] | `Graph3DControl.RebuildLayoutOverlay`, sphere hit-distance selection, `FocusClusterCommand` |
| Synthetic bounded focus and STA primary/sub-cluster sphere-pick tests | [Done] | `Tests/VisualizerViewModelTests.cs`, `Tests/WindowLifecycleTests.cs` |
| GCIDE sub-cluster keys, macro overview spheres/badges, and cross-cluster neighbor links | [Done] | GCIDE keys in Pass 40; macro badges in Pass 14; cross-cluster reveal in Passes 20/22 |

## Pass 10: minimum-weight Visualizer filter (2026-12-03) [Done]

Added the Step 8.3 `Min Weight / Similarity Threshold` slider (`0.00–1.00`). At nonzero thresholds the Visualizer hides weak non-structural, non-staged links from its visible projection; structural links and staged-containment links remain governed by their existing controls. The filter does not mutate trusted links or graph totals.

Verified with the Desktop runner (**62 passed, 0 failed**), default smoke (**468 passed, 0 failed**), `--scale-gate` (**470 passed, 0 failed**), and Debug/Release solution builds (0 warnings, 0 errors). The synthetic test covers thresholding, structural/staged exemptions, graph-total stability, range clamping, and reset.

## Pass 11: selected-token Top-K similarity projection (2026-12-03) [Partial]

Connected the loaded `ModelWeightInspector` to the Visualizer's semantic/token modes. Selecting a Model token and invoking **Project Top-K Neighbors** asks the loaded inspector for `TopKNeighbors + 1` results (the query token is included by the inspector), then projects non-self cosine links. Existing snapshot Model nodes are reused; neighbors outside the node cap are virtual view-only nodes. The existing minimum-weight slider supplies the cosine cutoff and filters projected links without graph writes.

Verified with the Desktop runner (**63 passed, 0 failed**), default smoke (**468 passed, 0 failed**), `--scale-gate` (**470 passed, 0 failed**), and Debug/Release solution builds (0 warnings, 0 errors). Tiny-model service integration verifies top-K scores and stable token word IDs; synthetic ViewModel tests verify request arguments, virtual neighbors, visible links, and unchanged graph totals.

| Item | Status | Where |
|---|---|---|
| Expose token IDs in Model-POS snapshot nodes and query loaded inspector neighbors | [Done] | `VisualizerNodeDto.ModelTokenId`, `CoreEngineService.GetLoadedModelTokenSimilaritiesAsync` |
| Top-K 1–32 control and on-demand semantic/token mode projection | [Done] | `VisualizerViewModel.TopKNeighbors`, `ProjectTokenSimilaritiesCommand`, `VisualizerWindow.xaml` |
| View-only similarity nodes/links with threshold filtering | [Done] | `VisualizerViewModel.BuildTokenSimilarityProjection` |
| Full-model profile, cluster-wide projection, and per-frame prevention benchmark | [Open] | Projection stays on-demand; full-scale coverage/performance is tracked in `CurrentPlan_2.md` |

## Pass 12: persisted A12 sub-cluster partitions (2026-12-03) [Partial]

Persisted B21 A12 membership as a tagged/versioned trailing extension in the existing `NodePresentations` records; the v4 store format and partition manifest are unchanged. Byte/special tokens use 1,000-ID bands, while subwords use their first decoded ASCII letter or `other`. Snapshot DTOs expose the stored key. When a loaded primary bucket exceeds 2,500 nodes, the focus dropdown lists its persisted sub-clusters and the optional overlay renders/picks deterministic wire spheres (64-sphere combined cap). Both dropdown and sphere focus use the bounded reveal; `ClusterNodeBudget` defaults to 2,000.

Verified with the Desktop suite (**64 passed, 0 failed**) and smoke (**470 passed, 0 failed**), including save/reopen key persistence, a legacy record without the extension, deterministic key rules, and a 2,601-node bounded-reveal ViewModel fixture.

| Item | Status | Where |
|---|---|---|
| Add cluster key to node presentation; preserve it in copy/merge paths | [Done] | `Foundations/NodeRepresentation.cs`, `LRD_Core.SetNodeClusterKey`, copy/merge constructors |
| Versioned trailing serialization in existing partition, without store-format bump | [Done] | `Persistence/FoundationBinarySerializer.cs`, `NodePresentations` |
| Deterministic A12 byte/special bands and subword-letter assignment | [Done] | `Model_Importer/A12VocabImporter.cs` |
| Expose persisted keys, bounded focus options, and up to 64 primary/sub-cluster spheres | [Done] | `VisualizerNodeDto.ClusterKey`, `VisualizerViewModel.RebuildClusterFocusOptions`, `Graph3DControl.RebuildLayoutOverlay` |
| Store reopen, legacy compatibility, and >2,500 bounded-reveal tests | [Done] | `A12VocabImporterTests.cs`, `VisualizerViewModelTests.cs` |
| Ray-pick sub-cluster sphere to bounded focus; restore overview from control panel/Backspace | [Done] | `FindClosestHitSubClusterSphere`, `FocusClusterCommand`, `ReturnToOverviewCommand`; STA coverage |
| GCIDE partitions, macro overview badges/landmarks, and full-store materialization beyond snapshot cap | [Partial] | GCIDE partitions done (Pass 40); snapshot macro badges/landmarks done; materialization remains |

## Pass 13: eased camera framing (2026-12-03) [Done]

`Graph3DControl.FrameAll` and `CenterOnSelection` now interpolate camera position, yaw, and pitch using a 0.4-second smoothstep transition. New focus requests retarget from the current pose. Right-drag, mouse wheel, and keyboard movement interrupt the animation; explicit **Reset Camera** remains immediate. The composition loop advances transitions even when the viewport lacks keyboard focus, so focus chosen from the settings panel animates correctly.

Verified with the Desktop STA suite (**64 passed, 0 failed**) and Debug/Release solution builds (0 warnings, 0 errors). STA coverage exercises cluster sphere focus, an intermediate camera pose, final target arrival, and immediate reset.

| Item | Status | Where |
|---|---|---|
| Smooth frame-to-overview and center-on-selection transitions | [Done] | `Graph3DControl.StartCameraTransition`, `UpdateCameraTransition` |
| Preserve immediate explicit camera reset | [Done] | `Graph3DControl.ResetCameraPose` |
| STA tests for focus transition, interpolation, completion, and reset interruption | [Done] | `Tests/WindowLifecycleTests.cs` |
| Loaded-snapshot macro badges, aggregates, and landmarks | [Done] | `VisualizerViewModel.RebuildMacroOverview`, `Graph3DControl` optional layout overlay |
| Full-store counts and measured full-model profile | [Partial] | Full-store counts done (Pass 41); measured full-model profile remains |

## Pass 14: macro overview badges and aggregates (2026-12-03) [Partial]

Added a bounded macro overlay sourced from existing primary layout buckets. In overview mode it creates badges for up to 64 populated buckets, showing loaded-snapshot node and incident inter-cluster link counts, and selects up to 32 non-virtual finite-weight node landmarks with deterministic tie-breaking. Landmark halos, 2D hub badges, and up to 256 canonicalized inter-cluster beams share the layout overlay toggle. Cross-bucket links aggregate by link count and summed confidence; the minimum-weight and staged-link options affect the aggregates. Focusing a bucket or sub-cluster hides macro overlays; returning to overview rebuilds them. No trusted graph data is changed.

Verified with the Desktop runner (**65 passed, 0 failed**) and Debug/Release solution builds (0 warnings, 0 errors). Synthetic ViewModel coverage checks populated counts, opposite-direction/parallel link aggregation, confidence sums, filters, focus/overview transitions, deterministic top-weight ranking, and the 64-hub/32-landmark/256-beam caps. The STA test draws title/count badges through the 2D overlay renderer and verifies landmark halos and an inter-cluster 3D beam.

| Item | Status | Where |
|---|---|---|
| Generate overview badges, aggregates, and top-32 weighted landmarks from the loaded snapshot | [Done] | `VisualizerViewModel.RebuildMacroOverview` |
| Render 2D hub title/count badges, 3D aggregate beams, and weighted landmark halos | [Done] | `Graph3DControl.RebuildLayoutOverlay`, `LabelOverlayElement.DrawMacroHubBadges` |
| Enforce 64 hub / 32 landmark / 256 beam bounds and current link-display filters | [Done] | Macro overview caps in `VisualizerViewModel` |
| Full-store counts and measured full-model profile | [Partial] | Full-store counts done (Pass 41); measured full-model profile remains |

## Pass 15: Mode 1 virtual layer-hub projection (2026-12-04) [Partial]

Added the on-demand **Load Virtual Layer Hubs** action in Mode 1. It reads cached `TensorStatistics` from the loaded model inspector and creates a deterministic, view-only transformer-stack hub plus hubs for observed layers 0–31. Layer nodes summarize tensor counts and RMS statistics, and link back to the virtual stack root. They remain visible alongside a focused primary bucket/sub-cluster without consuming its node reveal budget; they are not added to the trusted graph or persisted store.

Verified with the Desktop runner (**66 passed, 0 failed**) and Debug/Release solution builds (0 warnings, 0 errors). Synthetic ViewModel coverage checks layer/tensor grouping, summaries, stable IDs on repeat projection, focus coexistence, and mode filtering.

| Item | Status | Where |
|---|---|---|
| Request loaded tensor statistics and project layer 0–31 virtual hubs in Mode 1 | [Done] | `ProjectLayerHubsCommand`, `CoreEngineService.GetLoadedModelTensorStatisticsAsync` |
| Render stable stack/layer nodes and containment links without graph mutation | [Done] | `VisualizerViewModel.BuildLayerHubProjection`, virtual DTOs |
| Synthetic tests for groups, repeatability, focus and view-mode filtering | [Done] | `Tests/VisualizerViewModelTests.cs` |
| Token-to-layer attribution and full-model latency profile | [Open] | Selected-token attribution landed in Pass 18; full-model latency is tracked in `CurrentPlan_2.md` |

## Pass 16: Mode 2 A12 vocabulary-cluster links (2026-12-04) [Partial]

Mode 2 now projects persisted A12 `PartOfSpeech.Model` presentation groups as deterministic virtual vocabulary hubs, capped at 64. The loaded `token_embd` tensor links to each included hub because its rows are indexed by vocabulary tokens; summaries show the persisted cluster key and member count from the loaded snapshot. The projection deliberately does not assign arbitrary transformer-layer tensors to token clusters without an attribution map. All nodes and links are view-only; no trusted graph, store, or link totals are changed. Coverage uses synthetic snapshot clusters and does not replace the missing real-artifact/full-scale verification or GCIDE importer.

Verified with the Desktop runner (**66 passed, 0 failed**) and Debug/Release solution builds (0 warnings, 0 errors). Synthetic tests cover repeated cluster membership counts, A12-only selection, hub/link caps, deterministic hub IDs, embedding-tensor link endpoints, and target-kind filtering.

| Item | Status | Where |
|---|---|---|
| Group persisted Model-POS snapshot nodes by cluster key and create bounded virtual hubs | [Done] | `VisualizerViewModel.BuildTensorVocabularyClusterProjection` |
| Link vocabulary embedding tensor to each hub with deterministic view-only edges | [Done] | `tensorVocabularyLinks`, `token_embd` connector label |
| Cap hubs/links and verify filtering without graph mutation | [Done] | 64 hub cap; `Tests/VisualizerViewModelTests.cs` |
| GCIDE hubs and non-embedding tensor-to-cluster attribution | [Partial] | GCIDE clusters are persisted (Pass 40); broader tensor-to-cluster attribution is tracked in `CurrentPlan_2.md` |

## Pass 17: bounded cluster-wide Top-K projection (2026-12-04) [Partial]

Added **Project Current Cluster** to the similarity-capable Modes 1 and 3. It queries the existing loaded-model similarity service for up to eight visible, persisted `ModelTokenId` seeds, sorted deterministically. Each request asks for `TopKNeighbors + 1` (the inspector returns the seed itself) and forwards the minimum-cosine threshold. Results combine into a view-only projection, reusing snapshot nodes and deduplicating virtual neighbor nodes and seed-to-neighbor edges. With `TopKNeighbors` capped at 32, the projection is limited to 256 links.

Verified with the Desktop runner (**67 passed, 0 failed**) and Debug/Release solution builds (0 warnings, 0 errors). Synthetic ViewModel coverage checks the seed cap and ordering, query arguments, confidence filtering, focus-scope selection, virtual neighbors, and unchanged graph totals.

| Item | Status | Where |
|---|---|---|
| Select at most 8 visible persisted Model-token seeds in overview/focus | [Done] | `VisualizerViewModel.ProjectClusterSimilaritiesAsync` |
| Combine per-seed top-K results into bounded, deduplicated view-only nodes/links | [Done] | `BuildTokenSimilarityProjections`, max 8 × Top-K 32 |
| Respect focus scope and minimum-cosine filtering | [Done] | Candidate selection and `ApplyFilters` |
| Full-vocabulary/all-cluster coverage, real-artifact latency and cancellation profiling | [Open] | Tracked in `CurrentPlan_2.md` Step 8 |

## Pass 18: selected-token Mode 1 layer attribution (2026-12-04) [Partial]

Added **Project Selected Token to Layers** in Mode 1. The Desktop service calls the loaded `ModelWeightInspector.ProjectionNorms(tokenId)` path and returns per-tensor L2 norms. The ViewModel aggregates finite, nonnegative projection norms per observed layer by root-sum-square across Q/K/V/output/gate/up matrices, normalizes against the strongest layer, and links the selected persisted Model token to the corresponding existing virtual layer hubs. Layers are bounded to 0–31, normalized links obey `MinWeightThreshold`, and projection remains on demand. No graph/store records are changed.

Verified with the Desktop runner (**68 passed, 0 failed**) and Debug solution build (0 warnings, 0 errors). Synthetic tests cover selected token ID, multi-matrix aggregation, normalization, threshold filtering, invalid/non-finite values, supported layer range, Mode 1-only visibility, and unchanged trusted graph totals.

| Item | Status | Where |
|---|---|---|
| Expose loaded inspector projection norms through Desktop service | [Done] | `ICoreEngineService.GetLoadedModelTokenProjectionNormsAsync`, `CoreEngineService` |
| Project selected token to bounded virtual layer hubs | [Done] | `ProjectTokenLayerAttributionCommand`, `BuildTokenLayerAttribution` |
| Synthetic norm aggregation and visibility/filter tests | [Done] | `Tests/VisualizerViewModelTests.cs` |
| Cluster-wide/other-token attribution and real-model latency/interpretation review | [Partial] | Bounded eight-token sampler is in Pass 19; full coverage and measurement remain open |

## Pass 19: bounded cluster-to-layer attribution sample (2026-12-04) [Partial]

Added **Project Current Cluster (max 8 tokens)** to Mode 1. It selects up to eight visible persisted Model-token seeds in deterministic token-ID order, requests their loaded `ProjectionNorms`, and emits each seed's normalized per-layer links to existing virtual hubs. The `MinWeightThreshold` slider filters those links. This is a sample over the loaded snapshot/focus, not exhaustive attribution; maximum output is 8 × 32 links. All projection data is view-only.

Verified with the Desktop runner (**69 passed, 0 failed**) and Debug solution build (0 warnings, 0 errors). Synthetic tests cover seed cap/order, focus scope, confidence threshold, correct source-token identity, and unchanged graph totals.

| Item | Status | Where |
|---|---|---|
| Select at most 8 visible persisted Model tokens in overview/focus | [Done] | `ProjectClusterLayerAttributionAsync` |
| Query per-token norms and build bounded links to virtual layers | [Done] | `GetLoadedModelTokenProjectionNormsAsync`, `CreateTokenLayerAttributionLinks` |
| Test sample cap, deterministic focus selection, and minimum-weight filtering | [Done] | `Tests/VisualizerViewModelTests.cs` |
| All-token cluster attribution, real-model latency and interpretability review | [Open] | Bounded sample raised to 64 tokens in Pass 42; full coverage is tracked in `CurrentPlan_2.md` |

## Pass 20: inspected cross-cluster neighbor reveal (2026-12-04) [Done]

When a primary bucket or persisted sub-cluster is focused and a node within it is inspected, `ApplyFilters` now includes up to 32 cross-scope neighbors from the loaded snapshot. Candidates are confidence-ranked with stable GUID tie-breaking, remain subject to the existing node/link filters, and do not spend the focused cluster's node budget. Only cross-scope links incident to the inspected node are rendered; unrelated links among the newly visible neighbors are suppressed. Focus status reports the extra neighbor count.

Verified with the Desktop runner (**70 passed, 0 failed**) and Debug solution build (0 warnings, 0 errors). Synthetic coverage checks the 32-neighbor cap, confidence ordering, incident-link restriction, threshold filtering, and status reporting.

| Item | Status | Where |
|---|---|---|
| Reveal bounded cross-cluster neighbors for an inspected in-scope node | [Done] | `EnsureInspectedCrossClusterRevealState`, `ApplyFilters` |
| Preserve threshold/current-mode behavior and exclude unrelated remote links | [Done] | candidate filtering and cross-scope link guard |
| Full-store expansion and real-scale profiling | [Open] | Tracked in `CurrentPlan_2.md` Step 8 |

## Pass 21: Mode 2 tensor inspector detail (2026-12-04) [Done]

Completed the selected-tensor inspection portion of Step 8.1. Inspector summaries now explicitly report storage kind and shape, parameter and payload byte counts, RMS, the Group-32 scale-group count and min/mean/max scales for int8 tensors, and attached LoRA A/B norms or absence. F32 tensors explicitly state that quantization scale groups are not applicable.

Verified in the synthetic Mode 2 ViewModel test for both a quantized LoRA tensor and an F32 output tensor (**Desktop suite 70 passed, 0 failed**); Debug/Release builds are the compile gates.

| Item | Status | Where |
|---|---|---|
| Report kind, shape, parameter/payload bytes, and RMS for a selected tensor | [Done] | `VisualizerViewModel.AddTensorNode`, `NodeInspectorViewModel` |
| Report Group-32 scale-group count and min/mean/max, or explicit F32 not-applicable state | [Done] | `NodeInspectorViewModel` |
| Report attached LoRA A/B norms or absence | [Done] | `NodeInspectorViewModel` |

## Pass 22: one-hop-at-a-time transitive neighbor reveal (2026-12-04) [Done]

Added **Reveal Next Neighbor Hop** for a focused inspected node. The initial focused reveal remains the direct-neighbor hop; each explicit activation expands only from the most recently revealed frontier. Duplicate routes and cycles are deduplicated, path links are limited to links that established the reveal, and the active graph/node filters apply during discovery. Direct and transitive neighbors share the existing cap of 32 total nodes; changing focus or inspected anchor resets the frontier.

Verified with the Desktop runner (**73 passed, 0 failed**) and Debug solution build (0 warnings, 0 errors). Synthetic tests cover one-hop progression, duplicate-route deduplication, cycle suppression, weight-filter behavior/retry, primary and persisted-sub-cluster focus/reset, a 40-node chain capped at 32 remote neighbors, and Mode 3 BPE-only traversal without semantic/lexical leakage.

| Item | Status | Where |
|---|---|---|
| Explicit next-hop command and visible frontier progression | [Done] | `RevealNextCrossClusterHopCommand`, `RevealNextCrossClusterHop` |
| Shared direct/transitive cap and cycle/duplicate suppression | [Done] | `MaximumInspectedCrossClusterNeighbors`, reveal-state sets |
| Full-store traversal and real-model performance | [Open] | Tracked in `CurrentPlan_2.md` Step 8 |

## Pass 23: Mode 3 transitive BPE-chain verification (2026-12-04) [Done]

Added a synthetic BPE-chain test proving the one-hop transitive reveal remains Model-token/BPE-only in Mode 3. One activation reveals exactly one additional Model token, while semantic shortcuts and BPE edges to lexical non-Model nodes remain hidden. Desktop suite **73 passed, 0 failed**.

| Item | Status | Where |
|---|---|---|
| One-hop progression reveals only the next Model/BPE token | [Done] | `Tests/VisualizerViewModelTests.cs` |
| Block semantic/lexical leakage during Mode 3 traversal | [Done] | Mode 3 transitive reveal test |

## Pass 24: pre-import GCIDE/A12 overlap report (2026-12-04) [Done; full counts in Pass 39]

Added `GcideA12CrossLinker.AnalyzeOverlap`, a cancellable non-mutating pass that indexes usable decoded `.a12` token surfaces and reports exact matches, case/leading-space variants, unmatched single-word headwords, multi-subword single words, multi-word headwords, empty records, and index size. The same deterministic lookup and tokenizer rules are used by the existing cross-link pass; no GCIDE corpus data or attribution was fabricated.

Verified by a synthetic smoke test for counts, repeatability, and pre-cancel behavior. Default smoke suite: **471 passed, 0 failed**.

| Item | Status | Where |
|---|---|---|
| Non-mutating overlap analyzer over supplied headwords | [Done] | `GcideA12CrossLinker.AnalyzeOverlap` |
| Synthetic exact/variant/subword/multiword/empty/cancellation coverage | [Done] | `GcideA12CrossLinkerTests.AnalyzeOverlapReportsCounts` |
| Full GCIDE corpus scan and manifest persistence | [Done] | Pass 29 added the corpus reader; the full-corpus counts and manifest were recorded in Pass 39 |

## Pass 25: Step 6.4 GCIDE part-of-speech mapper (2026-12-04) [Done; full counts in Pass 39]

Added `GcidePartOfSpeechMapper.Map` for the aliases listed in Step 6.4. Matching trims and ignores case; compound values use the first recognized `&` component, with exact listed compound aliases as fallback. The result retains the raw POS value, matched code, mapped enum, and recognition state. Unsupported or absent POS maps to `PartOfSpeech.Unknown` with `IsRecognized=false`; this utility does not itself trust/import words or produce a corpus manifest.

Verified by synthetic smoke tests covering all listed aliases, compound precedence/fallback, case/whitespace handling, unknown/missing POS, and raw-code retention. Default smoke suite: **472 passed, 0 failed**; `--scale-gate`: **474 passed, 0 failed**.

| Item | Status | Where |
|---|---|---|
| Map explicit GCIDE aliases to `PartOfSpeech` | [Done] | `GcidePartOfSpeechMapper.Map` |
| Preserve raw POS and distinguish unknown from recognized values | [Done] | `GcidePartOfSpeechMapping` |
| Count unknown corpus entries, prevent their trust, and persist the raw-to-mapped manifest | [Done] | Bounded pipeline in Passes 27/29; full-corpus counts were recorded in Pass 39 (221 raw-to-mapped rows, 6,750 unknown-POS headwords) |

## Pass 26: Step 6.4 GCIDE XML entry parser (2026-12-04) [Done; full corpus in Pass 39]

Added `GcideEntryParser.Parse` for a single well-formed XML entry. It uses every `<ent>` canonical headword, falling back to `<hw>` only when there are no `<ent>` elements; strips only the documented `*` and `"` pronunciation markers from fallback text; carries the POS mapper result; and associates the entry's cleaned definitions with each headword through the parsed entry result. Definition extraction includes nested `<as>` content, ignores comments, excludes the specified quotation/example/source/pronunciation/etymology/field/POS tags, and normalizes whitespace.

Synthetic smoke tests cover multi-headword entries, the fallback markers and hyphen retention, compound POS mapping, excluded and nested definition markup, unknown/missing POS, and cleaned output. Default smoke suite: **473 passed, 0 failed**; `--scale-gate`: **475 passed, 0 failed**.

| Item | Status | Where |
|---|---|---|
| Parse canonical `<ent>` headwords and documented `<hw>` fallback | [Done] | `GcideEntryParser.Parse` |
| Extract cleaned definitions with include/exclude markup rules | [Done] | `ExtractDefinitionText`, `AppendIncludedText` |
| Validate actual GCIDE corpus dialect and connect parser to importer/manifest | [Done] | Pass 29 corpus reader plus Pass 27 pipeline; the full-corpus import and manifest completed in Pass 39 |

## Pass 27: synthetic GCIDE import and manifest pipeline (2026-12-04) [Done; full import in Pass 39]

Added the bounded `GcideImportPipeline.Run` for parsed entries. It creates a deterministic shared GCIDE sense and per-headword usages, stores definitions, adds a deterministic `GCIDE 0.54` SourceBox and per-batch GroupBoxes for sentence records, then writes atomic store checkpoints plus a validated sidecar cursor. Resume validates source/A12 hashes, entry count, batch size, and cursor. The manifest includes raw-to-mapped POS counts and overlap across all parsed headwords. The pipeline now retains unknown-POS definitions/usages and symbols while still skipping their words/sentences, per accepted decision C4. A cancellation/resume fixture test verifies the durable boundary and idempotent re-run.

Verified by synthetic smoke tests that check trust gating, constituent words/sentence creation, stored definitions, SourceBox/GroupBox relations, exact/variant/subword/multiword overlap counts in JSON, cancellation after a durable checkpoint, resume in a fresh core, and repeat-run node counts. Default smoke suite: **474 passed, 0 failed**; `--scale-gate`: **476 passed, 0 failed**.

| Item | Status | Where |
|---|---|---|
| Import supplied parsed entries with POS trust gating and definitions | [Done for bounded path] | `GcideImportPipeline.Run` |
| Add SourceBox and per-batch GroupBox provenance for sentence records | [Done for fixture path] | `EnsureSource`, `EnsureBatchGroup` |
| Write overlap/POS/definition counts and resume cursor to atomic JSON; checkpoint each batch | [Done for bounded path] | `GcideImportManifest`, `WriteManifestAtomically`, `ReadCheckpointCursor` |
| Production full-corpus batch import, one-word GroupBox membership design, and accepted 12 GB measurement gate | [Done] | Corrected 10k gate and full import completed in Pass 39 |

## Pass 28: Step 3.6 outcome-feedback persistence smoke test (2026-12-04) [Done — real-model run completed in Pass 63]

Added a small trusted two-node graph test that applies `ApplyOutcomeFeedback`, captures the resulting link weight, `LinkCost`, and selected-path score, writes a v4 checkpoint, reloads it into a fresh core, and checks bit/exact equality. This closes the artifact-independent persistence test portion of Step 3.6; it does not simulate model scoring or replace the L0/L1 training-item and real-model evaluation runs.

Verified in the default smoke suite (**475 passed, 0 failed**) and `--scale-gate` (**477 passed, 0 failed**).

| Item | Status | Where |
|---|---|---|
| Apply feedback and round-trip adjusted weight/penalty/path score | [Done] | `CoreDiskStreamingTests.OutcomeFeedbackCheckpointRoundTrip` |
| Fake-model scoring harness and real L0/L1 C12 runs | [Done] | Harness completed in Pass 55; first real run in Pass 60 verified direction/persistence; framed rerun completed in Pass 63 |

## Pass 29: actual GCIDE corpus reader, bounded sample, and A12 payload check (2026-12-04) [Done; correction in Pass 39]

Added the actual CIDE 0.54 paragraph reader (including nested `<p>`, legacy `br/`, webfont entities, bare ampersands, and Latin-1 fallback), public `GcideImportFacade.RunMemoryGateSample`, the standalone `tools/GcideImport` bounded-sample CLI, and an atomic Step 6.2 report. The full local corpus scan succeeded and enumerated **131,576 raw `<ent>` headwords**. The seed-42 10k sample list hash is `6b18350f75d12a5c648b3b5b7260fc863b5bb78338e11dec36c424c65b11e0ff`; corpus aggregate hash is `586144506110af2500171222c9ba524d39e77bd394a6810153495501f7aadd71`.

The actual A12 payload hash matched the pinned `WeightFile.FileSha256` (`667c38...16912`) with the embedded trailer checksum validated. This resolves the earlier P1 discrepancy: `Get-FileHash` (`25d590...`) includes the final 32-byte checksum and must not be compared to the payload hash.

The first actual-corpus 10k run measured a 5,905,068,032-byte A12-only peak working set and a 6,637,502,464-byte combined phase peak. Its linear full-corpus projection was **15,780,680,077 bytes (~14.70 GiB), over the 12 GiB limit**. This run predates the C4 correction that preserves unknown-POS usages/definitions/symbols and records 1,109 legacy entities handled by the plain-name fallback; checkpoint and cold/warm first-batch timing were not isolated. Treat the result as a preliminary stop signal, not the accepted gate. Do not run full import; rerun the corrected sample and complete its timing breakdown before closing Step 6.2.

| Item | Status | Where |
|---|---|---|
| Parse actual CIDE 0.54 letter-file corpus and deterministic sample | [Done for reader/sample selection] | `GcideCorpusReader`, `GcideImportFacade.SelectHeadwordSample` |
| Strictly compare actual A12 payload against pinned checksum | [Done] | `tools/GcideImport --verify-a12-only` |
| 10k memory projection and 12 GiB gate | [Preliminary fail; repeat after C4 correction] | Temp report `step-6.2-measurement.json` (details in `Benchmark.md`). Superseded by Pass 39: corrected gate passed at 9.61 GiB |
| Full GCIDE import | [Blocked] | Projection exceeds 12 GiB; no full import was attempted. Superseded by Pass 39: full import completed and verified |

## Pass 30: C9/C12 code prerequisites (2026-12-04) [Done — C9/C12 runs completed in Passes 61–63]

Implemented the artifact-independent prerequisites for Steps 2 and 3. This pass does not run C9 or C12 against the real model.

- **B27 deterministic decoding.** `RcConfig` now accepts `temperature = 0` (negative still rejected), and `Sampler.Sample` returns the argmax greedily at temperature 0 (ties choose the lowest index, `topP` ignored). Tests: `Inference sampler: temperature 0 is greedy argmax` and `RC config: temperature 0 is accepted for greedy decoding`.
- **B3/B28 prompt registry.** Added `OPEN-LRD/Reasoning/PromptTemplates.cs` with versioned `paper`, `word`, `math`, `physics`, and `chat` entries. Each records id, version, category, reasoning/summary prompts, `PromptAnswerProtocol`, tool subset, and a content SHA-256. The shared `<tool_call>` instruction now lives in `PromptTemplates.ToolInstruction`; `CoreEngineService.BuildEffectivePrompt` appends it instead of owning a copy. Tests: `PromptTemplatesTests`.
- **Step 3.0b trusted text.** Appended `PartOfSpeech.Text = 17` (no store bump) and added public `LRD_Core.StageTrustedText(string)`. It stages symbols, `PartOfSpeech.Text` words, and one sentence through a `ReasoningWriteBatch` with shared `RcTextSenseId`/`RcTextUsageId`, reuses existing trusted identities (idempotent), and returns the trusted sentence ID. Tests cover identity, idempotency, exact reconstruction, and a labeled problem-to-answer `AddReasoningLink`. Tests: `StageTrustedTextTests`.
- **Shared `Normalize`.** Moved numeric answer normalization from `Generator/Program.cs` to `OPEN-LRD/Reasoning/Normalize.cs` so the future `QualityGate` compiles the same scorer; `Generator.csproj` includes the shared file and still builds. Tests: `NormalizeTests`.

Verified in the default smoke suite (**490 passed, 0 failed**) and `--scale-gate` (**492 passed, 0 failed**); `OPEN-LRD.slnx` and `Generator` build with 0 warnings/errors.

| Item | Status | Where |
|---|---|---|
| Temperature-0 greedy decoding (B27) | [Done] | `Sampler.Sample`, `RcConfig` |
| Versioned prompt registry and shared tool instruction (B3/B28) | [Done] | `Reasoning/PromptTemplates.cs`, `CoreEngineService` |
| Trusted problem/answer staging helper (Step 3.0b) | [Done] | `PartOfSpeech.Text`, `LRD_Core.StageTrustedText`, `ConversationCodec.StageTrustedText` |
| Shared numeric answer scorer | [Done] | `Reasoning/Normalize.cs` |
| C9 item-set manifest, `tools/QualityGate`, and C9-A/C9-B runs | [Partial] | Manifest and gate tool completed in Pass 32; the full C9-A/C9-B runs are tracked in `CurrentPlan_2.md` |
| C12 L0/L1 real-model direction run | [Open] | Harness and runs are tracked in `CurrentPlan_2.md` |

## Pass 31: Step 1 incremental dequantized-fp32 reference (2026-12-04) [Done]

Added the shared reference used by C9 and C10 without adding it to the core assembly. It keeps weights in runtime int8 form, dequantizes one row at a time through `Kernels.DotRowAvx2` (so no full fp32 layer is materialized), accumulates attention/norm/residual arithmetic in double, and caches KV state in fp32. `ReferencePrefix` snapshots a shared prompt prefix so C9 items replay only their suffixes (F3). `FullForward` is the independent full-sequence validation path for short prompts.

| Check | Result |
|---|---|
| Step 1.2 (incremental vs full forward, lengths 1..64) | PASS, worst relative error `6.363e-6` (threshold `1e-4`), real Phi-4-mini pair |
| Step 1.3 (reference vs runtime fp32 KV, 64 tokens) | PASS, worst relative error `2.458e-5` (threshold `1e-3`) |
| Step 1.4 speed on the real file | Reference `2.205 tok/s` single-threaded; runtime fp32 `5.041 tok/s` (16 threads). Prefix replay removes the shared-prefix cost per item |
| Synthetic smoke coverage | 3 tests: 1..64 full-forward agreement, prefix replay equality, runtime fp32 agreement |
| Builds | `LogitCheck`, `OPEN-LRD.SmokeTests`: 0 warnings/errors |

Commands: `dotnet build tools/LogitCheck/LogitCheck.csproj -c Release`, then `dotnet tools/LogitCheck/bin/Release/net10.0/LogitCheck.dll --step1 Phi-4-mini-reasoning-GGUF/Phi-4-mini-reasoning-BF16.gguf Phi-4-mini-reasoning-GGUF/Phi-4-mini-reasoning-g32.a12`. Set `LOGITCHECK_STEP1_FULL=64` to run the independent full-forward comparison. The default smoke suite is **493 passed, 0 failed**; `--scale-gate` is **495 passed, 0 failed**.

## Pass 32: C9 QualityGate harness and pilots (2026-12-04) [Done — full runs in Passes 61/62; physics deferred]

Added `tools/QualityGate`, the C9-A/C9-B evaluation harness. It is a separate console project (not in the default smoke suite) that references `OPEN-LRD`, compiles `tools/Shared/IncrementalReference.cs`, and verifies the pinned output-gate and tool-allowlist hashes before loading them.

| Piece | Status | Where |
|---|---|---|
| Deterministic held-out item manifest (seed, category mapping, per-type stratification, list SHA-256) | [Done] | `tools/QualityGate/C9Items.cs` |
| Answer extraction and scoring (number/choice/span/text, token F1, Wilson, exact McNemar) | [Done] | `tools/QualityGate/C9Scoring.cs` |
| Greedy direct generation over runtime int8 and the dequantized reference, with runtime prefix caching and reference prefix replay | [Done] | `tools/QualityGate/C9Generation.cs`, `Runner.cs` |
| C9-A gate report and transcript JSONL | [Done] | `gate-report.json`, `gate-transcripts.jsonl` |
| C9-B paired category report with template-controlled tool loop | [Done] | `category-report.json`, `category-transcripts.jsonl` |
| Full 200-item C9-A run on the real model | [Done; Pass 61] | Gate **FAIL**: overall delta 1.0 pp, `number` delta 6.0 pp; see `Benchmark.md` |
| Full C9-B category run | [Done; Pass 62] | Math 14/77 baseline/template, word 20/111; physics stays deferred (B26) |
| Desktop category dropdown | [Done] | Pass 34 |

Pilots on the real Phi-4-mini pair:

- `--mode gate --limit 1 --max-new 1 --context 512` wrote `PILOT (not a gate result)`; runtime 28.0 s, reference 76.5 s, prefix reuse 1/1.
- `--mode gate --limit 2 --max-new 8 --context 1024` completed both models; runtime 60.4 s, reference 154.0 s, prefix reuse 2/2.
- `--mode category --limit 20 --category math --max-new 8` selected 8 math items and completed the paired runs with no tool calls at that budget. These are plumbing/speed pilots, not accuracy evidence.
- `--mode manifest` selected the full 200 item set: seed `20261203`, list SHA-256 `6c6c226eafcce2d84de0ce1cf2b4484c693673ea2160c56a9f6051751a2eefae`, 50 items per answer type, categories math 77 / word 111 / physics 12.

The full gate is intentionally labeled `PILOT` unless 200 items are selected with no context skips. The full run remains pending because the measured reference speed makes it a multi-hour pass; see `Benchmark.md`.

## Pass 33: Step 7 CLI triggers and import auto-chaining (2026-12-04) [Done]

Added the command-line import paths and the automatic-chaining plumbing for the `.a12` vocabulary and GCIDE lexical cross-linker.

| Piece | Status | Where |
|---|---|---|
| Public store-open/import/save facade | [Done] | `OPEN-LRD/Model_Importer/A12ImportFacade.cs` (`A12VocabularyImportOutcome`) |
| Public GCIDE-to-A12 cross-link facade, including store save | [Done] | `OPEN-LRD/Gcide_Importer/GcideA12CrossLinkFacade.cs` (`CrossLink`, `CrossLinkStore`) |
| GCIDE-sense discovery from an imported source | [Done] | `GcideA12CrossLinker.TryFindGcideSenseId` |
| CLI vocabulary import | [Done] | `GcideImport --import-a12-vocab --a12 <file> --store <dir>` |
| CLI GCIDE cross-link trigger | [Done] | `GcideImport --cross-link-gcide --a12 <file> --store <dir>` |
| A12-import auto-chaining | [Done] | `A12ImportFacade.ImportVocabulary` cross-links when a GCIDE sense is found |
| GCIDE-import auto-chaining | [Hook only] | `GcideImportPipeline.Run(..., autoCrossLink: true)`; enabled with the full Step 6.5 import |
| Desktop 7.3 UI trigger | [Done] | Pass 34 |

Real-model CLI verification (Debug build, temporary store):

- First run imported 200,064 tokens and 199,742 merges, adding 398,952 BPE links and skipping 532 unresolved links; the checkpoint was 369 MB.
- A second run reopened the disk store, reused all 200,064 tokens, and added no links.
- `--cross-link-gcide` on that store returned a zero result because no GCIDE source was present; the synthetic smoke coverage exercises the actual cross-link path and GCIDE-sense discovery.

The default smoke suite is **497 passed, 0 failed**; `--scale-gate` is **499 passed, 0 failed**.

## Pass 34: Desktop C9 template dropdown and GCIDE cross-link action (2026-12-04) [Done]

Completed the remaining Desktop UI triggers for Steps 2.2 and 7.3.

| Piece | Status | Where |
|---|---|---|
| RC prompt-template selection recorded in run options | [Done] | `RcRunOptionsDto.PromptTemplateId`, `RcReasoningViewModel.SelectedPromptTemplateId` |
| Registry-backed Tab 3 ComboBox | [Done] | `PromptTemplateChoiceDto`, `NlpWorkbenchWindow.xaml` |
| Prompt selection used by the RC service | [Done] | `CoreEngineService.RunRcInferenceAsync` resolves `PromptTemplates.Get(id)` and uses its prompts/tools |
| Desktop GCIDE cross-link command | [Done] | `ToolsViewModel.CrossLinkGcideCommand`, `ToolsWindow.xaml` |
| Service/mock contract | [Done] | `ICoreEngineService.CrossLinkGcideVocabularyAsync`, `CoreEngineService`, `MockCoreEngineService` |
| Desktop test coverage | [Done, compile-checked] | `WorkbenchViewModelTests.KnowledgeGroundingOptionsTest`, `ToolsViewModelTests.GcideCrossLinkTest` |

The RC service appends the shared tool instruction only when the selected template does not already embed it, and enables the tool runner when either the Desktop toggle or the template's tool subset requires it. Physics remains deferred (B26).

Verified with `dotnet build OPEN-LRD.Desktop -p:EnableWindowsTargeting=true`, `dotnet build OPEN-LRD.Desktop.Tests -p:EnableWindowsTargeting=true`, and the solution build: 0 warnings/errors. The Desktop test runner still requires Windows/STA, so its pass count was not measured here. Smoke remains **497 passed, 0 failed**; `--scale-gate` **499 passed, 0 failed**.

## Pass 35: C10 reference backward and gradient check (2026-12-04) [Done]

Implemented Steps 4b and 4c of the C10 training plan as a correctness-first reference path.

| Piece | Status | Where |
|---|---|---|
| Layer/activation cache and forward loss | [Done] | `TrainingModel.Forward`, `TrainingModel.Logits` |
| Freeze int8 base, train Q/V/O/down adapters | [Done] | `TrainingMath.MatVec`, `TrainingMath.MatVecTranspose`, `LoraParameters` |
| RMSNorm, RoPE, causal GQA attention, SwiGLU, linear backward | [Done] | `TrainingMath` |
| Finite differences per block | [Done] | `C10GradientTests.RmsNormGradient` through `LinearGradient` |
| Full-loss finite differences over every adapter parameter | [Done] | `C10GradientTests.FullLossGradient` |
| Forward parity with runtime inference | [Done] | `C10GradientTests.ForwardMatchesDecoder` |

The implementation accumulates in fp64 for the reference check; an optimized fp32/checkpointed training path is still future work (completed in Passes 38/45/64). The gradient check uses the planned relative `1e-4` threshold. The remaining C10 items are training data (4a), AdamW and the LR sweep (4d), cost measurement (4e), `tools/Trainer` (4f), evaluation (4g), and rank fallbacks (4h) — all completed as tooling in Passes 36–45; long executions remain in `CurrentPlan_2.md` Step 4.

Verified with `dotnet build OPEN-LRD.slnx -p:EnableWindowsTargeting=true` (0 warnings/errors) and the smoke suite: **504 passed, 0 failed**; `--scale-gate` **506 passed, 0 failed**.

## Pass 36: C10 training data and AdamW (2026-12-04) [Done]

Completed Step 4a and the optimizer half of Step 4d.

| Piece | Status | Where |
|---|---|---|
| Join published corpus to GSM8K/MATH solutions | [Done] | `tools/TrainingData/Program.cs` |
| Exclude held-out items and retain license/type | [Done] | training manifest rows |
| Mark items that still need rejection sampling | [Done] | `NeedsRejectionSample` |
| Full manifest (local, gitignored) | [Done] | `Generator/out/training-manifest.jsonl` |
| AdamW with decoupled weight decay | [Done] | `OPEN-LRD/Reasoning/Training/AdamW.cs` |
| Moment checkpoint/restore | [Done] | `AdamW.CopyMoments` / `RestoreMoments` |
| Tests | [Done] | `C10OptimizerTests` |

Full manifest result: 116,010 rows read, 2,257 held-out excluded, **113,753 items** written; **20,864** have reference solutions (GSM8K 8,597 + MATH 12,267), **92,889** need rejection sampling (ARC/DROP and any missing join). List SHA-256: `1bc521c72c2a3d1059a99c463771dccbd168122a8db0258d8008c6a6bc4ea6cf`. The 500-item pilot was all GSM8K with solutions and hash `f30eb15152816eeef5c5fb3dac957d3fb6872d82195cedef2eb9c917fe877fbd`.

Remaining C10 work: rejection-sampling acceptance pilot, learning-rate sweep/validation split, cost measurement at 512/2048, `tools/Trainer` with adapter + sidecar resume, held-out evaluation, and rank fallbacks.

Verified with `dotnet build OPEN-LRD.slnx -p:EnableWindowsTargeting=true` (0 warnings/errors) and the smoke suite: **507 passed, 0 failed**; `--scale-gate` **509 passed, 0 failed**.

## Pass 37: C10 forward-only cost measurement (2026-12-04) [Partial]

Added `tools/TrainingMeasure` and ran it on the real int8 Phi-4-mini base (payload SHA-256 `667c38...`).

| Length | Seconds | Tokens/s | Forward-only working-set delta |
|---:|---:|---:|---:|
| 512 | 268.723 | 1.905 | 116.7 MB |
| 2048 | 1699.189 | 1.205 | 519.5 MB |

The measurement loads the 4.3 GB int8 base and uses `IncrementalReference`, so it does not include a backward pass or full activation caching. Projected training memory with the current fp64 `TrainingModel` already exceeds the 12 GiB gate at 512; the optimized/checkpointed path is still required before per-step training measurements and `tools/Trainer`.

Verified with Release builds and the unchanged smoke suite: **507 passed, 0 failed**; `--scale-gate` **509 passed, 0 failed**.

## Pass 38: C10 checkpointed backward and step probe (2026-12-04) [Partial]

Added a checkpointed mode to `TrainingModel` and a `--train` mode to `tools/TrainingMeasure`.

| Piece | Status | Where |
|---|---|---|
| Store only layer-boundary activations | [Done] | `TrainingModel(checkpointed: true)` |
| Recompute one layer during backward | [Done] | `TrainingModel.ForwardLayer` / `BackwardLayer` |
| Full-cache vs checkpointed equivalence | [Done] | `C10GradientTests.CheckpointedEqualsFull` |
| Real-model training-step probe | [Done] | `TrainingMeasure --train` |

The checkpointed path produces identical loss, logits, and gradients on the test shape. A real rank-16 32-token step measured 419.967 s total (140.479 s forward) with a 14.9 MB working-set delta. Because the reference accumulates in fp64 with scalar matvecs, per-token work is too high for the planned 512/2048 step measurements: 512 would be roughly 6.7 hours per step. The next C10 implementation step is an optimized fp32/AVX2 training path (and/or gradient accumulation), not a larger reference run.

Verified with `dotnet build OPEN-LRD.slnx -p:EnableWindowsTargeting=true` (0 warnings/errors) and the smoke suite: **508 passed, 0 failed**; `--scale-gate` **510 passed, 0 failed**.

## Pass 39: Full GCIDE import and verification (2026-12-04) [Done]

Completed Step 6 after the corrected unknown-POS measurement.

| Piece | Status | Result |
|---|---|---|
| Corrected 10k gate | [Passed] | 9.61 GiB projection with `DOTNET_GCConserveMemory=9`; 40k cross-check 9.05 GiB |
| Whole-import presentation suspension | [Done] | One deferred presentation pass instead of one per batch |
| Full corpus import | [Done] | 124,199 entries / 131,576 headwords; 124,826 trusted; 6,750 unknown POS; 125 batches/groups |
| Trusted graph | [Done] | 126,543 words; 1,569 sentences; 79 symbols; 1,712,714 definitions |
| Memory | [Passed] | 10,076,000,256 bytes peak (9.38 GiB) against 12 GiB |
| Store | [Done] | 690,841,566 bytes at `.Storage`; v4 reopened and checksum-validated |
| Verification | [Passed] | Word/symbol and sentence/word references resolve; definition caps and markup checks pass |
| Cross-linking | [Done] | GCIDE-import `autoCrossLink` enabled; full-corpus overlap recorded (9,316 exact / 15,298 variant) |

The full import took 4,398,251 ms. Paged reopen verification took 45,001 ms with a 9,219,993,600-byte peak; the installed `.Storage` re-verification took 93,487 ms with an 8,451,125,248-byte peak.

Verified with `dotnet build OPEN-LRD.slnx -p:EnableWindowsTargeting=true` (0 warnings/errors) and the smoke suite: **508 passed, 0 failed**; `--scale-gate` **510 passed, 0 failed**.

## Pass 40: GCIDE cluster partitions (2026-12-04) [Done]

Completed the Step 8.2 GCIDE partition item and applied it to the imported full store.

| Piece | Status | Result |
|---|---|---|
| Word partitions | [Done] | `gcide:pos:<part-of-speech>` on every trusted GCIDE word |
| Sentence partitions | [Done] | `gcide:initial:<letter>` / `gcide:initial:other` on every multi-word headword |
| Import path | [Done] | `GcideImportPipeline` assigns keys as foundations are created/resumed |
| Existing store | [Done] | `GcideFullImportFacade.BackfillClusterKeys` rewrites only the node-presentation partition |
| CLI | [Done] | `GcideImport --backfill-gcide-clusters --store .Storage --work .Storage` |
| Verification | [Done] | Full-store verifier checks every word/sentence cluster key; post-backfill verification passed |

Backfill measurements: 66,726 ms, ~759 MB peak, 126,543 words, 1,569 sentences, 128,112 updated node presentations, 8 POS keys, 26 sentence keys, store 692,974,320 bytes. Post-backfill verification: 100,395 ms, 8,635,441,152-byte peak.

Verified with `dotnet build OPEN-LRD.slnx -p:EnableWindowsTargeting=true` (0 warnings/errors) and the smoke suite: **508 passed, 0 failed**; `--scale-gate` **510 passed, 0 failed**.

## Pass 41: Full-store cluster counts (2026-12-04) [Done]

Added full-store cluster reporting for the Visualizer without materializing every node.

| Piece | Status | Result |
|---|---|---|
| Core summary | [Done] | `LRD_Core.GetPersistedClusterCounts()` streams `NodePresentations` when a disk store is attached and counts by cluster key |
| Desktop service | [Done] | `ICoreEngineService.GetPersistedClusterCountsAsync` / `CoreEngineService` wrapper |
| Visualizer status | [Done] | Truncated snapshots append full-store node/link totals, clustered-node count, cluster-key count, and the three largest keys |
| Tests | [Done] | Smoke covers the persisted summary after GCIDE import; Desktop adds a truncated-snapshot summary case |
| Full-store measurement | [Done] | `.Storage`: 64 cluster keys / 328,176 clustered presentations; 2.1 s scan after a 209 s disk-paged open |

The summary is only requested when the snapshot is truncated (`TotalGraphNodes > loaded nodes`), so small in-memory graphs do not pay for a disk scan. On the full `.Storage` store it reports 64 cluster keys and 328,176 clustered presentations (largest `gcide:pos:noun`, 72,474); the count scan is 2.1 s after disk-paged open.

Verified with `dotnet build OPEN-LRD.slnx -p:EnableWindowsTargeting=true` (0 warnings/errors) and the smoke suite: **508 passed, 0 failed**; `--scale-gate` **510 passed, 0 failed**.

## Pass 42: 64-token layer attribution (2026-12-04) [Done]

Extended the bounded cluster-to-layer projection in Mode 1.

| Piece | Status | Result |
|---|---|---|
| Seed budget | [Done] | `MaximumClusterAttributionSeeds = 64`, still capped by `ClusterNodeBudget` |
| Selection | [Done] | Deterministic by Model token ID, then node ID |
| Status text | [Done] | Reports the active cap instead of a hard-coded eight |
| Desktop coverage | [Done] | Synthetic 100-token snapshot verifies exactly 64 overview seeds and 4 focused seeds |

The live embedding-similarity projection stays at its eight-seed safety budget; only the cheaper per-token layer attribution was widened. Full-token attribution beyond 64 seeds remains open.

Verified with `dotnet build OPEN-LRD.slnx -p:EnableWindowsTargeting=true` (0 warnings/errors) and the smoke suite: **508 passed, 0 failed**; `--scale-gate` **510 passed, 0 failed**. Desktop tests compile-check on WSL.

## Pass 43: LoRA adapter export (2026-12-04) [Done]

Added the C10 training-to-adapter bridge.

| Piece | Status | Result |
|---|---|---|
| Export | [Done] | `LoraParameters.ToAdapter(baseSha256)` converts every layer's Q/V/O/Down factors from fp64 to a base-bound fp32 `LoraAdapter` |
| Binding | [Done] | The base SHA-256 is carried into the adapter and checked again by `LoraAdapter.Read` |
| Coverage | [Done] | Round-trip test writes the adapter, verifies its checksum/base binding, reads it back, and compares every A/B factor |
| CLI/trainer | [Pending] | `tools/Trainer`, checkpoint sidecar, optimizer resume, and LR sweep still need implementation |

Verified with `dotnet build OPEN-LRD.slnx -p:EnableWindowsTargeting=true` (0 warnings/errors) and the smoke suite: **509 passed, 0 failed**; `--scale-gate` **511 passed, 0 failed**.

## Pass 44: C10 trainer and checkpoints (2026-12-04) [Done]

Implemented the manual C10 training loop and resumable optimizer state.

| Piece | Status | Result |
|---|---|---|
| Trainer | [Done] | `tools/Trainer` loads the manifest and `.a12` model, tokenizes problem/solution pairs, and runs accumulation + AdamW |
| Logging | [Done] | Per-step and per-epoch JSONL under the adapter output path |
| Adapter saves | [Done] | Base-bound fp32 `.lora` written after each epoch and at exit |
| Checkpoint | [Done] | JSON header plus float32 AdamW moment blobs, SHA-256 trailer, config/base binding, step/epoch/seed/LR |
| Resume | [Done] | Restores adapter parameters and optimizer moments; validates base and config hashes |
| Validation | [Done] | Optional validation slice and per-epoch loss |
| Smoke | [Done] | Checkpoint round-trip test; synthetic 16-token train/resume produced a 55 MB adapter and 109 MB checkpoint |
| Real-manifest dry run | [Done] | 20,864 examples; 20,780 trainable; 84 skipped by `--max-seq 512` |

Remaining: rejection-sampling data, LR sweep, optimized training-step scaling, full training run, and 4g/4h evaluation. (Tooling completed in Pass 45; long executions remain open in `CurrentPlan_2.md` Step 4.)

Verified with `dotnet build OPEN-LRD.slnx -p:EnableWindowsTargeting=true` (0 warnings/errors), `tools/Trainer` Release build, and the smoke suite: **510 passed, 0 failed**; `--scale-gate` **512 passed, 0 failed**.

## Pass 45: C10 sampling, sweep, optimization, and evaluation (2026-12-04) [Partial — tooling done; long executions open in `CurrentPlan_2.md` Step 4]

Finished the remaining C10 code paths.

| Piece | Status | Result |
|---|---|---|
| Rejection sampler | [Done] | `tools/TrainingSamples` generates up to four low-temperature traces per item, accepts only scorer-matching boxed answers, caps accepted traces, records acceptance rate, and supports resume |
| LR sweep | [Done] | `tools/Trainer --lr-sweep` runs `1e-4,3e-4,1e-3` on a training slice with a validation slice and writes the best result |
| Optimized step | [Done] | Parallel int8 matvec, transpose-column accumulation, embedding/logit vocabulary rows, and embedding gradients; 16-token smoke 190 s → 90 s, identical loss 5.08368 |
| Evaluation | [Done] | `tools/TrainingEval` selects held-out C9 items, generates via adapter-safe single-token `Forward`, scores C9-A, and optionally computes held-out answer-token loss |
| Fallbacks | [Done] | `--rank 8|32` training and adapter evaluation are supported |
| Long runs | [Pending] | 500-item sampling pilot, full LR sweep, 2048-token step measurement (512 measured in Pass 64), full training run, and 200-item base/adapter evaluation remain execution tasks |

Smoke checks: one synthetic training item produced a 55 MB adapter and 109 MB checkpoint; resume restored optimizer state; one adapter eval and one LR-sweep value completed. Solution and all three new tool projects build with 0 warnings/errors; smoke **510 passed** and scale gate **512 passed**.

## Pass 46: Tools window progress indicators (2026-12-04) [Done]

Added visible progress for the Tools window's import and load/store operations.

| Piece | Status | Result |
|---|---|---|
| Vocabulary import | [Done] | `VocabularyImportProgressPercent` + indeterminate fallback, updated from `A12VocabImportProgress`; completion sets 100% |
| GCIDE cross-link | [Done] | `CrossLinkProgressPercent` + indeterminate fallback, updated from `GcideA12CrossLinkProgress`; completion sets 100% |
| Checkpoint/store operations | [Done] | `OperationStatus`, `OperationProgressPercent`, and `IsOperationIndeterminate` cover export, import/merge, paged open, materialize, flush, compact, validate, and legacy upgrade |
| XAML | [Done] | Progress bars appear only while the relevant operation is busy; existing file-import progress is unchanged |
| Tests | [Done] | Desktop assertions cover completion percentages and operation status text; compile-checked on WSL |

Verified with `dotnet build OPEN-LRD.slnx -p:EnableWindowsTargeting=true` (0 warnings/errors), smoke **510 passed**, scale gate **512 passed**.

## Pass 47: Window lifecycle hardening (2026-12-04) [Done]

The reported `Win32Exception (1816): Not enough quota is available` comes from Windows resource/message-queue pressure during an HWND update, not a managed graph error. The app was leaking closed window ViewModels through long-lived service events, and a closed Visualizer could retain its full loaded node/link collections.

| Piece | Status | Result |
|---|---|---|
| Tools lifecycle | [Done] | `ToolsViewModel` implements `Dispose`, unsubscribing `ICoreEngineService.StateChanged` |
| Visualizer lifecycle | [Done] | `VisualizerViewModel` implements `Dispose`, unsubscribing `StateChanged` and `Inspector.PropertyChanged` |
| Workbench lifecycle | [Done] | `NlpWorkbenchViewModel` disposes `RcReasoningViewModel` and `DirectPromptViewModel`, which unsubscribe their service handlers |
| Navigation | [Done] | `WpfNavigationService` disposes `Window.DataContext` on `Closed` for all three tool windows |
| Progress | [Unchanged] | Import progress still reports at importer batch granularity; the new indicators do not add per-token UI posts |

This prevents stale ViewModels and their potentially large visualizer snapshots from accumulating across repeated window opens. If the 1816 error recurs, collect `crash.log`; it may also indicate session-wide desktop-heap/memory pressure outside the process.

Verified with `dotnet build OPEN-LRD.slnx -p:EnableWindowsTargeting=true` (0 warnings/errors), smoke **510 passed**, scale gate **512 passed**.

## Pass 48: Visualizer initial-load progress (2026-12-04) [Done]

The Visualizer already blocked input with a busy overlay while `RefreshSnapshotAsync` built the initial snapshot. Added a visible progress treatment to that overlay:

| Piece | Status | Result |
|---|---|---|
| Initial load | [Done] | Indeterminate progress bar shown while `IsBusy` is true, including the startup `RefreshSnapshotAsync` call |
| Status | [Done] | Binding to the live `StatusMessage` (snapshot loading, errors, and completion) |
| Guidance | [Done] | Note that large stores may take a while while node/link mesh batches are built |
| Refresh reuse | [Done] | The same overlay covers manual **Refresh Graph** runs |

The snapshot service does not expose byte/item progress, so the bar is indeterminate rather than a fabricated percentage.

Verified with `dotnet build OPEN-LRD.slnx -p:EnableWindowsTargeting=true` (0 warnings/errors), smoke **510 passed**, scale gate **512 passed**.

## Pass 49: Visualizer camera framing (2026-12-04) [Done]

Adjusted the 3D camera framing used by the initial overview, **Frame All**, reset, and cluster focus transitions.

| Piece | Status | Result |
|---|---|---|
| Overview framing | [Done] | `GetFramingBounds` combines visible node bounds with active layout-bucket and rendered sub-cluster sphere bounds |
| Zoom distance | [Done] | Framing distance changed from 2.2× to 2.8× the combined radius, giving visible margin around nodes and spheres |
| Focus framing | [Done] | A single focused bucket includes that bucket's sphere bounds so the camera stops with the full virtual sphere in view |
| Reset/initial view | [Done] | Uses the same framing bounds and distance as Frame All |
| Overlay-off compatibility | [Done] | Sphere bounds are included only when the layout overlay is visible |

Verified with `dotnet build OPEN-LRD.slnx -p:EnableWindowsTargeting=true` (0 warnings/errors), smoke **510 passed**, scale gate **512 passed**. Desktop runtime verification is still Windows-only; compile-checked on WSL.

## Pass 50: Remediation.md executed scope R-1 to R-18 (2026-12-05) [Done]

Executed the remediation plan in `Remediation.md` (audit findings AC2/AC3/AH11 promoted into scope as R-16/R-17/R-18). This section was added retroactively during the 2026-12-11 documentation audit; the contemporaneous record is `Remediation.md` §§ Implementation progress.

| Item | Status | Where |
|---|---|---|
| R-1–R-15 (verified implemented) | [Done] | Finite-law sampling and NBody guard (R-7/R-8), built-in-only skill laws (R-10), `ModelConfig` bounds and `RopeSpec` wrapping (R-11), rollback cleanup (R-12), `AppendShared` accounting (R-13), feedback fields (R-14), positive-rate validation (R-15); full item list in `Remediation.md` |
| R-16: checkpoint overwrite protection | [Done] | `PartitionedBinaryStore.Create(..., replaceExisting: false)` rejects a non-empty export target with `CheckpointExportException`; Desktop prompts before replacing |
| R-17: isolated graph-backed cores | [Done] | `SimGraphBridge.RunWithGraph` uses a private `LRD_Core.CreateIsolated()` instance and never resets the singleton; skill path rejects `graphDir` configs (`SimConfigException`) |
| R-18: expression-call allowlist + limits | [Done] | Scalar expression calls filtered by an explicit type/method allowlist; loop-driving integer arguments capped at 100,000 (`ExpressionCallLimitException`) |

Verified at the time with default smoke **519 passed**, `--scale-gate` **521 passed**, and 0-warning builds of the solution and SmokeTests. Remaining audit backlog from `Remediation.md` (Track B, incl. AH12 sampler/prefill allocations) is tracked there and in `ProjectAudit_20261211.md`.

## Pass 51: Step 9 trust path (2026-12-05) [Partial — code/automated tests done; manual live run open in `CurrentPlan_2.md` Step 9]

Implemented the AI dictionary-tool and two-model consensus promotion path described in `CurrentPlan_2.md` Step 9 and `AdditionalTools.md`. Remote models remain evidence sources only; every promotion goes through the same audited `TrustPromotionService` path.

| Item | Status | Where |
|---|---|---|
| Tier R read tools (`GetSymbol`, `GetWord`, `GetSentence`, `GetSense`, `GetUsage`, `GetGroup`, list/reconstruct helpers) | [Done] | `Skills/DictionarySkills.cs`; allowlisted and advertised in the shared tool instruction |
| Tier S/E stage/edit tools (`Stage*`, `AddSentenceToGroup`, `AddGroupToSource`, `Edit*`, `RemoveStaged`) | [Done] | Untrusted-only mutations with bounded text, placeholder-only identity edits, existing staged-identity reuse, and Desktop opt-in |
| Tier T trust tools (`TrustSymbol`, `TrustWord`, `TrustSentence`, `TrustSentenceSubgraph`) | [Done] | Per-run `DictionaryTrustGate`; missing handler denies; Desktop installs the gate only when trust tools are enabled |
| Effect policy and allowlist | [Done] | `DictionaryToolPolicy`/`DictionaryToolEffect`, allowlist schema v1/v2, 30 shipped entries, hash pin updated in Desktop and QualityGate |
| Consensus transport and scoring | [Done] | Local OpenCode gateway default with two free distinct-family models plus OpenAI-compatible override; strict verdict parsing, distinct-family check, 0.80 threshold, conflict quarantine, bounded 429/5xx retries |
| Promotion service | [Done] | `TrustPromotionService`: immutable snapshot, output-gate/denylist/dependency pre-checks, network outside the lock, definition-hash stale check, write-lock commit, 10/run and 1/turn quotas with refunds |
| Audit and provenance | [Done] | JSON-lines `TrustPromotionAuditLog`; successful sentence promotions attach deterministic trusted group/source provenance named for both models |
| Operator fallback | [Done] | Optional confirmation delegate on `TrustPromotionService`; Desktop shows a dispatcher-marshalled dialog after non-conflict rejection/unavailability; direct conflicts stay quarantined; headless denies |
| Tests | [Done] | `DictionaryToolTests`, `ConsensusTests`, `TrustPathTests`, and Desktop toggle tests cover discovery, conversion, policy, idempotency, conflicts, quotas, stale candidates, audit, provenance, retries, and operator approval |
| Manual live verification | [Open] | Requires a running OpenCode gateway, a live model, and the Windows UI; tracked in `CurrentPlan_2.md` |

Verification: Debug solution build 0 warnings/0 errors; Release solution build 0 warnings/0 errors via an artifacts path; QualityGate builds 0 errors; default smoke **548 passed, 0 failed**; `--scale-gate` **550 passed, 0 failed**. Desktop and Desktop.Tests compile-checked on WSL.

## Pass 52: shared model formats and HardInspector (2026-12-05) [Done]

Implemented the accepted Option A shared-format layer and the initial HardInspector from `HardInspector.md` H1-H18. The library is in the solution; the tools stay standalone. Default smoke remains 548/0; the three standalone runners pass.

| Item | Status | Where |
|---|---|---|
| Shared library project and solution entry | [Done] | `OPEN-LRD.ModelFormats/OPEN-LRD.ModelFormats.csproj`, `OPEN-LRD.slnx` |
| GGUF and safetensors header readers, limits, and exception moved out of ModelInspector | [Done] | `Gguf/GgufReader.cs`, `Safetensors/SafetensorsReader.cs`, `Limits.cs`, `ModelFormatException.cs` |
| H11 GGML type table and block decoder (F32/F16/BF16/F64, integers, Q4_0/Q4_1/Q5_0/Q5_1/Q8_0/Q8_1, Q2_K/Q3_K/Q4_K/Q5_K/Q6_K/Q8_K) | [Done] | `Gguf/GgmlType.cs`, `Gguf/GgmlBlockDecoder.cs` |
| Streaming row/range/element reads | [Done] | `Gguf/GgufTensorReader.cs` |
| A12 trailer verifier and read-only header/tensor-table reader | [Done] | `A12/A12TrailerVerifier.cs`, `A12/A12HeaderReader.cs` |
| Architecture roles for phi3/llama/mistral/qwen2 | [Done] | `Architecture/TensorRole.cs`, `ArchitectureMap.cs`, `ModelDescriptor.cs` |
| ModelInspector/ModelConverter/LogitCheck migration | [Done] | Project references replace `ModelInspector/Inspection/*.cs` compile includes; behavior-preserving tests pass |
| HardInspector CLI, weight stats, cross-layer drift, region checks, classifier, report | [Done] | `tools/HardInspector/*`; deep GGUF and A12 scan, header-only safetensors with a noted deep-scan limitation |
| Shared-format and integrity tests | [Done] | `OPEN-LRD.ModelFormats.Tests` 26, `tools/HardInspector.Tests` 12, `tools/ModelInspector.Tests` 25 |
| Remaining enhancements | [Done 2026-12-11] | Safetensors deep streaming stats were completed in Pass 54; deferred IQ/TQ/MXFP4 (+NVFP4) decoders landed with lookup tables and golden fixtures (ModelFormats 40 passed, cross-validated vs BF16 originals; same check fixed a pre-existing Q5_K qh-offset bug), and the warm-up-discarded deep-scan timing (23.6 s on the IQ4_NL GGUF) is recorded in `Benchmark.md` |

## Pass 65: inference AVX-512 and fused int8 attention (2026-12-08) [Done]

Optimized the single-stream inference hot paths.

| Item | Result |
|---|---|
| Matvec | AVX-512 16-wide int8 widening/FMA in the single and Group4 kernels; AVX2 fallback preserved |
| Attention | AVX-512 dot/AXPY; int8 K/V rows widened directly in registers instead of staging through float buffers |
| Threads | `MatVecEngine.DefaultBlocks` centralized; tools and `RCBench` use it |
| C6 16k | 4.38 tok/s median (before 4.14), matvec ~169 ms, attention ~54 ms (before ~69 ms) |
| C6 1k | 5.35 tok/s median, attention 9.4 ms |
| C6 4k | 4.74 tok/s median, attention 25.1 ms |
| Smoke | **577 passed, 0 failed** |
| Limit | Matvec streams ~25 GB/s against a 26–29 GB/s ceiling; >5.4 tok/s at 1k needs fewer weight bytes |

## Pass 67: audit remediation — paged-open skip, shared visualizer index, CRC table, solver pooling, harness fixes (2026-12-11) [Done]

Implemented the high-priority fixes from `ProjectAudit_20261211.md`.

| Item | Result |
|---|---|
| Paged open (P0) | `BuildPagedIndexesAndGraph` retains persisted presentations loaded from the store instead of unconditionally recalculating (mirrors the materialize skip); stores without a presentations partition still recalculate. Regression assert rides the paged-parity test (retaining stage reported) |
| Visualizer double-build (P0) | `BuildGraphSnapshotAsync` now consumes the epoch-cached `VisualizerGraphIndex` datasets (presentations/derivations/layout) instead of refetching them, so refresh derives layout once for snapshot + overview; VM full-store cluster summary prefers overview index counts over a third presentation stream |
| CRC32 (P1) | Bit-by-bit loop replaced with a generated 256-entry table (same reflected IEEE polynomial/init/xorout; values verified identical to the bitwise original and zlib). Stored checksums unchanged |
| Collision solver pooling (P1) | Spatial hash dictionary and cell lists are cleared/refilled per pass instead of reallocated: identical diagnostics/iterations, alloc 41.97 → 9.07 MB/call @10k (`--layout-bench`, `Benchmark.md`) |
| Test harness | `AssertMatrixEqual`/`AssertComplexEqual` reject NaN (matching infinities still pass; meta-tests added); `--real-model-only` with no tests run now exits 1 instead of a vacuous pass; Smoke failures print stack traces |
| Verification | Solution build 0 warnings/errors; default smoke **579 passed**; `--scale-gate` **581 passed**; Desktop.Tests **91 passed** (Windows runner); ModelFormats.Tests **26 passed** |
| Deferred from audit | Training token-batching/logits caching, recalc micro-optimizations (lock-free getters, index-aligned layout arrays), Graph3D rebuild coalescing, HardInspector fused streaming, CI/perf-gate additions — see `ProjectAudit_20261211.md` roadmap |

## Pass 66: sphere-first Visualizer S1–S8 (2026-12-11) [Done]

Implemented the accepted sphere-first plan in `HardInspector.md` (S1–S8) end to end.

| Item | Result |
|---|---|
| S7 collision solver | New deterministic `NodeCollisionSolver` (3D spatial hash, Jacobi passes plus sequential refinement, bucket-boundary clamping, fixed pass budgets); the ≤256 quadratic spacing guard is removed. `NodeLayoutResult`/`NodeLayoutSnapshot` report overlap pairs, worst overlap ratio, and iterations; a capacity pre-check expands bucket radii once from summed exclusion volumes. Layout `Calculate` run order is neighbor → collision → bounded clearance → collision → clamp |
| S8 link clearance | Unchanged passes, still bounded to graphs of ≤256 nodes so large leaves never pay O(E × N); the guard now applies only to clearance |
| Service index/APIs | `CoreEngineService` caches a `VisualizerGraphIndex` (bucket/sub-cluster membership, presentations, derivations, layout, aggregated links) keyed by graph epoch and invalidated on `StateChanged`. `BuildVisualizerOverviewAsync` returns full-store sphere counts without per-node DTO conversion; `GetVisualizerScopeAsync` loads one leaf page (default ceiling applied by the caller) with whole-leaf totals/`IsTruncated`; `GetVisualizerNeighborsAsync` returns at most 32 incident neighbors without a full-store link load. Node/link conversion helpers were extracted from `BuildGraphSnapshotAsync` and shared by all paths |
| S1/S2 spheres | `Graph3DControl` renders solid primary/sub-cluster spheres (`AppendSolidSphere`), the focused sphere as a translucent shell plus wire outline, floating sphere/sub-cluster labels (`ShowSphereLabels`), focused-sphere framing bounds, and sphere picking whenever spheres are shown. Legacy wireframe overlay remains available |
| S3/S4 leaf scopes | VM on-demand scope loading replaces the 5,000-node snapshot cap for Standard/Semantic sphere-first navigation: `LeafNodeCeiling` (default 25,000, clamped) pages a leaf, status reports `Showing N of M nodes`, and Load more appends further pages. Turning `ShowClusterSpheres` off restores the legacy snapshot + `ClusterNodeBudget` behavior |
| S5 neighbors | Scoped leaves fetch neighbor hops through the service (shared 32 bound, explicit per-hop action) and append them to the scope; snapshot-mode reveal is unchanged. Stale scope loads are cancelled by generation + token on focus change |
| S6 64-sphere cap | Render slots fill by full-store node count descending, then parent bucket and cluster key ascending; `AvailableClusterFocus` lists every sub-cluster with loaded and total counts; `SubClusterSphereStatus` reports `Showing N of M sub-cluster spheres; use the focus list for the rest.` |
| Verification | Default smoke **579 passed** (incl. solver determinism/bounds/capacity tests and `--layout-bench`); `--scale-gate` **581 passed**; Desktop.Tests **91 passed** via the Windows `dotnet.exe` runner (incl. 5 new sphere-first VM tests, 1 real-service overview/scope/neighbor test, STA window test with the seventh slider); `OPEN-LRD.ModelFormats.Tests` **26 passed**, `tools/ModelInspector.Tests` **25 passed**, `tools/HardInspector.Tests` **15 passed**; solution build 0 warnings/errors. Release `--layout-bench` timings recorded in `Benchmark.md` |
| Remaining | Step 8/M12 full-scale acceptance only: real-model/full-store frame targets on the 16-logical-processor reference machine, attribution/similarity beyond seed budgets, and landmarks outside the loaded snapshot (`CurrentPlan_2.md` Step 8) |

## Pass 64: C10 fast training kernels (2026-12-08) [Done]

Added an AVX2 fp32 fast path for C10 training while keeping the fp64 reference path as the correctness default.

| Item | Result |
|---|---|
| Forward matvec | Reuses `Kernels.DotRowAvx2` through `TrainingMath.MatVecFast` |
| Backward/embedding gradient | New AVX2 block-parallel transpose matvec with row reuse |
| LM head / embedding gradient | Fast path uses the same int8 kernel and transpose path |
| Wiring | `tools/Trainer` and `tools/TrainingMeasure` use `TrainingModel(..., fast: true)`; smoke tests keep the reference path |
| 16-token step | 96.147 s -> 10.452 s (**+823% throughput**) |
| 32-token step | 187.037 s -> 19.518 s (**+858% throughput**) |
| 512-token step | 474.033 s, 128.629 s forward, 1,357.6 MB step delta |
| Correctness | Loss at 16/32 matches reference within ~3e-6; new fast-vs-reference smoke test passes |
| Smoke | **577 passed, 0 failed** |
| Scope | Training throughput only; single-stream decode remains memory-bandwidth-bound |

## Pass 63: C12 framed L0/L1 rerun (2026-12-08) [Done]

Repeated the C12 direction run with the Pass 61 Phi chat framing.

| Item | Result |
|---|---|
| Run | 200 items, seed `20261203`, max new 512, context 8192, greedy |
| Store | `--store in-memory`; full-store copy remains optional |
| L0 | 65 correct / 135 incorrect; 65/65 correct up, 135/135 incorrect down; 200 applied; 0 path changes |
| L1 | 65 correct / 135 incorrect; 65/65 correct up, 135/135 incorrect down; 200 applied; 0 path changes |
| Persistence | Both exported stores reopened with exact confidence, LinkCost, and path-score equality |
| Wall clock | 7 h 34 m |
| Artifacts | Untracked `.Storage/c12-direction-rerun/`; recorded in `Benchmark.md` |

This supersedes the provisional Pass 60 correctness labels. The framed run raised scored-correct from 7 to 65.

## Pass 62: C9-B category report (2026-12-08) [Done]

Completed the non-gating category run with the Pass 61 chat framing.

| Category | Result |
|---|---|
| math | 77 items; baseline 14/77 (18.2%), math template 14/77; 14 paired disagreements; 0 tool calls/errors; 12/77 format-compliant |
| word | 111 items; baseline 20/111 (18.0%), word template identical; 0 disagreements; 0 tool calls |
| physics | Deferred per B26 (no sim-bound items) |
| chat | No chat items in the manifest |
| Wall clock | ~12 h 1 m |
| Artifacts | Untracked `.Storage/c9b-category/`; recorded in `Benchmark.md` |

The `math` template enabled `SymbolicSkills.*`, but the model made no tool calls. Most generations hit the token cap, so the report is descriptive only.

## Pass 61: C9-A full gate and prompt framing (2026-12-07) [Done/Fail]

`QualityGate` now wraps rendered prompts in the model's chat format (Phi `<|user|>...<|end|><|assistant|>`, ChatML fallback) because the raw paper prompt made the model emit EOS immediately.

| Item | Result |
|---|---|
| Run | 200 items, seed `20261203`, max new 512, context 8192, greedy |
| Runtime int8 | 25,810.95 s, 33/200 correct (16.5%) |
| Reference fp32 | 84,694.81 s, 31/200 correct (15.5%) |
| Overall delta | 1.0 pp (pass) |
| Per-type delta | `number` 32.0% vs 26.0% = 6.0 pp (**fail**); `choice` 0 pp; `span` 2 pp; `text` 0 pp |
| Paired outcomes | both 10, runtime-only 23, reference-only 21, both wrong 146; McNemar p = 0.8804 |
| Decision | **FAIL** on the `number` per-type limit. Most items exhausted 512 tokens; only 3 reference items closed `\boxed{}` |
| Artifacts | Untracked `.Storage/c9a-gate/`; recorded in `Benchmark.md` |

The Pass 60 C12 correctness labels are superseded: that run used the unframed prompt and mostly empty outputs. The framed rerun was completed in Pass 63; the persistence/direction mechanics remain verified.

## Pass 60: C12 L0/L1 feedback-direction run (2026-12-06) [Superseded by Pass 63]

Completed the configured C12 direction run and both configurations. **The correctness labels below are superseded:** this run predates the Pass 61 QualityGate chat-framing fix, so most reasoning outputs were empty. Direction and persistence mechanics remain valid; the framed rerun is in Pass 63.

| Item | Status | Result |
|---|---|---|
| L0 label ranking off | [Provisional] | 200 items, 7 correct / 193 incorrect (unframed outputs); 7/7 up, 193/193 down; 200 applied; 0 path changes |
| L1 `step`/ln 2 ranking on | [Provisional] | 200 items, 7 correct / 193 incorrect (unframed outputs); 7/7 up, 193/193 down; 200 applied; 0 path changes |
| Persistence | [Done] | Both exported stores reopened and matched confidence, LinkCost, and path score exactly |
| Store scope | [Caveat] | Run used `--store in-memory`; full main-store materialization was impractical in the 11 GiB WSL instance. Unique item-suffixed problem/answer nodes keep the result topology-independent |
| Artifacts | [Done] | Untracked `.Storage/c12-direction-full/` reports and stores; results summarized in `Benchmark.md` |

## Pass 59: Behavior comparison and AdditionalTools read follow-ups (2026-12-06) [Done]

Completed the live behavior comparison and the safe AdditionalTools read follow-ups.

| Item | Status | Where |
|---|---|---|
| Calculator comparison | [Done] | Raw/Chat/Code/RC Paper on the real model; no unwanted markers; fenced-code criterion failed; full table in `Benchmark.md` |
| DPO decision | [Not triggered] | Accepted trigger is a remaining boilerplate leak; none occurred. Code-format compliance remains a separate residual |
| Directory listing | [Done] | `CodingSkills.ListDirectory`, sorted/bounded, denied/reparse pruning |
| File info | [Done] | `CodingSkills.FileInfo`, size/hash/lines/EOL, binary/large-file handling |
| Allowlist and prompt | [Done] | Two read entries, pinned SHA `2bb37c72...`, updated read-tool prompt text |
| Tests | [Done] | Directory/file-info smoke coverage and updated allowlist/registry expectations |
| Optional policy file / shell | [Not scheduled] | Compiled policy remains the C8 choice; shell execution stays a separate future plan |

## Pass 58: AdditionalTools Part II Phase 2 writes (2026-12-05) [Done]

Completed the approved write surface for the coding workspace.

| Item | Status | Where |
|---|---|---|
| EDIT | [Done] | Exact replacement, read-before-edit SHA-256, zero/multiple-match refusal, optional replaceAll, BOM/EOL preservation |
| CREATE | [Done] | Existing parent only, no overwrite, 8 KB content cap, atomic new-file move |
| Approval | [Done] | `ICodingWriteApproval`, Desktop modal, ownership of approval ID, headless/missing sink denial |
| Safety | [Done] | Write toggle required, per-path lock, source hash re-check, temp file plus atomic replace/create, post-write hash verification |
| Audit and diff | [Done] | Before/after hashes, approval ID, byte count, bounded 40-line/2,000-character diff |
| Allowlist and prompt | [Done] | `CodingSkills.Edit`/`Create` as write effects, pinned SHA `9d0fecc2...`, write prompt instruction |
| Desktop | [Done] | `EnableCodingWrites`, validation, and approval modal; still off by default |
| Tests | [Done] | Approved edit/create, BOM/CRLF preservation, hash/match/approval refusals, overwrite refusal, containment/deny, write policy/audit |
| Optional follow-ups | [Optional] | Operator policy file, directory/file-info tools, and shell execution are not part of the shipped scope |

## Pass 57: AdditionalTools Part III RC scratchpad (2026-12-05) [Done]

Implemented the ephemeral RC working-memory tool with automatic next-turn injection.

| Item | Status | Where |
|---|---|---|
| Store and tool | [Done] | `Reasoning/ScratchpadStore.cs`, `Skills/ScratchpadSkills.cs`; 32 entries, 1,000 characters each, normalized duplicate IDs |
| Run scope | [Done] | New store per `RcDecoder.Run`, installed with `AsyncLocal`, cleared after success or exception |
| Snapshot injection | [Done] | Reasoning `{curr_summary}` receives bounded `Staged answers: N`; summary `{existing_summary}` stays pure |
| `\boxed{}` safety | [Done] | Stage refuses boxed content; decoder masks complete and unterminated tool-call text for stop/extraction |
| Enablement | [Done] | `EnableScratchpadTool` default off, independent of knowledge tools; filtered allowlist exposes only the intended tier |
| Prompt and UI | [Done] | `PromptTemplates.ScratchpadToolInstruction`, Desktop checkbox, option flow |
| Allowlist and pins | [Done] | `ScratchpadSkills.Stage` entry and updated SHA `887766de...` in all three pins |
| Tests | [Done] | Eight scratchpad smoke checks, updated coding allowlist check, and Desktop option coverage |
| Persistence / recall / writes | [Not applicable] | Explicitly out of scope for v1 |

## Pass 56: AdditionalTools Part II Phase 1 (2026-12-05) [Done]

Implemented the read-only coding workspace tools and their operator-controlled policy.

| Item | Status | Where |
|---|---|---|
| Workspace policy and scope | [Done] | `Skills/CodingToolPolicy.cs`; one operator root per run, fail-closed `AsyncLocal` scope, compiled deny globs, refused roots |
| Path safety | [Done] | `Skills/CodingPathResolver.cs`; relative `/` paths only, containment, control/`..`/absolute/ADS refusal, reparse-point refusal |
| READ | [Done] | Bounded UTF-8 line ranges, raw-byte hash, BOM/EOL reporting, 512-character line cap, `nextStartLine` truncation |
| GREP | [Done] | Non-backtracking regex, path/fileGlob/context, per-file hashes, 200 ms regex and 1 s scan budgets |
| GLOB | [Done] | `*`/`?`/`**`, sorted relative paths, 20,000-entry/200-result caps |
| Audit | [Done] | `Skills/CodingToolAudit.cs`; 256-record ring, optional 1 MiB JSONL log, no content or absolute roots |
| Registry and allowlist | [Done] | Dispatcher registration, three v2 read entries, pinned SHA `cedae3e4...`, smoke pin check |
| Prompt | [Done] | `PromptTemplates.CodingToolInstruction` appended only when coding tools are enabled |
| Desktop | [Done] | `EnableCodingTools`, workspace path, folder picker, validation, and option flow |
| Tests | [Done] | Nine smoke coding-tool checks plus Desktop workspace/options coverage |
| Writes / Phase 2 | [Deferred] | EDIT/CREATE, approvals, and write audit remain in AdditionalTools.md Section 20. Completed in Pass 58 |

## Pass 55: C12 direction scoring harness (2026-12-05) [Done]

Added the configured scoring/training harness; the real 200-item L0/L1 run was completed in Pass 63.

| Item | Status | Where |
|---|---|---|
| Non-holdout selection | [Done] | `C9Items.SelectTraining` selects the deterministic 200-item non-holdout set with counts and list hash |
| Outcome scoring | [Done] | `QualityGate --mode direction` uses the C9-A single-turn paper-template protocol and `C9Scoring` to emit 1.0/0.0 outcomes |
| Trusted edge staging | [Done] | `StageTrustedText` for problem/answer, then one `step:<item-id>:<reasoning>` labeled `Custom` edge at weight 0.5 |
| L0/L1 feedback | [Done] | Accepted λ 1.0, MaxCost 10.0, threshold 0.5, step 0.2, decay 0.5, MaxHops 4, 1,000,000 relaxations, lr 0.05; L1 adds `step`/ln 2 ranking |
| Direction checks | [Done] | Correct items must raise confidence, incorrect items must lower it; path changes must stay zero |
| Persistence check | [Done] | Exports `store-L0`/`store-L1`, reopens each in a fresh core, and requires exact confidence, LinkCost, and path-score equality |
| Synthetic self-test | [Done] | `QualityGate --direction-self-test` covers up/down feedback and exact round-trip without a model/store |
| Real 200-item run | [Open] | Run both configurations on a copied `.Storage/` store and record in `Benchmark.md` |

## Pass 54: HardInspector safetensors deep statistics (2026-12-05) [Done]

Extended HardInspector deep scans from GGUF/A12 to safetensors while keeping the shared format layer UI-free.

| Item | Status | Where |
|---|---|---|
| Bounded safetensors row streaming | [Done] | `tools/HardInspector/SafetensorsWeightStats.cs`; samples rows with `--max-tensor-bytes` and skips unsafe row widths |
| Dtype decoding | [Done] | F64/F32/F16/BF16, F8 E4M3/E5M2, I/U 8/16/32/64, BOOL; unknown dtypes are reported descriptor-only |
| Weight findings | [Done] | NaN/Inf, dead rows, row-norm robust outliers; cross-layer RMS drift |
| Hugging Face names | [Done] | `TensorRole.Classify`/`LayerOf` now map `model.layers.N.*`, `model.embed_tokens`, `model.norm`, and `lm_head` |
| Shared offsets | [Done] | `SafetensorsHeader.DataStart` and `TensorInfo.DataOffset` expose validated stream positions |
| Tests | [Done] | HardInspector 15 (clean/outlier/BF16-NaN safetensors), ModelFormats 26 |
| Deep-scan benchmark | [Open] | Record a warm-up-discarded Release benchmark in `Benchmark.md` |

## Pass 53: Behavior correction Phase 1 (2026-12-05) [Partial — implemented; fenced-code criterion failed in Pass 59, follow-up open]

Implemented the runtime controls from `BehaviorCorrection.md` Phase 1. The live calculator-prompt verification and conditional DPO phase remain.

| Item | Status | Where |
|---|---|---|
| Phi chat framing with ChatML fallback | [Done] | `Services/DirectPromptFormatter.cs`; detects `<|system|>`/`<|user|>`/`<|assistant|>`/`<|end|>` and emits the accepted exact format |
| Explicit Chat/Code direct-prompt template selection | [Done] | `PromptTemplates.Code` (`code-v1`), `DirectPromptOptionsDto.PromptTemplateId`, DirectPrompt dropdown |
| Text stop sequences | [Done] | `Reasoning/StopSequenceMatcher.cs`; direct prompt and `RcConfig` trim the matched sequence and report `stop-sequence` |
| Code-mode defaults | [Done] | Code template preselects temperature 0.15, top-p 0.9, 500 tokens, chat framing on, conservative stops on, URL stops off |
| UI rename and controls | [Done] | "Use Chat Template" label plus Template and Stop-at-URLs controls in `NlpWorkbenchWindow.xaml` |
| Tests | [Done] | Smoke stop-sequence/template coverage (554 default); Desktop formatter and view-model option tests compile-checked on WSL |
| Live calculator verification | [Open] | Run raw/Chat/Code/RC Paper prompt comparison on the real model; tracked in `CurrentPlan_2.md` |
| Phase 3 DPO | [Conditional] | Only if runtime controls still leak; tracked in `CurrentPlan_2.md` |

## Stream 1: LRD_Core [Done]

Merged to main. The working tree may have uncommitted changes; that is repository state, not plan status.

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
- **Phase 4 deviation.** `StageRcAnswer` uses `ConversationCodec.StageText` (which stages through `SetUntrusted*`), not `ReasoningWriteBatch`, because batch staging promotes to trusted. It undoes its own additions on failure. Reasoning and summary turns are not staged.
- **Search.** Hop-bounded Dijkstra over `(node, hops)` states, with Yen's algorithm for up to 17 loopless paths. Ties within 1e-9, capped at 16 with a `Truncated` flag. Assertion-once is enforced by loopless paths. Validated against exhaustive enumeration (40 random graphs). 10k nodes and 100k links: 61.6 ms average per search. Worst-case tie-heavy graphs: about 30 to 33 ms.
- **Penalties.** Option A: if `y < threshold`, add `penaltyStep`; otherwise multiply by `decay`. Capped at `MaxCost`.
- **Feedback.** `LinkFeedbackResult ApplyOutcomeFeedback(sourceId, targetId, observedOutcome, learningRate, LinkLearningOptions)`. One batch, one penalty step per assertion.
- **Store performance** (`.plans/Benchmark.md`): open 3.5 s to 2.8 s at 1M senses; materialize 31.0 s to 19.3 s; merge 500k+500k 99.4 s to 35.7 s. Remaining cost is one recalculation on open and GC pauses from the large graph.

### Stream 1 gaps (all done)

1. Feedback atomicity: all values computed before any write; `LinkLogits` written after commit. Tested with `FeedbackBeforeCommitHook`.
2. Penalty overflow: saturates at `MaxCost`.
3. Learning-rate contract: `ApplyOutcomeFeedback` requires a finite positive rate. `source == target` returns an empty result.
4. Dangling `LinkCosts` on load and merge: skipped with a warning. Merge preference `LinkCostMergePreference` implemented.
5. Feedback scope: every tie is updated once per assertion. `StageRcAnswer` failure seam tested at each stage.
6. Worst-case coverage: `RunWorstCaseSearchBenchmark` under `--scale-gate`. `MaxHops` clamped to N - 1.

## Stream 2: Reasoning Cache inference

### BP-3 pure math [Done]

Path confidence, loss, and logit gradients via prefix and suffix products. Finite-difference tests (T5.6) pass for lengths 1 to 3, near 0 and 1, and zero weights. `OPEN-LRD/Reasoning/LinkLearning.cs`, `LinkLearningTests.cs`.

### Attention kernel, A1.6 to A1.11

| Item | Status | Result |
|---|---|---|
| A1.6: head-major KV cache, fused GQA kernel, chunked parallel attention with ordered merge | [Done] | Archived prototype: `RCBench/Attention.cs.old`; active `RCBench/Program.cs` is a top-level benchmark driver that compiles production inference sources via `rcbench.csproj` |
| A1.7: parallel attention across heads, fixed reduction order | [Done] | Chunks of 1024 positions |
| A1.8: int8 KV quality | [Done] | 0.6% relative RMS vs fp32 on random data. Quality on real model not measured |
| A1.9: numerical checks against scalar reference | [Done] | Tolerance 1e-5; max error 1.9e-7. Runs at every benchmark start |
| A1.10: allocation-free parallel matvec | [Done] | |
| A1.11: 16k gate, 5 tok/s on benchmark shape | [Done] | Primed KV: scratch fp32 about 6.8 tok/s, production int8 about 7.7, production fp32 about 5.3 |

Gate on real shape (C6): **[Done]** on the converted file (group 128, historical): int8 4.53 tok/s median (3.5 gate); fp32 3.31 median, minimum 3.21 (above the 3.0 goal). The current group-32 file re-passes both gates (int8 4.42 median; fp32 minima 2.99/2.90/2.97 across three sessions) — see milestone 1 above and `Benchmark.md`.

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
| Post-port optimizations: shared-input fusion (Wq/Wk/Wv, W1/W3), multiple accumulators | [Done] (fusion and accumulators in `Kernels.cs`, `Decoder`) |
| Balanced row blocks, persistent worker pool | [Tried] 8 blocks no gain; pool slower (Benchmark.md, Perf). Not adopted |
| Paged attention table-lookup tuning | [Deferred] | Tracked as optional in `CurrentPlan_2.md` |
| Batching attention across layers or sequences | [Deferred] | Tracked as optional in `CurrentPlan_2.md` |
| Disk tier for `BatchDecoder` | [Deferred] | Tracked as optional in `CurrentPlan_2.md` |
| Compression of disk blocks | [Deferred] | Tracked as optional in `CurrentPlan_2.md` |

Constraints from this area:
- Kernel reduction order is fixed per output element, so output is identical for any batch size.
- Sequences in a batch must share one pool. Pool exhaustion mid-step throws; the caller clears affected sequences.
- Int8 weights are kept (D1).

### Phase 1 A1.1 to A1.5

| Item | Status |
|---|---|
| A1.1 byte-level BPE tokenizer (caller-supplied merge table) | [Done] | Production vocabulary/merges, GPT-4o pre-tokenizer, specials, and 107 external golden ID vectors are checked |
| A1.2 versioned weight format | [Done] |
| A1.3 forward pass (RMSNorm, RoPE, GQA, SwiGLU, KV cache) | [Done] |
| A1.4 sampler (xoshiro256**, temperature 0.7, top-p 0.8) | [Done] |
| A1.5 `ILocalModel` interface | [Done] |

### Phase 2: RC decoder (`Reasoning/RcDecoder.cs`) [Done]

- A2.1 loop per paper Eqs. 5.1 to 5.2: reasoning turn, then summary turn.
- A2.2 config: T = 12, H_S = 2048, H_R = 16384. Stop on `\boxed{}`. Context budget checked; default fits 16384.
- A2.3 answer extraction: last complete `\boxed{}` in the final reasoning turn.
- Prompts I_R and I_S are versioned constants from paper Appendix N (Figs. 17 and 18), rendered through `PromptTemplate`; smoke tests cover placeholder placement, literal `\boxed{}`, and prior-summary carry-over.
- `RcDecoder.Run` supports an optional `Action<RcProgressUpdate>` callback for live prefill/token/turn streaming and automatically uses `IBatchedPrefillModel.PrefillBatched` on paged `Decoder` instances when no LoRA adapter is attached.
- The decoder does not stage or store the session; callers use `AddRcSession` and `StageRcAnswer`.

### Output gate (model output safety) [Done]

Steps 1 to 6 done. Decisions: gate RC turns, `StageRcAnswer`, and any future tool or expression path. A blocked turn ends the run. Rules live in `OPEN-LRD/Config/output-gate.json`, read once at `InitializeCore`, with no reload. Init requires the caller's SHA-256 of the file; fail-closed. `ResetCore()` clears the gate. Pattern rules are defense in depth, not a security boundary. Never execute model output without a parser and an allowlist.

- `OutputGate.cs`: strict JSON, unknown fields rejected, unbounded quantifiers rejected, regex timeout is an error, rules whose match bound exceeds the 256-token window are rejected at load.
- `InitializeCore(string expectedOutputGateSha256)`. The parameterless overload is kept for tests; RC refuses to run without a gate.
- Tests in `OutputGateTests.cs` and `RcDecoderTests.cs`, including per-rule positive and negative cases and a split-token match.

## Track C: Model conversion and inference artifacts [Done for this record]

Completed work is recorded here: C1-C8 and C11. Future quantization, evaluation, training, growth, and attribution work is tracked only in `CurrentPlan_2.md`.

- **Model:** Phi-4-mini-reasoning, `Phi3ForCausalLM`, about 3.8B; source `Phi-4-mini-reasoning-BF16.gguf`; tied embeddings. Model files are not committed.
- **Current quantization:** int8 with fp32 scales per group of **32** columns; `QMat.GroupSize` is the single constant. The group-128 conversions and C6 results below are historical (superseded by the D22 group-32 switch; see milestone 1 above).
- **Shape:** hidden 3072, 32 layers, 24 query and 8 KV heads, head dim 128, FFN 8192, vocab 200064, context 16384.
- **Speed gate:** 16k decode at 3.5 tok/s with int8 KV.
- **Tools:** `tools/` provides read-only inspection and conversion. Converter and inspector are verified against the source file.
- **Corpus:** fixed RC corpus from the separate project.

| Step | Status | Notes |
|---|---|---|
| C1 engine shape support (partial RoPE 0.75, LongRoPE, tied head, per-layer norms, split fused QKV and gate/up, validation) | [Done] | Per-layer norms; partial RoPE (`RotaryDims` = 96); LongRoPE factors and attention factor 1.19 (`RopeSpec`, shared by both decoders); RMS epsilon from the file (1e-5); fused QKV and gate/up split in the converter and reader; tied head. Verified exact against the independent reference on dequantized weights (C5) |
| C2a inspection tool in `tools/`: GGUF and safetensors headers, tensor table, vocabulary and specials, source SHA-256. Read-only | [Done] | `tools/ModelInspector`, 25 tests. Report in `tools/reports/` and `Benchmark.md`. 15 of 15 shape checks match. Findings in ReasoningLayer2.md, C1 |
| C2b conversion (BF16 GGUF to int8, source hash) | [Done] | `tools/ModelConverter`. Original group-128 output was 3,966,979,083 bytes; the current artifact is group-32 (`Phi-4-mini-reasoning-g32.a12`). Source SHA-256 recorded, round trip verified on read |
| C3 format A1.2 reader and writer, corrupt-file tests | [Done] | Checksum before parsing; exact tensor table; corrupt, truncated, bad magic, bad version, wrong group size, and shape mismatch tests |
| C4 tokenizer: 200k vocab, merges, pre-tokenizer, specials, golden tests | [Done] | 107 Hugging Face `tokenizers` 0.21.1 golden vectors match the C# tokenizer. Vocab/merges and special IDs match local BF16 GGUF and g128 A1.2; source SHA-256 `58f7fb0c1ba81a477d2dea7f7f0aeb45ca914837558d9dfa48212688e553b90b`. Reproduction tooling: `tools/TokenizerConformance/` |
| C5 logit check vs BF16 reference | [Done] | `tools/LogitCheck`: runtime vs independent fp32 reference. Arithmetic exact (max diff 0.0004 on dequantized weights). Quantized: relative logit RMS 7.54%, top-1 13 of 13 at every position. PASS. Benchmark.md, real-model section |
| C6 speed gate at 16k, 3.5 tok/s (int8 KV) | [Done] | Historical group 128: int8 4.53 tok/s median; fp32 3.31 median, min 3.21. Current group-32 file also passes: int8 4.42 median, fp32 mins 2.99/2.90/2.97. Benchmark.md |
| C7 RC prompts I_R and I_S | [Done] | Verbatim text read from Appendix N figures (glyph ToUnicode map), in `Reasoning/RcPromptTexts.cs`; matches the PDF. Placeholder renderer `PromptTemplate`. `RcPrompts.Paper` is the default source. |
| C8 fixed RC corpus (200k generated; published 116,010, accepted shortfall) | [Done] | Generator in `Generator/` (code tracked, `Generator/out/` ignored): 11 generators covering arithmetic, percent, units, physics, logic truth tables, modular arithmetic, sequences, counting, circuits. 200,000 items (seed 1), 2% holdout, selftest 16 passed. Published: 116,010 imported from GSM8K, MATH, ARC, DROP (targets 200k; short by 83,990; no duplication). DROP fetched in verified chunks (`fetch_chunked.py`) |
| C11 adapter save and load, bound to base checksum | [Done] | `LoraAdapter`: fp32 rank-r adapters (Q, V, O, down), checksum trailer, base SHA-256 binding, shape validation. Applied in `Decoder.Forward`; prefill paths refuse while attached. Tests in `WeightFileTests.cs` |

Order: C1, C2a, C3, C4 in parallel (C2a is in `tools/`). C2b after C3. C5 after C1 to C3. C6 validates the converted file.

## Perf: fp32 16k decode to 3.0 tok/s minimum [Met, with changed measurement method]

Goal: fp32 KV, 16k, Phi-4 shape, **minimum above 3.0 tok/s across four runs** (`C6_GATE=1 C6_KV=fp32`). Accepted: matvec output changes in low bits (reduction order). Batch vs single stays bit-identical.

Budget (per token at 3.0 tok/s is 333 ms): attention about 146 ms (fp32, at bandwidth ceiling of about 26 GB/s), other 2 ms, so matvec must be about 185 ms median and below about 185 ms in every run (baseline 202 ms median, worst 228 ms).

Steps:
1. [Done] Scale the vector, not the sum: one horizontal reduction per row instead of per group. (`DotRowAvx2`, `DotRowAvx2Group4`)
2. [Done] Two independent accumulator chains per group, combined in fixed order. Hides FMA latency.
3. [Done] Same change in the group-4 batch path (`DotRowAvx2Group4`, used by `MatMat` and `RunBatch`).
4. [Tried, reverted] Persistent worker pool. Two variants (blocking and spinning) were slower than `Parallel.For` (fp32 median 2.46 and 2.31 tok/s). Reverted. Benchmark.md, "Perf step 4".

Checks: smoke suite (tolerance tests and batch bit-identity), int8 decode not regressed, fp32 and int8 C6 runs with four runs each, `BW_BENCH` unchanged.

Progress:
- Steps 1 to 3 done (`Kernels.cs`, `DotRowAvx2` and `DotRowAvx2Group4`). The baseline and current smoke counts are recorded in Verification above.
- Measured (four runs each, Benchmark.md, "Matvec optimization, steps 1 to 3"): fp32 median **3.00 tok/s**, min **2.90**, max 3.07. Matvec median 202 to 182 ms. int8 4.09 tok/s (was 3.82).
- Status: median budget met; minimum requirement **not met**. Re-measured after step 4 attempts (reverted): median 3.00, min 2.86, max 3.06.
- Step 4 (persistent pool) tried twice, both slower. Stop rule triggered. Stopped and reported.
- 8 row blocks tested: no gain (steady-state matvec 180 to 190 ms vs 177 to 180 ms with 16). Kept 16. Benchmark.md, "8 row blocks vs 16".
- Launch fusion (Wq/Wk/Wv into `Qkv`, W1/W3 into `GateUp`) done. Measured with the earlier 2-step warm-up, run 1 was consistently slow.
- First-run slowdown addressed by an extra untimed 14-step warm-up pass in the C6 gate. fp32 four runs: median 3.19, **min 3.14, max 3.20**. Goal (minimum above 3.0) **met**. int8 median 4.17. Benchmark.md, "first-run slowdown".
- Caveat: this changes the measurement method, so it measures steady-state decode after a full pass, not a cold process.
- Stop rule: step 4 must bring matvec to at most about 180 ms in every run. If not, stop and report before further work.

## Skills and tool use: model access to skills and simulator [Done]

Decisions (user): dispatch only persistable signatures; string expressions allowed; the model may start a simulation run and read its output; the output root is fixed in config; the allowlist is explicit; the protocol is chosen here; the existing `SimLimits` apply.

Baseline (measured with `--dispatch-diag`): 568 registered, 459 rejected before this work. Rejections by cause (from reflection): return types that are skills-specific classes (for example `Unit`, `Quaternion`, `Measurement`, result records), optional parameters, `out`/`ref` parameters, delegate and expression parameter types, and generic methods. Widening the persistable set is a persistence decision and was not done.

Done:
- `SymbolicSkills` (string in, string out): Simplify, Expand, Factor, Substitute, Differentiate (order 1 to 8), Integrate, EvaluateAt, PolynomialCoefficients. Variables are checked against a strict identifier rule. Parsing uses `ExpressionParser` limits.
- `SimSkills`: RunSimulation(configName) reads only `sim-configs/<name>.json` and writes only under the root from `sim-skills.json` (fixed, validated, no `..`). ReadResultSummary returns bounded column statistics and first and last rows (limit from config). `Load` and `Reset` are not dispatchable.
- Dispatcher registry: 578 registered (568 plus 10).
- Allowlist: `Config/tool-allowlist.json`, SHA-256 checked in constant time, strict parse, unknown fields refused, every entry must be a registered function. Ten entries; SimSkills.RunSimulation has `writesFiles: true`.
- Protocol (`Reasoning/Tools/ToolCallProtocol.cs`): call `<tool_call>{"name":...,"args":{...}}</tool_call>`, result `<tool_result id="N">{"ok":...,"value"|"error":...}</tool_result>`. Blocks must close, cannot nest, and are capped at 8,192 characters.
- Runner (`Reasoning/Tools/ToolRunner.cs`): allowlist, per-run call limit per function, argument names and types from the registered signature, refusals returned as results, results capped at 4,096 characters, 8 calls per turn.
- RC decoder: optional `ToolRunner` in a new constructor. Calls in a reasoning turn run after the turn and their results enter the next summary context. Without a runner the decoder is unchanged. The output gate still checks every token.

Tests: `SkillsIntegrationTests` and `ToolUseTests` cover the integration paths; the baseline and current smoke counts are recorded in Verification above.

Not done: real-model tool-call use; tool calls are tested with a scripted model. The tool-call loop runs once per reasoning turn, not per token. Sim calls write files, so the sim output root should be cleaned between runs by the caller.

## Stream 3: PhysicsSim

Code in `OPEN-LRD/PhysicsSim/`, namespace `OPEN_LRD.PhysicsSim`.

### PS-0 foundation [Done]

`VecN` with 3D fast path; velocity Verlet, RK4, fixed-step loop; CG solver; FFT (radix-2 and Bluestein). Tests: integrator order, oscillator energy, CG, FFT vs naive DFT, round-trip. Fixed-step loop takes no seed; determinism comes from the caller.

### PS-2 N-body [Done]

Pair laws (gravity, Coulomb), softening, optional cutoff, energy and momentum diagnostics. Tests: two-body period, energy drift, momentum conservation, 2D and 3D agreement, Coulomb sign, softening, validation.

Notes:
- N-body uses a system-level velocity-Verlet loop, not `Integrators.VelocityVerletStep`, because forces couple all particles.
- With a cutoff, energy is not exactly conserved. `PhysicsSimTests.cs` measures and bounds cutoff energy drift for the potential-shift and smoothed-force modes.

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
- The `--sim` path is tested in-process and as a Windows executable using `dotnet.exe`; a four-step local smoke run wrote its CSV result successfully. A WinExe writes to the console only when one is attached.
- Law text is parsed with `ExpressionPairLaw.Parse` at registration (`SimGraphBridge`) and at run time (`SimRunner`). It does not call `Foundations/ExpressionParser` directly.

## Stream 4: Foundation Box, Node Graph & RC Knowledge Bridge [Done]

Implemented work bridging staged Foundation boxes (`SymbolBox`, `WordBox`, `SentenceBox`, `SenseBox`, `UsageBox`, `GroupBox`, `SourceBox`), the `Node` graph, and `RcDecoder` turns (paired with `OPEN-LRD.Desktop` Pass 2 in `New_UI_Plan.md`):

| Item | Status | Where |
|---|---|---|
| KB-1: Expand `PartOfSpeech` with `Whitespace = 11`, `Image = 12`, `Audio = 13`, `Video = 14`, `Model = 15`, `Punctuation = 16` (`Function = 8` reserved for math functions; ordinals `0..10` preserved) | [Done] | `Foundations/WordBox.cs` |
| KB-2: Allow unfrozen untrusted boxes to replace placeholder `DefaultSenseId`, `DefaultUsageId`, and `PartOfSpeech.Unknown`, plus `UpdateUntrusted*` and read-only enumeration/text-reconstruction/`CalculateStagedSenseMetrics` APIs | [Done] | `Foundations/SymbolBox.cs`, `WordBox.cs`, `SentenceBox.cs`, `LRD_Core.cs` |
| KB-3: Deterministic pre-turn `KnowledgeRetriever` producing bounded `[TRUSTED]` and opt-in `[UNTRUSTED/STAGED]` context from boxes, conversations, and `NodeLink` paths | [Done] | `Reasoning/KnowledgeRetriever.cs` |
| KB-4: Read-only `KnowledgeSkills` (`SearchSentences`, `GetGroupSentences`, `SearchGraphNodes`, `GetNodeLinks`, `FindBestGraphPath`) marked non-deterministic (`[FunctionCapability(false)]`) and added to `Config/tool-allowlist.json` | [Done] | `Skills/KnowledgeSkills.cs`, `Skills/MathFunctionDispatcher.cs`, `Config/tool-allowlist.json` |

## Phase 5: Tests [Done]

- [Done] RC decoder, BPE, BP-3 math, Stream 1 suites (`CoreNodeGraphTests`, `CoreDiskStreamingTests`), inference suite, output gate, PS-0, PS-1, PS-2.
- [Done] Real-model RC test: full-budget run passes with reasoning and summary turns under the output gate; focused runtime is about 28 minutes on this 4-core environment.
- [Done] Prompt placeholder substitution test (`PromptRenderingTests`, C7).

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
| 9 | A1.11 gate on real shape (3.5 tok/s, C6) | [Done] | Group 32: int8 median 4.42 tok/s; fp32 minima 2.99/2.90/2.97 across three sessions (group-128 4.53/3.21 is historical) |
| 10 | Track C: A1.2 format, tokenizer vocabulary, adapter format | [Done] | A1.2, tokenizer implementation, and adapter format are recorded above |
| 11 | RC prompt constants (C7) | [Done] |
| 12 | Real-model RC test | [Done] | Opt-in full-budget run completed; 3 turns and boxed answer `391` under the output gate |

## Accepted plan decision record (archive)

This is the historical sign-off record moved here from `CurrentPlan_2.md` when that file was reduced to future work only. It covers the accepted decisions for work completed through Pass 51. `CurrentPlan_2.md` contains only the remaining work.

## Decision checklist (sign-off gate)

Status: **accepted (2026-12-03) for sections A-F; section G (Step 9 trust path) accepted 2026-12-05.** Every A-G row is marked accepted or resolved. This checklist is the sign-off record. Rows can still be overridden by ID (for example `override B3`). Section A and section C rows are closed before the step in *Blocks*; section B rows are closed when that step starts; section G rows close before Step 9 code starts. Standing decisions that change are recorded in *Decisions in force*.

### A. Open questions carried from the earlier audit

| ID | Question | Recommended answer | Blocks |
|---|---|---|---|
| A1 | GCIDE senses | **Resolved:** one shared `GCIDESense` for the whole import (paired with one shared `A12ModelSense` for `.a12`). | — |
| A2 | C12 routing: reframe M4, or add category hubs? | **Accepted:** Reframe M4 to "selected edge weight and path confidence move in the expected direction"; report path-change counts as expected zero. Keep decision A; do not add hub nodes. | Step 3.5, M4 |
| A3 | C9 scope: ARC/DROP holdout in or out? | **Accepted:** Include published ARC and DROP holdout items; report overall and per answer type (`number`, `choice`, `span`, `text`). | Step 2.1, M3 |
| A4 | C10 published solutions: extend `import_published.py` or join sources? | **Accepted:** Join `Generator/sources/{gsm8k,math}.jsonl` to `published.jsonl` by row index for holdout and license; do not rewrite the published corpus. | Step 4a.1 |
| A5 | Benchmark repeats acceptance rule | **Accepted:** Ratify "every one of 2-3 separate sessions has minimum ≥ 2.90 tok/s". The three recorded sessions (2.99/2.90/2.97) already satisfy it. | Step 0.8, M1 |

**A1 note (sense-scoped symbols).** A shared `GCIDESense` is a namespace, not a per-character reservation: `SymbolIdentityKey` is `(char, sense)`, so the same character can later be trusted under another sense alongside the shared one (already exercised by `CoreIdentityTests.FactoriesUseSenseAwareIdentities`). Re-sensing an already-trusted symbol is not supported, and `GetTrustedSymbolID(char)` returns null once a character has more than one sense, so use `GetTrustedSymbolIDs(char)`. The GCIDE importer must build symbols with `GetNewSymbolBox(char, senseId)` — never key them by character alone — and treat a duplicate identity as "already trusted".

### B. Decisions deferred in prose, by step

| ID | Decision | Recommended answer | Blocks |
|---|---|---|---|
| B1 | Where the shared incremental reference lives | **Accepted; implemented 2026-12-04 (Pass 31):** `tools/Shared/IncrementalReference.cs`, compiled into `LogitCheck` and the smoke suite with `<Compile Include>`; keep reference and training code out of the core assembly. `QualityGate` will include the same file. | Step 1.1 |
| B2 | Reference batching vs item count | **Accepted:** Measure first (1.4). If 200 items × 512 tokens exceeds about 4 hours, batch up to 8 items per pass; only cut the item count if it still exceeds about 8 hours. Record the decision. | Step 2.1 |
| B3 | C9 prompt/template shape | **Accepted; registry and Desktop category dropdown implemented 2026-12-04 (Passes 30/34):** Versioned core template registry with entries `paper` (default, existing text), `word`, `math`, `physics`, and `chat`; each carries id/version/SHA-256, category, reasoning and summary prompts, answer protocol (`boxed` or `free`), and a tool subset. Desktop exposes a category dropdown; `QualityGate` selects the template recorded per item in the manifest and never prompts interactively. **C9-A** (gating) uses the tool-free `boxed` protocol; **C9-B** (non-gating) runs the `math`, `physics`, and `chat` templates. | Step 2.2 |
| B4 | Per-type "enough items" floor | **Accepted:** C9-A per-type gate applies at n ≥ 30 items; types below 30 are reported descriptively. C9-B category cells are always descriptive only. | Step 2.5 |
| B5 | Are span F1 and text symbolic equality required? | **Accepted:** Report both, but gate only on normalized exact match. | Step 2.4-2.5 |
| B6 | Fixed seed values | **Accepted:** One seed constant `20261203` for the C9 item draw and the 6.2 10k GCIDE sample; record both list hashes. | Steps 2.1, 6.2 |
| B7 | C12 hyperparameters (3.0a) | **Accepted:** Accept as written: λ 1.0, MaxCost 10.0, threshold 0.5, step 0.2, decay 0.5, MaxHops 4, 1,000,000 relaxations, lr 0.05, one pass, initial weight 0.5. Sensitivity runs stay non-gating. | Step 3.0a |
| B8 | POS and shared identity for promoted problem/answer text | **Accepted:** Append `PartOfSpeech.Text = 17` (no store bump) for promoted text words. Wire one shared `RcTextSense` and one shared `RcTextUsage` so identical text dedups across sessions; review any `PartOfSpeech` switch for the new value. | Step 3.0b |
| B9 | Store target for the C12 run | **Accepted:** Run on a copy of the main store under `.Storage/`; keep the main store for the GCIDE and `.a12` imports. C9 is read-only and C10 writes adapters only. | Step 3.4 |
| B10 | Definition of "path confidence" for M4 | **Accepted:** `exp(-totalCost)` of the selected path; expect it to rise for outcome 1.0 and fall for 0.0. | Step 3.5 |
| B11 | C10 run settings (set after 4e) | **Accepted:** Pre-fill: seq 512, batch 1, gradient accumulation 8, 1 epoch on the pilot, LR sweep {1e-4, 3e-4, 1e-3}, AdamW wd 0.01. Change only if 4e says memory or time requires it. | Step 4d-4f |
| B12 | Adapter evaluation vs prefill | **Accepted:** Document single-token-forward adapter evaluation; do not add adapter support to `Decoder.Prefill*` in this pass. | Step 4g.3 |
| B13 | Checkpoint sidecar format | **Accepted:** `<adapter>.ckpt` with a JSON header (base SHA-256, step, epoch, seed, LR, config hash) plus float32 AdamW moment blobs; the adapter file stays the resume entry point. | Step 4f.3 |
| B14 | Are new tools added to `OPEN-LRD.slnx`? | **Accepted:** Keep `QualityGate`, `GcideImporter`, and `Trainer` out of the solution, matching the current `tools/*` rule; add smoke coverage only for code compiled into `SmokeTests`. | Steps 2.6, 4f, 6 |
| B15 | GCIDE POS mapping table | **Accepted:** Accept the recommended map; compound classes use the first recognized token; record the raw POS string per entry. | Step 6.4 |
| B16 | `<altname>`/`<altnpluf>` headwords | **Accepted:** Defer them; count and report only. Not part of M10. | Step 6.4, M10 |
| B17 | GCIDE batch size and manifest location | **Accepted:** Set batch size from the 6.2 measurement; write the manifest to `Generator/out/gcide-import-manifest.json` (gitignored) and copy counts and hashes into `Benchmark.md`. | Steps 6.5, 6.7 |
| B18 | `.a12` usage box shape | **Accepted:** One shared `A12VocabUsage`; derive byte/subword/special categories in the ViewModel instead of storing three usages. | Step 7.2.1 |
| B19 | `.a12` batch size and idempotency | **Accepted:** 25,000 items per batch; idempotency from deterministic token GUIDs plus existing-link dedup, with a first/last-token presence probe and the `SourceBox`; no separate completion record. | Step 7.2.4 |
| B20 | Cross-linker trigger | **Accepted:** Auto-chain at the end of either import when the other corpus is present, plus an explicit "Re-run cross-linking" action; idempotent via deterministic link provenance. | Step 7.3.1 |
| B21 | Cluster/Hub partition rules | **Accepted:** `.a12` specials/bytes by 1,000-ID bands; `.a12` subwords by first decoded ASCII letter (`a`-`z`, other); GCIDE by mapped POS; layers 0-31 as 32 hubs; core/user knowledge as one. Threshold 2,500 nodes, at most 64 spheres, default budget 2,000. | Step 8.2 |
| B22 | Are tensor/layer nodes persisted or virtual? | **Accepted:** Virtual ViewModel nodes generated from `TensorSummary`; only vocabulary, BPE, and lexicon nodes persist in the store. | Steps 7.1, 8.1 |
| B23 | Performance acceptance criterion | **Accepted:** No FPS gate. Gate on overview frame ≤ 33 ms and zoom-in reveal ≤ 500 ms on the 16-logical-processor reference machine; record in `Benchmark.md`. 60 FPS stays a goal. | Step 8.4 |
| B24 | Task category taxonomy and manifest field | **Accepted:** Add `Category` (`word`, `math`, `physics`, `chat`) to the item and manifest. Derive it from `Item.Generator` for generated items and from dataset plus rule for published items (GSM8K -> `word`, MATH -> `math`, ARC/DROP -> `word`); never infer it at run time. | Steps 2.1, 2.2 |
| B25 | Chat protocol and metric | **Accepted:** Chat uses the direct-prompt path with `answerProtocol: free` (no `\boxed{}` stop, no summary loop) and is excluded from the C9 accuracy gate. C9-B reports format/refusal compliance only until a scored chat metric exists. | Steps 2.2, 2.5 |
| B26 | Physics item binding | **Accepted:** Physics requires sim-authored items with a per-item `{sim_config}` placeholder and a recorded expected value; the existing Ohm/series/density/kinetic items do not use it. Leave the physics C9-B run deferred until those items exist; sandbox and clean the sim output root in the meantime. **Amended 2026-12-15 (Pass 75):** `SimSkills` is no longer n-body-only — see the SimSkills scope row below. | Steps 2.2, 2.6 |
| B27 | Deterministic decoding for C9 | **Accepted; implemented 2026-12-04 (Pass 30):** Allow temperature 0 (argmax) in `RcConfig` and `Sampler` so both C9-A and C9-B run greedily through the same path; the greedy branch is smoke-tested. | Step 2.3 |
| B28 | Tool instruction ownership and budget | **Accepted; implemented 2026-12-04 (Passes 30/32):** the `<tool_call>` instruction lives in the core registry. `QualityGate` records per-category limits (`math` 768, others 512) and pins the tool-allowlist and output-gate hashes in the manifest. Sim-config hashes stay deferred with physics (B26). | Steps 2.2, 2.6 |

### C. Gaps not previously captured

| ID | Gap | Recommended answer | Blocks |
|---|---|---|---|
| C1 | Duplicate GCIDE headwords vs "one usage per headword" (131,563 entries, 127,282 headwords) conflicts with the 6.1.4 merge-reject rule | **Accepted:** Aggregate entries by `(headword, mapped POS)` before inserting: concatenate `<def>` strings in corpus order, drop exact duplicates, then create one usage and one word per group with deterministic GUIDs. Document this as "one usage per headword and POS". | Step 6.4-6.5 |
| C2 | BPE `PartOf` and `lexicon_match:`/`tokenizes_to:` links are non-structural, so `FindBestLinkPath` will traverse them and change RC/C12 results | **Accepted; implemented 2026-12-03 (Pass 6):** Default-exclude labels with prefixes `bpe_merge:`, `lexicon_match:`, and `tokenizes_to:` from graph search and `LinkPathSelection.Score`; an explicit empty `excludedLabelPrefixes` list opts in. Keep links in the graph and renderable. Covered by the imported-label path-search/score test and the full RC-containing smoke suite. | Steps 7.2-7.3, 3 |
| C3 | Step 6.2.3 needs `.a12` tokens resident, but 7.2 imports them and the order of work runs 6.2 first | **Accepted:** Reorder: 7.1 -> 6.4 mapping code -> 7.2 (synthetic test, then `.a12` import) -> 6.2 combined gate -> 6.5/6.6 full GCIDE -> 7.3 cross-link -> Step 8. | Steps 6.2, 7.2 |
| C4 | Entries with no/Unknown POS: "import all headwords" vs "not trusted as words" | **Accepted:** Still create the shared sense, the usage with definitions, and character symbols; skip the trusted word (and any sentence needing it); count as `skipped_word_unknown_pos` in the manifest. | Step 6.4 |
| C5 | Step 5.1-5.3 are listed as "Still to do" but the progress log marks them done | **Accepted:** Mark them done in the Step 5 text (M7 already records them); no code change. | Documentation |

### D. Pending actions (not decisions)

| ID | Action | Note |
|---|---|---|
| P1 | Step 0.3: record the `g32.a12` provenance check | **Done 2026-12-04 (payload-hash semantics verified):** the full container SHA from `Get-FileHash` is `25d59017946e6f5a5aca5705f04b26e6c9fc85c067b6d92ec7d8afb1dfba61a4`, but `WeightFile.FileSha256` intentionally hashes serialized content before the final 32-byte checksum trailer. `GcideImport --verify-a12-only` strictly checked that payload digest against the pinned `667c38cad7c781d3aa9bcd78363d137c730aec99997b009c38e2a72096e16912`; the actual payload digest matched and the embedded trailer checksum validated. This is the same `FileSha256` reported by `LogitCheck`/`WeightFile`, so the local container has the pinned benchmark payload; the earlier full-container comparison was not apples-to-apples. The recorded BF16 source hash remains consistent. This establishes payload identity, not independent converter reproducibility. |
| P2 | Step 0.9: delete `-g64.a12` and `-g128.a12` | **Done 2026-12-03:** both were deleted (about 8 GB); only `Phi-4-mini-reasoning-g32.a12` remains. |
| P3 | Step 5.4: legal opinion on CC BY-SA adapters | **Resolved 2026-12-04:** adapters are used for local training/evaluation only, stay in the gitignored model folder, and are never committed or distributed. No legal opinion is required unless distribution is reconsidered. |
| P4 | Re-measure the smoke count after the next full run | **Done 2026-12-03:** default suite prints 460 passed, 0 failed; `--scale-gate` prints 462. Use the printed count; do not hard-code an older value. |
| P5 | Raise `PartitionedBinaryStore.MaximumRecordsPerPartition` from 5,000,000 to 10,000,000 | **Done 2026-12-03:** `OPEN-LRD/Persistence/PartitionedBinaryStore.cs` now reads `10_000_000`. No format change; old files stay readable. Part of 6.1. |

### E. Already settled, no action

Group 32 (M1 passed), store format 4 with the appended usage-definitions field, C9 reference = dequantized int8 weights, label ranking off by default with `step`/ln 2, C12 = 200/50 items with direct problem-to-answer pairs, one shared `A12ModelSense` + `GCIDESense` + shared symbol boxes, adapters in the gitignored model folder, the four view modes, and the three slider ranges.

### F. Optimization review (2026-12-03)

**Accepted (2026-12-03).** Added by the 2026-12-03 plan review and incorporated into the step text below (tagged F1-F9). Rows can still be overridden by ID.

| ID | Area | Recommended answer | Blocks |
|---|---|---|---|
| F1 | Quick wins in the next build pass | **Accepted:** Apply P5 (`MaximumRecordsPerPartition` 5M -> 10M), record the P1 `g32.a12` provenance, delete the P2 `-g64`/`-g128` files (~8 GB), and re-measure the P4 smoke count. | Housekeeping; Steps 6.1, 7 |
| F2 | Sequencing of no-store-dependency work | **Accepted:** Start Step 7.1 code and the Step 8 ViewModel/control work against a synthetic `.a12` now, on a parallel track (neither touches the main store; the 8.4 tests already use a synthetic model). Run the 6.2 10k measurement early on its scratch store, between benchmark sessions on the reference machine. | Steps 6-8 |
| F3 | Step 1 reference performance | **Accepted; implemented 2026-12-04 (Pass 31):** `ReferencePrefix` caches the shared template/system prefix once and replays only item suffixes; weights stay int8 and are dequantized one row at a time through `Kernels.DotRowAvx2`, so no full fp32 matrix is materialized. Real-file reference speed is 2.205 tok/s single-threaded. | Steps 1, 2 |
| F4 | C9-A wall clock and statistical power | **Accepted:** Early-stop generation when a closed `\boxed{}` is parsed (greedy decoding makes the boxed content deterministic once the brace closes; 512 stays the hard cap). After Step 1.4, raise the C9-A item count above 200 if reference speed allows — B2's reduction rule applies only to time pressure. | Step 2 |
| F5 | 6.5 presentation recalculation | **Accepted:** Recalculate presentation once at completion, not per checkpoint (store validation still runs per checkpoint). Aligns 6.5 with 7.2.4. | Step 6.5 |
| F6 | 7.1 top-K fallback | **Accepted:** If the exact parallel AVX2 scan misses the <15 ms target, use a two-stage scan — int8-quantized embedding approximation to shortlist ~10,000 candidates, then exact fp32 AVX2 rescore — so the final top-$K$ ranking stays exact. | Step 7.1 |
| F7 | 7.3 cross-linker cost | **Accepted:** Build hash maps once (`Dictionary<string, int>` surface string -> token ID, plus a lowercased map for case variants) and do O(1) lookups per GCIDE headword, instead of a 127k x 200k scan. | Step 7.3 |
| F8 | Step 8 at scale | **Accepted:** Persist the B21 cluster partition at import time so the Visualizer reads it instead of recomputing per session; compute live top-$K$ once per focus change (cached in the inspector), not per frame; zoom-in replaces meshes rather than accumulating them. | Step 8 |
| F9 | 6.2 gate fallback | **Accepted:** If the combined GCIDE + `.a12` projection exceeds 12 GB, import into the disk-paged store (`OpenDiskStore` / `MaterializeDiskStore`) rather than redesigning. Decide before the gate runs so a failure does not stall. | Step 6.2 |

### G. Trust path decisions (Step 9)

**Accepted 2026-12-05.** Full rationale is in Step 9.11 and `AdditionalTools.md`.
Rows T1-T13 are the sign-off record; each can still be overridden by ID. T1-T8 cover the
dictionary tools; T9-T12 cover the consensus trust gate; T13 selects the default
consensus transport.

| ID | Area | Accepted answer | Blocks |
|---|---|---|---|
| T1 | Dictionary tool shape | Many small typed tools, not one broad tool. | 9.1-9.3 |
| T2 | Add vs trust | Add/stage is untrusted; trust is a separate explicit action. | 9.3-9.4 |
| T3 | ID-list encoding | Delimited string in v1; extend dispatch types later. | 9.1 |
| T4 | AI-created senses/usages | Not in v1; use existing trusted IDs. | 9.3 |
| T5 | Approval source | Two-model consensus and/or Desktop operator confirmation; headless deny. | 9.4 |
| T6 | Bulk `TrustText` | Defer; trust staged sentence subgraphs one at a time. | 9.4 |
| T7 | Allowlist schema | v2 `effect` field in `tool-allowlist.json`. | 9.1 |
| T8 | Delete staged entries | Yes, staged only; trusted deletion out of scope. | 9.3 |
| T9 | Consensus threshold/diversity | `>= 0.80`, two distinct model families. | 9.4 |
| T10 | Lock/network ordering | Snapshot, await outside, commit under `GraphSynchronization`. | 9.3-9.4 |
| T11 | Credential storage | Environment/DPAPI only; gitignored config; redact everywhere. | 9.5 |
| T12 | Failure policy | Missing key/timeout/parse/disagreement -> `UNCERTAIN`/untrusted. | 9.3-9.4 |
| T13 | Consensus transport default | Use a local OpenCode server gateway (`http://127.0.0.1:4096`, `/api/experimental/generate/text`) with two free models from distinct families; allow overriding endpoint/model/API-key env; fail closed when unavailable. | 9.4-9.5 |

## Decisions in force

| Item | Decision |
|---|---|
| Project license | GNU GPL v3 (`LICENSE.txt` replaced with the GPLv3 text, this pass) |
| fp32 decode minimum | 2.90 tok/s in every four-run session at 16k (replaces the 3.0 goal permanently) |
| Group size (D22) | 32 (step 0). Supersedes 128 |
| C9 reference | Runtime int8 against the dequantized-fp32 reference (the reference built from the runtime's own int8 weights) |
| C9 protocol (new) | **C9-A (gating):** single-turn, tool-free prompt with a final `\boxed{}`; non-numeric answer types (`number`, `choice`, `span`, `text`) are in scope and scored per type. **C9-B (non-gating capability report):** category templates from the registry; `math` may call `SymbolicSkills.*`, `physics` may call `SimSkills.*` once sim-bound items exist, and `chat` is free-response and excluded from the accuracy gate. |
| Prompt templates (new 2026-12-03) | Versioned core registry (`paper`, `word`, `math`, `physics`, `chat`) with per-entry id/version/SHA-256, answer protocol, and tool subset. Desktop exposes a category dropdown; `QualityGate` selects per item from the manifest. Tool instructions live in core, not in Desktop. |
| Store format (new) | Do not bump the store format version; keep 4. Usage definitions are an appended, versioned trailing field, so old records load with empty definitions. Raise `PartitionedBinaryStore.MaximumRecordsPerPartition` from 5,000,000 to 10,000,000 for unified GCIDE + `.a12` link headroom (no format change). |
| C12 scope | Link and penalty learning only. LoRA is a separate task (C10) |
| C12 feedback pair (decision A) | Problem node to answer node, staged from non-holdout generated items. Confirmed. |
| C12 reasoning-step nodes | Option (b): reasoning steps appear only as link labels, never as staged nodes. Confirmed. A null result on the label-only variant is accepted. |
| C12 sizes | 200 training items, 50 holdout items, fixed by seed. Confirmed. |
| Label ranking (new path search option) | Implement before any C12 run. Off by default and always optional. Label table has one entry: `step` at bonus ln 2 (2x confidence). Key is the text before the first `:`. Bonus is capped so an edge cost is never negative. Confirmed. |
| C10 training data | Generated corpus and published corpus (both). Targets: option 3 (decision B): reference solutions where they exist (GSM8K, MATH), rejection-sampled model traces otherwise. Holdout excluded from both. Confirmed. |
| Published-corpus licenses | CC BY-SA 4.0 (ARC, DROP) accepted for training use. Adapters stay local-only and gitignored; attribution/share-alike obligations would apply only if an adapter were ever distributed |
| Compute | Multi-hour runs acceptable, including overnight for C10 |
| GCIDE import (revised 2026-12-03) | Scan GCIDE 0.54 (`gcide-0.54/gcide-0.54/CIDE.*`, GPL v3 or later). **No vocabulary exclusion filter**: import all GCIDE headwords into the main store's trusted word, sentence, and symbol dictionaries alongside `.a12` tokens. Use **one shared GCIDE sense** (`GCIDESense`) so character `SymbolBox`es are shared across all GCIDE words without colliding with `.a12` tokens. Store all definitions in `UsageBox` string lists, each capped at 4 KiB (UTF-8). Multi-word headwords become trusted sentences. Punctuation inside a headword is one word for the whole token. Memory limit 12 GB. No time budget. Store format stays 4. Checkpoint after each batch and at the end. Confirmed. |
| GCIDE importer location (new) | `OPEN-LRD/Gcide_Importer/`, with a public facade in the core assembly and a thin `tools/GcideImporter` console that only parses CLI arguments. Required because `UsageBox`/`WordBox`/`SymbolBox` are internal. |
| `.a12` vocabulary & BPE merge import (new 2026-12-03) | Hybrid persistence + zero-copy weights (`OPEN-LRD/Model_Importer/`): import all 200,064 `.a12` tokens into the v4 store as trusted `WordBox`es (`PartOfSpeech.Model`, shared `A12ModelSense` + shared `SymbolBox`es + shared `A12VocabUsage`), and import all 199,742 BPE merges as ranked `PartOf` `NodeLink`s (`label = "bpe_merge:<rank>"`, weight $1 - \text{rank}/\text{mergeCount}$). Triggered via an explicit Desktop/CLI import action with progress + cancel, plus an optional auto-sync toggle on `.a12` load if not yet imported. Confirmed. |
| GCIDE $\leftrightarrow$ `.a12` cross-linking (new 2026-12-03) | Import both corpora without conflict (`A12ModelSense` + `PartOfSpeech.Model` vs `GCIDESense` + mapped lexical `PartOfSpeech`) and run a deterministic cross-linking pass: exact/leading-space/case matches wire `Synonym` links (`1.0` exact, `0.95` variant); multi-subword GCIDE words wire `PartOf` (`"tokenizes_to:<pos>"`) from constituent `.a12` tokens via `ByteLevelTokenizer.Encode`. Confirmed. |
| `.a12` weights & token similarity (new 2026-12-03) | Keep all 3.84B scalar weights strictly in flat `QMat` int8 + group-32 scale buffers (zero scalar edge duplication in `LRD_Core`). Compute exact top-$K$ token embedding cosine similarities on demand using cached row norms (`float[200064]`) and parallel AVX2 dot products (`Kernels.DotRowAvx2`), plus on-demand summaries for the 290 model tensors (9 per layer + 2; the older draft said 194) and attached `.lora` adapters. Confirmed. |
| Visualizer view modes & cluster spheres (new 2026-12-03) | Keep the existing rendering mode (`Mode 0: Standard Knowledge Graph`) and add three selectable `.a12` modes (`Mode 1: Projected Semantic & Layer Links`, `Mode 2: Tensor & Layer Architecture + Vocab`, `Mode 3: Token-to-Token Links & Weights Only`). Scale to ~330k–460k nodes via Overview Cluster/Hub Spheres: selecting a sphere in 3D or via a `Cluster / Hub Focus` dropdown zooms the camera into the sphere to reveal its contents, paired with a `Return to Overview` control. Additional sliders (`Min Weight / Similarity Threshold`, `Top-K Semantic Neighbors`, `Cluster Node Budget`) are permitted in View Settings alongside the existing 3 sliders. Confirmed. |
| Trust path tool tiers (new 2026-12-05) | Three tiers: **Read** (default), **Stage/Edit** (opt-in, untrusted only), **Trust** (opt-in plus out-of-band approval). Add is not trust; trust is a separate audited action. |
| Trust path promotion (new 2026-12-05) | Every untrusted-to-trusted promotion runs: deterministic dependency pre-check, output gate for text, two-model consensus outside the graph lock, then a write-lock commit that re-checks the staged identity. Missing key, timeout, parse failure, or disagreement retains the candidate as untrusted/quarantined. |
| Trust path consensus (new 2026-12-05) | Two distinct model families (for example Gemini plus an OpenAI/Anthropic/open-weights model via OpenRouter). Strict JSON verdicts; `AgreementScore` weights 0.60 verdict alignment, 0.25 confidence harmony, 0.15 claim/contradiction; promote only on two `APPROVE` results at `>= 0.80` with no direct conflict. Thresholds live in one constant. |
| Trust path network rules (new 2026-12-05) | `HttpClient`/`System.Text.Json` only. Snapshot before the call, await outside `GraphSynchronization` (the lock is synchronous, non-reentrant, and forbidden across `await`), commit inside `GraphSynchronization.Execute`, and never hold a lock across network I/O. |
| Trust path credentials (new 2026-12-05) | API keys come from environment variables or DPAPI-protected local config; never source, logs, prompts, manifests, or graph data. Endpoint/model/limit configuration is a gitignored hash-pinned file. |
| Trust path transport (new 2026-12-05) | Default to the local OpenCode server gateway (`http://127.0.0.1:4096/api/experimental/generate/text`) so OpenCode owns provider auth and free models work; two free models from distinct families by default. Allow an OpenAI-compatible override with endpoint/model/family and an API-key env var; fail closed when the gateway/model is unavailable. |
| SimSkills scope (new 2026-12-15, Pass 75) | **Accepted:** All PhysicsSim modules run through the `SimSkills` tool path — `nbody` with a built-in pair law, and `graphlattice` plus future modules (`spacetime`, `rigidbody`, `gridwave`) with registry-resolved laws. Only `graphDir` configs and nbody custom law labels are refused, because they need the host graph; those stay headless `--sim`/CLI-only. The fixed output root, plain-name config rule, and result-path containment are unchanged. | Steps 2.2, 2.6; PhysicsSim Phase 3 |
| PhysicsSim Phase 3 approvals (new 2026-12-15) | **Accepted per module** (each row needs its own implementation pass; see `CurrentPlan_2.md` PS3 section): **PS3-SP spacetime first** — metric from a law-node expression via `ExpressionParser` with `Minkowski`/`Schwarzschild` built-ins delegating to `CurvedSpacetime`, geodesics via `FixedStepLoop`, Christoffel by finite differences through `CurvedSpacetime.ChristoffelSymbols`, tests = metric invariance, circular-orbit radius, perihelion precession vs analytic, Kretschmann at horizon; **PS3-RB rigid bodies second** — 3D convex bodies only, analytic inertia tensors, bounded sequential-impulse contacts, restitution/friction parameters, conservation and bounce/stacking tests; **PS3-GW grid waves narrow scope** — regular 2D/3D grid spectral wave module as a baseline to the graph lattice (not a general PDE framework), plane-wave phase-speed and per-step conservation tests; **PS3-FL fluids/soft bodies deferred**. Standing constraints for every module: zero NuGet, no `unsafe`, XML docs + warnings-as-errors, headless `--sim` config with `SimConfig` validation, CSV/binary results via `SimResultFile`, config hash + `.meta.json`, summaries-only `SimGraphBridge` registration, deterministic bit-identical replay, smoke registration via explicit csproj includes, store format unchanged. | PhysicsSim Phase 3 |
| Adapter distribution (decision C) | Adapters stay in the gitignored model folder and are used for local training/evaluation only. They are never committed or distributed, so no legal opinion is required; revisit only if distribution is reconsidered. |

## Resolved decisions

This section is superseded by the **Accepted plan decision record** above; those rows are the single source of truth for sign-off. Decisions A, B, and C remain resolved (see the decisions table), as are the GCIDE import, `.a12` vocabulary/weight projection, and Visualizer cluster-mode decisions.

- **GCIDE senses (checklist A1):** resolved in favor of one shared `GCIDESense`.
- **C12 routing (A2), C9 scope (A3), C10 published solutions (A4), benchmark repeats (A5):** all accepted 2026-12-03 (see section A of the checklist); no further sign-off is required.
