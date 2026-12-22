# OPEN-LRD: Current Plan 2

This file records **future work and items still needing verification only**. Completed work - including the accepted decision checklist, the Step 9 trust path, the PhysicsSim graph-lattice testbed, HardInspector/shared formats, the sphere-first Visualizer, AdditionalTools Parts II/III, and the Pass 78 live-reasoning base plus its 2026-12-17 follow-ups - is recorded in `CurrentPlan.md`.

## Open questions and blockers (checklist)

The work below is future work or still needs verification. Check an item off only when its evidence is recorded (run output, result files, or a written decision).

### Real implementation blockers

- [ ] **C10 long runs** need the fast/reference smoke test and gradient check to pass on the same code version before the full training run (the Pass 64 fast path is 474 s per 512-token step with a 1.36 GB step delta).
- [ ] **Manual trust-path verification** needs a live OpenCode gateway, a real model, and the Windows Desktop; the Step 9 checklist below is the script.
- [ ] **Live-reasoning real-model validation** needs a real `.a12` model and a manual Windows UI pass; per-token latency, prefill responsiveness, and software-renderer frame behavior are unmeasured.
- [ ] **Step 8/M12 frame targets** need measurement on the 16-logical-processor reference machine with the real model/full store (overview frame <= 33 ms, zoom-in reveal <= 500 ms; no FPS gate).
- [ ] **Tool-use training** has no trajectory encoder, trainer format, or RC-loop evaluator yet; Phase 0 must land before the first probe or run.
- [ ] **PhysicsSim Phase 3 modules** are designed but not implemented (PS3-SP spacetime first, then PS3-RB, then PS3-GW; PS3-FL deferred), and `PS-R6` (quantum module path + two-site tensor state) is still deferred.
- [ ] **GCIDE residual** (8,058 webfont entity fallbacks) needs either source resolution and a clean re-import (with a fresh memory projection) or an explicit recorded acceptance with sampled entries.
- [ ] **Persistent weight/LoRA edits** in live reasoning have no design yet: delta format, where a delta is persisted, how it is applied on reload, and how reversibility is guaranteed.

### Open questions

- [ ] Is the C9-A `number` per-type failure (6.0 pp over the 2 pp limit, Pass 61) accepted as recorded, or should the gate be examined again?
- [ ] Should the optional C12 full main-store copy cross-check be run?
- [ ] Is the fenced-code compliance residual worth fixing, or accepted? (DPO is not triggered: no boilerplate-marker leak was observed.)
- [ ] Should the deferred HardInspector fused-streaming optimization be done, or stay deferred?
- [ ] Should the PhysicsSim wave/routing-cost laws be tuned further, or is the current plugin boundary enough? (See "Open modeling choices".)
- [ ] Should fp32 performance gates also report cold-start numbers? (Benchmark reporting decision; the current goal is met under the warm-up method.)
- [ ] Is the v3-to-v4 penalty-reset release note due now? (It is due at the first release.)
- [ ] Phase 6 answer promotion: the design is not settled - is it still out of scope?

## Current verification baseline

- Default smoke suite: **678 passed, 0 failed** (2026-12-17; includes the live-reasoning follow-ups below: sampling reconfiguration, full-vocabulary candidate search, session save/replay, and branch tree/diff).
- `--scale-gate`: **680 passed, 0 failed** (2026-12-17).
- Standalone runners: `OPEN-LRD.ModelFormats.Tests` **40 passed**, `tools/ModelInspector.Tests` **25 passed**, `tools/HardInspector.Tests` **16 passed** (2026-12-17). `RCBench`, `tools/LogitCheck`, and `tools/ModelConverter` rebuild clean.
- Desktop.Tests: **107 passed, 0 failed** via the Windows `dotnet.exe` runner (2026-12-17; adds live sampling reconfiguration, full-vocabulary search, session save/replay, and branch tree/diff tests); Desktop/Desktop.Tests build clean in Debug and Release.
- Re-measure and use the printed count. Do not hard-code an older suite count.

## Remaining work

