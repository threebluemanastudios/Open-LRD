# OPEN-LRD.Desktop: Strict MVVM WPF Architecture & Implementation Plan

## 1. Executive Summary & Architectural Mandates

`OPEN-LRD.Desktop` is a dedicated .NET 10 WPF desktop application providing the graphical interface for the rebuilt `OPEN-LRD` knowledge graph, partitioned v4 binary store, `LinkLearning` path-search/feedback engine, computational `Skills` dispatcher, local `RcDecoder` transformer runtime, and 3D presentation engine.

### Core Mandates
1. **Strict Project Decoupling**: `OPEN-LRD.Desktop` (`net10.0-windows`) references `OPEN-LRD.csproj` (`net10.0`, UI-free class library) strictly as the domain/engine library through `ICoreEngineService`. Legacy WPF entry-point files were removed from Core; the Desktop application owns WPF startup and the `--sim` headless entry behavior.
2. **Zero Business Logic in Code-Behind**: Window `.xaml.cs` files contain only `InitializeComponent()` (and optional `DataContext` constructor assignment). Complex 3D viewport rendering, camera physics, raycast hit-testing, and 2D label projection are encapsulated in a reusable View-layer control (`Views/Controls/Graph3DControl.cs`) driven exclusively through `DependencyProperty` bindings and `ICommand` invocations.
3. **100% UI-Free ViewModels**: ViewModels contain **zero** references to `System.Windows`, `System.Windows.Controls`, or `System.Windows.Media`. Command requery integration with WPF's `CommandManager` is bridged via an optional static `CommandRequeryHook` registered at startup in `App.xaml.cs`.
4. **Zero External NuGet Packages**: Pure C# .NET 10 implementation across MVVM primitives, dark-theme `ControlTemplate`s, 3D mesh builders, and the test runner.

---

## 2. Solution & Directory Structure

