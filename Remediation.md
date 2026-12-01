# Remediation Plan

Audit of `CurrentPlan.md` (excluding C9, C10, C12) against the current tree on branch `Restructuring`.
The initial audit was static; implementation and test results are tracked below.

## Implementation progress

- **Phase 0 — complete:** baseline default suite `412 passed, 0 failed`; scale gate `414 passed, 0 failed`. Logs: `/tmp/opencode/phase0-default.log`, `/tmp/opencode/phase0-scale.log`.
- **Phase 1 — complete:** R-1 prompt rendering and placeholder contract implemented; default suite `415 passed, 0 failed`.
- **Phase 2 — complete:** R-2/R-3/R-4/R-11/R-13 implemented with registered tests; default suite `425 passed, 0 failed`.
- **Phase 3 — complete:** R-5 through R-10 implemented with registered tests; default suite `432 passed, 0 failed`.
- **Phase 4 code — complete:** R-12/R-14/R-15 implemented; default suite `434 passed, 0 failed` (`/tmp/opencode/phase4-code.log`).
- **C4 tokenizer follow-up — complete:** local BF16 GGUF token/merge arrays and special IDs match both `g32.a12` and `g128.a12`; source SHA-256 verified. Added 107 offline golden vectors generated with Hugging Face `tokenizers` 0.21.1.
- **Audit follow-up — complete:** R-12 tests rollback after a simulated second-direction removal failure; R-13 tests copy-on-write after `AppendShared`, donor preservation, and balanced pool release.
- **Documentation reconciliation — complete:** `CurrentPlan.md` reconciles baseline/current counts, C4 status, stale paths, cutoff coverage, `StageRcAnswer`, and prompt rendering. Future quantization/evaluation/training/growth/attribution work remains in `CurrentPlan_2.md`.
- **Final verification — complete:** default suite `436 passed, 0 failed` (`/tmp/opencode/final-default-realmodelfix.log`); `--scale-gate` `438 passed, 0 failed` (`/tmp/opencode/final-scale-realmodelfix.log`); `git diff --check` clean.
- **Builds:** solution build and `tools/TokenizerConformance/TokenizerConformance.csproj` both succeeded with 0 warnings and 0 errors.
- **Headless CLI:** `dotnet.exe run --project OPEN-LRD.csproj -- --sim <config>` succeeded with the Windows .NET runtime and wrote the expected 3-row result file.
- **Real-model opt-in:** the initial full-suite attempt was stopped during CPU-bound execution after about 61 minutes. A focused full-budget rerun passed both real-model tests in about 28 minutes (`/tmp/opencode/real-model-full.log`); the combined full suite then passed `438 passed, 0 failed` (`/tmp/opencode/real-model-combined-full.log`). The RC run produced 3 turns (reasoning, summary, reasoning) and answer `391`.
- **Working state:** branch `Restructuring`, ahead by 4 commits. Pre-existing `LICENSE.txt` changes and `CurrentPlan_2.md` are preserved.

## Scope and method

- Target: `CurrentPlan.md` items other than C9, C10, C12.
- Out of scope: `CurrentPlan_2.md` (D22 group-32, C9, C12, C10, licensing).
- Each item lists: severity, location, defect, fix, tests to add, acceptance.
- Fix order is dependency- and risk-ordered. Critical correctness first, then robustness, then docs.

## Severity legend

- **Critical**: produces wrong results, crashes, corrupts data, or violates a stated invariant on supported inputs.
- **High**: wrong on plausible inputs or leaks/DoS reachable from public APIs.
- **Medium**: edge cases, silent acceptance of invalid data, or design deviation.
- **Low**: documentation drift, wording, or cosmetic gaps.

---

## Phase 0: Guardrails

Before changing behavior, establish a baseline so fixes can be proven.

1. Build and run the smoke suite as-is and record the result:
   `dotnet run --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj`
2. Record the scale-gate run separately:
   `dotnet run --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj -- --scale-gate`