| Area | Status | Remaining |
|---|---|---|
| Step 2 / C9-B physics category | Items built; run pending | Execute the physics category run and record it in `Benchmark.md`. |
| Step 2 / C9-A gate | Recorded (Pass 61); gate FAIL | Accepted as recorded unless reopened (see open questions). |
| Step 3 / C12 | Complete (Pass 63) | Optional full main-store copy cross-check only. |
| Step 4 / C10 | Fast training path done (Pass 64); executions pending | 500-item sampling pilot, LR sweep, 2048-token measurement, full training, and evaluation. |
| Tool-use training | Planned; not started | Phase 0 foundation through Phase 4 gated scaling (section below). |
| ImageSkills image analysis | Planned; not started | Four local read-only text-analysis tools over a contained workspace (BMP/PNG/PPM first, JPEG later), opt-in RC toggle (section below). |
| Step 6 / GCIDE residual | Import verified | Resolve or explicitly accept the 8,058 webfont entity fallbacks. |
| Step 8 / Visualizer scale | Modes done; scale work open | Attribution/similarity seed limits, broader tensor attribution, out-of-snapshot landmarks, and reference-machine frame-target measurement. |
| Live reasoning | Base and four follow-ups done | Real-model/manual validation, branch merge/undo, persistent weight/LoRA edits, export of interventions/controls/traces, and real tokenizer/template/gate combinations. |
| Step 9 / trust path | Code and automated tests done | Manual live OpenCode gateway + Windows UI run. |
| HardInspector | Complete except one deferred optimization | Fused-streaming optimization (deferred). |
| Behavior correction | Phase 1 done; DPO not triggered | Fenced-code compliance residual; conditional DPO only if the leak returns. |
| PhysicsSim Phase 3 | Designs accepted; not started | PS3-SP, PS3-RB, PS3-GW; PS3-FL deferred; PS-R6 deferred. |
| AdditionalTools | Parts II/III done | Operator policy file not needed under C8; shell execution unscheduled. |

## Step 2: C9-B physics category run (open)

C9-A and the C9-B math/word cells are recorded in `CurrentPlan.md` (Passes 61-62) and in `Benchmark.md`. The only remaining C9 run is the physics category, against the 40 sim-authored items (each carries a `{sim_config}` config run through `SimRunner` for its expected answer; the physics cell uses the `physics` template and the `SimSkills` tool path):

```bash
dotnet run --project tools/QualityGate -c Release -- <g32.a12> 20261203 --mode category --category physics
```

C9-B is non-gating: record per-category accuracy, tool-call parse rate, argument validity, tool errors, and runtime in `Benchmark.md`.

## Step 3: C12 optional cross-check

The framed 200-item L0/L1 direction run is complete and recorded in `CurrentPlan.md` (Pass 63) and in `Benchmark.md`. Only the optional full main-store copy cross-check remains: repeat the run against a materialized copy of the main store and compare exported weights, costs, and path confidences.

## Step 4: C10 long-running executions

C10 code and tooling are complete: data manifest, fp64 reference backward, gradient checks, AdamW, adapter export, trainer/checkpoints, rejection sampler, LR sweep, parallel hot loops, and adapter evaluation. Remaining executions:

1. Run `tools/TrainingSamples` on the 500-item pilot and record the acceptance rate. If acceptance is below 10%, apply and record the approved fallback.
2. Run `tools/Trainer --lr-sweep` over `{1e-4, 3e-4, 1e-3}` and choose the learning rate by validation loss.
3. Complete the real 2048 step measurement with `tools/TrainingMeasure`; record time, peak memory, and step delta in `Benchmark.md`. (The 512-token step was measured in Pass 64: 474.033 s, 1.36 GB step delta — see `Benchmark.md`.)
4. Run the full training job with the accepted settings: sequence 512, batch 1, gradient accumulation 8, AdamW wd 0.01, and the chosen learning rate. Use the Pass 64 fast training path. Record commit/file hashes, adapter hash, and per-step/per-epoch logs.
5. Run `tools/TrainingEval` for held-out loss and C9-A accuracy before/after the adapter on the 200-item holdout. If rank 16 does not improve over the base, run ranks 32 and 8 with the same data and schedule.
6. Record all results in `Benchmark.md`; adapter evaluation uses single-token forward because `Decoder.Prefill*` refuses an attached adapter.

## Tool-use training modules (planned; not started)

Goal: teach the local `.a12` model to emit valid `<tool_call>` blocks and use tool results through the real RC loop. The first pass focuses on the newest tools, **`CodingSkills` and `ScratchpadSkills`**, followed by the remaining deterministic tool families. This is an additional trajectory/SFT path alongside C10; the existing C10 `Problem`/`Solution`/`Answer` trainer behavior stays unchanged.

### Why this is a separate training track