```
OPEN-LRD.slnx
├── OPEN-LRD/                                         # Core Engine, Foundations, Skills, Reasoning, Persistence
├── OPEN-LRD.SmokeTests/                              # Cross-platform Engine Smoke Suite (437 passed)
└── OPEN-LRD.Desktop/                                 # Dedicated WPF Desktop UI (net10.0-windows)
    ├── OPEN-LRD.Desktop.csproj                       # Copies Config/output-gate.json to output directory
    ├── App.xaml / App.xaml.cs                        # Dark theme ControlTemplates, DI bootstrap, exception guard
    ├── Mvvm/
    │   ├── ObservableObject.cs                       # INotifyPropertyChanged & INotifyPropertyChanging
    │   ├── CommandRequeryHook.cs                     # Decoupled requery bridge (pure C# in tests, CommandManager in WPF)
    │   ├── RelayCommand.cs                           # Synchronous ICommand & RelayCommand<T>
    │   ├── AsyncRelayCommand.cs                      # Async ICommand with CancellationToken, IsRunning & CancelCommand
    │   └── EventToCommand.cs                         # Attached behavior routing UI events to ICommand
    ├── Services/
    │   ├── ICoreEngineService.cs / CoreEngineService.cs
    │   ├── IDialogService.cs
    │   ├── IDispatcherService.cs
    │   ├── INavigationService.cs
    │   └── WpfServices.cs                            # WpfDialogService, WpfDispatcherService, WpfNavigationService
    ├── Models/
    │   └── EngineModels.cs                           # Immutable DTOs for Core telemetry, Tools, Workbench, Visualizer
    ├── Converters/
    │   └── Converters.cs                             # BoolToVisibility, NullToVisibility, TrustToColor, RgbToBrush
    ├── ViewModels/
    │   ├── MainViewModel.cs                          # Core init (auto OutputGate SHA-256 + fallback toggle), telemetry
    │   ├── Tools/
    │   │   ├── ToolsViewModel.cs
    │   │   ├── TopicSelectionViewModel.cs            # Provenance SourceBox & GroupBox / Node selection
    │   │   ├── FileImportViewModel.cs                # Tool_1 + ConversationCodec chunked file staging (Untrusted default)
    │   │   ├── DirectIngestionViewModel.cs           # Multi-sentence Foundation staging (Untrusted default) & conversation reg
    │   │   ├── StagingReviewViewModel.cs             # Untrusted box inspector, Sense/Usage builder & prevalidated promotion
    │   │   ├── CheckpointViewModel.cs                # v4 Store stream, merge/replace import, page, materialize, compact
    │   │   └── StatusLogViewModel.cs                 # Timestamped run log with clear & file export
    │   ├── Workbench/
    │   │   ├── NlpWorkbenchViewModel.cs              # Orchestrates all 4 Workbench tabs & live streaming trace
    │   │   ├── GraphExplorerViewModel.cs             # Node search, link creation, LinkLearning Yen path search & feedback
    │   │   ├── SkillsRunnerViewModel.cs              # ExpressionParser/SymbolicSkills & MathFunctionDispatcher runner
    │   │   ├── RcReasoningViewModel.cs               # Strictly RcDecoder-only (.a12/.lora, I_R/I_S streaming, StageRcAnswer)
    │   │   ├── DirectPromptViewModel.cs              # Tab 4: Direct Single-Turn general prompts with batched prefill & streaming
    │   │   ├── CandidateRankingViewModel.cs          # Confidence-filtered path/candidate table
    │   │   └── SessionHistoryViewModel.cs            # Live-updating RcSession / Direct turn inspector
    │   └── Visualizer/
    │       ├── VisualizerViewModel.cs                # Snapshot state, Node & Link parameter search, 3-slider View Settings
    │       └── NodeInspectorViewModel.cs             # Unified Node OR Link inspector state
    ├── Views/
    │   ├── Controls/
    │   │   └── Graph3DControl.cs                     # Strict-MVVM Viewport3D host: batched meshes, fly camera, 2D labels, picking
    │   ├── MainWindow.xaml / .cs
    │   ├── ToolsWindow.xaml / .cs
    │   ├── NlpWorkbenchWindow.xaml / .cs
    │   └── VisualizerWindow.xaml / .cs
    └── Tests/
        ├── OPEN-LRD.Desktop.Tests.csproj             # Automated ViewModel, Core-Integration & STA UI Test Runner
        ├── Program.cs
        ├── TestHarness.cs
        ├── Mocks/                                    # MockCoreEngineService, MockDialogService, MockNavigationService, ImmediateDispatcher
        ├── MvvmTests/                                # ObservableObject, RelayCommand, AsyncRelayCommand, EventToCommand tests
        ├── MainViewModelTests.cs                     # OutputGate auto-verify + un-gated fallback, lifecycle, navigation
        ├── ToolsViewModelTests.cs                    # Provenance, file/direct ingestion, cancellation, GCIDE, v4 checkpoints
        ├── WorkbenchViewModelTests.cs                # Graph/LinkLearning, Expressions/Skills, RcDecoder & OutputGate blocks
        ├── VisualizerViewModelTests.cs               # Node & Link parameter search + not-found feedback, 3-slider view settings
        ├── CoreEngineServiceIntegrationTests.cs      # Real LRD_Core end-to-end service verification
        └── WindowLifecycleTests.cs                   # STA window rendering & Graph3DControl lifecycle verification
```

---

## 3. Rebuilt-Core Module Specifications

### 3.1 Module 1: Launcher Shell (`MainWindow`)
- **`OutputGate` Auto-Verification with Fallback Toggle**:
  - Copies `Config/output-gate.json` next to `OPEN-LRD.Desktop.exe`.
  - `EnableOutputGate` (`bool`, default `true`): When enabled, `LaunchCoreCommand` computes/verifies the SHA-256 of `output-gate.json` and calls `LRD_Core.InitializeCore(sha256)` so `OutputGateLoaded == true` by default. Unchecking the toggle allows explicit fallback to un-gated `LRD_Core.InitializeCore()`.
- **Telemetry**: Displays `GraphEpoch`, `TrustedNodeCount`, `UntrustedNodeCount`, `TrustedLinkCount`, `StorageMode` (`In-Memory Mutable`, `Disk-Paged Read-Only`, `Legacy v1 Read-Only`), `OutputGateStatus`, and `LoadedModelStatus`.