3. Record real-model run if a model file is available (`REAL_MODEL=1`), noting it is opt-in.
4. Capture the actual test count and reconcile the conflicting numbers later (see Phase 4).
5. Do not touch `CurrentPlan_2.md` or `LICENSE.txt` as part of this work.

Acceptance: baseline test output saved; every later fix is validated against the same command.

---

## Phase 1: Stream 1 inference (Critical)

### R-1: Render RC prompts before encoding

- **Severity**: Critical
- **Location**: `OPEN-LRD/Reasoning/RcDecoder.cs:176`, `OPEN-LRD/Reasoning/RcDecoder.cs:186`, `OPEN-LRD/Reasoning/RcDecoder.cs:259`
- **Problem**: `Run` builds the reasoning and summary contexts with `Join(prompts.ReasoningPrompt, problem, summary)` and `Join(prompts.SummaryPrompt, problem, Join(reasoning.Text, toolResults), summary)`. It never calls `PromptTemplate.Render`. The prompt constants in `RcPromptTexts` still contain `{problem}`, `{curr_summary}`, `{existing_summary}`, `{reasoning}`, and `\boxed{{}}`. The model therefore receives literal placeholders, with the problem and summary appended at the end instead of at their labeled positions, and the boxed-answer instruction is malformed. `PromptTemplate.Render` is currently only exercised by `InferenceShapeTests.cs:80-96`. The comment at `RcDecoder.cs:11-14` is stale.
- **Fix**:
  - Reasoning context:
    `PromptTemplate.Render(prompts.ReasoningPrompt, new Dictionary<string,string> { ["problem"] = problem, ["curr_summary"] = summary })`.
  - Summary context:
    `PromptTemplate.Render(prompts.SummaryPrompt, new Dictionary<string,string> { ["problem"] = problem, ["existing_summary"] = summary, ["reasoning"] = Join(reasoning.Text, toolResults) })`.
  - Keep `Join` only for concatenating reasoning text and tool results (empty parts filtered).
  - Update the `RcDecoder.cs:11-14` comment to state that prompts are rendered through `PromptTemplate`.
  - Verify `RcPrompts.Paper` values still match `RcPromptTexts` (they do at `RcDecoder.cs:29-30`); custom `RcPrompts` must follow the same placeholder contract.
- **Tests to add** (in `InferenceShapeTests` or a new RC test):
  - `RcPrompts.Paper` placeholders equal `{problem,curr_summary}` for reasoning and `{problem,existing_summary,reasoning}` for summary.
  - A fake `ILocalModel`/tokenizer captures the encoded prompt; assert no `{problem}`, `{curr_summary}`, `{existing_summary}`, `{reasoning}` remain.
  - Assert the problem text appears after `### PROBLEM` and the summary after `### SUMMARY OF PREVIOUS ATTEMPT`.
  - Assert `\boxed{}` is present as a literal single-brace instruction.
  - Assert a turn-2 reasoning context contains the previous summary.
- **Acceptance**: Captured prompts contain no unresolved placeholders; `RealModelTests` turn-count test still passes; a seeded fake-model test is deterministic.

### R-2: Honor partial RoPE in BatchDecoder

- **Severity**: Critical
- **Location**: `OPEN-LRD/Reasoning/Inference/BatchDecoder.cs:150-164`; reference `OPEN-LRD/Reasoning/Inference/Decoder.cs:691-707`
- **Problem**: `BatchDecoder.Rope` uses `int half = cfg.HeadDim / 2` and indexes `cos/sin` as `pos * half + i`. For models with `EffectiveRotaryDims < HeadDim` (e.g. Phi-4-mini: `RotaryDims=96`, `HeadDim=128`), this rotates 64 pairs instead of 48, rotates the pass-through dimensions, and uses the wrong table stride. The table is sized `MaxSeq * (EffectiveRotaryDims/2)`, so `pos >= 12288` reads out of bounds. `Decoder.Rope` is correct. This contradicts the batch-equals-single claim at `BatchDecoder.cs:10`.
- **Fix**:
  - Mirror `Decoder.Rope` exactly: `int rot = cfg.EffectiveRotaryDims; int half = rot / 2;`
  - Loop `i < half`, pair `(off + i, off + i + half)`, index `pos * half + i`.
  - Leave dimensions `[rot, HeadDim)` untouched.
