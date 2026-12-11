# OPEN-LRD

OPEN-LRD is a .NET 10 relational knowledge graph and
computational engine built with C#. It stores lexical,
structural, and functional knowledge; links trusted data
with provenance; persists graph state in partitioned binary
checkpoints; and includes mathematics, physics, statistics,
graph algorithms, a local transformer inference runtime, and
a strict-MVVM WPF desktop application.

The engine is a UI-free `net10.0` class library. The WPF
front end is a separate `net10.0-windows` project.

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
- Engine library target: `net10.0`.
- Desktop application target: `net10.0-windows`.
- Cross-platform smoke test target: `net10.0`.
- Desktop test target: `net10.0-windows`.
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

---

## 2. Architecture

The solution contains four projects:

- `OPEN-LRD` is the UI-free engine class library.
- `OPEN-LRD.Desktop` is the WPF MVVM desktop application.
- `OPEN-LRD.SmokeTests` is a dependency-free console
  verification suite that compiles selected core sources
  directly.
- `OPEN-LRD.Desktop/Tests` is a Windows-only STA console
  runner for MVVM, service, integration, and UI lifecycle
  tests.

The engine project contains:

- `LRD_Core.cs`: trusted and untrusted registries,
  graph indexes, lifecycle, link learning, and persistence
  APIs.
- `Foundations/`: lexical boxes, functions, nodes,
  conversations, expressions, vectors, and value types.
- `Persistence/`: binary serializers and partitioned
  checkpoint storage.
- `Skills/`: computational, mathematical, physical,
  knowledge-query, and dictionary tool libraries.
- `Tools/`: lossless character-grid file parsing and
  writing.
- `Reasoning/`: link learning (`LinkLearning.cs`), the
  local inference runtime (`Inference/`), the reasoning
  cache decoder (`RcDecoder.cs`), prompt templates,
  knowledge retrieval, tool calling, the output gate, and
  the two-model consensus trust path (`Consensus/`).
- `Model_Importer/` and `Gcide_Importer/`: `.a12`
  vocabulary/BPE merge import, GCIDE lexical import, and
  deterministic cross-linking.
- `Config/`: hash-pinned tool allowlist, output gate, and
  simulation skill configuration.
- `PhysicsSim/`: vector math, integrators, solvers, FFT,
  N-body, headless simulation, result files, and graph
  bridging.
- `IngestionPipeline/`, `ExGenPipeline/`, and
  `Reasoning/Reasoning_1.cs`: empty placeholder classes.

`OPEN-LRD.Desktop` separates MVVM primitives, services,
view models, views, and a 3D graph control. It references
the engine only as a library. WPF startup, dialogs,
dispatcher access, navigation, and the `--sim` headless
entry point live in the Desktop project.

`GraphSynchronization` protects core state and mutable
foundation objects with a shared synchronization lock.
Multi-object mutations use `BeginReasoningWriteBatch()` or
`SuspendPresentationRecalculation()` so presentation is
recomputed once and failed writes leave no partial state.

Projects outside the solution (`Generator/`, `RCBench/`,
and `tools/`) build and run from their own `.csproj`.
`RCBench`, `tools/LogitCheck`, and `tools/ModelConverter`
compile production inference sources directly.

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
  memory budget, supports cooperative cancellation, and
  reports per-partition progress. A store whose complete
  persisted `NodePresentations` partition validates reuses
  those presentations instead of recalculating them.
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
models contain no WPF references; views use `RelayCommand`,
`AsyncRelayCommand`, and an `EventToCommand` behavior.
Services cover core access, dialogs, dispatching, and
navigation.

### Launcher

`MainWindow` provides the top-level launcher. **Launch Core**
initializes `LRD_Core` and updates telemetry: graph epoch,
trusted/untrusted node counts, trusted link count, storage
mode, output-gate status, and loaded-model status. An
`Enable Output Gate` toggle defaults to on and verifies the
shipped `output-gate.json` SHA-256 before initializing.

### Tools, staging, and promotion

- Source and group attribution from real `SourceBox` and
  `GroupBox` identities.
- Chunked file ingestion through `Tool_1` and
  `ConversationCodec`, with auto-detected or overridden
  encodings, bounded file/chunk counts, progress reporting,
  and cancellation. Staged lexical data is untrusted by
  default.
- Direct text ingestion into untrusted sentence subgraphs
  with a dry-run preview.
- Staging review for untrusted sentences, words, and
  symbols; token classification across `PartOfSpeech`;
  `SenseBox` metric calculation; and atomic prevalidated
  promotion into trusted groups.
- Checkpoint operations: export, replace/merge import,
  paged open, materialize, flush, compact, validate,
  upgrade, and partition diagnostics.

### Reasoning workbench

The NLP workbench hosts four tabs:

1. **Graph explorer:** search trusted and untrusted nodes,
   inspect summaries, assert typed links, run
   `FindBestLinkPath`, and apply outcome feedback.
2. **Skills runner:** evaluate and transform expressions
   through `ExpressionParser` and `SymbolicSkills`, browse
   registered `MathFunctionDispatcher` capabilities, and
   dispatch or stage `FunctionBox` definitions.
