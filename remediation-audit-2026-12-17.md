# Remediation plan - full-project audit 2026-12-17

Extension of `Remediation.md` after R-18. Source: the 2026-12-17 audit of HEAD `981048a`.
Severity legend matches `Remediation.md`: Critical / High / Medium / Low.
Verified baseline at audit time: forced rebuild + smoke suite `667 passed, 0 failed`; Release solution build 0 warnings, 0 errors.

## High-severity wave (implement first)

### R-19: Serialize model inference and cancel runs when their window closes

- **Severity**: High
- **Location**: `OPEN-LRD.Desktop/Services/CoreEngineService.cs:203-226` (`BeginModelInference`/`EndModelInference`), `:1702` (`RunRcInferenceAsync`), `:1936` (`RunDirectPromptAsync`), `:2181-2262` (live-session lock), `OPEN-LRD.Desktop/ViewModels/Workbench/RcReasoningViewModel.cs:361-365`, `OPEN-LRD.Desktop/ViewModels/Workbench/DirectPromptViewModel.cs:202-206`, `:246`.
- **Problem**: `BeginModelInference` only increments `activeInferenceUsers`; it never excludes a second inference user. RC and Direct Prompt each check only their own VM `IsBusy`, and both capture the same `loadedDecoder` (`PagedKvSequence` + `Decoder` are documented not thread-safe). Two concurrent runs race on the KV cache (corrupted output, index errors, hangs). Closing the Workbench mid-run leaves the command running invisibly with `activeInferenceUsers > 0`, so the next window cannot unload the model.
- **Fix**:
  - Add one engine-level gate: `private readonly SemaphoreSlim inferenceGate = new(1, 1);`. Acquire it with the run's `CancellationToken` before touching the decoder (the run already executes inside `Task.Run`, so a synchronous `Wait(token)` is acceptable; or make the acquisition awaitable at the top of the async service method). Release in the matching `finally`, together with `EndModelInference`.
  - Keep the existing live-session / maintenance exclusions on top of the gate.
  - In `RcReasoningViewModel.Dispose` and `DirectPromptViewModel.Dispose`, keep references to the running `AsyncRelayCommand`s and call `Cancel()` (and best-effort wait) before unsubscribing.
  - Add `engineService.HasActiveLiveReasoningSession` to the `CanExecute` of Unload/Attach/Detach LoRA so they disable instead of throwing into the global handler.
- **Tests to add** (`OPEN-LRD.Desktop/Tests`):
  - Two concurrent inference calls against one real core/decoder both complete correctly and never overlap (assert via a flag/observed serialization, not timing).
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
  - Keep pruning before addition, but now with valid weights; alternatively move pruning after `AddCorrelatedShortcuts`. Add an invariant comment.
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
  - After computing the antiderivative, probe the integrand at ~64 points strictly inside `(lower, upper)` (and just inside both endpoints). If any sample is non-finite (or the antiderivative is non-finite), fall back to `NumericIntegral`.
  - If the numeric result is also non-finite, return `double.NaN` and document the divergence result instead of returning a wrong finite value.
- **Tests to add** (`MathCoverage`/`Math_3` tests):
  - `∫₋₁¹ x⁻²` is not −2: returns NaN (documented divergence) or a non-finite numeric value.
  - `∫₀¹ 1/√x` ≈ 2 if the numeric path handles the endpoint singularity; otherwise documented.
  - `∫₀¹ x²` = 1/3 and `∫₀^π sin x` = 2 unchanged (exact symbolic path still used).
- **Acceptance**: No finite symbolic answer is returned across an interior pole; pole-free results are unchanged.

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

## Verification

- Build: `dotnet build OPEN-LRD.slnx` (Windows) or with `-p:EnableWindowsTargeting=true` elsewhere; expect 0 warnings / 0 errors.
- Smoke suite: `dotnet run --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj` (record the printed count; baseline 667 passed at audit time).
- Scale gate: `dotnet run --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj -- --scale-gate`.
- Desktop (Windows/STA): `dotnet run --project OPEN-LRD.Desktop/Tests/OPEN-LRD.Desktop.Tests.csproj`.
- Standalone: `dotnet run --project OPEN-LRD.ModelFormats.Tests/OPEN-LRD.ModelFormats.Tests.csproj`, `tools/ModelInspector.Tests`, `tools/HardInspector.Tests`.
- Each R item lands with its tests; run the full suite after each group.
