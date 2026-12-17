# OPEN-LRD

OPEN-LRD is a .NET 10 relational knowledge graph and
computational engine built with C#. It stores lexical,
structural, and functional knowledge; links trusted data
with provenance; persists graph state in partitioned binary
checkpoints; and includes mathematics, physics, statistics,
graph algorithms, a local transformer inference runtime, and
a strict-MVVM WPF desktop application.

The engine is a UI-free `net10.0` class library backed by a
shared UI-free `net10.0` model-format library. The WPF front
end is a separate `net10.0-windows` project.

## Contents

1. [Build](#1-build)
2. [Architecture](#2-architecture)
3. [Core lifecycle](#3-core-lifecycle)
4. [Foundations](#4-foundations)
5. [Node graph](#5-node-graph)
6. [Persistence](#6-persistence)
7. [Desktop application](#7-desktop-application)
8. [Skills library](#8-skills-library)
   - [Local inference runtime](#8a-local-inference-runtime)
   - [Reasoning cache and tools](#8b-reasoning-cache-and-tools)
9. [Physics simulation](#9-physics-simulation)
10. [Core API](#10-core-api)
11. [Smoke tests and benchmarks](#11-smoke-tests-and-benchmarks)
12. [Auxiliary tools](#12-auxiliary-tools)

---

## 1. Build

- Runtime: .NET 10.
- Engine and shared model-format library targets: `net10.0`.
- Desktop application and Desktop test targets: `net10.0-windows`.
- Cross-platform smoke and standalone test targets: `net10.0`.
- External packages: none.
- Nullable analysis and warnings-as-errors are enabled.
- XML documentation is generated; public members need
  `<summary>` comments. Only `OPEN-LRD.Desktop.Tests`
  suppresses CS1591.

Build the solution (`OPEN-LRD.slnx`, not `.sln`):

```bash
dotnet build OPEN-LRD.slnx
```

On non-Windows hosts, enable Windows targeting:

```bash
dotnet build OPEN-LRD.slnx \
  -p:EnableWindowsTargeting=true
```

Run the cross-platform smoke tests:

```bash
dotnet run --project \
  OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj
```

Run the Desktop tests on Windows:

```bash
dotnet run --project \
  OPEN-LRD.Desktop/Tests/OPEN-LRD.Desktop.Tests.csproj
```

Run the standalone shared-format and inspector test runners:

```bash
dotnet run --project \
  OPEN-LRD.ModelFormats.Tests/OPEN-LRD.ModelFormats.Tests.csproj

dotnet run --project \
  tools/ModelInspector.Tests/ModelInspector.Tests.csproj

dotnet run --project \
  tools/HardInspector.Tests/HardInspector.Tests.csproj
```

---

## 2. Architecture

The solution contains five projects:

- `OPEN-LRD.ModelFormats` is the shared, UI-free `net10.0`
  model-format library: GGUF, safetensors, and A1.2 header and
  trailer readers, GGML block decoding, streaming tensor reads,
  and architecture/tensor-role mapping. It references no engine,
  Desktop, or tool project and uses zero NuGet packages.
- `OPEN-LRD` is the UI-free engine class library; it references
  `OPEN-LRD.ModelFormats`.
- `OPEN-LRD.Desktop` is the WPF MVVM desktop application.
- `OPEN-LRD.SmokeTests` is a dependency-free console
  verification suite that compiles selected core sources
  directly.
- `OPEN-LRD.Desktop/Tests` is a Windows-only STA console
  runner for MVVM, service, integration, visualizer, live-reasoning,
  graph-lattice viewer, and UI lifecycle tests.

The engine project contains:

- `LRD_Core.cs`: trusted and untrusted registries,
  graph indexes, lifecycle, link learning, and persistence
  APIs.
- `Foundations/`: lexical boxes, functions, nodes,
  conversations, expressions, vectors, and value types.
- `Persistence/`: binary serializers and partitioned
  checkpoint storage.
- `Skills/`: computational, mathematical, physical,
  knowledge-query, dictionary, workspace coding, scratchpad,
  and simulation tool libraries.
- `Tools/`: lossless character-grid file parsing and
  writing.
- `Reasoning/`: link learning (`LinkLearning.cs`), the
  local inference runtime (`Inference/`) including interactive
  token stepping and step interventions, the reasoning cache
  decoder (`RcDecoder.cs`), prompt templates, knowledge
  retrieval, tool calling, the output gate, training helpers
  (`Training/`), and the two-model consensus trust path
  (`Consensus/`).
- `Model_Importer/` and `Gcide_Importer/`: `.a12`
  vocabulary/BPE merge import, GCIDE lexical import, and
  deterministic cross-linking.
- `Config/`: shipped tool allowlist, output gate, and
  simulation-skill configuration; the tool allowlist and output
  gate are SHA-256 pinned, and `sim-skills.json` fixes the
  simulation-skill output root and summary-row cap.
- `PhysicsSim/`: vector math, integrators, solvers, FFT,
  N-body, graph-lattice and quantum-lattice modules/laws,
  experiments, headless simulation/configuration/sweeps/live
  sessions, result/snapshot files, visualization embedding,
  graph bridging, and trusted-subgraph import.
- `IngestionPipeline/`, `ExGenPipeline/`, and
  `Reasoning/Reasoning_1.cs`: empty placeholder classes.

`OPEN-LRD.Desktop` separates MVVM primitives, services,
view models, views, and a 3D graph control. It references
the engine project only as a library. WPF startup, dialogs,
dispatcher access, navigation, and view factories live in the
Desktop project; startup also dispatches `--sim <run.json>`
to `SimEntry` without creating a window (the `SimEntry` CLI
itself lives in `OPEN-LRD/PhysicsSim/Headless/`).

`GraphSynchronization` protects core state and mutable
foundation objects with a shared synchronization lock.
Multi-object mutations use `BeginReasoningWriteBatch()` or
`SuspendPresentationRecalculation()` so presentation is
recomputed once and failed writes leave no partial state.

Projects outside the solution (`Generator/`, `RCBench/`,
`tools/`, and `OPEN-LRD.ModelFormats.Tests/`) build and run
from their own `.csproj`. `RCBench`, `tools/LogitCheck`, and
`tools/ModelConverter` compile production inference sources
directly; `tools/ModelInspector`, `tools/HardInspector`, and
the shared-format tests reference `OPEN-LRD.ModelFormats`.

---

## 3. Core lifecycle

Access the singleton through `LRD_Core.Instance`.
Registry and query operations require initialization.

### Initialization and reset

- `InitializeCore()` creates an empty ready core and is
  idempotent. A fresh core includes stable trusted
  sources and groups:
  - `Dictionary`: `GCIDE`.
  - `User`: `TextBox`, `FileLoad`.
  - `Import`: `FileLoad`.
  - `Unknown`: `TextBox`, `FileLoad`.
- Each source owns distinct group identities, even when
  group names repeat.
- `InitializeCore(expectedOutputGateSha256)` also loads
  `output-gate.json` next to the executable, verifies its
  SHA-256 in constant time, and builds an immutable output
  gate. A missing, mismatched, or invalid file fails init
  and leaves the core unchanged. The parameterless overload
  initializes without a gate; RC runs refuse without one.
- Opening or streaming a validated checkpoint also
  initializes the core.
- Loading a checkpoint does not inject missing defaults.
- `ResetCore()` clears registries, graph indexes,
  presentations, caches, disk handles, and the output gate.

### Trusted and untrusted data

- Symbols, words, sentences, functions, and nodes may be
  staged as untrusted data.
- Incomplete or conflicting identities cannot be
  promoted.
- Sentence subgraphs can be prevalidated and promoted
  atomically with their untrusted words and symbols.
- Canonical resolution can rebind duplicate staged
  lexical items to an existing trusted identity.
- Trusted foundation identities and memberships are
  append-only. Reset clears trusted state.
- Unfrozen untrusted boxes may replace placeholder sense,
  usage, and part-of-speech values before promotion.

### Storage modes

- **In-memory mutable:** the default initialized mode.
  Trusted additions and link mutations are enabled.
- **Disk-paged read-only:** records are loaded on demand
  through bounded per-partition LRU caches. Indexes and
  graph links are built when the store is opened.
  Call `MaterializeDiskStore()` before mutation.
- **Legacy read-only:** format-version 1 stores cannot
  be changed until `UpgradeLegacyDiskStore()` upgrades
  them to the current format.

---

## 4. Foundations

Every foundation box uses a non-empty `Guid` identity.
Trusted boxes freeze identity fields.

### Lexical and structural boxes

- **`SymbolBox`:** one UTF-16 code unit, including NUL
  and surrogate values, plus a sense ID. A separate
  assigned-state flag distinguishes an unset value from
  the assigned NUL character.
- **`WordBox`:** ordered symbol IDs, sense and usage IDs,
  and part of speech. Identity includes all these fields.
  `PartOfSpeech` covers grammatical classes plus
  whitespace, image, audio, video, model, and punctuation
  values.
- **`SentenceBox`:** ordered word IDs and a sense ID.
  Dictionary-based construction sorts positions.
- **`SenseBox`:** sentence membership, leading and
  trailing words, and finite position metrics.
- **`UsageBox`:** ordered, deduplicated sentence IDs plus
  a definitions list. Each definition is a bounded UTF-8
  string.
- **`GroupBox`:** normalized optional name and ordered
  sentence membership.
- **`SourceBox`:** normalized optional name and ordered
  group membership.

Trusted group and source membership changes go through
`LRD_Core` so indexes and structural graph links remain
consistent.

### Function definitions

`FunctionBox` stores a function key, typed variables,
expected result type and unit, and the last result.

- Variable names are unique and ordinal-sensitive.
- Definitions allow at most 256 variables.
- Declared types must be closed runtime types.
- Values must match their declared type and nullability.
- Definitions can be edited only while untrusted.
- A trusted definition requires a valid dispatched
  result with matching type and unit metadata.
- Dispatch uses an immutable definition snapshot and
  revision check. Failed calls preserve the last
  successful result; stale results cannot be promoted.
- Reusing a staged function ID for a different box is
  rejected.
- `MathFunctionDispatcher` audits verification state and
  exposes function capabilities for discovery.

### Conversation containers

- `ConversationText` maps `UInt128` IDs to strings.
- `ConversationSymbolic` maps `UInt128` IDs to symbol
  ID sequences.
- Range additions snapshot and validate all input
  before mutation.
- Sequential ID allocation is checked for overflow.
- Symbol sequences reject `Guid.Empty` and are copied
  defensively.
- `ConversationCodec` stages text into untrusted lexical
  subgraphs and registers the paired conversations.

### Mathematical and symbolic primitives

- **`Fraction`:** immutable, reduced `BigInteger`
  rational with arithmetic, comparison, parsing, and
  invariant formatting.
- **`Vector2` and `Vector3`:** immutable finite vectors
  with arithmetic, dot/cross products, normalization,
  angles, distances, interpolation, and formatting.
- **Expression AST:** immutable nodes for constants,
  variables, unary and binary operations, calls, and
  conditional expressions.
- **Expression parser:** bounded input and nesting;
  arithmetic, comparisons, boolean operators,
  conditionals, factorial, implicit multiplication,
  scientific notation, function calls, constants, and
  diagnostic locations.
- Built-in expression calls include trigonometry,
  logarithms, special functions, statistics, activations,
  rounding, unit-free constants, and registered scalar
  skill functions.
- Indexed `sum` and `prod` expressions are expanded with
  a bounded iteration count. `let` bindings and common
  mathematical and physical constants are supported.

---

## 5. Node graph

Each `Node` wraps a foundation target and has its own
identity. A null label identifies the canonical node for
that target; additional labeled nodes may coexist.

### Structural and semantic links

Foundation registration automatically wires canonical
nodes with structural links:

- `HasSense`, `HasUsage`, and `ContainsSymbol`.
- `ContainsWord`, `LeadingWord`, and `TrailingWord`.
- `ContainsSentence` and `ContainsGroup`.

Structural links are derived from foundation membership
and cannot be manually changed. Semantic relations include
`Synonym`, `Antonym`, `IsA`, `PartOf`, `Causes`, `Implies`,
`EvaluatesWithFunction`, and `Custom`. Endpoint kinds
are validated for typed relations.

### Provenance and confidence

Each `NodeLink` has a confidence weight in `[0, 1]` and
immutable provenance:

- assertion ID and origin;
- asserted time and optional author;
- optional trusted source and evidence target IDs;
- optional confidence and validity window.

Synonym and antonym assertions maintain a pair of
directed links with one shared assertion ID. Link changes
keep outgoing, incoming, key, and graph indexes aligned.

`AddReasoningLink` creates deterministic assertion IDs.
`UpdateReasoningLinkWeight` only changes reasoning-origin
assertions. Validity windows are inclusive through
`NodeLinkProvenance.IsActiveAt(...)`.

Link queries and graph snapshots can filter by relation,
origin, author, minimum confidence, and active time. If no
instant is supplied, queries use the current UTC time and
exclude expired assertions.
`GetTrustedLinksByProvenanceTarget` returns distinct
assertions for a trusted source or evidence target.
`FindTrustedNodes` filters by target kind, label,
canonical status, net trust weight, and incident links.
`BuildTrustedKnowledgeGraphSnapshot(asOf)` returns an
immutable typed node/assertion snapshot with provenance and
an explicit time context. `BuildSkillsCostGraphSnapshot`
projects confidence `c` to non-negative path cost
`-ln(max(c, 1e-12))`; the regular skills graph retains
confidence as its edge weight.

`BeginReasoningWriteBatch()` stages link-only inference
writes. `Commit()` validates and applies the complete batch
atomically, recalculating presentation once; disposing an
uncommitted batch discards it. Use
`SuspendPresentationRecalculation()` when batching other
core mutations.

### Trust and presentation

Nodes track verified and invalid reference counts with
overflow checks. The core derives node class, weight,
trust rating, color, label, and size from target data,
references, and graph evidence.

Presentation positions use deterministic 3D layouts with
separate trusted and untrusted regions. Layout biases can
be configured. Presentation IDs, positions, and layout
settings are persisted with checkpoints. Derivation
snapshots are built once per search or visualizer request.

### Link learning and path search

`LinkLearning.cs` holds the pure math (path confidence,
loss, logit gradients, sigmoid and logit). `LRD_Core`
applies it to the graph:

- `FindBestLinkPath(source, target, LinkLearningOptions)`
  runs a hop-bounded Dijkstra over `(node, hops)` states,
  with Yen's algorithm for up to 17 loopless candidates.
  Score is `sum(log w) - lambda * sum(cost)`. Ties within
  1e-9 are reported in tie-break order (fewest hops, then
  assertion IDs), capped at 16 with a `Truncated` flag.
  `MaxHops` is clamped to N - 1, since a loopless path
  cannot be longer. Exceeding `MaxRelaxations` throws.
- An optional label-ranking table bonuses selected edge
  labels (for example a `step` label at bonus `ln 2`).
  It is off by default and capped so an edge cost is never
  negative.
- `ApplyOutcomeFeedback(source, target, outcome, rate,
  options)` updates every tied path. Each assertion moves
  once, in logit space, and gets one penalty step (below
  the threshold) or a decay (at or above it). Penalties
  saturate at `MaxCost`. A zero learning rate applies
  penalties without changing weights. A source equal to the
  target returns an empty result. Logits are cached only
  after the batch commits, so a failed commit changes
  nothing.
- Per-assertion costs (`LinkCost`: base and penalty) are
  persisted in checkpoint partition 16. Removing an
  assertion or calling `ResetCore()` drops its cost.

### Indexes and graph algorithms

The core maintains ordered O(1) reverse indexes for
senses, usages, symbols, words, groups, and sources.
Helpers include lexical text reconstruction and node
summaries.

`BuildSkillsGraphSnapshot(...)` returns an isolated graph
for algorithms including traversal, shortest paths,
connected components, topological sorting, minimum
spanning trees, maximum flow, and PageRank.
Graph algorithm outputs are defensive read-only snapshots.
`PageRank(..., confidenceWeighted: true)` normalizes
non-negative outgoing weights; the default retains uniform
transitions. Floyd-Warshall is limited to 512 nodes; maximum
flow uses sparse residual adjacency. The generic `Graph<T>`
models algorithm-specific costs/capacities, while
knowledge-link confidence remains in `[0, 1]`.

---

## 6. Persistence

`PartitionedBinaryStore` and
`FoundationBinarySerializer` persist trusted state in
versioned binary records. New writes use checkpoint format
v4; v1 legacy, v2, and v3 checkpoints remain readable, while
unsupported future versions are rejected.

Format v4 writes each partition's index sorted by key bytes.
The loader reads the index in chunks into flat key, offset,
and length arrays and binary-searches them. Formats 1 to 3
store index entries in record order; they are sorted once
at load and rejected if they contain duplicate keys.

### Checkpoint contents

The store has sixteen partitions in format v4:

- symbols, words, sentences, senses, usages;
- groups, sources, functions, nodes, and links;
- node presentations and layout settings;
- text conversations, symbolic conversations, Reasoning
  Cache sessions (with turns), and link costs.

Current checkpoints contain a manifest and data/index
pairs for these partitions. Formats 1 to 3 have no
partitions 13 to 16. They load with those partitions empty,
so link penalties reset once on upgrade. Format 4 requires
all partitions except presentations and layout settings.

Each data record stores a GUID key, payload length,
payload, and CRC32 checksum. Fixed-size index entries
store keys, offsets, and payload lengths. The manifest
contains partition counts and SHA-256 hashes.

Read and write limits include:

- 5 million records per partition;
- 64 MiB maximum record payload;
- 1 MiB maximum strict UTF-8 string;
- 1 million maximum collection items;
- 4,096 maximum cached records per partition in paged mode.

Function scalar records support `BigInteger`, `Fraction`,
Foundation `Vector2`/`Vector3`, `Complex`, `double[]`, and
`int[]` in addition to the original scalar types. Extended
values use bounded, tagged encodings. Usage records include
an appended, versioned definitions field; records without
the field load with an empty list and the store format stays
at 4. `GetDiskStoreDiagnostics()` reports partition
counts/sizes, cache hit/miss totals, and the most recent
validation error for an attached store.

Writes stage checkpoint files in a sibling directory,
validate the output, and then replace the destination.

### Streaming and merge

- `StreamTrustedDictionariesToDisk(...)` writes a
  checkpoint.
- `OpenDiskStore(...)` validates and pages records on
  demand with bounded LRU caches.
- `MaterializeDiskStore()` loads paged records into
  mutable in-memory dictionaries. It estimates the
  additional working set first, honors an absolute process
  memory budget, supports cooperative cancellation and
  progress reporting, and reports per-partition progress. A
  store whose complete persisted `NodePresentations`
  partition validates reuses those presentations instead of
  recalculating them. The Desktop derives its default budget
  from available physical memory; `OPEN_LRD_MATERIALIZE_MEMORY_LIMIT_MB`
  overrides it. Materialize diagnostics append to
  `store-operations.log` next to the executable.
- `FlushTrustedDiskStore()`, `CompactTrustedDiskStore()`,
  and `ValidateDiskStore()` manage attached stores.
- Imports can replace current state or merge into it.
  Merge validates identities, reconciles container
  memberships, references, nodes, links, and layouts
  before installing state. Shared conversation and session
  IDs must have identical content, or the merge is
  rejected. Link costs follow the layout merge preference
  (`BaseWins` or `IncomingWins`). Usage definitions must
  agree or the merge is rejected.
- A `LinkCosts` record for an unknown assertion is skipped
  on load and on merge. Each skip calls `Debug.WriteLine`
  and adds a message to `LRD_Core.StoreWarnings`, which is
  cleared on each load or merge.
- Format version 1 loads read-only and can be upgraded
  atomically to the current format.

---

## 7. Desktop application

`OPEN-LRD.Desktop` is a strict-MVVM WPF application. View
models contain no `System.Windows` references; views use
`RelayCommand`, `AsyncRelayCommand`, and an `EventToCommand`
behavior (`CommandRequeryHook` bridges `CommandManager`).
Services cover core access, dialogs, dispatching, navigation,
and typed write approval.

### Launcher

`MainWindow` provides the top-level launcher with **Tools**,
**Visualizer**, **Lattice**, and **Workbench** buttons, plus
**Launch Core**, **Reset Core**, and **Refresh Telemetry**.
Telemetry shows graph epoch, trusted/untrusted node counts,
trusted link count, storage mode, output-gate status, and
loaded-model status. An **Enable Output Gate** toggle defaults to
on and verifies the shipped `output-gate.json` SHA-256 before
initializing. WPF runs on the software renderer for process
stability on hybrid-GPU systems.

### Tools, staging, and promotion

`ToolsWindow` combines shared provenance/topic selection
(base, GUID, trusted `SourceBox`, `GroupBox`, sense, node label,
or current topic), an `.a12` vocabulary/BPE import and **GCIDE
cross-link** toolbar with progress and cancellation, and an
exportable system run log. Vocabulary import and GCIDE
cross-linking require a loaded model and mutable storage;
cancelling leaves completed additions and reruns safely.

Its tabs provide:

- **File ingestion:** chunked ingestion through `Tool_1` and
  `ConversationCodec`, with auto-detected (or format-overridden)
  Plain Text, CSV, JSON, or XML input, optional Source GUID
  override, bounded file-MB and chunk counts, dry-run mode,
  progress reporting, and cancellation. Staged lexical data is
  untrusted by default.
- **Direct text:** direct ingestion (up to 1,000 characters) into
  untrusted sentence subgraphs with a dry-run preview.
- **Staging & promotion:** filterable review of staged sentences,
  words, and symbols; diagnostics and placeholder evidence;
  trusted `SenseBox` creation with metric calculation;
  `UsageBox` creation; all 17 `PartOfSpeech` classifications plus
  suggestions, placeholder edits, and atomic prevalidated
  promotion into trusted groups.
- **Checkpoints & v4 store:** export, replace or merge import
  (with incoming layout/link-cost precedence toggle), paged open,
  materialize with progress and cancellation, flush, compact,
  validate, v1-to-current upgrade, and per-partition diagnostics.

### Reasoning workbench

`NlpWorkbenchWindow` shares a model bar (load/unload `.a12`,
auto-sync or import vocabulary and BPE merges into a mutable
graph, attach/detach `.lora`), a shared output banner (short
result, streamed/detailed trace, clear, save `.txt`, and an
OutputGate blocked badge), four primary tabs, and two bottom
inspection tabs:

1. **Graph & LinkLearning:** search trusted nodes and optionally
   untrusted nodes by label/target kind, inspect summaries and
   IDs, assert typed semantic links with confidence and label,
   run Yen `FindBestLinkPath` with max-hops/cost-weight controls,
   and apply outcome feedback with a learning rate.
2. **Expressions & Skills Dispatcher:** run `ExpressionParser`
   and `SymbolicSkills` operations, filter and browse registered
   `MathFunctionDispatcher` capabilities, fill typed/unit
   parameter slots, set an expected unit, and dispatch or
   stage/promote `FunctionBox` definitions.
3. **Local Reasoning (RcDecoder):** select a registered prompt
   template (`paper`, `word`, `math`, `physics`, `chat`, or
   `code`), configure turns/budgets/seed, opt into auto-staging
   boxed answers, pre-turn `KnowledgeRetriever` grounding (trusted
   and optionally labelled staged text), and mid-run allowlisted
   knowledge/math/simulation tools, dictionary stage/edit tools,
   two-model dictionary trust tools, the per-run scratchpad,
   read-only coding workspace tools, or approved coding writes
   with an operator-selected workspace path. Runs stream
   progress/tokens and can be cancelled or staged manually.
4. **Direct Single-Turn Prompt:** select Chat or Code prompt
   templates, configure max tokens/temperature/top-p/seed, optional
   Phi or ChatML chat framing, optional URL stop sequences in Code
   mode, and the same grounding options, with streaming and
   cancellation.

The bottom tabs show **Ranked Candidates & Paths** (minimum
confidence filter; target/kind/confidence/path score/cost/hops/
relation/evidence columns) and **Session & RC Turn History**
(turn, role, prompt/completion token counts, UTC time, content,
and blocked flags).

### 3D visualizer

`VisualizerWindow` renders core-provided node positions, colors,
and sizes plus links in a batched `Viewport3D` and provides
search, inspection, view settings, projections, sphere-first
cluster navigation, and live reasoning.

- `Graph3DControl` supplies fly/orbit camera controls (WASD,
  right-drag look, Alt+orbit, wheel zoom, speed scaling),
  raycast picking for nodes and links, selection and hover
  highlights, frame/reset, 2D labels in `Focused` or `All Visible`
  mode, layout spokes/virtual spheres, staged-containment links,
  and bounded sphere-first cluster overlays.
- **View modes:** `Mode 0 — Standard Knowledge Graph`;
  `Mode 1 — Projected Semantic & Layer Links`; `Mode 2 — Tensor &
  Layer Architecture + Vocab`; `Mode 3 — Token-to-Token Links &
  Weights Only`; and `Mode 4 — Live Reasoning`.
- **Sphere-first cluster navigation:** layout buckets and persisted
  sub-clusters can render as bounded solid spheres (at most 64,
  with labels) with macro-overview hub badges, aggregated
  inter-cluster links, and top-weighted landmarks. The
  cluster/hub focus selector chooses the overview, a primary
  bucket, or a persisted sub-cluster; sphere picking focuses a
  bucket; focused leaves load on demand under a leaf node ceiling
  and cluster node budget with **Load More Leaf Nodes**;
  cross-cluster neighbors reveal one hop at a time (up to 32
  total); **Backspace** or the button returns to overview.
- **Search & inspect:** visibility filtering by label and target
  kind, plus parameter search across node and link fields (node
  ID, target ID/kind, label, trust state/class, assertion ID,
  endpoints, relation, label, origin, and author) with explicit
  not-found feedback. The unified inspector shows node identity,
  target kind, trust state/class, 3D position, stored size, trust
  rating, incident/reference counts, summary, and link assertion,
  relation, confidence, label, provenance, link cost, and
  endpoints.
- **View settings:** sliders for movement speed, rotation speed,
  mesh scale, minimum link weight/similarity threshold, top-K
  semantic neighbors, cluster node budget, and leaf node ceiling,
  plus label/overlay/staged-containment toggles, mouse-axis
  inversion, and reset.
- **Projections and similarity:** `Mode 2` loads cached tensor
  statistics and builds virtual tensor and vocabulary-cluster
  nodes; `Mode 1` can load virtual transformer layer hubs and
  project measured L2 norms for a selected Model token or a
  bounded cluster sample through layer tensors. `Mode 1`/`Mode 3`
  project top-K embedding cosine neighbors for a selected token or
  up to eight visible cluster tokens; `Mode 3` shows Model
  part-of-speech words and `bpe_merge` links.
- **Live Reasoning (`Mode 4` and the Live Reasoning tab):** steps
  the loaded model token by token without loading the graph
  snapshot. The tab exposes prompt, temperature/top-p/top-K/seed,
  optional model chat framing, start/reset, sample & step, force
  candidate, preview-as-branch, token logit bias/suppress/clear
  controls (one-step or persistent), branch list/fork/activate/
  discard and preview/adopt/discard, and single-layer intervention
  controls (attention/MLP scales, per-head gates, post-attention/
  post-MLP embedding-token residual steering, persistence,
  stage/clear) plus a last-forward trace panel (layer residual
  norms, selected-layer head norms/gate effect, attention
  entropy/top attended tokens). The 3D scene shows the prompt
  anchor, history chain, current token, probability-sized
  candidates, tail mass, preview styling, and up to eight inactive
  branch lanes; the inspector exposes live token/candidate
  metadata. The visualizer opens without eagerly building the graph
  snapshot; **Refresh Graph** loads it on demand.

Layout biases remain core-only; the visualizer does not expose
layout-bias editing.

### Graph lattice viewer

`MainWindow` opens `GraphLatticeViewerWindow`, a decoupled
snapshot/replay viewer that never mutates the solver. It loads
`<run>.snapshots.bin` replay files, supports frame scrubbing,
play/pause at 1-60 fps, single-step, first/last, reset embedding,
and fixed or routing-cost spring embedding modes. It renders
saturation-thresholded nodes with dominant-component colors and
size/opacity scaling, top-flux edge filaments (fraction of edges),
a bounded active-node budget, a 2D XY orthographic slice,
per-component solo/mute filters, click-to-probe node details, and
an emergence overlay (classification from `<run>.meta.json` and
per-frame readout from `<run>.emergence.csv`).

### Headless simulation

Desktop startup recognizes `--sim <run.json>` and runs a
configured headless simulation without creating a window,
writing outputs under the application base directory. `SimEntry`
runs configuration with `graphDir` through the isolated
`SimGraphBridge`; other runs use `SimRunner` directly. See
section 9.

---

## 8. Skills library

Skills are implemented in native C# under `OPEN_LRD.Skills`.
Methods validate domains, bounds, and finite values.

### Function dispatcher

`MathFunctionDispatcher` routes `FunctionBox` definitions
and direct calls to registered functions.

- Supports canonical keys and unqualified method names.
- Matches parameter types, argument counts, result
  types, and unit metadata.
- Infers a function only when a signature is unique;
  ambiguity errors list matching keys.
- `ResolveFunctionKey(...)` returns the stable registry
  key for an alias or inferred signature.
- Unit mismatches identify cases requiring conversion.
- `GetFunctionCapabilities()` and discovery diagnostics
  expose which methods are dispatchable.

### Core mathematics

- **`Math_1`:** numeric and `BigInteger` arithmetic,
  fractions, number theory, combinatorics, statistics,
  sequences, ratios, roots, powers, and logarithms.
  Includes `Gcd`, `Lcm`, `Factorial`, permutations,
  combinations, quartiles, variance, correlation,
  Fibonacci, and progression helpers.
- **`Math_2`:** trigonometry, hyperbolic functions,
  geometry, triangle solving, mensuration, and vector
  calculations. Includes inverse functions, line and
  plane geometry, Heron's formula, and 2D/3D shapes.
- **`Math_3`:** expression parsing, simplification,
  differentiation, integration, evaluation, series,
  limits, quadrature, root finding, and extrema.
  Includes symbolic Taylor series, Riemann sums,
  Newton-Raphson, and bisection.
- **`Math_4`:** multivariable calculus, numerical vector
  calculus, line/surface/multiple integrals, and ODE
  solvers for scalar and system equations. Includes
  gradients, divergence, curl, Jacobians, Euler, and RK4.
- **`Algebra`:** polynomial, matrix, complex, quaternion,
  inequality, and symbolic manipulation operations.
  Includes polynomial division/factorization, root
  solvers, row reduction, linear systems, and rational
  and trigonometric simplification.
- **`SymbolicCalculus`:** simplification rules,
  differentiation, integration, coefficient extraction,
  and expression evaluation.

### Advanced mathematics and algorithms

- **`LinearAlgebraAdvanced`:** LU, QR, Cholesky,
  eigenvalue and singular-value decompositions,
  pseudoinverse, null/column spaces, least squares,
  matrix norms, and condition numbers.
- **`NumericalMethods`:** interpolation, curve fitting,
  root solvers, quadrature, iterative linear solvers,
  adaptive ODE solvers, and convergence acceleration.
  Includes cubic splines, PCHIP, Brent, Romberg,
  Gauss-Legendre, and Dormand-Prince methods.
- **`Optimization`:** scalar and multivariable
  minimizers, constrained optimization, linear
  programming, and assignment. Includes Nelder-Mead,
  BFGS, simplex, and Hungarian assignment.
- **`ProbabilityAndStatistics`:** special functions,
  distributions, quantiles, intervals, tests, Bayesian
  updates, regression, and seeded sampling. Includes
  Normal, t, Chi-Square, F, Gamma, Beta, Binomial, and
  Poisson distributions.
- **`DiscreteMath`:** modular arithmetic, congruences,
  sieves, primality, factorization, combinatorics,
  number sequences, and base conversion.
- **`InformationTheoryAndMLMath`:** entropy, divergence,
  activations, losses, classification metrics, distance
  measures, standardization, PCA, and k-means. Includes
  ROC/AUC, confusion matrices, Softmax, and cross-entropy.
- **`Geometry3DAndGraphics`:** hulls, polygons,
  triangulation, barycentric coordinates, rays,
  intersections, curves, and 3D transforms.
- **`TransformsAndSignals`:** DFT, FFT, convolution,
  correlation, windows, FIR filters, and Fourier series.
- **`FinancialMath`:** interest, present/future values,
  annuities, amortization, investment, depreciation,
  bonds, yield, and duration.
- **`TimeAndDate`:** calendar, ISO week, business-day,
  age, timestamp, time-zone, and ISO-8601 utilities.
- **`GraphAlgorithms`:** traversal, shortest paths,
  topological sort, components, spanning trees, flow,
  and PageRank.

### Units, measurement, and physics

- **`UnitsAndMeasurement`:** SI dimensions, SI and US
  customary units, prefixes, conversions, measurements,
  uncertainty propagation, and significant figures.
  Supports affine temperature and scale conversions.
- **`BasicPhysics`:** physical constants, mechanics,
  gravitation, and projectile trajectories. Includes
  force, momentum, energy, orbital speed, and drag.
- **`Thermodynamics`:** gas laws, heat transfer,
  expansion, entropy, efficiency, and radiation.
  Includes adiabatic state relations and Carnot limits.
- **`FluidMechanics`:** hydrostatics, buoyancy, flow,
  Bernoulli relations, drag, and pressure loss.
  Includes Reynolds and Poiseuille calculations.
- **`Electromagnetism`:** electric and magnetic fields,
  circuits, transients, induction, and wave power.
  Includes Coulomb, Lorentz, Biot-Savart, RC, and RL
  calculations.
- **`CondensedMatter`:** crystal lattices, diffraction,
  tight-binding models, phonons, and Fermi quantities.
- **`ManyBodyInteractions`:** pair potentials,
  N-body forces and energies, and velocity-Verlet
  simulation.
- **`CurvedSpacetime`:** metrics, Schwarzschild values,
  curvature tensors, and geodesic integration.
- **`ExtremeScalars`:** extended-exponent scalar
  arithmetic and scalar-field simulation.

### Symbolic, simulation, knowledge, workspace, and scratchpad skills

- **`SymbolicSkills`:** string-in/string-out simplify,
  expand, factor, substitute, differentiate, integrate,
  evaluate-at, and polynomial-coefficient operations.
- **`SimSkills`:** `RunSimulation` accepts only a plain config
  file name from `sim-configs` next to the executable and returns
  the written result path relative to the fixed `outputRoot` in
  `sim-skills.json`. It supports `nbody` runs with built-in pair
  laws and `graphlattice` runs resolved through the built-in wave
  and routing-cost law registries; configs with `graphDir` and
  nbody custom pair-law labels are refused because they require a
  host graph. `ReadResultSummary` resolves result paths inside the
  output root and returns columns, row count, per-column min/max,
  and bounded head/tail rows (`maxSummaryRows`).
- **`KnowledgeSkills`:** read-only `SearchSentences`,
  `GetGroupSentences`, `SearchGraphNodes`, `GetNodeLinks`,
  and `FindBestGraphPath` queries over core data. These
  are marked non-deterministic for dispatch.
- **`CodingSkills`, `CodingToolPolicy`, and `CodingToolAudit`:**
  workspace-scoped code tools. `Read`, `Grep`, `Glob`,
  `ListDirectory`, and `FileInfo` are read-only; optional `Edit`
  (requires the current file SHA-256; unique or `replaceAll`
  match) and `Create` (new UTF-8 files only) require an
  operator-selected workspace root, write enablement, and per-call
  approval. Missing ambient policy fails closed; paths are
  workspace-relative using `/`, results are bounded, sensitive,
  VCS, build, internal config, store, secret, and model paths are
  denied, direct file reads/edits are capped at 1 MiB, and calls
  append to a bounded in-memory ring plus an optional JSONL audit
  log (the Desktop writes `coding-tool-audit.jsonl` next to the
  executable).
- **`ScratchpadSkills`:** per-run RC working memory. `Stage` stores
  up to 32 normalized entries of at most 1,000 characters
  (duplicates report the existing ID, and `\boxed{}` is refused);
  the bounded snapshot (at most 4,000 characters) is injected into
  the next reasoning turn while the scratchpad tool is enabled.
  Entries are ephemeral and never persisted.

---

## 8a. Local inference runtime

`OPEN_LRD.Reasoning.Inference` is a pure C# decoder for a
small transformer shape (RMSNorm, RoPE, GQA, SwiGLU).
Weights are int8 with fp32 scales per group of 32 columns
(`QMat.GroupSize`, decision D22). No external packages and
no `unsafe` code are used.

- `ModelConfig` validates shapes; `Phi4Mini` is hidden
  3072, 32 layers, 24 query / 8 KV heads, head dim 128,
  partial RoPE of 96 dimensions, FFN 8192, vocab 200064,
  context 16384.
- `Kernels` provides scalar, AVX2/FMA, and row-parallel AVX2
  matvec engines with bit-identical results across batch sizes and
  thread counts. `RopeSpec` and `Attention` implement partial RoPE
  and grouped-query attention with scalar or fused fp32/int8
  kernels; `Attention` also supports per-head attention capture
  from contiguous and paged caches.
- `KvCache` and `Attention`: contiguous or paged KV storage in
  fp32 or int8. `KvPolicy` selects int8 when the maximum context is
  4096 positions or more.
- `KvPaging`: fixed-size block pool with reference counts,
  copy-on-write forks, and a shared prefix index;
  `PagedKvSequence` exposes required-free-block calculation before
  writes.
- `PrefixCache`: RAM and disk tiers for prefix blocks.
  Hits are verified and are bit-identical to cold prefill.
- `Decoder` (single sequence, with optional
  `StepIntervention`/`StepTrace` forward arguments,
  `PrefillBatched`, and `Fork`) and `BatchDecoder` (several paged
  sequences in one pool). Null intervention/trace paths remain
  bit-identical to the plain forward.
- `Sampler` (seeded xoshiro256**, temperature 0.7, top-p 0.8) and
  `StepDistribution`/`TokenSamplingMath` share ordering and top-p
  math. Distributions expose ranked candidates with logits, raw and
  filtered sampling probabilities, inclusion flags, entropies,
  paginated access, and transactional per-token logit bias/
  suppression (`WithLogitControls`).
- `TokenStepSession` (`TokenStepOptions`, `TokenStepBranch`,
  `TokenStepResult`, `TokenStepCapacityException`) drives
  interactive stepping: deterministic seed+history sampling, forced
  commits, sampling reconfiguration, copy-on-write branch
  fork/activate/discard with branch-count and free-block prechecks,
  OutputGate/stop-token/stop-sequence/repetition/context-full parity,
  and one-step or persistent candidate token controls.
- `StepIntervention` (`ResidualSite`) and `StepTrace` /
  `StepAttentionCapture` / `HeadAttentionSnapshot`: layer
  attention/MLP residual scales, per-query-head gates,
  post-attention or post-MLP residual vectors and normalized
  embedding-row directions, plus residual/head norm traces and
  optional per-head attention entropy/top-position summaries for one
  selected layer across contiguous fp32/int8 and paged caches.
- `ModelWeightInspector`: deterministic tensor summaries (shape,
  byte size, RMS, group-scale range, adapter factor norms),
  embedding norms, per-token layer projection L2 norms, and top-K
  cosine token similarity using an exact scan unless its budget is
  exceeded, then a deterministic int8-approximation/exact-shortlist
  two-stage path (`TokenSimilarity`, `TensorStatistics`,
  `ProjectionNorm`).
- `ILocalModel` / `IBatchedPrefillModel`: the interfaces
  used by tests and callers.
- `LoraAdapter`: fp32 rank-r adapters bound to the base
  file's SHA-256, applied in the decoder; prefill refuses
  while an adapter is attached.
- `BpeTokenizer`: byte-level BPE with a caller-supplied
  merge table. `ByteLevelTokenizer` reads the model's
  vocabulary and merges from the versioned weight file and
  implements the GPT-4o pre-tokenizer and special tokens.
- `WeightFile` (`tools/ModelConverter` output, format A1.2):
  versioned header, exact tensor table, tokenizer section,
  and a checksum trailer verified before parsing; header and
  vocabulary summaries can be read without loading full weights.
- `OPEN_LRD.Reasoning.Training`: `AdamW`, `LoraParameters`,
  `TrainingMath` (RMSNorm/RoPE/GQA/SwiGLU forward/backward plus
  fast AVX2 matvec), `TrainingModel`, and atomic, base-hash-bound
  `TrainingCheckpoint` for resumable C10 LoRA training.

`OPEN-LRD.ModelFormats` is the shared UI-free format layer:
`GgufReader` parses GGUF headers, metadata, and tensor tables;
`GgufTensorReader`/`GgmlBlockDecoder` stream and dequantize GGML
blocks; `SafetensorsReader` reads safetensors headers;
`A12HeaderReader`/`A12TrailerVerifier` parse and verify A1.2
headers and trailers; `ArchitectureMap`, `ModelDescriptor`, and
`TensorRole` map tensor names to canonical roles.
`tools/ModelInspector` renders read-only GGUF/safetensors reports;
`tools/ModelConverter` produces the int8 A1.2 file;
`tools/LogitCheck` compares runtime logits against an independent
fp32 reference (and has a `--step1` incremental check);
`tools/TokenizerConformance` verifies A1.2 vocabulary/merge order,
special token IDs, and source hash against the source GGUF and
writes a gzipped vocabulary JSON.

Recorded on the Phi-4-mini-reasoning file (group 32):
quantized relative logit RMS about 5.1% with top-1 13 of
13; dequantized worst max logit difference 0.0003. At 16k
positions, int8 KV decodes at about 4.4 tok/s median and
fp32 KV clears the 2.90 tok/s minimum in three of three
sessions with 12 row blocks. `RCBench/` holds the
benchmarks and compiles production sources. Its `*.cs.old`
files are superseded copies kept for reference.

Opt-in real-model tests run with
`REAL_MODEL=1 REAL_MODEL_A12=<path>` (see section 11 for
`--real-model-only`, `REAL_MODEL_RC_FULL`, and `--behavior-check`).

---

## 8b. Reasoning cache and tools

### Reasoning cache decoder

`RcDecoder` runs the paper's two-turn loop: a reasoning
turn followed by a summary turn, stopping on `\boxed{}` or
the configured budget.

- `RcConfig` holds turn count, summary and reasoning token
  budgets, and the context check.
- `RcPrompts` and `RcPromptTexts` hold versioned I_R and
  I_S prompt constants rendered through `PromptTemplate`.
  `PromptTemplates` holds versioned, hashed prompt entries
  (`paper`, `word`, `math`, `physics`, `chat`, `code`) with
  tool subsets and boxed/free answer protocols; Desktop and
  QualityGate select entries by id.
- `RcDecoder.Run` accepts an optional progress callback for
  live prefill, token, and turn updates, and uses batched
  prefill when no adapter is attached.
- The decoder does not store sessions itself. Callers use
  `AddRcSession`, then `StageRcAnswer(sessionId,
  boxedContent)` to promote the final boxed answer.
- `RcSession` and `RcTurn` records are persisted in
  partition 15.
- `RepetitionGuard` stops degenerate loops after a minimum
  amount of output.

### Knowledge retrieval

`KnowledgeRetriever` builds bounded, provenance-labeled
pre-turn context from trusted and optionally untrusted
sentences, source/group membership, conversations, and
node-link paths. Labels distinguish `[TRUSTED]` content
from `[UNTRUSTED/STAGED]` content.

### Tool calling

- `ToolCallProtocol` parses `<tool_call>` JSON blocks and
  formats `<tool_result>` responses. Blocks must close,
  cannot nest, and are length-capped.
- `ToolRunner` enforces the allowlist, per-run call limits,
  registered argument names and types, refusal results,
  result-size caps, and a maximum of 8 calls per turn.
- `ToolAllowlist` reads `tool-allowlist.json` and verifies
  its SHA-256. Every entry must name a registered function;
  write-capable functions are marked explicitly.
- The shipped allowlist covers symbolic, simulation,
  knowledge, dictionary, coding, and scratchpad skills.
  Dictionary entries carry an effect (`read`, `stage`, or
  `trust`); coding write entries are marked `write`. The
  default Desktop policy is read-only unless the separate
  operator toggles enable stage/trust, coding tools/writes, or
  the scratchpad.
- `RcDecoder` can run allowlisted knowledge, math, simulation,
  dictionary, coding, and scratchpad calls after each
  reasoning turn and feed results into the next summary
  context. Without a runner the decoder is unchanged.

### Dictionary tools and the trust path

- **Read** tools retrieve symbols, words, sentences, senses,
  usages, groups, and reconstructed text. They are enabled
  with the normal knowledge tools.
- **Stage/edit** tools create or modify untrusted boxes
  only. They are opt-in in the Desktop and use bounded
  text and placeholder-only identity edits.
- **Trust** tools request promotion of staged symbols,
  words, sentences, or sentence subgraphs. Promotion runs
  only through `TrustPromotionService`: dependency and
  output-gate pre-checks, two-model consensus outside the
  graph lock, a definition-hash stale check, then a
  write-lock commit and audit record.
- Consensus uses two distinct model families and requires
  both to approve at an agreement score of at least 0.80.
  The default transport is the local OpenCode gateway at
  `http://127.0.0.1:4096`; an OpenAI-compatible override is
  available. Missing credentials, timeouts, parse failures,
  low scores, and direct conflicts fail closed to
  `UNCERTAIN`/untrusted. Transient 429/5xx responses retry
  at most twice with jitter.
- A Desktop operator confirmation is the explicit fallback
  when consensus does not approve; direct conflicts stay
  quarantined. Headless runs deny because no confirmation
  handler exists.
- Successful sentence promotions attach a deterministic
  trusted provenance group/source named for both models.
  Decisions append JSON lines to `trust-audit.jsonl` beside
  the executable; keys and authorization headers are never
  recorded.
- Trust tools, prompts, and approvals are disabled unless
  the Desktop stage/trust toggles are on. Trust quotas are
  10 per run and 1 per turn, reserved before network I/O and
  refunded on refusal, cancellation, or error.

### Output gate

Model output is checked before it leaves the system. RC
turns and `StageRcAnswer` are gated. A blocked turn ends
the RC run with `OutputBlockedException`. Rules come from
`output-gate.json` next to the executable.

- `InitializeCore(expectedOutputGateSha256)` reads the
  file once, verifies its SHA-256 in constant time, and
  builds an immutable gate.
- There is no reload API. Rules are fixed for the process.
- Every RC turn is checked as it is decoded. A match ends
  the run with `OutputBlockedException` (rule, path,
  token index and ID, trigger text), and the block is
  logged to `OutputGate.Blocks`. Rules whose match could
  exceed the window are rejected at load.
- `ResetCore()` clears the gate; RC runs need a fresh
  init.
- Pattern rules are defense in depth. They do not stop a
  manipulated model from producing text no rule lists.
  Never execute model output without a parser and an
  allowlist.

---

## 9. Physics simulation

`OPEN_LRD.PhysicsSim` is a pure C# simulation package with
UI-free modules, laws, solvers, experiments, headless runners,
and result/replay formats.

### Core and numerics

- `VecN` supports arbitrary dimensions with an optimized
  3D fast path.
- `Integrators` provides velocity Verlet and RK4, plus the
  deterministic `FixedStepLoop`.
- `ConjugateGradient`, `BiConjugateGradientStabilized`, and
  `Fft` provide sparse linear solvers and radix-2/Bluestein
  transforms.
- `PairLaw`/`NewtonianGravity`/`Coulomb` and
  `ExpressionPairLaw` define pair forces and potentials;
  `ExpressionPairLaw` reads a two-line force/potential law for
  graph-registered expression laws.
- `NBodySystem` supports Newtonian gravity and Coulomb
  pair laws, softening, optional cutoffs, and energy and
  momentum diagnostics.
- `SimResultFile` writes and reads CSV or binary result tables
  with atomic replacement; `SimConfig` parses and validates JSON
  run configuration under `SimLimits`.
- `SimRunner` runs `nbody` and `graphlattice` headless runs and
  returns result paths, metrics, metadata, optional snapshot/replay
  files, and optional emergence trace information.

### Graph lattice

- `GraphLatticeTopology` builds validated sparse undirected
  topologies with optional deterministic layout coordinates:
  chain, ring, square/triangular/cubic lattices (periodic or
  open), octahedron/icosahedron (geodesic subdivisions),
  dodecahedron, random-geometric and Poisson-disc graphs, and
  explicit edges.
- `GraphLatticeSystem` simulates per-node vector states on a graph
  with synchronous double-buffered ticks, pluggable wave laws and
  dynamic routing-cost laws, frozen/clamped edge costs,
  law-independent canonical-load overflow redistribution with
  carry-forward residual conservation, optional per-component
  bounds, splash propagation, deterministic parallel wave
  application at a node threshold (bit-identical to serial), and
  optional deterministic noise and dynamic shortcut rewiring.
- `WaveLawRegistry` ships five conservative wave laws: linear,
  nonlinear local-potential, first-order edge flux, complex NLS
  (symplectic rotation/dispersion with optional nonlinear
  mobility), and second-order position-Verlet.
  `RoutingCostLawRegistry` ships static, load-compressed,
  wave-modulated, and stateful-relaxed routing-cost laws. Laws
  declare parameter schemas, optional energy diagnostics,
  stability/CFL limits, and shortcut affinities; configuration
  validation and pre-step runtime checks reject unstable steps
  before state changes.
- `GraphLatticeNoiseOptions` injects optional deterministic initial
  or per-step node-state noise, immediate edge-cost noise, and
  graph-diffusion spatially correlated noise with optional warmup
  and ramp windows.
- `GraphLatticeRewiringOptions` optionally adds bounded
  deterministic shortcut edges on an interval with uniform,
  clustering, or spreading selection (or law affinity),
  force/energy weighting, and flux/age pruning.
  `OverflowRedistributor` implements bounded-cascade overflow
  redistribution with pending carry-forward residual.
- `GraphLatticeSnapshot` is the immutable tick contract
  (topology endpoints, state/saturation/dominant components, edge
  costs/fluxes, layout positions, and diagnostics).
  `GraphLatticeCostEmbedding` provides decoupled fixed or
  routing-cost spring projections.

### Quantum lattice

`QuantumLatticeSystem` is a unitary tight-binding quantum lattice
on a `GraphLatticeTopology` (`H = coupling * L + diag(onsite)`),
using a Strang-split onsite phase rotation and a unitary
Crank-Nicolson hopping step solved with BiCGSTAB. It provides
onsite potentials, Hamiltonian application, expectation energy,
Born sampling, and an optional local probability-saturation cap
with residual reporting. It is currently a library/testbed module
and is not yet wired into headless run configuration.

### Experiments and analysis

- `GraphLatticeExperiments` provides reproducible presets:
  soliton-stability/eigenstate, geodesic bending, two-arm
  interferometer (with optional non-local shortcut, phase shift,
  and arm blocking), and two-packet collision.
- `GraphLatticeRunMetrics` and `GraphLatticeAnalysis` summarize
  conservation, peak saturation, overflow, wave energy, cluster
  lifetime, stability overlap, dominant temporal/spatial
  frequencies, deflection, detector coincidence/anti-coincidence/
  visibility, and emergence fields.
- `GraphLatticeEmergenceAnalyzer` and `GraphLatticeEmergenceOptions`
  implement conservative emergence classification (`none`,
  `stable-structure`, `traveling-front`, `cyclic`, or `mixed`)
  with selectable profiles, precursor/formation timing, and
  per-step trace rows.
- `GraphLatticeSweepRunner` executes deterministic mixed-radix
  parameter sweeps from a JSON file (`module: graphlattice-sweep`)
  with typed numeric/string/boolean axes (or numeric ranges),
  `wave.*`/`routingCost.*` overrides, a 10,000-run cap, and a
  summary CSV.

### Headless runs, snapshots, and viewer

- `SimConfig` supports `nbody` and `graphlattice` modules with
  topology, law/parameter, noise, rewiring, snapshot, and emergence
  settings under `SimLimits`; `GraphLatticeRunConfig` resolves the
  topology, law parameters, options, emergence settings, initial
  state, and reproducibility config hash.
- `SimRunner` writes `<run>.csv` or `<run>.bin` results and, for
  graph-lattice runs, `<run>.meta.json` metadata, optional
  `<run>.snapshots.bin` replay data, and `<run>.emergence.csv` when
  emergence is classified.
- `GraphLatticeSnapshotFile` and `GraphLatticeSnapshotWriter`
  stream versioned binary snapshots atomically.
  `GraphLatticeLiveSession` runs a background solver with a bounded
  ring buffer, pause, single-step, resume, and published/dropped
  counters.
- `GraphLatticeGraphImport` builds a bounded deterministic graph
  lattice from a trusted OPEN-LRD subgraph with node/edge
  mappings, collapsed directed-assertion provenance, and
  existing-core or BFS ring layout coordinates.
- `SimGraphBridge` stores pair-law text and run/parameter/result
  records as trusted graph nodes and links through batched writes.
  Configs with `graphDir` load/materialize/run/record/save the
  store in an isolated core so the process-wide
  `LRD_Core.Instance` is never reset or mutated.
- `SimEntry` is the `--sim <run.json>` CLI used by Desktop
  startup. `GraphLatticeViewerWindow` replays snapshot files with
  playback, scrubbing, embedding modes, saturation/flux filtering,
  component solo/mute, 2D slice, node probing, and emergence
  sidecars (see section 7).
- `SimSkills` exposes `RunSimulation`/`ReadResultSummary` to the
  tool path under the fixed `sim-skills.json` output root (see
  section 8).

---

## 10. Core API

```csharp
LRD_Core core = LRD_Core.Instance;
core.InitializeCore();

core.AddTrustedSense(sense);
core.AddTrustedSymbol(symbol);
core.AddTrustedWord(word);
core.AddTrustedSentence(sentence);

core.AddReasoningLink(
    sourceNodeId,
    targetNodeId,
    NodeRelationType.Implies,
    confidence: 0.9,
    evidenceTargetId: evidenceId);

Graph<Guid> snapshot = core.BuildSkillsGraphSnapshot(
    NodeRelationType.Implies,
    NodeLinkOrigin.Reasoning,
    minimumConfidence: 0.7);
```

Use `GetTrustedNodeByTarget(...)` to resolve canonical
nodes and `FindTrustedNodes(...)` for filtered queries.
Use `OpenDiskStore(...)` and
`MaterializeDiskStore()` to switch between paged and
mutable storage. Use `BeginReasoningWriteBatch()` for
atomic multi-object writes.

Sessions and answers:

```csharp
core.AddRcSession(session);
Guid answerId = core.StageRcAnswer(session.SessionId, boxedText);
```

Link learning:

```csharp
LinkPathSearchResult paths = core.FindBestLinkPath(
    sourceNodeId, targetNodeId, options);

LinkFeedbackResult feedback = core.ApplyOutcomeFeedback(
    sourceNodeId, targetNodeId, observedOutcome: 1.0,
    learningRate: 0.1, options);
```

### Core invariants

1. IDs are non-empty and identities complete before
   promotion.
2. Trusted foundation identities and memberships are
   append-only.
3. Structural links match foundation membership and
   cannot be edited through semantic-link APIs.
4. Trusted node labels and function definitions are
   immutable.
5. Link mutations preserve adjacency and graph
   consistency, including symmetric assertions.
6. Checkpoint imports validate staged state before
   replacing or merging current state.
7. Multi-object writes commit atomically or leave no
   partial state.

---

## 11. Smoke tests and benchmarks

`OPEN-LRD.SmokeTests` is a console runner with no external
test framework. It compiles selected core sources through
explicit `Compile Include` entries (add any new `OPEN-LRD/`
source file there when the smoke suite should exercise it). It
covers:

- core identity, lifecycle, concurrency, and graph invariants;
- node layout, provenance, and presentation behavior;
- checkpoint paging, integrity, merge, and migration;
- foundation validation, conversations, functions, usage
  definitions, expression parsing, and lossless file parsing and
  writing;
- mathematics, numerical methods, statistics, optimization,
  and graph algorithms;
- units, measurement, physics, and extreme scalars;
- link learning, label ranking, knowledge retrieval, dictionary
  tools, coding tools/policy/audit, scratchpad, the consensus
  trust path, and output gating;
- the local inference runtime: kernels, attention, KV paging,
  prefix caching, batched decoding, tokenizer, adapter, weight
  inspector, A12 import and cross-linking, live token stepping
  and branches, token controls, interventions/traces, and
  attention capture;
- PhysicsSim: N-body, graph-lattice topologies, laws, overflow,
  noise, rewiring, snapshots, visualization, import, emergence,
  experiments and sweeps, quantum lattice, and graph-store
  isolation.

The default suite prints its pass count when run. With
`--scale-gate` (or `OPEN_LRD_RUN_SCALE_GATE=1`) it adds two heavy
checks: the seeded 10k-node/100k-link calibration gate and a
worst-case search benchmark with tie-heavy layered and
parallel-edge graphs. Use the printed count rather than
hard-coding one.

Optional real-model tests are skipped unless `REAL_MODEL=1` and
`REAL_MODEL_A12=<path>` are set. `--real-model-only` runs only
those tests (and exits nonzero if they were skipped);
`REAL_MODEL_RC_FULL=1` enables the full RC budget;
`--behavior-check` requires `REAL_MODEL_A12` and runs the
behavior comparison. `--dispatch-diag` prints registered and
rejected dispatcher capabilities and scalar expression function
keys.

`OPEN-LRD.Desktop.Tests` is a Windows-only STA runner for MVVM
primitives, view models, mock and real core services, direct
prompt formatting, main/tools/workbench view models, visualizer
and live-reasoning behavior, graph-lattice viewer behavior, and
window/3D lifecycle. Run it on Windows for the printed pass count
(WSL checks compilation only). The standalone format and
inspector test runners are listed in sections 1 and 12.

Benchmarks use a Release build. Discard the first pass as
warm-up and record only a later pass. Store load:

```bash
dotnet run -c Release --project \
  OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj -- \
  --store-bench 1000000 5
```

Other smoke benchmarks: `--merge-bench`, `--recalc-bench`,
`--link-path-bench`, `--layout-bench`, `--graphlattice-bench`,
and `--dispatch-diag`. Results are recorded in `Benchmark.md`.

---

## 12. Auxiliary tools

These projects are not in the solution and build from their
own `.csproj` (shared source used by several training/evaluation tools
lives in `tools/Shared/`):

- `OPEN-LRD.ModelFormats` (solution library) and
  `OPEN-LRD.ModelFormats.Tests`: GGUF, safetensors, and A12
  readers, GGML block decoding, streaming tensor reads, and
  architecture/tensor-role mapping; the separate test project is
  a plain console runner with no NuGet packages.
- `tools/ModelInspector` and `tools/ModelInspector.Tests`:
  read-only GGUF/safetensors header, tensor table, vocabulary,
  and source-hash inspection over the shared format layer, plus
  its standalone regression runner; reports can be written
  atomically with `--out` or `--append`.
- `tools/HardInspector` and `tools/HardInspector.Tests`: opt-in
  deep integrity scanner for GGUF, safetensors, and A12 files,
  with deterministic markdown findings and exit code 4 when deep
  findings meet the `--fail-on` threshold (default suspect), plus
  its fixture/exit-code test runner.
- `tools/ModelConverter`: converts the BF16 GGUF source to the
  int8 A1.2 weight format, splits fused tensors, and records the
  source hash. Rebuild it after inference changes.
- `tools/LogitCheck`: compares runtime logits against an
  independent fp32 reference, quantized or dequantized, and
  includes the `--step1` incremental check.
- `tools/TokenizerConformance`: verifies A1.2 vocabulary/merge
  order, special token IDs, and source hash against the source
  BF16 GGUF, and writes a gzipped vocabulary JSON.
- `tools/QualityGate`: runs the C9 int8-vs-reference gate
  (`--mode gate`), the non-gating category report
  (`--mode category`), the C12 L0/L1 feedback-direction harness
  (`--mode direction`), and manifest output (`--mode manifest`).
  Its physics cell is fed by the sim-authored items in
  `tools/QualityGate/sim-items-seed20261203.jsonl` with per-item
  configs in `tools/QualityGate/sim-configs/` (regenerate with
  `dotnet run --project Generator -- sim --out tools/QualityGate`);
  after `<model> <seed>`, select it with
  `--mode category --category physics
  --generated tools/QualityGate/sim-items-seed20261203.jsonl`.
- `tools/GcideImport`: full GCIDE corpus import, `.a12`
  vocabulary/BPE graph import, GCIDE-to-vocabulary cross-linking,
  and A1.2 vocabulary verification modes.
- `tools/Trainer`, `tools/TrainingData`, `tools/TrainingSamples`,
  `tools/TrainingMeasure`, and `tools/TrainingEval`: C10 manifest
  construction from generated/published corpora, rejection
  sampling, throughput/step measurement, resumable LoRA training
  with LR sweeps and `.lora` export, and held-out evaluation.
- `Generator/`: self-contained RC corpus generator with `generate`
  and `selftest` commands and C9-B sim-authored physics items and
  configs with `sim`, using exact self-computed reference answers.
  Published corpora are supplied separately to the training tools,
  not imported by Generator; generated output is ignored.
- `RCBench/`: inference and attention benchmarks that compile
  production inference sources directly. Rebuild after inference
  changes; keep `C6_WARMUP` at 1 or more. Its `*.cs.old` files are
  superseded copies kept for reference.

## License and attribution

OPEN-LRD is licensed under the GNU General Public License v3 (`LICENSE.txt`).
Third-party training and evaluation data remain under their own licenses (MIT and
CC BY-SA 4.0); see `THIRD-PARTY-NOTICES.md` for sources, versions, and usage.
Adapters trained on CC BY-SA data carry share-alike obligations when distributed.
GCIDE-derived dictionary content imported into the store remains GPL v3 or later.
