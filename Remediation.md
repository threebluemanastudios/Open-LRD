# Remediation Plan

Audit of `CurrentPlan.md` (excluding CurrentPlan.md items C9, C10, C12) against the current tree on branch `Restructuring`, plus audit findings AC2, AC3, and AH11 promoted into the executed scope as R-16, R-17, and R-18 (Phase 5). Audit findings use AC/AH prefixes so they never collide with CurrentPlan.md item IDs (e.g. the tokenizer item C4).
The initial audit was static; implementation and test results are tracked below.

## Implementation progress

- **Phase 5 (R-16/R-17/R-18) — complete:** all three items implemented and registered as tests; default suite `519 passed, 0 failed`; scale gate `521 passed, 0 failed` (`%TEMP%\opencode\phase5-scale.log`). Main, Desktop, and smoke projects build with 0 warnings and 0 errors.
  - R-16: `PartitionedBinaryStore.Create` takes a `replaceExisting` flag; `StreamTrustedDictionariesToDisk(..., replaceExisting: false)` is the export path and rejects a non-empty target with `CheckpointExportException`; the Desktop export calls the safe path and prompts first.
  - R-17: `SimGraphBridge.RunWithGraph` uses a private `LRD_Core.CreateIsolated()` instance and never resets the singleton; `SimSkills.RunSimulation` rejects `graphDir` configs with `SimConfigException`.
  - R-18: scalar expression calls are filtered by an explicit type/method allowlist; loop-driving integer arguments are capped at 100,000 and over-cap calls throw `ExpressionCallLimitException`.
- **Phase 4 — complete:** `CurrentPlan.md` reconciliation is done: current counts recorded as Pass 50 (`519`/`521`), item C4 is `[Done]` with the 107 golden vectors, RCBench points at `RCBench/Attention.cs.old`, the cutoff-energy and `StageRcAnswer` wording are corrected, and forward planning stays in `CurrentPlan_2.md`.
- **R-1–R-15 — verified implemented:** the code and registered tests for every item exist in the tree (R-7/8 finite-law sampling and NBody guard, R-10 built-in-only skill laws, R-11 `ModelConfig` bounds and `RopeSpec` wrapping, R-12 rollback cleanup, R-13 `AppendShared` accounting, R-14 feedback fields, R-15 positive-rate validation).
- **Executed scope complete:** every R-item in this plan is implemented; the remaining findings are explicitly Track B backlog below.
- **Decision record:** R-5 implements both guards (config-load rejection of overlapping `outputDir`/`graphDir` plus graph-save-before-result-write); R-9 rejects graph-law names that collide with built-ins at registration; R-15 rejects `learningRate <= 0`.
- **Working state:** branch `Restructuring`, 32 commits ahead of `main` and in sync with `origin/Restructuring`. Pre-existing `LICENSE.txt` changes and `CurrentPlan_2.md` are preserved.

## Scope and method

- Target: `CurrentPlan.md` items other than C9, C10, C12, plus promoted audit findings AC2, AC3, AH11 (executed as R-16, R-17, R-18 in Phase 5).
- Out of scope: `CurrentPlan_2.md` (D22 group-32, C9, C12, C10, licensing) and the remaining audit backlog (AC1, AC4, AH1–AH10, AH12, and the medium/low findings), tracked as Track B at the bottom of this file.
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
- **Fix** (decision recorded — implement both):
  - Validate at config load that `outputDir` and `graphDir`, resolved under the same output root, are neither equal nor nested in either direction; throw `SimConfigException`.
  - Reorder `RunWithGraph` to save the graph before writing the result, so the result is never inside the replaced directory.
- **Tests to add**:
  - `outputDir == graphDir` is rejected with `SimConfigException`.
  - `outputDir` nested under `graphDir` and vice versa are rejected.
  - Disjoint directories still work, the graph save precedes the result write, and the `file|` label points to an existing file.
- **Acceptance**: Overlapping configs are always rejected, and after every accepted graph-backed run the result file exists and every `file|` label resolves to an existing path.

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
- **Fix** (decision recorded — reject at registration): registering a graph law whose name collides with a built-in ("Newtonian gravity", "Coulomb") throws a typed registration exception; graph laws never silently shadow built-ins. Document the rejection rule in the law-resolution docs.
- **Tests to add**: registering a built-in name throws the typed exception; a non-colliding custom name resolves; the documented rule matches behavior.
- **Acceptance**: A built-in-name collision always throws; no silent shadowing is possible.

### R-10: Pass law lookup through SimSkills (decision recorded — built-in-only skill path)

- **Severity**: Medium
- **Location**: `OPEN-LRD/Skills/SimSkills.cs` (`RunSimulation` call site)
- **Problem**: `SimSkills.RunSimulation` calls `SimRunner.Run(configPath, root)` without `lawLookup`, so custom graph laws cannot resolve via the skill path, while the graph bridge path can.
- **Fix** (decision recorded — built-in laws only): the skill path rejects any `graphDir` config (R-17) and any non-built-in `pairForce` label with `SimConfigException` that names the two built-in laws and points to the headless/CLI path. Custom graph laws remain available through `--sim` and the bridge.
- **Tests to add**: a custom label is rejected with the documented error and writes no result; a built-in label still runs through the skill path.
- **Acceptance**: Skill and CLI behavior for custom laws are consistent and documented.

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
- **Fix** (decision recorded — reject non-positive rates): validate `learningRate > 0` at config load; zero and negative values throw a validation exception. Remove the "documented gap 3" no-op wording from the docs so behavior and documentation agree.
- **Tests to add**: zero and negative rates are rejected; a positive rate still runs.
- **Acceptance**: `learningRate <= 0` is always rejected and the docs no longer describe a zero-rate no-op mode.

---

## Phase 4: Documentation reconciliation

Update `CurrentPlan.md` (not `CurrentPlan_2.md`):

- [x] Reconcile stale test-count references against the Phase 0 baseline and current suite; `CurrentPlan.md` now records Pass 50 at `519 passed, 0 failed` / `521 passed, 0 failed` on the scale gate.
- [x] Resolve CurrentPlan.md item C4 (tokenizer) status as `[Done]` using the local GGUF/A1.2 tokenizer parity check and checked-in external golden vectors.
- [x] Replace the stale RCBench path with `RCBench/Attention.cs.old` and describe the active `Program.cs` benchmark driver.
- [x] Correct the PhysicsSim cutoff-energy claim; `PhysicsSimTests.cs` measures and bounds cutoff drift.
- [x] Correct `StageRcAnswer` wording: it uses `ConversationCodec.StageText` (which calls `SetUntrusted*`).
- [x] Record the R-1 `RcDecoder.cs` prompt-rendering comment and implementation update.
- [x] Keep future quantization, evaluation, training, growth, and attribution planning in `CurrentPlan_2.md` only.

Acceptance: `CurrentPlan.md` has no self-contradictory status or counts and no stale file paths.

---