- **Tests to add**:
  - Batch vs single equivalence on a partial-RoPE config (`RotaryDims < HeadDim`), comparing logits within tolerance.
  - Decode at a position beyond `MaxSeq` derived from `HeadDim/2` but within the `EffectiveRotaryDims/2` table bound; assert no exception and equality with single decode.
  - Explicit unit test that a vector's dims `[rot, HeadDim)` are unchanged after `Rope`.
- **Acceptance**: Batch and single decode match for full and partial RoPE; no out-of-bounds access for valid positions.

### R-3: Null-check every batch sequence before dereference

- **Severity**: Critical
- **Location**: `OPEN-LRD/Reasoning/Inference/BatchDecoder.cs:37` (dereference), `:42` (null check)
- **Problem**: `Decode` reads `sequences[0].Pool` before validating elements. A null first element throws `NullReferenceException` instead of the intended `ArgumentException`. The existing test at `:912-923` does not place a null first.
- **Fix**: Validate the whole `sequences` array (null array, empty, any null element, inconsistent pool) before any element access. Use a single validation pass, then proceed.
- **Tests to add**: null array, empty array, null first element, null later element, mixed pool references; each expects `ArgumentException` (or the documented type), never `NullReferenceException`.
- **Acceptance**: All invalid inputs throw the documented exception type.

### R-4: Validate before allocating in PagedPrefixIndex.TryGet

- **Severity**: High
- **Location**: `OPEN-LRD/Reasoning/Inference/KvPaging.cs:417-425`; throw site `:186-190`; constructor checks `:373-381`
- **Problem**: `TryGet` allocates a pool block and then calls `RestoreBlock` before checking `tokens.Length == Pool.BlockSize`. `RestoreBlock` throws on the mismatch, leaking the allocated block. The constructor only checks shape, mode, and block size, so a malformed entry can reach this path through the public `PrefixCache` spill.
- **Fix**:
  - Validate `tokens.Length == Pool.BlockSize` (and any other shape preconditions) before allocation.
  - If an allocation is unavoidable before a later check, wrap in try/catch and restore/free on failure.
  - Keep the `RestoreBlock` validation as defense in depth.
- **Tests to add**:
  - Malformed entry with wrong token length: assert throws and pool free-block count is unchanged.
  - Repeated malformed lookups do not exhaust the pool.
- **Acceptance**: No pool-block count change on any failing `TryGet`.

---

## Phase 2: PhysicsSim (Critical / High)

### R-5: Prevent result-file deletion when output and graph directories overlap

- **Severity**: Critical
- **Location**: `OPEN-LRD/PhysicsSim/Bridge/SimGraphBridge.cs:106-108`; `OPEN-LRD/PhysicsSim/Headless/SimRunner.cs` (result write); `OPEN-LRD/Persistence/PartitionedBinaryStore.cs:115-121`
- **Problem**: `RunWithGraph` writes the run result into the output directory, then saves the graph. `PartitionedBinaryStore.Create` moves the existing graph directory to a backup and deletes it. If `outputDir == graphDir` or `outputDir` is nested under `graphDir`, the freshly written result file (and the `file|` run label target) is deleted. There is no disjointness validation in `SimConfig`.
- **Fix** (choose one, prefer both):
  - Validate at config load that `outputDir` and `graphDir`, resolved under the same output root, are neither equal nor nested in either direction; throw `SimConfigException`.
  - Save the graph before writing the result, or write the result after the graph save, so the result is never inside the replaced directory.