### 3.2 Module 2: Tools, Staging & Promotion (`ToolsWindow`)
- **Provenance Attribution (`TopicSelectionViewModel`)**: Selects real `LRD_Core` `SourceBox` (`Dictionary`, `User`, `Import`, `Unknown`, or explicit GUID/New Source) and `GroupBox` (`TextBox`, `FileLoad`, or custom group) rather than obsolete v1.0 `OntologyTypes`.
- **File Ingestion (Untrusted-by-Default)**: Reads files via `Tool_1.ReadFileToCharGridDocument` and `ConversationCodec`, enforces `MaxFileMb` and `MaxChunks`, auto-detects or overrides format (`Auto-Detect`, `Plain Text`, `CSV`, `JSON`, `XML`), registers `ConversationText`/`ConversationSymbolic` in `LRD_Core`, and stages lexical `SymbolBox`/`WordBox`/`SentenceBox` hierarchies as **Untrusted** with real `IProgress<ImportProgressDto>` updates and cooperative mid-import `CancelCommand`.
- **Direct Text Ingestion (Untrusted-by-Default)**: Splits sentences, stages lexical subgraphs as **Untrusted** via `ConversationCodec.StageText` into `LRD_Core` (updating untrusted node counts), registers `ConversationText`/`ConversationSymbolic`, and supports `Dry Run` preview and `Clear`.
- **Untrusted Staging & Promotion Tab (`StagingReviewViewModel`)**:
  - **Untrusted Box Browser**: Inspect and filter untrusted `SentenceBox`, `WordBox`, and `SymbolBox` items with reconstructed text, current `SenseID`, `UsageID`, `PartOfSpeech`, and promotion-readiness diagnostics (identifying placeholder `DefaultSenseId`, `DefaultUsageId`, or `PartOfSpeech.Unknown`).
  - **`SenseBox` & `UsageBox` Builder / Calculator**: Browse existing trusted `SenseBox`/`UsageBox` items, compute `AverageWordPosition`, `AverageSentencePosition`, and `AverageSpread` from staged/trusted occurrences via `CalculateStagedSenseMetrics`, refine values manually if needed, and register new trusted `SenseBox` and `UsageBox` instances.
  - **Token Classification & Atomic Promotion**: Inspect member `WordBox`es and `SymbolBox`es of a staged `SentenceBox`; pre-suggest non-lexical classes (`Whitespace` for whitespace runs, `Punctuation` for sentence structure punctuation, `Value` for numeric literals, reserving `Function` for mathematical function representations) across the expanded 17-member `PartOfSpeech` enum (`Noun`, `Verb`, `Adjective`, `Adverb`, `Pronoun`, `Preposition`, `Conjunction`, `Interjection`, `Function`, `Value`, `Unknown`, `Whitespace`, `Image`, `Audio`, `Video`, `Model`, `Punctuation`). Apply edits to unfrozen untrusted boxes and execute `ResolveOrPromoteUntrustedSentenceSubgraph` + `AddSentenceToTrustedGroup` to wire complete `Source` $\rightarrow$ `Group` $\rightarrow$ `Sentence` $\rightarrow$ `Word` $\rightarrow$ `Symbol` structural `NodeLink`s.
- **Deferred Core Hook — GCIDE Lexicon Import**: Deferred (`GcideEntryReader` / GCIDE import is future planned core work in `CurrentPlan_2.md`, not part of this pass).
- **Checkpoints & Store (Format v4)**: Supports `StreamCheckpointsAsync` (Export), `ImportCheckpointAsync` (`Replace` vs `Merge` with `BaseWins`/`IncomingWins`), `OpenDiskStoreAsync` (paged read-only), `MaterializeDiskStoreAsync`, `FlushDiskStoreAsync`, `CompactDiskStoreAsync`, `ValidateDiskStoreAsync`, `UpgradeLegacyStoreAsync`, and 16-partition diagnostics.