- `tools/Trainer` currently reads single-turn `Problem`/`Solution`/`Answer` rows, applies `Problem:\n...\n\nSolution:\n...\n\nFinal answer: ...`, and masks prompt tokens. It cannot represent rendered RC prompts, tool results, summaries, or multi-turn episodes.
- `tools/TrainingSamples` generates one completion per item without executing tools, so rejection sampling cannot create tool-call traces while the base model does not call tools. A tool-aware rollout path is future work after the first adapter can produce valid calls.
- The Pass 62 C9-B category report showed that the math template enabled `SymbolicSkills.*` but the model made **0 tool calls** (0 parse failures and 0 tool errors). The model has not been trained on the protocol.
- Runtime semantics must be mirrored exactly: `RcDecoder` executes complete `<tool_call>` blocks only after a reasoning turn; results enter the summary prompt; the summary and scratchpad snapshot enter the next reasoning prompt; Desktop adds Phi chat framing (`TurnPrefix`/`TurnSuffix`) and stop tokens. Tool-use examples must use the same rendered prompts, not a generic chat transcript.
- Real-model training is slow: the Pass 64 fast path measures a 512-token step at about 474 s. Keep fixtures/results short and gate any sustained run on a real step-time probe.

### Phase 0: Shared trajectory and replay foundation

1. **Trajectory schema (JSONL).** Add a standalone `tools/ToolTraining` generator/verifier and a shared encoder source (under `tools/Shared/`) with rows keyed by episode and turn. Each row records at least: `id`, `episodeId`, `turn`, `family`, `source`, `license`, `split` (`train`/`eval`), `promptTemplateId`, `promptTemplateSha256`, `allowlistSha256`, `outputGateSha256`, `toolSubset`, `operatorInstructions`, `prompt`, `completion`, `expectedAnswer`, `answerType`, `verifier`, `requiredTools`, and any skip reason. Provenance also includes the base model SHA-256, tokenizer identity, fixture-manifest hash, and generator seed where applicable.
2. **One prompt/completion row per assistant turn.** Do not flatten a multi-turn episode into one causal chat sequence: `RcDecoder` re-prefills a freshly rendered prompt each turn. Encode each turn as masked prompt tokens plus completion targets, and link rows by `episodeId`. Reuse `TrainingModel`, `LoraParameters`, and `AdamW`; no new training math is expected unless loss weighting is added later.
3. **Exact prompt and stop handling.** Build prompts from the shared `PromptTemplates`/`RcPromptTexts` constants, the operator instruction blocks, and the same Phi TurnPrefix/TurnSuffix framing the Desktop RC path uses. Include the runtime end-of-turn/stop token behavior in the completion target where applicable; record the decision and verify it during evaluation. Re-render each row from its structured episode and reject any prompt that does not match byte-for-byte.
4. **Masking rules.** Prompts, rendered tool results, and environment text are never targets. Only assistant-emitted tool calls, summaries, and final answers are trained. Tool results must be produced by actually executing the real `ToolRunner`/skill against a fixture, never fabricated.
5. **Replay verifier.** Replays each episode's calls through the real skill/policy under an isolated fixture root, checks the final answer with the existing C9/type scorer or a family-specific verifier, and rejects rows with mismatched prompts, fabricated results, disallowed calls, or invalid fixtures. Keep all fixtures in untracked/temporary output directories.
6. **Tests.** Add smoke coverage for token/target masking (zero loss on prompt and tool-result tokens), tokenizer round-trip, skip-on-overlength without cutting `<tool_call>`/`<tool_result>` blocks, malformed-call/error rows, replay determinism and isolation, and exact prompt parity with the runtime renderer. Add any new core source files to the explicit compile lists in `OPEN-LRD.SmokeTests` and the standalone tools.

Exit: an example trajectory can be generated, replayed, verified, encoded into `tokens`/`targets`, and unit/smoke tested without loading the real model or starting a training run.

### Phase 1: First pass - CodingSkills + ScratchpadSkills

Implement the newest tools first, with short deterministic fixtures and verified outcomes:

1. **`CodingSkills` read/search tasks** in `tools/ToolTraining`: fixture repositories and questions whose answers come from `Read`, `Grep`, `Glob`, `ListDirectory`, and `FileInfo`. Include follow-up range/truncation calls and error-recovery rows for out-of-range lines, binary/invalid UTF-8 files, denied paths, oversized files, and glob limits. Verify final answers from fixture content and record the exact tool results.
2. **`CodingSkills` write tasks (approval-gated):** `Edit` and `Create` against disposable fixtures only. Cover correct `expectedSha256` unique edits, `replaceAll`, empty `newText` deletion, refusing to overwrite on `Create`, SHA mismatch, non-unique match, and approval-denied paths. Verify the resulting file hash/diff and never touch tracked repository files; use a test approval sink.
3. **`ScratchpadSkills.Stage` tasks:** multi-step problems where staging an intermediate fact is useful or required. Generate a real Stage call, render the actual next-turn `Staged answers: N` snapshot, and verify the final boxed answer. Include duplicate normalization, empty/overlong content, `\boxed{}` refusal, disabled-store, and 32-entry limit rows.
4. **Negative and robustness rows:** no-tool-needed tasks, disabled-tool refusals, unknown functions, missing/unknown arguments, malformed JSON blocks, nested/unterminated blocks, and per-turn/per-run call caps. These prevent the model from forcing tool calls or learning only happy paths.
5. **Episode assembly:** encode the actual RC turn order: reasoning turn emits a call; summary prompt receives the real `<tool_result>`; the summary flows into the next reasoning turn; scratchpad snapshots appear directly in the next reasoning turn; final answer ends in `\boxed{}`. Keep calls/results short (roughly 1-3 calls per episode) so rows fit `--max-seq`.
6. **Trainer support:** extend `tools/Trainer` with an opt-in trajectory manifest format (for example `--format tool-sft`, with the final flag/schema documented) while leaving the default C10 manifest path unchanged. It must encode masked prompt/target rows, skip overlength rows with counts, and preserve checkpoint/resume behavior.
7. **Tool-use evaluation:** add a mode (in `tools/ToolTraining` or a dedicated evaluator that references `OPEN-LRD`) that runs base and adapter through the actual `RcDecoder` + `ToolRunner` loop with fixture policy and allowlist. Report parse rate, disallowed functions, invalid arguments, tool errors, calls per run, boxed-format compliance, per-family correctness, and base-vs-adapter deltas. Do not reuse QualityGate's category loop as the evaluator because it is not the RC loop and lacks coding/scratchpad policies.
8. **Tests and probe:** scripted-model evaluation tests, fixture isolation, trainer-format smoke tests on small shapes, and a tiny rank-16 real-model probe. Measure short-sequence step time and memory before any longer run; record printed suite counts rather than hard-coded historical counts.

Exit: CodingSkills and ScratchpadSkills produce verified train/eval splits; `tools/Trainer` trains on the new rows; evaluation runs base and adapter through the real RC loop; a tiny probe shows tool-call parse/correctness learning without non-tool regression; no full-scale run yet.

### Phase 2: SymbolicSkills + SimSkills

1. **`SymbolicSkills` modules:** tasks for `Simplify`, `Expand`, `Factor`, `Substitute`, `Differentiate`, `Integrate`, `EvaluateAt`, and `PolynomialCoefficients` with exact expected answers, registered argument types, and error recovery for malformed expressions/variables. This directly addresses the C9-B math-template gap (tools advertised but unused).
2. **`SimSkills` modules:** deterministic simulation configs and physics questions using `RunSimulation` then `ReadResultSummary`, copying the exact `G6` summary value into the final answer. Use isolated temporary output roots and clean them between episodes. Include invalid/missing configs and disabled-tool rows. Keep the 40 existing sim-authored C9-B items held out and out of training.
3. Reuse the Phase 0 encoder/replay verifier, Phase 1 trainer format, and RC evaluation harness; add per-family metrics and short fixtures.

### Phase 3: Fixed-fixture KnowledgeSkills + DictionarySkills

1. Build a small deterministic fixture store (or seeded test import snapshot) so `KnowledgeSkills.SearchSentences`, `GetGroupSentences`, `SearchGraphNodes`, `GetNodeLinks`, `FindBestGraphPath`, and `DictionarySkills` read/list/`ReconstructText` answers are stable and replayable.
2. After read tasks pass, cover deterministic stage/edit tools (`StageSymbol`/`StageWord`/`StageSentence`/`StageText`, `AddSentenceToGroup`, `AddGroupToSource`, `Edit*`, `RemoveStaged`) with the real staging store/policy, verifying staged state and no trust mutation.
3. Bound result lengths and include empty/no-match and limit-refusal cases. Do not include `DictionarySkills.Trust*` tools in this track: they depend on two external model reviews/gateway behavior and are non-deterministic; they need a separate future plan.