## Phase 5: Promoted audit findings (data loss and safety)

Promoted from the full-project audit (formerly AC2, AC3, AH11) into the executed scope. They run first in the execution order because they are Critical/High.

### R-16: Make checkpoint export non-destructive (was AC2)

- **Severity**: Critical
- **Location**: `OPEN-LRD/Persistence/PartitionedBinaryStore.cs:125-138`, `LRD_Core.cs:4306-4319`, `OPEN-LRD.Desktop/Services/CoreEngineService.cs:290-296`, `OPEN-LRD.Desktop/ViewModels/Tools/CheckpointViewModel.cs:198-205`
- **Problem**: `Create` moves an existing target directory aside and then deletes the backup. The Desktop export passes a user-picked folder through with no confirmation, so choosing Documents or Downloads destroys unrelated files.
- **Fix** (decision recorded — reject, never delete): if the export target exists and is non-empty, throw a typed persistence exception and leave the directory untouched; allow empty or non-existent targets. Add a confirmation prompt in `CheckpointViewModel` before any export. No code path may delete a pre-existing directory.
- **Tests to add**:
  - Export to an existing non-empty directory throws and every pre-existing file is still present afterwards.
  - Export to an empty or new directory succeeds.
  - Repeated failed exports leave the target byte-identical.
- **Acceptance**: No code path deletes a pre-existing non-empty directory; failed exports change nothing.

### R-17: Isolate graph-backed simulations from the host core (was AC3)

- **Severity**: Critical
- **Location**: `OPEN-LRD/PhysicsSim/Bridge/SimGraphBridge.cs:100-120`, `OPEN-LRD/Skills/SimSkills.cs:78-91`, `Config/tool-allowlist.json:12`, `OPEN-LRD.Desktop/Services/CoreEngineService.cs:198-206`
- **Problem**: the bridge unconditionally calls `LRD_Core.Instance.ResetCore()` (and again in `finally`); the tool is allowlisted and `LoadKnowledgeTools()` calls `SimSkills.Load(...)`, so a model tool call with a `graphDir` config can discard the running app's graph, sessions, and gate.
- **Fix** (decision recorded — refuse via the host tool path, isolate elsewhere): remove the unconditional `ResetCore()` calls from the shared-singleton path. When `SimSkills.RunSimulation` is invoked through the Desktop/tool path, reject configs with a `graphDir` with a typed error before any state changes; headless/CLI runs use a dedicated isolated core instance instead of the singleton.
- **Tests to add**:
  - Tool-path `RunSimulation` with a `graphDir` config is rejected with the typed error, and the host core's node count, sessions, and gate are unchanged.
  - The bridge never calls `ResetCore` on a shared instance (assert via fake/instrumentation).
  - A headless graph-backed run still completes against the isolated instance.
- **Acceptance**: Host core state is provably unchanged after any tool-path simulation; no unconditional `ResetCore` remains on the shared path.

### R-18: Expression-callable allowlist with argument and iteration caps (was AH11)

- **Severity**: High
- **Location**: `OPEN-LRD/Foundations/ExpressionParser.cs:759-762`, `OPEN-LRD/Skills/MathFunctionDispatcher.cs:54-65`, `:920-941`, `OPEN-LRD/Skills/Math_1.cs:2612-2623`
- **Problem**: `MathFunctionDispatcher` registers every public static scalar method, so an allowlisted `Simplify`/`Evaluate` expression can invoke arbitrary scalar skill methods and run unbounded loops (`CalculatePowerInt` loops `exponent` times), bypassing the tool allowlist.
- **Fix** (decision recorded — explicit allowlist plus caps): replace discovery-by-reflection with an explicit expression-callable allowlist; cap numeric arguments and iteration counts (integer exponents beyond a fixed cap are rejected); non-allowlisted or over-cap calls throw a typed expression exception.
- **Tests to add**:
  - A non-allowlisted method name in an expression is rejected with the typed exception.
  - A huge exponent (e.g. `CalculatePowerInt(x, 1e9)`) is rejected by the cap.
  - Allowlisted methods within caps still evaluate correctly.
- **Acceptance**: Only allowlisted methods are callable from expressions; every call is bounded; the tool allowlist cannot be bypassed through `Simplify`/`Evaluate`.

---

## Planned new and changed tests (summary)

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

Promoted audit findings (Phase 5):

- `CheckpointExportTests`: export into a non-empty directory is rejected and the target is byte-identical afterwards; empty/new targets succeed (R-16).
- `SimIsolationTests`: tool-path `graphDir` configs are rejected with a typed error, the host core is untouched, and the bridge never resets a shared instance (R-17).
- `ExpressionAllowlistTests`: non-allowlisted expression calls and over-cap iterations are rejected; allowlisted calls still evaluate (R-18).

---

## Verification commands

- Full smoke suite:
  `dotnet run --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj`
- Scale gate:
  `dotnet run --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj -- --scale-gate`
- Real model (opt-in, if available) — Windows syntax. PowerShell:
  `$env:REAL_MODEL="1"; dotnet run --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj`
  cmd.exe:
  `set REAL_MODEL=1 && dotnet run --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj`
- Focused full-budget real-model test — PowerShell:
  `$env:REAL_MODEL="1"; $env:REAL_MODEL_RC_FULL="1"; $env:REAL_MODEL_A12="C:\path\to\model.a12"; dotnet run --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj -- --real-model-only | Tee-Object %TEMP%\opencode\real-model-full.log`
  The output must contain `2 passed, 0 failed`. `0 passed, 0 failed` means the tests were skipped (env var or model file missing) and does NOT count as a pass.
- Build check for the main project:
  `dotnet build OPEN-LRD/OPEN-LRD.csproj`
- PhysicsSim headless smoke:
  `dotnet run --project OPEN-LRD/OPEN-LRD.csproj -- --sim <run.json>` (disjoint `outputDir`/`graphDir`)
