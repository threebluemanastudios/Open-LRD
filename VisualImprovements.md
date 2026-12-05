# Visual Improvements: Real 0–100% Progress Indicators

## Goal

Replace every indeterminate Tools, Visualizer, and Workbench progress bar with a real,
monotonic **0–100%** indicator. Thread progress through the core store, model-load, and
snapshot APIs rather than simulating progress with timers.

## Non-goals

- No store-format changes.
- No UI redesign beyond replacing indeterminate progress behavior with determinate bars.
- No fabricated percentages; each reported value should correspond to a completed stage,
  partition, or record-count milestone.

## Progress model

Add an internal core progress record:

```csharp
internal readonly record struct DiskStoreProgress(int Percent, string Stage);
```

- Percent is clamped to `[0, 100]` and must be monotonic within an operation.
- Core reports stage, partition, and record-count milestones.
- Desktop maps it to a public `StoreOperationProgressDto` for ViewModels.
- Callbacks are throttled to at most ~1% or ~250 ms so the dispatcher is not flooded.

## Core instrumentation

Add optional `IProgress<DiskStoreProgress>?` parameters to the store paths:

- `PartitionedBinaryStore.Create` and `WritePartition`
- `PartitionedBinaryStore.Open` / `OpenAndValidate`
- `PartitionedBinaryStore.Validate`
- `LRD_Core.StreamTrustedDictionariesToDisk`
- `LRD_Core.StreamTrustedDictionariesFromDisk` (replace and merge paths)
- `LRD_Core.MaterializeDiskStore`
- `LRD_Core.BuildPagedIndexesAndGraph`
- `LRD_Core.LoadMaterializedObjects`
- `LRD_Core.ValidateDiskStoreContents`
- `LRD_Core.UpgradeLegacyDiskStore`

Suggested milestone ranges:

| Operation | Progress reporting |
|---|---|
| Export / flush / compact | materialize 0–20%, serialize/write partitions 20–90%, validate 90–100% |
| Import (replace) | open/validate 0–15%, partition contents 15–35%, paged indexes 35–65%, materialize 65–90%, install/recalculate 90–100% |
| Import (merge) | open/validate 0–10%, validate contents 10–30%, base staging 30–50%, merge 50–75%, materialize/recalculate 75–95%, install 100% |
| Open paged store | hash/index validation 0–25%, partition indexes 25–85%, presentation/layout 85–100% |
| Materialize | paged indexes 0–40%, load boxes/nodes 40–85%, presentation recalculation 85–100% |
| Validate | one pass over partition record counts, reported per partition |
| Upgrade v1 | materialize 0–30%, rewrite partitions 30–90%, validate 90–100% |

No partition or store format changes are required.

### Reporting cadence

- Report partition boundaries explicitly.
- Inside large partitions, report at most every 1% or every ~250 ms, whichever is less frequent.
- Always report `100` after the final validation/install step.
- Never report a lower percentage after a higher one; use a monotonic reporter wrapper.

## Desktop service and UI

Extend `ICoreEngineService` store methods with an optional progress parameter:

- `StreamCheckpointsAsync`
- `ImportCheckpointAsync`
- `OpenDiskStoreAsync`
- `MaterializeDiskStoreAsync`
- `FlushDiskStoreAsync`
- `CompactDiskStoreAsync`
- `ValidateDiskStoreAsync`
- `UpgradeLegacyStoreAsync`

`CoreEngineService` wraps the core callback into `StoreOperationProgressDto`.

`CheckpointViewModel`:

- Consume progress into `OperationProgressPercent` and `OperationStatus`.
- Remove indeterminate behavior; always use determinate `Value`.
- Keep the status text for the current stage.
- Ensure completion sets `100%`; failures leave the last completed percentage visible until
  the operation status is replaced.

## Visualizer snapshot progress

The snapshot builder is already in `CoreEngineService`, so this can be fully measured
without new core plumbing.

Add `VisualizerSnapshotProgressDto(Percent, Status)` and an optional progress parameter
to `BuildGraphSnapshotAsync`:

- 2% start
- 15% presentations fetched
- 35% derivations built
- 45% layout calculated
- 45–75% node conversion
- 75–90% trusted links
- 90–95% staged links
- 100% complete

`VisualizerViewModel` exposes `SnapshotProgressPercent` and `SnapshotProgressStatus`.
Remove `IsIndeterminate="True"` from the busy overlay and bind the bar to the percentage.
The initial open and manual **Refresh Graph** both use the same path.

## Tools import and cross-link