### Phase 4: Evaluation hardening and scaling (gated)

1. Expand held-out sets per family, fixture, and seed; keep provenance hashes and no overlap with C9/C10 training or holdout items.
2. Compare base vs adapter on tool-call parse/validity/error/answer metrics and on C9 math/word regression after adapter attach/detach. Keep prompt/template/allowlist pins and deterministic seeds in the report.
3. Only after the Phase 1 tiny probe and short-sequence timing pass, choose rank/alpha/LR/epochs from a small sweep and run a larger training job. Record Release timings (warm-up discarded), memory, adapter hash, and suite results in `Benchmark.md`.
4. Hard-stop criteria: tool calls do not emerge or remain malformed; tool correctness does not beat the no-tool baseline; or non-tool C9/RC behavior regresses materially. If rank 16/32/64 is insufficient after data/steps are adequate, treat additional LoRA target modules as a separate decision.

### Risks and constraints for this track

- **Compute:** long tool instructions and multi-turn contexts multiply the already slow 474 s/512-token step. Use short fixtures, whole-row skip on overlength, small synthetic-shape smoke tests, and a step-time gate before real training.
- **Prompt drift:** runtime, generator, trainer, and evaluator must share the exact prompt/framing assembly and hash pins. A mismatch teaches the wrong context.
- **Tool-result leakage/fabrication:** mask all tool results and never synthesize them in data; treat results as untrusted text and preserve tool-call-aware boxed extraction.
- **Write safety:** coding writes run only on disposable fixtures with explicit approval-path tests; tracked files and real workspaces must never be modified.
- **Scheduling:** do not overlap tool training/evaluation runs with C10/C9 runs or store-mutating imports.

## ImageSkills: local image analysis tools (planned; not started)

Goal: give the text-only model a way to inspect local image files through the RC tool loop. The tools return stable, deterministic text analytics - not semantic descriptions - so the model can correlate recurring patterns across image sets. Everything stays local: no network call, and image bytes never enter the prompt, only the derived text.

Decisions (2026-12-18):

- "Explicit file path" means a path **inside** the operator-selected workspace root; relative or absolute forms are accepted only when they resolve inside it.
- Opt-in toggle in the existing RC path, like coding/scratchpad; no new prompt-template category.
- Four tools in v1: `ListImages`, `AnalyzeImage`, `FingerprintImage`, `CompareImages`.
- 64 MiB per-image cap.
- Formats: BMP, PNG, PPM/PGM first; JPEG deferred until the base formats are tested and proven. GIF/WebP/TIFF are out of scope for now.

### Tools

| Tool | Purpose |
|---|---|
| `ImageSkills.ListImages(directory, maxEntries)` | Enumerate supported images under a workspace directory with format, dimensions, and file size. Reads headers only, so it stays cheap over a large set. |
| `ImageSkills.AnalyzeImage(path)` | One image: format, dimensions, channels/alpha, luminance mean/std/entropy, dominant color bins, colorfulness, edge density, alpha coverage, an 8x8 spatial luminance grid, and a 64-bit perceptual hash. |
| `ImageSkills.FingerprintImage(path)` | Compact comparable fingerprint only (dHash + 32-bin luminance histogram + dominant color bins) for clustering many images without the full report. |
| `ImageSkills.CompareImages(pathA, pathB)` | Dimension match, histogram distance, mean absolute luminance difference, Hamming distance of the perceptual hashes, and a coarse similarity verdict. |

The report uses a stable `key=value` format so the model can line up results from many calls and spot recurring patterns (same grid shape, same palette, similar edge density, near-duplicate hashes).

### Safety and limits

- `ImageToolPolicy` with an operator-selected workspace root, ambient like `CodingToolPolicy`, fail-closed when absent; no write tools.
- Path resolution mirrors `CodingPathResolver`: canonical containment, reparse-point refusal, deny globs for stores/config/secrets/model files. Absolute paths are accepted only inside the root.
- Caps: 64 MiB per file, 16,384 px per side, 64M decoded pixels, a header-first decompression-bomb guard, and a bounded total read per call.
- Output is bounded to about 4,000 characters, like `CodingSkills`.

### Decoders (pure C#, zero NuGet)