### 3.3 Module 3: Reasoning, Graph & Skills Workbench (`NlpWorkbenchWindow`)
Includes four operational tabs:
1. **Graph & `LinkLearning` Explorer (Tab 1)**:
   - Search trusted/untrusted nodes, inspect foundation summaries, and assert typed semantic/reasoning links (`Synonym`, `Antonym`, `IsA`, `PartOf`, `Causes`, `Implies`, `EvaluatesWithFunction`, `Custom`).
   - Run `LRD_Core.FindBestLinkPath(sourceId, targetId, LinkLearningOptions)` (Yen's hop-bounded search, up to 16 top paths with `Score`, `Confidence`, `TotalCost`, `Hops`, and `Truncated` flag).
   - Run `LRD_Core.ApplyOutcomeFeedback(sourceId, targetId, outcome, learningRate, options)` and display `PriorLoss` $\rightarrow$ `PostLoss`, updated assertion weights, and `LinkCost` penalties.
2. **Expressions & `MathFunctionDispatcher` Skills Runner (Tab 2)**:
   - Symbolic evaluator (`Evaluate`, `Simplify`, `Expand`, `Factor`, `Differentiate`, `Integrate` via `ExpressionParser` and `SymbolicSkills`).
   - Searchable catalog of all registered `MathFunctionDispatcher.GetFunctionCapabilities()` functions; dynamic parameter entry, verified `FunctionBox` dispatch (`DispatchVerified` provenance), and staging/promoting `FunctionBox` into `LRD_Core`.
3. **Local Reasoning (`RcDecoder`) & `RcSession` Viewer (Tab 3 — Strictly `RcDecoder`-Only)**:
   - Load/unload `.a12` quantized model (`WeightFile.Read` into a paged `Decoder` over `KvBlockPool`) and attach/detach `.lora` adapter (`LoraAdapter`). Note: `.a12` weights (3.8B int8 parameters) and BPE subword merges (200k tokens) reside in flat SIMD inference arrays by design rather than `LRD_Core` graph nodes; RC outputs enter the graph when staged via `StageRcAnswer`.
   - Trims and normalizes problem input before rendering `I_R`/`I_S`, uses `Decoder.PrefillBatched` whenever no LoRA adapter is attached, and streams live prefill status, partial decoded tokens, and each completed turn immediately into the Workbench trace and `Session & RC Turn History` table.
   - **Dual Core Knowledge Grounding**:
     1. *Pre-Turn Retrieval Grounding (`KnowledgeRetriever`)*: Opt-in toggle (`Ground with Core Knowledge` + `Include Untrusted Staged Text`) injecting bounded, trust-labeled (`[TRUSTED]` vs. `[UNTRUSTED/STAGED]`) `SentenceBox`, `SourceBox`/`GroupBox`, `ConversationText`, and `NodeLink` path context into `{problem}`.
     2. *Mid-Run `<tool_call>` Lookup Skills (`KnowledgeSkills` + `ToolRunner`)*: Opt-in toggle (`Enable Knowledge & Math Tools (<tool_call>)`) verifying `Config/tool-allowlist.json` via SHA-256, passing `ToolRunner` to `RcDecoder`, and appending `<tool_call>` instructions for `KnowledgeSkills.*`, `SymbolicSkills.*`, and `SimSkills.*` so RC turns can actively query graph/box data mid-run.
4. **Direct Single-Turn General Prompts (Tab 4)**:
   - Shares the loaded `.a12` paged `Decoder` & `.lora` state without wrapping prompts in the `RcPrompts.Paper` math template.
   - Trims input, supports optional ChatML framing (`<|im_start|>user...<|im_end|>\n<|im_start|>assistant\n`), uses `Decoder.PrefillBatched` when no LoRA is attached, enforces `OutputGate` on every token, stops cleanly on `<|im_end|>`/`EOS`, streams tokens live, and supports opt-in pre-turn `KnowledgeRetriever` context grounding.

### 3.4 Module 4: Native 3D Graph Visualizer (`VisualizerWindow`)
- **Split Layout**:
  - **Top Toolbar**: `Refresh Graph`, `Frame All (F)`, `Reset View (R)`, `Toggle Labels (L)`, `Help (?)`, status/truncation indicator, `Close (Esc)`.
   - **Left 3D Viewport (`Graph3DControl`)**: Renders pre-calculated `NodeRepresentation` positions, RGB colors, and sizes ($[0.6, 2.0]$) plus `NodeLink` edges using frozen batched `MeshGeometry3D` models scaled uniformly by `MeshScale` (`ScaleTransform3D`). Structural links retain a distinct provenance color; other links are color-batched by `RelationType`. An opt-in overlay renders virtual layout spokes, sphere wireframes, and the core anchor without creating graph nodes or solid sphere geometry. Includes `CompositionTarget.Rendering` 60 FPS fly/orbit camera (`WASD`, `E`/`Q`, `Shift` boost, right-click mouse look, scroll wheel, `Alt` orbit), 3D raycast picking for nodes and links, selection/hover wire/cube highlights, and a decluttered `OnRender` 2D label overlay.
  - **Right Side Panel (Tabbed)**:
    1. **Search & Inspect Tab**:
       - **Parameter Type Dropdown** covering both Node and Link parameters:
          - *Node Parameters*: `Node: Node ID (GUID)`, `Node: Target ID (GUID)`, `Node: Label`, `Node: Target Kind`, `Node: Trust State (Trusted/Untrusted)`, `Node: Class` (the derived dominant relation class).
         - *Link Parameters*: `Link: Assertion ID (GUID)`, `Link: Source Node ID (GUID)`, `Link: Target Node ID (GUID)`, `Link: Relation Type`, `Link: Label`, `Link: Origin`, `Link: Author`.
       - **Search TextBox + Search Button + Match List**: Selects and optionally frames any matching Node or Link for inspection without clicking in 3D. Displays clear, explicit feedback (`SearchFeedbackMessage` / warning badge) whenever the requested Node or Link cannot be found.
       - **Unified Inspector**: Displays complete metadata for the currently selected Node **or** Link, with `Center View` and `Clear Selection` commands.
    2. **View Settings Tab**:
       - Since node positions, colors, and sizes are pre-calculated and stored in `LRD_Core`, **the only sliders in View Settings are**:
         1. **Movement Speed** (`MovementSpeed`: $0.1\times$ – $5.0\times$)
         2. **Rotation Speed** (`RotationSpeed`: $0.1\times$ – $5.0\times$)
         3. **Mesh Scale** (`MeshScale`: $0.1\times$ – $5.0\times$, scaling the entire 3D graph mesh)
        - Accompanied by read-only Graph Metrics, Label Mode selector (`Focused` vs `All Visible`), `Show Layout Spokes & Virtual Spheres` checkbox (opt-in, default off; reset restores off), `Show Staged Containment Links` checkbox (visual-only `Untrusted Sentence` $\rightarrow$ `Word` $\rightarrow$ `Symbol` preview edges), Mouse Axis Inversion checkboxes (`Invert Horizontal Yaw`, `Invert Vertical Pitch`), and `Reset View Settings`. Core `NodeWeightBias` and `NeighborPositionBias` intentionally remain core-only with no Desktop controls.

---

## 4. Implementation Roadmap & Live Progress Tracker

- **[Done] Step 1: Plan Revision & MVVM Foundation Hardening**
  - [x] Audit `New_UI_Plan.md` against rebuilt `OPEN-LRD` core and confirm design decisions.
  - [x] Add `CommandRequeryHook` to decouple `RelayCommand`/`AsyncRelayCommand` from WPF `CommandManager`.
  - [x] Fix `EventToCommand.cs` closure reflection defect.
  - [x] Configure `OPEN-LRD.Desktop.csproj` to copy `Config/output-gate.json`, `sim-skills.json`, and `tool-allowlist.json` to output directory.

- **[Done] Step 2: Real `CoreEngineService` & Domain DTOs**
  - [x] Implement `OutputGate` auto-SHA256 verification and fallback init in `CoreEngineService`.
  - [x] Implement real `ConversationCodec` file/direct text ingestion and v4 store operations (`Import`, `Merge`, `Flush`, `Compact`, `Validate`, `Upgrade`).
  - [x] Implement `LinkLearning` path search & feedback, `ExpressionParser` / `MathFunctionDispatcher` execution, and `RcDecoder` + `.a12`/`.lora` model management.
  - [x] Implement complete Node & Link snapshot extraction (real `TargetKind`, `IsTrusted`, `AssertionId`, `Origin`, `Author`, `LinkCost`, derived trust/summaries).

- **[Done] Step 3: Module 1 – Launcher Shell (`MainWindow`)**
  - [x] Update `MainViewModel` & `MainWindow.xaml` with `EnableOutputGate` toggle, `StorageMode`, and `LoadedModelStatus`.

- **[Done] Step 4: Module 2 – Tools & Ingestion (`ToolsWindow`)**
  - [x] Update `TopicSelectionViewModel`, `FileImportViewModel`, `DirectIngestionViewModel`, `CheckpointViewModel`, and `ToolsWindow.xaml` (GCIDE deferred per `CurrentPlan_2.md`).

- **[Done] Step 5: Module 3 – Reasoning, Graph & Skills Workbench (`NlpWorkbenchWindow`)**
  - [x] Implement `GraphExplorerViewModel`, `SkillsRunnerViewModel`, `RcReasoningViewModel` (Tab 3: strictly `RcDecoder`-only with trimmed input, `PrefillBatched`, and live streaming), `DirectPromptViewModel` (Tab 4: Direct Single-Turn general prompts), `NlpWorkbenchViewModel`, and `NlpWorkbenchWindow.xaml`.

- **[Done] Step 6: Module 4 – 3D Graph Visualizer (`VisualizerWindow` & `Graph3DControl`)**
  - [x] Implement `VisualizerViewModel` & `NodeInspectorViewModel` with Node/Link parameter dropdown search, not-found feedback, and strict 3-slider View Settings (`MovementSpeed`, `RotationSpeed`, `MeshScale`).
  - [x] Implement `Graph3DControl` (batched frozen 3D meshes, `ScaleTransform3D`, fly/orbit camera, 3D raycast picking, 2D projected label overlay) and split-panel `VisualizerWindow.xaml`.

- **[Done] Step 6 Follow-up: NodeReps Visual Integration & Core Library Decoupling**
  - [x] Convert `OPEN-LRD.csproj` to a UI-free `net10.0` class library, remove legacy WPF entry-point files, and preserve `--sim` through `OPEN-LRD.Desktop`.
  - [x] Expose isolated virtual layout buckets, sphere bounds, core anchor, and per-node bucket assignments through `CoreEngineService` DTOs.
  - [x] Rename visualizer `DominantRelation` terminology to `Class`, use stored core sizes without renderer clamping, and color non-structural links by relation.
  - [x] Add the default-off `Show Layout Spokes & Virtual Spheres` View Settings checkbox and frozen wireframe overlay; keep layout biases core-only and retain exactly 3 sliders.
  - [x] Build derivation snapshots once per search/visualizer request rather than once per node.

- **[Done] Step 7: Comprehensive Unit, Integration & STA Verification (Pass 1)**
  - [x] Expand `OPEN-LRD.Desktop.Tests` across all ViewModels, `EventToCommand`, real `CoreEngineService` integration (`PrefillBatched`, LoRA fallback, live streaming, Tab 4 direct prompt), visualizer Class/layout snapshot mapping, and STA `Graph3DControl` + Window lifecycle/overlay tests: **48 passed, 0 failed**.
  - [x] Verify default `OPEN-LRD.SmokeTests` passes (**437 passed, 0 failed**) and solution builds cleanly in Debug and Release with **0 warnings, 0 errors**.

---

## 5. Pass 2 Plan: Bridging Foundation Boxes, the Node Graph, and RC Reasoning

- **[Done] Step 8: `OPEN-LRD` Core Foundation, Retrieval & `KnowledgeSkills`**
  - [x] Expand `PartOfSpeech` in `OPEN-LRD/Foundations/WordBox.cs` by appending `Whitespace = 11`, `Image = 12`, `Audio = 13`, `Video = 14`, `Model = 15`, and `Punctuation = 16` after `Unknown = 10` (`Function = 8` reserved for mathematical functions; `Punctuation = 16` for sentence structure; preserves binary checkpoint compatibility for `0..10`).
  - [x] Allow `SetSenseID`, `SetUsageID`, and `SetPartOfSpeech` on unfrozen untrusted `SymbolBox`, `WordBox`, and `SentenceBox` instances to replace staged placeholders (`DefaultSenseId`, `DefaultUsageId`, `PartOfSpeech.Unknown`) and add `UpdateUntrustedSymbol` / `UpdateUntrustedWord` / `UpdateUntrustedSentence` on `LRD_Core`.
  - [x] Add thread-safe read-only helpers on `LRD_Core`: `GetUntrustedSymbolIds()`, `GetUntrustedWordIds()`, `GetUntrustedSentenceIds()`, `GetTrustedSenseIds()`, `GetTrustedUsageIds()`, `GetTextConversationIds()`, `ReconstructWordText(Guid)`, `ReconstructSentenceText(Guid)`, and `CalculateStagedSenseMetrics(Guid, NodeTargetKind)`.
  - [x] Implement `OPEN-LRD/Reasoning/KnowledgeRetriever.cs` for bounded, provenance-labeled (`[TRUSTED]` vs. `[UNTRUSTED/STAGED]`) pre-turn retrieval across `SentenceBox`es, `SourceBox`/`GroupBox` memberships, `ConversationText` entries, and `NodeLink` / `FindBestLinkPath` neighborhoods.
  - [x] Implement `OPEN-LRD/Skills/KnowledgeSkills.cs` (`SearchSentences`, `GetGroupSentences`, `SearchGraphNodes`, `GetNodeLinks`, `FindBestGraphPath`) decorated with `[FunctionCapability(isDeterministic: false)]`, register in `MathFunctionDispatcher`, and add to `OPEN-LRD/Config/tool-allowlist.json`.

- **[Done] Step 9: `ToolsWindow` — Untrusted Staging & Promotion Tab (`OPEN-LRD.Desktop`)**
  - [x] Keep File Ingestion and Direct Text Ingestion untrusted-by-default.
  - [x] Implement `StagingReviewViewModel` and a new `Staging & Promotion` tab in `ToolsWindow.xaml`:
    - Filterable browser for untrusted `SentenceBox`, `WordBox`, and `SymbolBox` items with reconstructed text and promotion-readiness diagnostics.
    - `SenseBox` & `UsageBox` workspace: select existing trusted boxes or run `Calculate Metrics & Create Trusted SenseBox` (`AverageWordPosition`, `AverageSentencePosition`, `AverageSpread`) and `Create Trusted UsageBox`.
    - Inline token editor pre-suggesting `Whitespace`, `Punctuation`, `Value`, and `Function` where applicable while exposing all 17 `PartOfSpeech` values, plus the prevalidated `ResolveOrPromoteUntrustedSentenceAndAddToTrustedGroup` operation (normal validation failures make no changes; unexpected post-mutation graph exceptions are not generally rolled back).

- **[Done] Step 10: Workbench Dual Grounding & Visualizer Staged Containment (`OPEN-LRD.Desktop`)**
  - [x] Add `Ground with Core Knowledge (Pre-Turn RAG)` and `Include Untrusted Staged Text` toggles to Workbench Tab 3 (`RcDecoder`) and Tab 4 (`Direct Single-Turn`).
  - [x] Add `Enable Knowledge & Math Tools (<tool_call>)` toggle to Workbench Tab 3 (`RcDecoder`), loading/verifying `tool-allowlist.json` via SHA-256, wiring `ToolRunner` into `RcDecoder`, and appending `<tool_call>` instructions for allowlisted `KnowledgeSkills.*`, `SymbolicSkills.*`, and `SimSkills.*` functions.
  - [x] Add `Show Staged Containment Links` checkbox in `VisualizerWindow` View Settings (maintaining strictly the 3 sliders `MovementSpeed`, `RotationSpeed`, and `MeshScale`) to project visual-only `Untrusted Sentence` $\rightarrow$ `Word` $\rightarrow$ `Symbol` edges.

- **[Done] Step 11: Verification & Plan Synchronization**
  - [x] Add smoke tests in `OPEN-LRD.SmokeTests` covering new `PartOfSpeech` values, placeholder editing, `CalculateStagedSenseMetrics`, `KnowledgeRetriever`, `KnowledgeSkills`, updated `tool-allowlist.json`, and `RcDecoder` `<tool_call>` execution.
  - [x] Add ViewModel & real-Core integration tests in `OPEN-LRD.Desktop.Tests` covering `StagingReviewViewModel` subgraph promotion into `GroupBox` and RAG + `ToolRunner` RC runs.
  - [x] Run full solution builds (`Debug` & `Release`) and default `OPEN-LRD.SmokeTests` + `OPEN-LRD.Desktop.Tests` (excluding optional long benchmarks) and update `CurrentPlan.md`, `CurrentPlan_2.md`, and `New_UI_Plan.md` statuses. **Result:** both builds completed with 0 warnings/errors; **445 smoke tests** and **55 Desktop tests** passed, 0 failed. Optional real-model tests remained skipped.