- Evidence logs are written under `%TEMP%\opencode\` on Windows (not `/tmp`).

Acceptance: default suite, scale gate, both builds, headless CLI smoke, and full-budget real-model RC tests passed (`2 passed, 0 failed` on `--real-model-only`); all new tests, including the Phase 5 tests, are registered in `OPEN-LRD.SmokeTests/Program.cs`.

---

## Suggested execution order and risk

1. R-16, R-17 (Phase 5; Critical data loss — run first).
2. R-18 (Phase 5; High safety gap).
3. R-1, R-2, R-3 (Stream 1 correctness; highest user-visible impact).
4. R-4, R-5 (leak and data loss).
5. R-6, R-7, R-8 (numerics correctness).
6. R-11, R-9, R-10, R-13 (robustness and consistency).
7. R-12, R-14, R-15 (low-risk cleanup and contract).
8. Phase 4 docs.

Each item is independently testable. Land in small commits with its tests, run the full suite after each group, and only then update `CurrentPlan.md` statuses.

---

## Full project audit (2026-12-05)

Read-only audit of the complete tree (about 107k LOC). Findings are numbered AC1–AC4 (critical) and AH1–AH12 (high) so they cannot collide with CurrentPlan.md item IDs. AC2, AC3, and AH11 have been promoted into the executed scope as R-16, R-17, and R-18 (Phase 5); every other finding below remains Track B backlog. The existing default and scale-gate suites still pass, but most paths below are not covered by them. Key findings were verified directly in source. The GCIDE counts were verified against the local `gcide-0.54` corpus.

Audit coverage: core graph and persistence, reasoning and inference, PhysicsSim, math/expression skills, GCIDE/model importers, training, tools, Desktop WPF, and build/test configuration.

### Critical: data corruption or data loss

| ID | Finding | Evidence and impact |
|---|---|---|
| AC1 | **GCIDE page blocks are parsed as one entry, assigning unrelated definitions to every headword.** The reader wraps an entire `<p>` as one `<entry>` and the parser takes every `<ent>` as headwords sharing every `<def>`. | `OPEN-LRD/Gcide_Importer/GcideCorpusReader.cs:54-68`, `GcideEntryParser.cs:65-93`. Verified a real block with 110 `<ent>`, 110 `<hw>`, and 111 `<def>`; all 110 words receive all 111 definitions. Corpus-wide: 5,089 multi-headword paragraphs containing 12,465 `<ent>` entries. This corrupts trusted word/definition associations. |
| AC2 | **Exporting a checkpoint to an existing directory recursively deletes it.** `Create` moves the existing directory aside and then deletes the backup. The Desktop export passes a user-picked folder through with no confirmation. **Promoted to R-16 (Phase 5, executed scope).** | `OPEN-LRD/Persistence/PartitionedBinaryStore.cs:125-138`, `LRD_Core.cs:4306-4319`, `OPEN-LRD.Desktop/Services/CoreEngineService.cs:290-296`, `ViewModels/Tools/CheckpointViewModel.cs:198-205`. Choosing Documents or Downloads destroys unrelated files. |
| AC3 | **A graph-backed `SimSkills.RunSimulation` wipes the host desktop graph.** The bridge unconditionally calls `LRD_Core.Instance.ResetCore()` and resets again in `finally`; the tool is allowlisted and `LoadKnowledgeTools()` calls `SimSkills.Load(...)`. **Promoted to R-17 (Phase 5, executed scope).** | `OPEN-LRD/PhysicsSim/Bridge/SimGraphBridge.cs:100-120`, `Skills/SimSkills.cs:78-91`, `Config/tool-allowlist.json:12`, `OPEN-LRD.Desktop/Services/CoreEngineService.cs:198-206`. A model tool call with a `graphDir` config can discard the running app's graph, sessions, and gate. |
| AC4 | **Transactions can commit nodes before their boxes, permanently omitting derived structural links.** Staged nodes are applied before staged symbols, words, sentences, groups, and sources. The later box registration returns early because the canonical target already exists. The saved store then fails its own structural-link validation on reload. | `OPEN-LRD/LRD_Core.cs:3751-3775`, `:3641-3644`, `:3939-4052`, validation `:5241-5303`. The existing transaction test checks the in-memory snapshot but never saves and reloads. |

### High: correctness, safety, or resource issues

| ID | Finding | Evidence and impact |
|---|---|---|
| AH1 | **About 50k GCIDE continuation paragraphs are silently dropped**, losing later senses such as `<p><sn>2.</sn>...<def>...`. | `OPEN-LRD/Gcide_Importer/GcideCorpusReader.cs:57-61`. Verified 50,138 definition-bearing paragraphs with no `<ent>` or `<hw>`; 179,756 total `<def>` tags in the corpus. |
| AH2 | **Valid link provenance can produce an unloadable checkpoint.** Link creation accepts trusted node IDs and staged non-deterministic function IDs, but disk validation only resolves foundation box targets. | `OPEN-LRD/LRD_Core.cs:6900-6910`, `:6942-6955`, `:5216-5222`, `:5406-5410`, `:4845`. A save/reload round trip rejects the link. |
| AH3 | **`FindBestLinkPath` is broken in read-only paged mode**, which the Desktop exposes as "Open Paged Store". | `OPEN-LRD/LRD_Core.cs:5506-5520`, `:5624-5628`; the paged loader at `:5976-6041` never fills `TrustedNodeDictionary`. Knowledge tools use this path. |
| AH4 | **One non-thread-safe `Decoder` is shared by RC and Direct Prompt, with no global operation gate.** Each ViewModel only checks its own `IsBusy`; LoRA attach/detach and unload can also race an active generation. | `OPEN-LRD.Desktop/Services/CoreEngineService.cs:1392`, `:1594`, `OPEN-LRD/Reasoning/Inference/Decoder.cs:191`, `OPEN-LRD.Desktop/App.xaml.cs:57`. The Workbench owns both ViewModels. |
| AH5 | **The output safety gate is not pinned.** Desktop hashes the same file it is about to trust, and `MainViewModel` always passes `null`. | `OPEN-LRD.Desktop/Services/CoreEngineService.cs:147-153`, `ViewModels/MainViewModel.cs:202`. A modified `output-gate.json` still reports "Verified". The tool allowlist is pinned; the gate should be too. |
| AH6 | **GCIDE final presentation and automatic cross-links are never saved.** The last store write happens inside the import loop before `presentationScope.Dispose()` and before `CrossLink`. `Verify` only checks counts and store reopen, not links or presentation. | `OPEN-LRD/Gcide_Importer/GcideImportPipeline.cs:341`, `:361`, `:376-384`; `GcideFullImportFacade.cs:205`, `:420-511`. Reopening loses cross-links and final node layout. |
| AH7 | **Headless PhysicsSim has no particle-by-step work budget.** Output-size validation only counts rows and columns; `NBody` is O(n^2) per step, with 100k particles and 10M steps allowed. | `OPEN-LRD/PhysicsSim/Headless/SimConfig.cs:23-26`, `:254-258`; `Modules/NBody.cs:337-354`. A small config can run effectively forever while producing three rows. |
| AH8 | **Prefix-cache blocks are not bound to the model identity and have no integrity checksum.** Only Hidden, Layers, KvHeads, HeadDim, and Vocab are stored; the weight SHA, FFN, RoPE factors, and epsilon are absent. Disk payloads have structural checks only. | `OPEN-LRD/Reasoning/Inference/PrefixCache.cs:263-267`, `:280-340`. Same-shape different models can silently reuse wrong KV and logits; bit flips are accepted. |
| AH9 | **`PagedPrefixIndex` can leak pool blocks when spilling fails.** Eviction removes the entry from the map and LRU before `CaptureBlock` and `spill.Insert`; a disk error skips `Pool.Release`. | `OPEN-LRD/Reasoning/Inference/KvPaging.cs:460-466`; the disk-hit path at `:427-438` has a similar window. Repeated I/O errors permanently exhaust the KV pool. |
| AH10 | **`NBody` commits non-finite accelerations and states, and `SimEntry` only catches two exception types.** A denormal mass or extreme coordinates can yield infinity or NaN; `SimulationException` and `InvalidOperationException` then escape `--sim`. | `OPEN-LRD/PhysicsSim/Modules/NBody.cs:172-184`, `:208-217`, `:299-300`; `Headless/SimEntry.cs:37-56`. |
| AH11 | **The expression evaluator can invoke arbitrary scalar skill methods, bypassing the tool allowlist and running unbounded integer loops.** `MathFunctionDispatcher` registers every public static scalar method; `CalculatePowerInt` loops `exponent` times. **Promoted to R-18 (Phase 5, executed scope).** | `OPEN-LRD/Foundations/ExpressionParser.cs:759-762`, `OPEN-LRD/Skills/MathFunctionDispatcher.cs:54-65`, `:920-941`, `Math_1.cs:2612-2623`. An allowlisted `Simplify` or `Evaluate` expression can consume huge CPU. |
| AH12 | **Major inference hot-path waste.** `Prefill` copies the full vocabulary logits for every prompt token; `Sampler` allocates two O(V) arrays and sorts the full vocabulary every token. | `OPEN-LRD/Reasoning/Inference/Decoder.cs:462-480`, `Sampler.cs:60-75`. At Phi-4-mini's 200k vocabulary, a 16k prompt allocates about 12.8 GB of transient arrays; sampling is O(V log V) per token. |

### Medium and lower findings

- **Persistence:** publishing swaps the directory before validation and has no crash recovery (`OPEN-LRD/Persistence/PartitionedBinaryStore.cs:125-145`); `Validate()` can read cached payloads instead of current disk content (`:214-223`, `:722-728`); CRC32 uses a per-bit loop and GCIDE rewrites and validates the full store every batch (`GcideImportPipeline.cs:341`, `PartitionedBinaryStore.cs:234-261`, `:432-445`).
- **GroupBox conversations:** text and symbolic conversations are public APIs but are never serialized, so checkpoint and merge silently lose them (`OPEN-LRD/Persistence/FoundationBinarySerializer.cs:176-190`, `Foundations/GroupBox.cs:16-17`, `:152-260`).
- **GCIDE resume and verification:** the checkpoint is not bound to the sample seed, sample list, parser version, or store content; `VerifyStore` accepts an incomplete checkpoint as verified (`GcideImportPipeline.cs:577-627`, `GcideImportFacade.cs:164-169`, `GcideFullImportFacade.cs:385-417`).
- **Training and conversion:** `AdamW.Step` increments `StepCount` and mutates moments and parameters before validating the whole gradient (`OPEN-LRD/Reasoning/Training/AdamW.cs:47-73`); resume does not validate seed, learning rate, max-seq, or accumulation (`tools/Trainer/Program.cs:72-98`, `:192-198`); `ModelConverter` verification skips NaN scales and samples only four rows of one tensor (`tools/ModelConverter/Program.cs:135-198`).
- **Math library:** `Gamma` loses the sign for negative non-integers (`SymbolicCalculus.cs:1011-1016`); `SimplifySquareRoot` overflows `factor * factor` and divides by zero for large square-free radicands (`Algebra.cs:865-878`); combinations and permutations overflow silently (`Math_1.cs:2504-2532`); quadratic roots use the unstable formula (`Algebra.cs:628-638`); linear algebra uses absolute `1e-9` tolerances and forms SVD via `A^T A` (`LinearAlgebraAdvanced.cs:29`, `:88`, `:217`, `:405`, `:652-665`).
- **KV cache:** `ReadRow` does not validate layer, head, or position, and storage sizes are computed in `int` (`OPEN-LRD/Reasoning/Inference/KvCache.cs:33`, `:109-118`).
- **Path and reader hardening:** output-root containment is lexical only, so symlinks can bypass it (`SimRunner.cs:116-124`, `SimSkills.cs:149-158`); result readers have no size, row, or column caps (`SimResultFile.cs:90-138`).
- **Safety configuration:** the unbounded-quantifier check can be bypassed by `\\*` or `\\+` (`OPEN-LRD/Reasoning/Safety/OutputGate.cs:83`); `ToolRunner` per-run counters persist if a decoder is reused (`Reasoning/Tools/ToolRunner.cs:46-57`, `RcDecoder.cs` stores the runner).
- **Build and test hygiene:** `.editorconfig` is ignored and untracked despite AGENTS and solution references; the smoke project omits `GcideA12CrossLinkFacade.cs`, `GcideFullImportFacade.cs`, `Ingestion.cs`, `Reasoning_1.cs`, and `ExGen_1.cs` (`OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj:79-83`); several tests are tautological or catch broad `Exception` (`OutputGateTests.cs:302`, `SkillsIntegrationTests.cs:56`, `PhysicsSimHeadlessTests.cs:394`, `:437`); output-gate pinning has no cross-platform test; `--real-model-only` exits 0 with zero model tests when the environment is absent (`OPEN-LRD.SmokeTests/Program.cs:57-63`, `RealModelTests.cs:20-24`).
- **UI performance and robustness:** the Visualizer rebuilds all 3D geometry on each filter keystroke and slider tick (`VisualizerViewModel.cs:444-453`, `:566-577`); topic validation blocks the UI thread with `GetAwaiter().GetResult()` (`TopicSelectionViewModel.cs:243`); streaming posts full transcripts per token (`CoreEngineService.cs:1463-1484`); snapshot caps are applied after full graph materialization (`CoreEngineService.cs:1869-1886`).

### Performance and optimization opportunities

- Remove the per-token logits copy in `Decoder.Prefill`; copy only at block boundaries and once for the final result.
- Reuse sampling buffers and replace the full-vocabulary sort with partial top-p selection or a heap.
- Compile expression pair laws once instead of revalidating the AST on every pair evaluation; separate force-only and potential-only paths and avoid per-pair vector allocations.
- Use a table-based or hardware CRC32 and remove redundant full-store validation passes; consider incremental GCIDE checkpoints instead of rewriting the whole store each batch.
- Cache model and storage flags for WPF `CanExecute` predicates instead of calling engine methods that take the global graph lock on every command requery.
- Debounce Visualizer filters and separate "filter changed" from "scene geometry changed"; compute snapshot limits before materializing the full graph.
- Reduce ModelConverter peak memory by releasing source arrays before read-back and verifying without loading a second full model.

### Backlog proposal (Track B — not in the executed scope)

Renumbered to Track B (phases B1–B5) so it cannot be confused with the executed Phases 0–5 above. Items covering AC2, AC3, and AH11 were promoted into Phase 5 as R-16/R-17/R-18 and are removed from this list.

**Track B phase B1 — regression tests first.** Add checked-in fixtures and failing tests for GCIDE page blocks and continuations, transaction save/reload, provenance node evidence, paged `FindBestLinkPath`, and GCIDE final store links. (Fixtures for export into a non-empty directory, `SimSkills` graph-tool isolation, and the expression allowlist moved to R-16/R-17/R-18 in Phase 5.)

**Track B phase B2 — data integrity (highest priority).**
1. Split GCIDE paragraphs into real entries using `<hw>` and `<def>` boundaries; carry continuation state across `<p>`; add real-corpus count tests. (AC1, AH1)
2. ~~Make checkpoint publishing non-destructive~~ — promoted to R-16.
3. Save the GCIDE store once after presentation recalculation and cross-linking; extend `Verify` to check links, layouts, and group membership. (AH6)
4. Fix transaction ordering by applying boxes before nodes or rewiring after all boxes; pre-validate untrusted ID and identity collisions. (AC4)
5. Align provenance validation with what is persisted; reject unsupported evidence targets or persist them. (AH2)
6. Fix paged `FindBestLinkPath`; persist and restore GroupBox conversations. (AH3, plus the medium persistence findings)

**Track B phase B3 — safety and concurrency.**
7. Pin the output-gate SHA-256 in Desktop and add a tamper test. (AH5)
8. Add one global engine operation gate for inference, load/unload, LoRA, reset, import, and checkpoints, or isolate model runs; cancel operations when windows close. (AH4)
9. ~~Isolate graph-backed simulations from the host core~~ — promoted to R-17.
10. ~~Explicit expression-callable allowlist with argument and iteration caps~~ — promoted to R-18. Remaining here: harden path containment with real-path checks and result-reader limits.

**Track B phase B4 — inference and physics correctness and performance.**
11. Bind `PrefixCache` to the weight SHA and full model/RoPE configuration; add payload checksums; fix eviction with `finally` release and add spill-failure tests. (AH8, AH9)
12. Remove per-token logits copies in `Prefill`; make `Sampler` reuse buffers and avoid full sorts. (AH12)
13. Add a particle-by-step budget, stream diagnostics, and finite checks before NBody commits; broaden `SimEntry` exception handling. (AH7, AH10)
14. Fix KV cache bounds and overflow, plus the verified math defects; add property and edge-case tests.

**Track B phase B5 — test, build, and documentation.**
15. Add missing source files to the smoke project; track `.editorconfig`; add cross-platform pin tests and per-test timeouts and teardown; update stale counts and coverage documentation.

Verification after each Track B phase: solution build with Windows targeting, default smoke suite, `--scale-gate`, and the relevant opt-in real-model and Desktop tests, using the Windows command syntax in the Verification commands section.

---

## Incident remediation: materialize disk store crash (2026-12-05)

### Finding

The reboot was a Windows kernel bugcheck, not a managed app exception:

- Event 1001: `0x0000010E (0x2d, ...)`, dump at `C:\WINDOWS\Minidump\120526-52218-01.dmp`.
- `0x10E` is `VIDEO_MEMORY_MANAGEMENT_INTERNAL`; subcode `0x2D` is `DdiMapCpuHostAperture failed`. Microsoft documents this as usually caused by a video driver.
- Host: ASUS TUF F17, 16 GB RAM, Intel UHD driver `31.0.101.5333` (2024-02) and NVIDIA RTX 3060 driver `32.0.15.6607` (2024-10), Windows 11 build 26300.

App-side relevance: materialize is the heaviest path. `.Storage` is 661 MB with ~3.09M links, 460k nodes, and 326k words. The 1M-sense benchmark takes ~19 s and allocates ~7.9 GB. The current path has no memory budget, no cancellation (`CheckpointViewModel` passes `CancellationToken.None`), and recalculates every presentation even when persisted presentations are already valid. That load likely exposed the GPU driver bug. App hardening reduces the trigger and impact, but cannot guarantee a kernel driver will not fault again.

### Scope

App hardening only. No store-format changes and no writes to the store during materialize. Updating the Intel/NVIDIA drivers remains the direct host-side fix if the bugcheck recurs.

### 1. Add a bounded, cancellable core materialize API

Files: `OPEN-LRD/LRD_Core.cs`, new `OPEN-LRD/Persistence/DiskStoreMaterializeOptions.cs`, `OPEN-LRD/Persistence/PartitionedBinaryStore.cs`, `OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj`

- Add public `DiskStoreMaterializeOptions` with `CancellationToken`, optional `MemoryLimitBytes`, optional progress sink, and a presentation-recalc policy. Add XML docs and the new file to the smoke-test compile list.
- Add `LRD_Core.EstimateMaterialize()` using existing `GetPartitionDiagnostics()` counts/data bytes. Return record counts, estimated peak bytes, and whether a complete persisted `NodePresentations` partition exists.
- Add `LRD_Core.MaterializeDiskStore(DiskStoreMaterializeOptions options)`; keep the parameterless overload.
- Before loading: force a compacting full GC, estimate peak, compare against the budget, and throw `InsufficientMemoryException` before any allocation if the estimate exceeds it.
- During `BuildPagedIndexesAndGraph` (`LRD_Core.cs:5990`), `LoadMaterializedObjects` (`:4667`), auxiliary loads, and presentation loading: check cancellation and memory at partition boundaries and every fixed record batch.
- Check cancellation immediately before `InstallTrustedStateFrom`; once install begins, complete it to avoid partial state. On cancellation/failure, discard the staged core and leave the original core attached and paged.
- Do not write to the store; materialize stays read-only.

### 2. Stop recalculating when persisted presentations are usable

Files: `OPEN-LRD/LRD_Core.cs`

- When `NodePresentations` exists, its count matches the trusted node count, and all records validate during load, skip the final `RecalculateAllNodePresentationsInternal` in materialize.
- Keep recalculation for legacy stores or stores missing/incomplete presentation partitions.
- Add a parity test using the existing fixed-point check at `OPEN-LRD.SmokeTests/CoreDiskStreamingTests.cs:972`, plus a no-presentation store test that still recalculates.

This removes the dominant remaining stage in the benchmark (roughly 9.5 s and 3.9 GB of allocation per 1M senses) and significantly lowers peak memory.

### 3. Add a Desktop memory budget and progress/cancel UI

Files: `OPEN-LRD.Desktop/Services/CoreEngineService.cs`, `ICoreEngineService.cs`, `OPEN-LRD.Desktop/ViewModels/Tools/CheckpointViewModel.cs`, `OPEN-LRD.Desktop/Views/ToolsWindow.xaml`

- Extend `MaterializeDiskStoreAsync` to accept the token and an optional progress object, and pass both into the core.
- Compute available physical memory on Windows (small `GlobalMemoryStatusEx` P/Invoke), reserve headroom for Windows/WPF, and derive a default process budget. Support an `OPEN_LRD_MATERIALIZE_MEMORY_LIMIT_MB` override.
- In `CheckpointViewModel`, give Materialize its own async method so the `AsyncRelayCommand` token reaches the service instead of `CancellationToken.None` at `:290`.
- Show a confirmation for large stores with record counts and estimated peak; refuse by default when the estimate exceeds the safe budget, with an actionable message.
- Report determinate progress per partition/stage through `IDispatcherService`; replace the indeterminate animation.
- Add a visible Cancel button bound to `MaterializeCommand.CancelCommand` next to the Materialize button at `ToolsWindow.xaml:450`.
- On cancel or memory refusal, report "store remains disk-paged read-only" and refresh diagnostics.

### 4. Add operation logging

Files: `OPEN-LRD.Desktop/Services/CoreEngineService.cs` or a new `StoreOperationLogger` service

- Append a flushed `store-operations.log` entry at start, each phase boundary, and finish.
- Record store path, partition counts, estimate, safe budget, available memory, phase timings, working-set samples, GC bytes, outcome, and cancellation.
- This survives a system crash and will show how close the process came to exhausting memory next time.
- Keep the existing `crash.log` handler, but avoid showing a MessageBox for `OutOfMemoryException`; write a minimal log and fail the operation cleanly.

### 5. Tests and verification

- Smoke tests: cancellation leaves the paged core intact and resumable; low budget is rejected without state change; estimate is sane; persisted-presentation materialize matches the recalculation path; missing presentations still recalc.
- Desktop tests: token and progress wiring, confirmation/refusal messages, cancel command state.
- Build: `dotnet build OPEN-LRD.slnx -p:EnableWindowsTargeting=true`; run the smoke suite; compile-check Desktop tests on WSL and run them on Windows.
- Benchmark: discard a warm-up, then run `dotnet run -c Release --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj -- --store-bench 1000000 3`; record the new materialize time, allocation, and peak in `Benchmark.md`.
- Manual: open `.Storage`, materialize, verify the operation log's estimated/actual peak; cancel mid-load and confirm the paged store is still readable; validate `.Storage` checksums after the incident.
- Update `ReadMe.md`/`AGENTS.md` for the new options, memory behavior, and test modes.

Residual risk: the underlying `0x10E/0x2D` is a video-memory-manager/driver failure. App hardening reduces the load and makes the operation safe and observable, but updating the Intel/NVIDIA drivers remains the direct fix if the bugcheck recurs.

### Implementation status (2026-12-05)

Implemented in the core, Desktop service/ViewModel, and tests:

- Core materialize now estimates peak memory, enforces an absolute process working-set budget, supports cancellation and progress at partition and record-batch boundaries, and leaves the original store paged on cancel/failure.
- Materialize reuses a complete persisted `NodePresentations` partition and skips the redundant recalculation; legacy stores without presentations still recalculate.
- Desktop derives a budget from available physical memory (2 GiB reserve, 75% of total cap), honors `OPEN_LRD_MATERIALIZE_MEMORY_LIMIT_MB`, blocks over-budget loads, shows a large-store confirmation, reports determinate progress, provides a cancel button, and writes `store-operations.log`.
- Verification: solution builds Debug and Release with 0 warnings; smoke suite `521 passed, 0 failed`; scale gate `523 passed, 0 failed`; Desktop tests `76 passed, 0 failed`. Release `--store-bench 1000000 2` materialize median is 10,034.7 ms with 3,588 to 3,769 MB allocated (pre-remediation: 19,291.5 ms and 7,873 MB). Real `.Storage` materialization remains a manual UI check to avoid recreating the incident conditions under WSL.

---

# Full-project audit remediation (2026-12-17)

Source: the 2026-12-17 audit of HEAD `981048a` (474 C# files across the core, Desktop, ModelFormats, PhysicsSim, five test runners, and the tools). Severity legend as above.
Verified baseline at audit time: forced rebuild + smoke suite `667 passed, 0 failed`; Release solution build 0 warnings, 0 errors.

## High-severity wave (implement first)

### R-19: Serialize model inference and cancel runs when their window closes

- **Severity**: High
- **Location**: `OPEN-LRD.Desktop/Services/CoreEngineService.cs:203-226` (`BeginModelInference`/`EndModelInference`), `:1702` (`RunRcInferenceAsync`), `:1936` (`RunDirectPromptAsync`), `:2181-2262` (live-session lock), `OPEN-LRD.Desktop/ViewModels/Workbench/RcReasoningViewModel.cs:361-365`, `OPEN-LRD.Desktop/ViewModels/Workbench/DirectPromptViewModel.cs:202-206`, `:246`.
- **Problem**: `BeginModelInference` only increments `activeInferenceUsers`; it never excludes a second inference user. RC and Direct Prompt each check only their own VM `IsBusy`, and both capture the same `loadedDecoder` (`PagedKvSequence` + `Decoder` are documented not thread-safe). Two concurrent runs race on the KV cache (corrupted output, index errors, hangs). Closing the Workbench mid-run leaves the command running invisibly with `activeInferenceUsers > 0`, so the next window cannot unload the model.
- **Fix**:
  - Add one engine-level gate (`SemaphoreSlim(1, 1)`); acquire it with the run's token before touching the decoder and release it in the matching `finally` together with `EndModelInference`.
  - Keep the existing live-session / maintenance exclusions on top of the gate.
  - In `RcReasoningViewModel.Dispose` and `DirectPromptViewModel.Dispose`, keep references to the running commands and cancel them before unsubscribing.
  - Add `engineService.HasActiveLiveReasoningSession` to the `CanExecute` of Unload/Attach/Detach LoRA so they disable instead of throwing into the global handler.
- **Tests to add** (`OPEN-LRD.Desktop/Tests`):
  - Two concurrent inference calls against one real core/decoder both complete correctly and never overlap.
  - Disposing the VM mid-run cancels the command and leaves the engine not busy.
  - Unload/LoRA commands are disabled while a live session is active.
- **Acceptance**: One decoder is never used by two runs; closing a window cancels its run; no inference command throws into the dispatcher handler because of session state.

### R-20: Preserve edge weights and flux across PhysicsSim rewiring

- **Severity**: High
- **Location**: `OPEN-LRD/PhysicsSim/Modules/GraphLattice.cs:917-950` (`InstallTopology`), `:487` (`MaybeRewire` call), `:579-610` (`PruneShortcuts`), `:745-786` (`AddCorrelatedShortcuts`/`ComputeShortcutFeatures`), `:344-349` (`Diagnostics`), `:447-457` (`CreateSnapshot`).
- **Problem**: `InstallTopology` replaces `edgeWeights` and `flux` with fresh zeroed arrays and never recomputes. `MaybeRewire` runs at the end of `Advance`, just before diagnostics and snapshot observers read this state, so on every rewire tick `WaveEnergy` is 0, `GetLastEdgeFlux` is 0 for every edge, and `GetEdgeWeight` is 0. Because pruning runs before correlated shortcut addition in the same pass, `ComputeShortcutFeatures` also sees all-zero weights, so the "hottest pair" selection silently degrades to lowest-index picks (and spreading mode loses its energy term). State evolution survives only because the next `Advance` recomputes weights first.
- **Fix**:
  - In `InstallTopology`, map surviving edges by `EdgeKey(oldA, oldB)` and copy their previous `flux` rows into the new array (zero for added edges).
  - Recompute `edgeWeights` from the new topology and costs before returning (invoke the existing `RecomputeEdgeWeights`; `WaveLawContext` holds the same array reference, so it observes the values).
  - Keep pruning before addition, but now with valid weights; add an invariant comment.
- **Tests to add** (`OPEN-LRD.SmokeTests/PhysicsSimGraphLatticeRefinementTests.cs`):
  - With rewiring + pruning enabled, force a rewire tick and assert `WaveEnergy > 0` and equal to the energy derived from `GetEdgeWeight` + state; assert flux is preserved for surviving edges.
  - Prune-and-add in one pass with `Clustering` mode asserts the selected pair is the one with the highest feature, not the lowest index.
- **Acceptance**: Diagnostics and snapshots on rewire ticks are consistent with a run that did not rewire; correlated selection is unaffected by pruning in the same pass.

### R-21: Correct affine-unit addition and subtraction

- **Severity**: High
- **Location**: `OPEN-LRD/Skills/UnitsAndMeasurement.cs:675` (`Add`), `:689` (`Subtract`).
- **Problem**: Both convert to base units and then re-apply the left unit's offset when converting back. Offsets cancel in a difference, so `Subtract` reports a temperature difference as an absolute temperature: 30 °C − 20 °C = −263.15 °C. `Add` of two absolute affine temperatures is physically meaningless and returns 323.15 °C for 20 °C + 30 °C.
- **Fix**:
  - `Subtract`: return `(leftBase - rightBase) / left.Unit.Scale` (a delta, no offset); divide the combined uncertainty by `left.Unit.Scale`. Document that the result is a difference expressed in the left unit.
  - `Add`: reject affine units (non-zero `Offset`) for either operand with a typed exception; linear units keep the current path.
  - Update any existing test that asserts the old values.
- **Tests to add** (unit/measurement tests in the skills suite):
  - 30 °C − 20 °C = 10 (delta), 5 m − 2 m = 3 m.
  - 20 °C + 30 °C throws; 3 m + 2 m = 5 m.
  - Uncertainty propagates through `Subtract` without an offset term.
- **Acceptance**: No affine offset is applied twice; linear-unit behavior is bit-identical to today.

### R-22: Detect interior singularities in `DefiniteIntegral`

- **Severity**: High
- **Location**: `OPEN-LRD/Skills/Math_3.cs:256-265`.
- **Problem**: The symbolic antiderivative is trusted whenever it evaluates finitely at both endpoints. `∫₋₁¹ x⁻² dx` returns −2 although the integral diverges (+∞), because the antiderivative −1/x is finite at ±1.
- **Fix**:
  - After computing the antiderivative, probe the integrand at ~64 points strictly inside `(lower, upper)` (and just inside both endpoints). If any sample is non-finite, fall back to `NumericIntegral`.
  - If the numeric result is also non-finite, return `double.NaN` and document the divergence result instead of returning a wrong finite value.
- **Tests to add** (`MathCoverage`/`Math_3` tests):
  - `∫₋₁¹ x⁻²` is not −2: returns NaN (documented divergence) or a non-finite numeric value.
  - `∫₀¹ 1/√x` ≈ 2 if the numeric path handles the endpoint singularity; otherwise documented.
  - `∫₀¹ x²` = 1/3 and `∫₀^π sin x` = 2 unchanged (exact symbolic path still used).
- **Acceptance**: No finite symbolic answer is returned across an interior pole; pole-free results are unchanged.

### Implementation status (2026-12-17)

All four high-severity items are implemented and verified on Windows:

- **R-19** - `CoreEngineService` now holds one `SemaphoreSlim(1, 1)` inference gate across `BeginModelInference`/`EndModelInference` (acquired with the run's token, released in `finally`), so RC and Direct Prompt can no longer share the decoder. `RcReasoningViewModel.Dispose` and `DirectPromptViewModel.Dispose` cancel their running commands, and Unload/Attach/Detach LoRA disable while a live reasoning session is active. New Desktop test `CoreEngineService serializes concurrent inference runs on one decoder` records the maximum concurrent entry into `Forward`; it fails with `MaxConcurrent = 2` when the gate is reverted and passes with it. Desktop.Tests: **103 passed, 0 failed**.
- **R-20** - `GraphLattice.InstallTopology` remaps surviving edges' flux rows by edge key and calls `RecomputeEdgeWeights()` before returning, so rewire ticks keep valid weights, flux, and wave energy, and correlated shortcut selection after a prune sees real features. New smoke test `Graph lattice rewiring keeps edge weights, flux, and wave energy on the rewire tick`.
- **R-21** - `Add` rejects affine units with an `ArgumentException`; `Subtract` returns `(leftBase - rightBase) / left.Unit.Scale`, a difference in the left unit, so 30 °C − 20 °C is 10. New smoke test `Affine unit arithmetic yields differences, not shifted absolutes`.
- **R-22** - `DefiniteIntegral` probes the antiderivative on a 128-interval interior grid and returns `double.NaN` when the largest step does not halve with the spacing and the step midpoint overshoots its endpoints (the signature of an interior pole); smooth antiderivatives, including steep ones, are unaffected. New `DefiniteIntegralTests` (interior pole, steep-but-smooth, regular integrals).
- Verification: solution builds Debug and Release with 0 warnings and 0 errors; smoke suite **672 passed, 0 failed** (667 baseline + 5 new tests); Desktop.Tests **103 passed, 0 failed** (102 baseline + 1 new test).

## Medium-severity queue (R-23 onward)

| ID | Item | Where | Effort |
|---|---|---|---|
| R-23 | Pin the shipped output-gate SHA-256 in the Desktop path (share one constant with QualityGate); pass it from `MainViewModel:209`; add a tamper test | `CoreEngineService.cs:265-271`, `MainViewModel.cs:209`, `OutputGateTests.cs:146` | S |
| R-24 | Validate the A12 tensor table (kind in {int8,f32}, rows/cols/count >= 0 and consistent with bytes) and wrap header reads so only `ModelFormatException` escapes; `TryGetUInt64` in safetensors `data_offsets` | `A12HeaderReader.cs:167-180`, `A12WeightStats.cs:31-39,87-90`, `SafetensorsReader.cs:101-104` | M |
| R-25 | Buffer incomplete UTF-8 across tokens for completion text, gate window, and stop matching (or re-decode the full token list) | `RcDecoder.cs:403-404`, `TokenStepSession.cs:605`, Desktop streaming | M |
| R-26 | Test-harness hardening: NaN-aware/tolerant Desktop asserts, per-test timeouts, assert `ExecutionException == null` after async commands, make bench modes non-green, print stack traces in standalone runners | `Desktop/Tests/TestHarness.cs`, `OPEN-LRD.SmokeTests/Program.cs`, tools test runners | M |
| R-27 | GCIDE import: checkpoint after `CrossLink` and after the presentation pass; compare de-duplicated definitions on resume; pin seed/sample hash/importer version; validate store-without-manifest | `GcideImportPipeline.cs:375-385, :665`, `GcideFullImportFacade.cs:196-222` | M |
| R-28 | `StepDistribution`: partial top-p selection + reused buffers instead of full-vocab sort per step; size `Decoder.clogits` as `Vocab`, not `t * Vocab` | `StepDistribution.cs:25-72,275-321`, `Decoder.cs:722` | M |
| R-29 | Cap `let`-substitution AST growth in `ExpressionParser.BuildLet` (re-validate size after each substitution) | `ExpressionParser.cs:645-679` | S |
| R-30 | Live reasoning close: don't block the UI on `liveSessionSync`; add a generation guard so late continuations cannot resurrect `HasLiveReasoningSession`; dispose `trustScope` on all paths; don't hold `visualizerIndexSync` during the index build | `CoreEngineService.cs:2181-2262, :1797-1806, :3161-3306`, `VisualizerViewModel.cs:4064` | M |
| R-31 | `PrefixCache` disk tier: bound/evict old `.kvb` files and write atomically | `PrefixCache.cs:280-315` | S |
| R-32 | PhysicsSim robustness: cap generated topology edges + spatial-grid neighbour search; reuse CN/N-body scratch buffers; bound `CMin`/`CMax` | `GraphLatticeTopology.cs:831-893`, `QuantumLattice.cs:305-383`, `NBody.cs:331-358`, `GraphLattice.cs:1158-1184` | M |
| R-33 | Math numerics: stable quadratic roots, `BigInteger` combinations/permutations, double accumulators for float statistics, R² zero-variance, Heron, iterative factorization | `Algebra.cs:684`, `Math_1.cs:279-284,823,2507,2529` | M |
| R-34 | One CI script chaining all five runners plus the standalone projects; add the standalone test projects to the solution or the script | repo root | S |

### Implementation status (2026-12-17, medium queue)

Verified on Windows: smoke suite **677 passed, 0 failed**; scale gate **679 passed, 0 failed**; Desktop.Tests **103 passed, 0 failed**; ModelFormats.Tests 40, ModelInspector.Tests 25, HardInspector.Tests 16 passed; solution builds Debug and Release with 0 warnings and 0 errors.

- **R-23** - `CoreEngineService.ExpectedOutputGateSha256` pins the shipped gate; a null caller pin now resolves to it instead of hashing the file being validated, and `OutputGateTests.ShippedConfigLoads` verifies the shipped file against the same literal. The pins in Desktop, QualityGate, and the test still must be updated together by hand.
- **R-24** - `A12HeaderReader` validates each tensor's kind (`int8`/`f32`), dimensions, and byte size against its payload, and converts truncation/overflow into `ModelFormatException` (`ModelFormatException` gained an inner-exception constructor). Safetensors `data_offsets` uses `TryGetUInt64`.
- **R-25** - `RcDecoder.Generate`, `TokenStepSession.CommitCore`, and the Desktop Direct Prompt loop decode the full token sequence per step instead of concatenating per-token pieces, so UTF-8 characters split across tokens stay intact. New smoke test `Token step session: text stays valid when a UTF-8 character is split across tokens`.
- **R-26** - Desktop `TestHarness` now rejects NaN in `AssertEqual`, has a relative-tolerance overload, and runs each test under a watchdog that exits the process on a hang (also in the smoke runner; `OPEN_LRD_TEST_TIMEOUT_SECONDS` overrides). All 144 test call sites of `ExecuteAsync().GetAwaiter().GetResult()` on commands were migrated to `ExecuteOrThrow()`, which rethrows `ExecutionException`. Standalone runners print the exception type and stack trace. Bench modes print a no-assertions banner (their exit code is still 0).
- **R-27** - the final GCIDE store write now happens after the presentation pass and the cross-link pass, so both are persisted; the final manifest records `CrossLinkApplied` and `GcideFullImportFacade.Verify` fails when the links are missing; resume compares the de-duplicated definition list and a new `EntrySampleSha256` pin. Not done: recovery from a store-without-manifest checkpoint.
- **R-28** - `Decoder.clogits` is vocabulary-sized; the full-vocabulary ordering uses a native keyed sort with an explicit tie-run pass so the documented tie order is exact. The heap-based partial selection was not done (the full rank array is part of the public distribution contract), so the per-step sort remains O(V log V).
- **R-29** - `ExpressionParser.BuildLet` checks each substitution's projected AST size before running it. New test: exponential let chains are rejected with a managed exception.
- **R-30** - `TryCloseLiveReasoningSession` closes immediately when no step holds the session lock; teardown defers to a background close otherwise, and a `liveViewClosed` guard drops late replies so the view state cannot resurrect. `trustScope` is disposed on setup failure paths, and the visualizer index builds outside `visualizerIndexSync`.
- **R-31** - `PrefixCache` disk writes are temp-file plus rename, and a byte budget (`DefaultMaximumDiskBytes`, 1 GiB) evicts the oldest `.kvb` files beyond it.
- **R-32** - `CMin`/`CMax` are bounded to `[1e-150, 1e150]` at config and construction, and geometric topologies use a spatial-hash radius search with the same exact pair set as brute force plus a 2M edge cap. New test compares grid pairs against a brute-force count from the retained layout. Not done: reuse of the Crank-Nicolson/N-body scratch buffers.
- **R-33** - stable quadratic roots (real and complex), exact `BigInteger` combinations/permutations with range checks, double accumulators in float statistics, zero-variance R^2, adjusted R^2 denominator validation, Kahan-stable Heron, an explicit stack for factorization, sign-preserving overflow in `RelativeDifference`, NaN short-circuit in adaptive Simpson, and the `int.MaxValue` interval guard.
- **R-34** - `eng/verify.ps1` and `eng/verify.sh` chain the build, smoke suite, scale gate (skippable), Windows Desktop tests, and the three standalone runners, aborting on the first failure.

## Verification

- Build: `dotnet build OPEN-LRD.slnx` (Windows) or with `-p:EnableWindowsTargeting=true` elsewhere; expect 0 warnings / 0 errors.
- Smoke suite: `dotnet run --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj` (record the printed count; baseline 667 passed at audit time).
- Scale gate: `dotnet run --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj -- --scale-gate`.
- Desktop (Windows/STA): `dotnet run --project OPEN-LRD.Desktop/Tests/OPEN-LRD.Desktop.Tests.csproj`.
- Standalone: `dotnet run --project OPEN-LRD.ModelFormats.Tests/OPEN-LRD.ModelFormats.Tests.csproj`, `tools/ModelInspector.Tests`, `tools/HardInspector.Tests`.
- Each R item lands with its tests; run the full suite after each group.