- **PNG**: 8-bit non-interlaced, color types 0/2/3/4/6 via `System.IO.Compression.ZLibStream`, chunk CRC verification, palette + `tRNS`.
- **BMP**: uncompressed `BI_RGB` 24/32-bit and 8-bit palette.
- **PPM/PGM**: P6/P5 with maxval <= 255.
- Refused with a clear message: JPEG (deferred), GIF, WebP, TIFF, interlaced or 16-bit PNG, and BMP RLE.
- All decoders normalize to one internal RGBA buffer; analysis downsamples while reading so memory stays bounded.

### Wiring

- `OPEN-LRD/Skills/ImageSkills.cs` (public tools) plus internal decoders, added to `DispatchSkillTypes`.
- Allowlist rows (`effect: read`, `writesFiles: false`, call caps) and the three hash pins updated together.
- `EnableImageTools` + `ImageWorkspacePath` on `RcRunOptionsDto`, an `ImageToolInstruction` appended only when enabled, Desktop toggle + folder picker, and filtered tool loading like coding/scratchpad.
- New source files added to the explicit compile list in `OPEN-LRD.SmokeTests.csproj`.

### Tests

- Programmatically generated PNG/BMP/PPM fixtures (no binary assets committed).
- Malformed inputs: truncated files, bad CRC, invalid filter byte, palette index out of range, oversized dimensions, bomb header, unsupported formats.
- Path denial: traversal, an outside-root absolute path, a reparse point, and a missing policy.
- Determinism (identical output on repeat) and fingerprint behavior (identical images distance 0, a shifted image a small hash distance, a recolored image a large histogram distance).
- Desktop coverage for the toggle/option flow.

### Phases

1. **Phase 1:** PNG/BMP/PPM decoders, policy/path resolver, `AnalyzeImage` + `ListImages`, and smoke tests.
2. **Phase 2:** `FingerprintImage` + `CompareImages`, RC/Desktop wiring, prompt instruction, allowlist pins, and Desktop tests.
3. **Phase 3 (optional):** JPEG, GIF, 16-bit/interlaced PNG, and BMP RLE.

Verification per phase: solution build (0 warnings), smoke suite, Desktop.Tests, and the standalone runners if touched; record the printed counts rather than hard-coded historical ones.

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

## Behavior correction: remaining work

Phase 1 (Phi chat framing, explicit Chat/Code template, stop sequences, code-mode defaults) and the Pass 59 live comparison are recorded in `CurrentPlan.md`. Only the following remain:

- **Fenced-code compliance residual.** The live comparison in Pass 59 produced no boilerplate/README/CI/upload markers in any mode, but the one-clean-Python-block criterion failed in all modes. This is a separate follow-up from DPO; no design has been accepted yet.

### Phase 3 (conditional)

Only build DPO if Phase 1 still leaks the pattern:

- Preference JSONL under gitignored `Generator/out/`: 200-pair pilot, 500-pair target, 1,000 only if needed; 50-100 prompts, 3-10 variants, 10% held out, 10-20% general/chat mix; mask prompt tokens; record SHA-256/source/license.
- Add `DpoMath` and `TrainingModel.SequenceLogProbability` plus `BackwardWithTokenWeights`; reference log-probs come from the frozen base.
- Extend `tools/Trainer` with `--objective sft|dpo`, `--preferences`, and `--beta 0.1`; include objective/beta in the checkpoint config hash.
- Pilot settings: rank 16, alpha 16, beta 0.1, LR 5e-7/1e-6/5e-6, 1 epoch, max-seq 512, accumulation 8, 200 pairs.
- Compare base, base + Phase 1 controls, and base + DPO adapter on unwanted-marker rate, single-code-block compliance, Python validity, calculator tests, response length, and C9 math/RC regression. Target unwanted-marker rate below about 5% with no math/RC regression and clean adapter detach.

Tests: Phi framing, code template, stop sequences, DPO finite-difference/gradient checks, preference loader/prompt masks, checkpoint objective binding, one synthetic DPO step, and Desktop coverage. Verification uses the current smoke suite and Windows Desktop tests; record new counts rather than the historical 510/512 in the source plan.

## PhysicsSim graph-lattice: open modeling choices

The completed testbed record is in `CurrentPlan.md` (Consolidated completed record).