- **Tests to add**:
  - `outputDir == graphDir` is rejected (or the result survives and the `file|` label path exists).
  - `outputDir` nested under `graphDir` and vice versa are rejected.
  - Disjoint directories still work and the `file|` label points to an existing file.
- **Acceptance**: After a graph-backed run, the result file exists and every `file|` label resolves to an existing path for all accepted configs.

### R-6: Detect CG non-convergence on non-finite values

- **Severity**: High
- **Location**: `OPEN-LRD/PhysicsSim/Numerics/Solvers.cs:39-52`
- **Problem**: On overflow, `Dot(b,b)` becomes `Infinity`, so `bNorm`, the target, and the residual become `Infinity`; `Infinity <= Infinity` is true, and the solver reports `Converged = true` with `x = 0`.
- **Fix**:
  - Reject non-finite `bNorm`, `target`, residual, or `alpha/beta` as non-convergence (or throw).
  - Check finiteness of the initial right-hand side and iterate; break with `Converged = false` on `NaN`/`Infinity`.
- **Tests to add**: an overflow-scale system returns `Converged = false` (or throws); a `NaN` RHS does not report convergence; normal systems unchanged.
- **Acceptance**: `Converged` is true only for finite residual at or below tolerance.

### R-7: Reject non-finite custom-law consistency results

- **Severity**: High
- **Location**: `OPEN-LRD/PhysicsSim/Laws/PairLaw.cs:49-54`, `:76-82`
- **Problem**: `RelativeMismatch` can return `NaN`; `Math.Max(worst, NaN)` stays `NaN`; `NaN > tolerance` is false, so `Verify` returns `NaN` without throwing. Invalid laws are accepted.
- **Fix**: Treat any non-finite mismatch as failure. In `Verify`, if `worst` is not finite, throw (or return a failure that callers cannot ignore). Guard the force/potential evaluation outputs before comparison.
- **Tests to add**: a law producing `NaN`/`Infinity` at the sampled points fails verification; a valid law still passes.
- **Acceptance**: Non-finite laws are rejected deterministically.

### R-8: Sample expression laws at multiple points

- **Severity**: Medium
- **Location**: `OPEN-LRD/PhysicsSim/Laws/ExpressionPairLaw.cs:49-59`, `:81-87`; `OPEN-LRD/PhysicsSim/Modules/NBody.cs:268-295`
- **Problem**: Consistency is checked only at `r = m1 = m2 = 1`. Laws such as `1/(r-2)` pass at that point but divide by zero at runtime. `NBody` has no runtime finite guard.
- **Fix**:
  - Evaluate consistency at several `r` values (including near/below softening, small and large `r`) and multiple mass pairs.
  - Add a runtime finite check on computed force/potential; on non-finite, throw a typed simulation exception rather than propagating `NaN`.
- **Tests to add**: `1/(r-2)` fails verification or runtime with a typed exception; a valid inverse-square law passes across sampled points; a run never emits non-finite diagnostics silently.
- **Acceptance**: Singular laws are rejected before or during the run with a clear error.

### R-9: Define graph-law precedence so built-ins cannot silently shadow

- **Severity**: Medium
- **Location**: `OPEN-LRD/PhysicsSim` law resolution (`ResolveLaw` and callers), `SimGraphBridge.FindLawText`
- **Problem**: `ResolveLaw` returns built-in gravity/Coulomb before consulting `lawLookup`, so a graph law named "Newtonian gravity" or "Coulomb" is ignored without warning.
- **Fix**: Either reject graph law names that collide with built-ins at registration, or give graph laws explicit precedence and document it. Prefer rejection to avoid ambiguity.
- **Tests to add**: registering a built-in name throws or is resolved per the documented rule; a non-colliding custom name resolves.
- **Acceptance**: No silent shadowing; behavior matches documentation.

### R-10: Pass law lookup through SimSkills