Use phase-weighted monotonic percentages:

- `.a12` vocabulary import:
  - Provenance 5%
  - Symbols 5%
  - Tokens 45%
  - Merges 45%
- GCIDE cross-link:
  - Indexing 40%
  - Lexical links 30%
  - Subword links 30%

Remove the indeterminate fallback. Start at 0% and set 100% only on success.
The phase weights should be constants/helpers in the ViewModels, not repeated XAML math.

## Workbench `.a12` load and vocabulary sync

The Workbench `RcReasoningViewModel` currently reports only text while
`LoadModelWeightsAsync` reads and verifies the model and while the optional
`AutoSyncVocabularyToGraphOnLoad` path imports vocabulary/BPE merges. Add a single
determinate progress bar for the combined load/sync operation in the RcReasoning tab.

### Model load progress

Add an optional `IProgress<A12ModelLoadProgressDto>?` to
`ICoreEngineService.LoadModelWeightsAsync` and thread it into `WeightFile.Read` via an
internal core progress callback.

Suggested stages for `WeightFile.Read`:

| Stage | Progress |
|---|---:|
| Start | 0% |
| SHA-256 trailer verification | 2–12% |
| Header parse/config/vocabulary/table validation | 12–25% |
| Tensor payload read/dequantize | 25–92% |
| Tokenizer/DecoderWeights construction | 92–98% |
| Model installation and state notification | 98–100% |

- Report tensor progress by completed payload bytes or tensor count, not per scalar.
- Throttle to at most ~1% or ~250 ms.
- `WeightFile.ReadHeaderAndVocab` can continue without progress; only the full model load
  used by the Workbench needs the callback.

### Vocabulary auto-sync progress

Reuse the phase-weighted `.a12` vocabulary progress from the Tools plan:

- Provenance 5%
- Symbols 5%
- Tokens 45%
- Merges 45%

When auto-sync is enabled, present the operation as one combined run:

- Model load: 0–60%
- Vocabulary/BPE sync: 60–100%

When auto-sync is disabled, the model load alone maps to 0–100%.
The manual **Import .a12 Vocab & Merges** command uses the same vocabulary mapping with
0–100%.

### Workbench ViewModel and XAML

`RcReasoningViewModel`:

- Add `OperationProgressPercent` and `OperationStatus`.
- Set `0` at the start of load/import, map both load and sync callbacks monotonically, and
  set `100` only after the whole requested operation completes.
- Update the status line with the current stage (SHA verification, tensor loading,
  vocabulary phases, final installation).
- Preserve cancellation semantics; a cancelled auto-sync should leave the loaded model in
  place and report the completed graph additions as it does today.
- Remove any indeterminate progress behavior from this tab.

`NlpWorkbenchWindow.xaml`:

- Add a determinate progress bar beneath the `.a12 Weights` load/import buttons.
- Bind it to `OperationProgressPercent`; bind the stage text to `OperationStatus` or the
  existing `StatusMessage`.
- Show it while model load or vocabulary sync is active and hide it when idle.
- Keep the existing Cancellation buttons enabled/disabled through the existing `IsBusy`
  command predicates.

## Tests

- Core smoke: temporary store export/open/materialize/validate emits non-decreasing
  progress and ends at 100%.
- Core smoke: `WeightFile.Read` (or a small test seam) emits non-decreasing model-load
  progress and ends at 100%.
- Desktop mocks: accept and invoke progress callbacks for every extended service method.
- Tools tests: phase transitions stay monotonic and finish at 100%.
- Visualizer tests: snapshot progress reaches 100%; mock reports stages.
- Checkpoint tests: each operation reports start and completion percentages.
- Workbench tests: combined load + auto-sync stays monotonic, maps the 60/40 split
  correctly, reaches 100%, and handles load-only/manual-sync paths separately.
- Compile-check WPF on WSL; run Windows Desktop tests through `dotnet.exe`.
- Run Release solution build, smoke **510/512**, and the Windows Desktop suite.

## Risks and decisions

- Merge-path progress is the most complex because validation, staging, merge, materialize,
  and recalculation are separate phases; coarse stage boundaries are acceptable there.
- Core reports while holding graph synchronization; progress callbacks must be asynchronous
  (`Progress<T>`) and must not call back into core.
- Do not report per record without throttling; large stores would flood the dispatcher again.
- Percent resolution inside a single partition is limited unless record counts are
  precomputed; partition/stage-level reporting is still real progress and avoids
  indeterminate bars.
- No progress callback should extend an operation’s lifetime or change cancellation semantics.