3. **Reasoning cache:** load an `.a12` model and optional
   `.lora` adapter, render the I_R/I_S prompts, stream
   prefill and tokens, run sessions, and stage boxed
   answers. Optional pre-turn `KnowledgeRetriever`
   grounding and mid-run allowlisted tool calls are
   available.
4. **Direct prompt:** single-turn general prompts with
   optional ChatML framing, streaming, and the same gate
   and grounding options, without the RC template.

### 3D visualizer

`VisualizerWindow` renders core-provided node positions,
colors, and sizes plus links in a batched `Viewport3D`.
`Graph3DControl` provides a fly/orbit camera, raycast
picking, selection and hover highlights, and decluttered 2D
labels. The side panel unifies node and link inspection and
parameter search. View settings expose six sliders
(movement speed, rotation speed, mesh scale, minimum
weight/similarity, semantic top-K, and cluster node budget),
plus label and overlay toggles. Layout biases remain
core-only.

### Headless simulation

The Desktop project owns the `--sim <run.json>` entry point.
It runs a configured headless simulation without a window
and writes a result file.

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

### Symbolic, simulation, and knowledge skills

- **`SymbolicSkills`:** string-in/string-out simplify,
  expand, factor, substitute, differentiate, integrate,
  evaluate-at, and polynomial-coefficient operations.
- **`SimSkills`:** `RunSimulation` reads only a plain config
  file name from `sim-configs` next to the executable and
  writes only under the configured output root.
  `ReadResultSummary` returns bounded column statistics
  and head/tail rows.
- **`KnowledgeSkills`:** read-only `SearchSentences`,
  `GetGroupSentences`, `SearchGraphNodes`, `GetNodeLinks`,
  and `FindBestGraphPath` queries over core data. These
  are marked non-deterministic for dispatch.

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
- `Kernels`: scalar, AVX2, and row-parallel matvec/matmat.
  Output is bit-identical across batch sizes.
- `KvCache` and `Attention`: contiguous or paged KV storage
  in fp32 or int8. `KvPolicy` selects int8 when the maximum
  context is 4096 positions or more.
- `KvPaging`: fixed-size block pool with reference counts,
  copy-on-write forks, and a shared prefix index.
- `PrefixCache`: RAM and disk tiers for prefix blocks.
  Hits are verified and are bit-identical to cold prefill.
- `Decoder` (single sequence, with `PrefillBatched`) and
  `BatchDecoder` (several paged sequences in one pool).
- `Sampler`: seeded xoshiro256**, temperature 0.7, top-p 0.8.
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
  and a checksum trailer verified before parsing.

`tools/ModelInspector` inspects GGUF and safetensors
headers, tensor tables, vocabularies, and source hashes
through `OPEN-LRD.ModelFormats`, which also decodes the
GGML quantized types and maps tensor roles for the tools.
`tools/ModelConverter` produces the int8 A1.2 file.
`tools/LogitCheck` compares the runtime against an
independent fp32 reference. `tools/TokenizerConformance`
checks the tokenizer against external golden vectors.

Recorded on the Phi-4-mini-reasoning file (group 32):
quantized relative logit RMS about 5.1% with top-1 13 of
13; dequantized worst max logit difference 0.0003. At 16k
positions, int8 KV decodes at about 4.4 tok/s median and
fp32 KV clears the 2.90 tok/s minimum in three of three
sessions with 12 row blocks. `RCBench/` holds the
benchmarks and compiles production sources. Its `*.cs.old`
files are superseded copies kept for reference.

Opt-in real-model tests run with
`REAL_MODEL=1 REAL_MODEL_A12=<path>`.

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
  and result-size caps.
- `ToolAllowlist` reads `tool-allowlist.json` and verifies
  its SHA-256. Every entry must name a registered function;
  write-capable functions are marked explicitly.
- The shipped allowlist covers symbolic, simulation,
  knowledge, and dictionary skills. Dictionary entries
  carry an effect (`read`, `stage`, or `trust`); the
  default policy is read-only.
- `RcDecoder` can run allowlisted calls after each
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

`OPEN_LRD.PhysicsSim` is a pure C# simulation package.

- `VecN` supports arbitrary dimensions with an optimized
  3D fast path.
- `Integrators` provides velocity Verlet and RK4, plus a
  fixed-step loop. Determinism comes from the caller.
- `ConjugateGradient` and `Fft` provide a sparse linear
  solver and radix-2/Bluestein transforms.
- `NBodySystem` supports Newtonian gravity and Coulomb
  pair laws, softening, optional cutoffs, and energy and
  momentum diagnostics.
- `ExpressionPairLaw` reads a two-line force/potential
  law, enabling graph-registered expression laws.
- `SimResultFile` writes and reads CSV or binary result
  tables with atomic replacement.
- `SimConfig` parses and validates JSON run configuration
  under `SimLimits`. Laws are referenced by label only.
- `SimRunner` runs a headless simulation and returns
  summary and result information.