- **Severity**: Medium
- **Location**: `OPEN-LRD/Skills/SimSkills.cs` (`RunSimulation` call site)
- **Problem**: `SimSkills.RunSimulation` calls `SimRunner.Run(configPath, root)` without `lawLookup`, so custom graph laws cannot resolve via the skill path, while the graph bridge path can.
- **Fix**: Wire the same `lawLookup` used by the bridge/skill layer, or document that skills support only built-in laws and reject custom labels with a clear error.
- **Tests to add**: a custom graph law runs through the skill path (or is rejected with the documented error).
- **Acceptance**: Skill and CLI behavior for custom laws are consistent.

---

## Phase 3: Robustness and design gaps

### R-11: Bound WeightFile shape before planning

- **Severity**: High
- **Location**: `OPEN-LRD/Reasoning/Inference/WeightFile.cs:238-247` (`cfg.Validate`), `:250` (`RopeSpec`), `:267` (`PlanTensors`)
- **Problem**: `PlanTensors(cfg)` runs before the tensor-count check, and `ModelConfig.Validate` does not cap `Layers`. A crafted header can exhaust memory. Also `new RopeSpec(...)` can throw `ArgumentOutOfRangeException` rather than the documented `InvalidDataException`.
- **Fix**:
  - Add upper bounds for `Layers` (and other dimensions) in `ModelConfig.Validate`, consistent with the model's supported range.
  - Validate the tensor-table count before building the full plan where possible, or compute the expected count arithmetically first.
  - Wrap `RopeSpec` construction exceptions into `InvalidDataException`.
- **Tests to add**: absurd `Layers`/dimensions fail fast with `InvalidDataException`; malformed RoPE spec throws `InvalidDataException`; a valid real weight file still loads.
- **Acceptance**: No untrusted header can trigger unbounded allocation; all read failures use `InvalidDataException`.

### R-12: Clean link cost/logit state on rollback

- **Severity**: Low
- **Location**: `OPEN-LRD/LRD_Core.cs:6738` (failure path); main cleanup at `:5496-5501`
- **Problem**: `RemoveTrustedLinkInternal` failure path does not clean `LinkCosts`/`LinkLogits`, unlike the main `RemoveTrustedLink`.
- **Fix**: Route both paths through the same cleanup helper so rollback removes cost and logit entries.
- **Tests to add**: force a failure after partial removal; assert no stale cost/logit entries remain.
- **Acceptance**: Rollback leaves link-related maps consistent.

### R-13: Re-verify PagedKvSequence.AppendShared

- **Severity**: Medium (unverified)
- **Location**: `OPEN-LRD/Reasoning/Inference/KvPaging.cs` (`PagedKvSequence.AppendShared`)
- **Problem**: Earlier analysis flagged this but the finding was truncated; confirm whether shared append correctly handles block boundaries, reference counts, and pool ownership.
- **Fix**: After verification, either add the missing invariant checks or fix ownership/refcount handling.
- **Tests to add**: append across block boundaries; shared blocks are not double-freed; pool counts remain balanced after dispose.
- **Acceptance**: Pool block accounting is balanced; no use-after-free.

### R-14: Complete outcome-feedback result fields

- **Severity**: Low
- **Location**: `LinkFeedbackResult` and `ApplyOutcomeFeedback` (`LRD_Core.cs`), design B6.5
- **Problem**: The result exposes `Applied`, `Search`, `Confidence`, `Loss` but not "predicted loss after" and "new weights" described by the design.
- **Fix**: Add the missing fields and populate them, or update the design/docs if intentionally dropped.
- **Tests to add**: feedback result contains post-update predicted loss and weights matching the updated state.
- **Acceptance**: Result matches the documented contract.

### R-15: Decide on learning-rate zero

- **Severity**: Low
- **Location**: learning-rate validation
- **Problem**: `learningRate == 0` is accepted (documented gap 3), which deviates from B6.1 requiring a positive rate.
- **Fix**: Reject zero (preferred) or explicitly document it as a no-op mode and keep the documented gap.
- **Tests to add**: zero is rejected (or no-op is asserted and documented).
- **Acceptance**: Behavior and documentation agree.