- The exact wave update equations and routing-cost constitutive laws are experimental variables; the plugin boundary exists for iterative tuning. The signed-sum bound is the working saturation contract; if per-component bounds or a different conserved quantity are later desired, add them as explicit options and tests rather than changing the default silently.
- Importing real OPEN-LRD graph slices is done (Pass 71), but whether further real-graph topologies are worth running is still open.
- Edge rewiring now exists (Pass 74, with correlation and pruning); whether the default stays disabled for experiments is still open.
- Visualization embedding and viewport rendering are projections only; solver tests and conservation guarantees must never depend on a particular 3D layout or viewer cadence.
- **PS-R6 (deferred):** `QuantumLatticeSystem` is not wired into config/headless and has no multi-particle state. Planned if quantum experiments are wanted: a quantum module path plus a two-site tensor state for entanglement experiments. Evidence is in the review table in `CurrentPlan.md`.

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

## Live reasoning visualizer: remaining follow-ups

The Pass 78 base and the 2026-12-17 follow-ups (sampling reconfiguration, full-vocabulary search, session save/replay, branch tree/diff) are recorded in `CurrentPlan.md`.

1. **Real-model and full-store validation.** No automated test runs live stepping against a real `.a12` model (Desktop live sessions use mocks; engine tests use small synthetic models), and no manual Windows UI pass has exercised Mode 4 with the real model or a loaded large `.Storage` store. Measure per-token latency, prefill responsiveness, and software-renderer UI frame behavior, especially with long prompts and contexts.
2. **Manual UI acceptance at real model dimensions.** Exercise the layer selector, head-gate list (Phi-4-mini has 32 layers × 24 query heads), residual-token controls, attention capture, and trace rows on real dimensions; long-context attention-capture cost is diagnostic and only one layer is captured per step, but offline timing is unmeasured.
3. **Session persistence and replay (partly done 2026-12-17).** The active session now exports to JSON (prompt, options, seed, model shape, branch tree with committed token ids) through `ExportLiveReasoningSessionAsync`, and the Visualizer saves it via a file dialog and loads it back for read-only replay (branch list, per-branch text, tree indentation, diff). Still open: exporting staged interventions, token controls, and per-step traces, and a deterministic replay artifact that re-executes generation against a model.
4. **Branch tooling beyond current limits (partly done 2026-12-17).** The branch list now indents forks by depth and can diff the selected branch against the active one (shared token prefix, per-branch unique token counts, shared text prefix). Fork/activate/discard and preview/adopt/discard remain, with inactive branch lanes capped at 8 rendered lanes (default session branch limit 16). Still open: branch merge views, a full branch-tree navigator, undo/backtrack beyond copy-and-switch preview, and configurable lane/branch budgets.
5. **Persistent weight/LoRA edits.** Implemented controls are step-scoped: per-token logit bias/suppression, attention/MLP layer scales, per-query-head gates, and residual steering vectors applied to one forward pass (or persistent until cleared for interventions/token controls). Permanent int8 `QMat`/embedding edits, saved LoRA adapters, or cross-layer weight-path editing remain future work.
6. **Real tokenizer/template/gate combinations.** OutputGate, stop-token/stop-sequence, repetition, and context-full behavior are covered at engine level with small models and via service wiring; real tokenizer/template combinations and OutputGate interactions in manual UI runs remain to be exercised.

## Remaining order of work

1. C10 sampling pilot, LR sweep, 2048-token measurement, full training, and evaluation.
2. Step 8 full-scale Visualizer work (including live-reasoning real-model/manual validation and the follow-ups above).
3. Step 6 residual entity cleanup.
4. Step 9 manual live trust-path run when the gateway and Windows UI are available.
5. Optional code-format follow-up for fenced Python blocks; the live comparison is complete and DPO is not triggered.
6. PhysicsSim Phase 3 modules in accepted order: **PS3-SP spacetime → PS3-RB rigid bodies → PS3-GW grid waves**; PS3-FL fluids deferred (designs accepted in Pass 75, above).
7. Tool-use training modules (phased section above): Phase 0 shared trajectory/replay foundation; Phase 1 first pass for CodingSkills + ScratchpadSkills; Phase 2 SymbolicSkills + SimSkills; Phase 3 fixed-fixture KnowledgeSkills + DictionarySkills; Phase 4 gated evaluation/scaling. Trust tools are excluded.
8. ImageSkills local image analysis (section above): decoders + path policy + `AnalyzeImage`/`ListImages`, then fingerprints/compare and RC/Desktop wiring.

C9/C10 runs should not overlap with each other or with a store-mutating import. Step 9 must not make remote calls during a C9/RC benchmark. Tool-training runs follow the same non-overlap rule.

## Deferred / not scheduled