- `SimGraphBridge` registers law nodes, run source nodes,
  parameter links, and result references in the knowledge
  graph through batched writes.
- `Open-LRD.Desktop --sim <run.json>` runs a headless
  simulation with no window.

Registered laws are internal to tests; expression laws
reach a run through an existing store. Each graph run
materializes and rewrites the store, so cost grows with
store size.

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
explicit `Compile Include` entries. It covers:

- core identity, lifecycle, concurrency, and graph
  invariants;
- node layout, provenance, and presentation behavior;
- checkpoint paging, integrity, merge, and migration;
- foundation validation, conversations, functions, usage
  definitions, and expression parsing;
- lossless file parsing and writing;
- mathematics, numerical methods, statistics,
  optimization, and graph algorithms;
- units, measurement, physics, and extreme scalars;
- link learning, label ranking, physics simulation,
  knowledge retrieval, dictionary tools, the consensus
  trust path, output gating, and the inference runtime
  (kernels, attention, KV paging, prefix caching, batched
  decoding, tokenizer, adapter).

The default suite reports **548 passed, 0 failed**. With
`--scale-gate` it runs two more heavy checks (550 total):
the seeded 10k-node/100k-link calibration and a worst-case
search benchmark with tie-heavy and parallel-edge graphs.
Re-measure and use the printed count rather than
hard-coding a number.

Optional real-model tests are skipped unless `REAL_MODEL=1`
and `REAL_MODEL_A12=<path>` are set.

`OPEN-LRD.Desktop.Tests` is a Windows-only STA runner for
MVVM primitives, view models, mock and real core services,
and window/3D lifecycle. The runner registers **67 tests**;
run it on Windows for the printed pass count (WSL checks
compilation only).

Benchmarks use a Release build. Discard the first pass as
warm-up and record only a later pass. Store load:

```bash
dotnet run -c Release --project \
  OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj -- \
  --store-bench 1000000 5
```

Other smoke benchmarks: `--merge-bench`, `--recalc-bench`,
`--link-path-bench`, and `--dispatch-diag`. Results are
recorded in `Benchmark.md`.

---

## 12. Auxiliary tools

These projects are not in the solution and build from their
own `.csproj`:

- `tools/ModelInspector`: read-only GGUF and safetensors
  header, tensor table, vocabulary, and source-hash
  inspection over the shared format layer.
- `OPEN-LRD.ModelFormats` (solution library): GGUF,
  safetensors, and A12 readers, GGML block decoding,
  streaming tensor reads, and architecture/tensor-role
  mapping. It has no runtime or UI dependency.
- Coding tools: `CodingSkills.Read`, `Grep`, `Glob`, `ListDirectory`, and
  `FileInfo` inspect an operator-selected workspace; approved `Edit`/`Create`
  are separately opt-in.
- RC scratchpad: `ScratchpadSkills.Stage` keeps a bounded per-run working memory
  that is injected into the next reasoning turn when enabled.
- `tools/HardInspector`: opt-in deep integrity scanner for
  GGUF, safetensors, and A12 files, with deterministic
  markdown findings and exit code 4 on suspect anomalies.
- `tools/ModelConverter`: converts the BF16 GGUF source to
  the int8 A1.2 weight format, split fused tensors, and
  record the source hash. Rebuild it after inference
  changes.
- `tools/LogitCheck`: compares runtime logits against an
  independent fp32 reference, quantized or dequantized.
- `tools/TokenizerConformance`: checks the tokenizer
  against external golden vectors.
- `tools/QualityGate`: runs the C9 int8-vs-reference gate,
  the non-gating category report, and the C12 L0/L1
  feedback-direction harness. Its physics cell is fed by the
  sim-authored items in `tools/QualityGate/sim-items-seed20261203.jsonl`
  with per-item configs in `tools/QualityGate/sim-configs/`
  (regenerate with `Generator sim --out tools/QualityGate`);
  run it with `--mode category --category physics
  --generated tools/QualityGate/sim-items-seed20261203.jsonl`.
- `tools/GcideImport`: imports the `.a12` vocabulary/BPE
  graph, the full GCIDE corpus, and the lexical cross-links.
- `tools/Trainer`, `tools/TrainingData`, `tools/TrainingSamples`,
  `tools/TrainingMeasure`, and `tools/TrainingEval`: C10
  manifest, sampling, measurement, training, and evaluation.
- `Generator/`: generates the fixed RC corpus and imports
  published sources. Generated output is ignored.
- `RCBench/`: inference and attention benchmarks that
  compile production inference sources directly. Rebuild
  after inference changes; keep `C6_WARMUP` at 1 or more.

## License and attribution

OPEN-LRD is licensed under the GNU General Public License v3 (`LICENSE.txt`).
Third-party training and evaluation data remain under their own licenses (MIT and
CC BY-SA 4.0); see `THIRD-PARTY-NOTICES.md` for sources, versions, and usage.
Adapters trained on CC BY-SA data carry share-alike obligations when distributed.
GCIDE-derived dictionary content imported into the store remains GPL v3 or later.