---

## Phase 4: Documentation reconciliation

Update `CurrentPlan.md` (not `CurrentPlan_2.md`):

- [Done] Reconcile stale test-count references against the Phase 0 baseline and current suite.
- [Done] Resolve C4 status as `[Done]` using the local GGUF/A1.2 tokenizer parity check and checked-in external golden vectors.
- [Done] Replace the stale RCBench path with `RCBench/Attention.cs.old` and describe the active `Program.cs` benchmark driver.
- [Done] Correct the PhysicsSim cutoff-energy claim; `PhysicsSimTests.cs` measures and bounds cutoff drift.
- [Done] Correct `StageRcAnswer` wording: it uses `ConversationCodec.StageText` (which calls `SetUntrusted*`).
- [Done] Record the R-1 `RcDecoder.cs` prompt-rendering comment and implementation update.
- [Done] Keep future quantization, evaluation, training, growth, and attribution planning in `CurrentPlan_2.md` only.

Acceptance: `CurrentPlan.md` has no self-contradictory status or counts and no stale file paths.

---

## New and changed tests (summary)

Stream 1 inference:

- `PromptRenderingTests`: placeholder sets, no unresolved placeholders, positional placement, literal `\boxed{}`, summary carry-over.
- `BatchRopeTests`: partial vs full RoPE batch/single equivalence, pass-through dims unchanged, high-position bound.
- `BatchSequenceValidationTests`: null array, empty, null first/later, mixed pools.
- `PrefixCacheLeakTests`: malformed token length leaves pool counts unchanged.
- `WeightFileTests`: local production vocabulary matches 107 external golden token-ID vectors.

PhysicsSim:

- `PhysicsSimHeadlessTests`: overlap rejection, graph-file survival, singular-law sampling, and built-in name collisions.
- `PhysicsSimTests`: non-finite CG/law results and runtime simulation guard.
- `SkillsIntegrationTests`: custom graph law via the SimSkills path.

Robustness:

- `WeightFileBoundsTests`: absurd shape fails fast; RoPE spec wrapped as `InvalidDataException`.
- `CoreNodeGraphTests`: partial removal rollback preserves learning state; completed removal clears it; feedback results report post-update loss and weights; positive-rate validation.
- `PagedKvSequenceTests`: shared append, copy-on-write, and pool ownership accounting.

---

## Verification commands

- Full smoke suite:
  `dotnet run --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj`
- Scale gate:
  `dotnet run --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj -- --scale-gate`
- Real model (opt-in, if available):
  `REAL_MODEL=1 dotnet run --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj`
- Focused full-budget real-model test:
  `REAL_MODEL=1 REAL_MODEL_RC_FULL=1 REAL_MODEL_A12=<model.a12> dotnet run --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj -- --real-model-only`
- Build check for the main project:
  `dotnet build OPEN-LRD/OPEN-LRD.csproj`
- PhysicsSim headless smoke:
  `dotnet run --project OPEN-LRD/OPEN-LRD.csproj -- --sim <run.json>` (disjoint `outputDir`/`graphDir`)

Acceptance: default suite, scale gate, both builds, headless CLI smoke, and full-budget real-model RC tests passed; all new tests are registered in `OPEN-LRD.SmokeTests/Program.cs`.

---

## Suggested execution order and risk

1. R-1, R-2, R-3 (Stream 1 correctness; highest user-visible impact).
2. R-4, R-5 (leak and data loss).
3. R-6, R-7, R-8 (numerics correctness).
4. R-11, R-9, R-10, R-13 (robustness and consistency).
5. R-12, R-14, R-15 (low-risk cleanup and contract).
6. Phase 4 docs.

Each item is independently testable. Land in small commits with its tests, run the full suite after each group, and only then update `CurrentPlan.md` statuses.