- **Benchmark reporting decision.** Decide whether fp32 performance gates should also report cold-start numbers; the current goal is met under the warm-up method.
- **Release note for the v3 to v4 penalty reset.** Due at the first release.
- **Phase 6 answer promotion.** Design is not settled; out of scope.
- **C9-B physics.** Sim-authored items built (40 held-out items, 7 question kinds, expected values computed by running each config; `Generator sim`, tracked under `tools/QualityGate/`). Remaining: execute the `--mode category --category physics` run and record it in `Benchmark.md`.
- **Optional inference performance work.** Paged attention tuning, `BatchDecoder` disk tier, disk compression, and fp16 KV remain accepted but unnecessary for the current gates.
- **Coding-tool policy file and shell execution.** The hash-pinned operator policy file is not needed under C8, and shell/command execution needs its own design and approval model.

## Remaining milestones

| # | Milestone | Done when |
|---|---|---|
| M3b | C9-B category report recorded | Complete in Pass 62: math/word results are in `Benchmark.md`; physics items built (40 sim-authored, smoke-verified), physics category run pending |
| M6 | First training run and evaluation | Sampling pilot, sweep, full run, adapter hash, and held-out/C9-A evaluation are recorded |
| Tool SFT | Tool-use training modules | Phase 0 trajectory encoder/replay verifier; Phase 1 CodingSkills + ScratchpadSkills first pass; Phase 2 SymbolicSkills + SimSkills; Phase 3 fixed-fixture KnowledgeSkills + DictionarySkills; Phase 4 gated evaluation/scaling complete and recorded; Trust tools excluded |
| M12 follow-up | Visualizer full-scale acceptance | Full-store/real-model performance and the listed attribution/similarity/landmark limits are measured |
| M13 follow-up | Manual trust-path verification | The live OpenCode/Windows UI checklist above is completed and recorded |
| BC Phase 3 (conditional) | DPO behavior correction | Not triggered: the live comparison showed no remaining boilerplate marker leak |
| PS3 | PhysicsSim Phase 3 modules | Designs accepted in Pass 75 (spacetime first, rigid bodies second, narrow grid-wave, fluids deferred; SimSkills opened to all modules); implementation not started — next PhysicsSim work |

## Risks affecting the remaining work

- **C9 statistical power.** The 200-item set gives roughly a ±6 to ±7 point Wilson half-width; the 2-point gate is descriptive, so rely on McNemar for significance. C9-B cells are thin and remain non-gating.
- **Physics template vs available data.** Do not claim a physics capability until sim-authored items with `{sim_config}` and expected values exist.
- **C12 topology.** The direct problem-to-answer pair gives one path per session, so path-change counts stay zero; report the direction of edge weight and path confidence instead.
- **C10 time and memory.** The Pass 64 fast path brings a 512-token training step to 474 s (1.36 GB step delta) versus the earlier multi-hour reference estimate. Sampling and evaluation remain long; keep the int8 base and do not start the full run unless the fast/reference smoke test and gradient check pass on the same code version.
- **Tool-training trajectory fidelity and cost.** Follow the real multi-turn RC prompt/tool-result loop turn by turn, mask tool results, and never fabricate outputs; short fixtures and a step-time probe must pass before any sustained tool-training run. Write tools use disposable fixtures only, and Trust tools stay out of scope.
- **Visualizer scale.** Keep `ClusterNodeBudget` bounded, reuse persisted partitions, and measure on the reference machine; do not add an FPS gate.
- **Trust-path privacy and credentials.** Model IDs and verdicts may be audited; prompts may leave the machine. Keys and authorization headers must never appear in prompts, logs, audit records, manifests, graph data, or tool results.
- **HardInspector memory and time.** Deep scans stream and sample; enforce `--max-tensor-bytes`, cancellation, and file-derived allocation caps. Record warm-up-discarded Release timings.
- **Behavior-correction regression.** Phase 1 must leave math/RC output unchanged. DPO data must include a general/chat mix and held-out preference validation to avoid degrading normal behavior.
- **Coding-tool path and secret exposure.** Enforce the relative-only resolver, canonical containment, reparse-point refusal, deny globs, and bounded results; never let the model choose or widen the root.
- **Scratchpad leakage and boxed confusion.** Keep the store memory-only and per run, keep `{existing_summary}` pure, refuse `\boxed` staged content, and ignore tool-call text during boxed detection.
- **Truthful completion records.** Record a run as done only after the command output and result files exist; use `PILOT` when a full item set was not run.
