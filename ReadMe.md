# OPEN-LRD

OPEN-LRD is a .NET 10 relational knowledge graph and
computational engine built with C# and WPF. It stores
lexical, structural, and functional knowledge; links
trusted data with provenance; persists graph state in
partitioned binary checkpoints; and includes mathematics,
physics, statistics, and graph algorithms.

## Contents

1. [Build](#1-build)
2. [Architecture](#2-architecture)
3. [Core lifecycle](#3-core-lifecycle)
4. [Foundations](#4-foundations)
5. [Node graph](#5-node-graph)
6. [Persistence](#6-persistence)
7. [Tools and UI](#7-tools-and-ui)
8. [Skills library](#8-skills-library)
   - [Local inference runtime](#8a-local-inference-runtime)
9. [Core API](#9-core-api)
10. [Smoke tests](#10-smoke-tests)

---

## 1. Build

- Runtime: .NET 10.
- WPF application target: `net10.0-windows`.
- Smoke test target: `net10.0`.
- External packages: none.
- Nullable analysis and warnings-as-errors are enabled.

Build the solution:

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

---

## 2. Architecture

The solution contains two projects:

- `OPEN-LRD` is the WPF application and engine.
- `OPEN-LRD.SmokeTests` is a dependency-free
  console verification suite.

The application project contains:

- `LRD_Core.cs`: trusted and untrusted registries,
  graph indexes, lifecycle, and persistence APIs.
- `Foundations/`: lexical boxes, functions, nodes,
  conversations, expressions, and value types.
- `Persistence/`: binary serializers and partitioned
  checkpoint storage.
- `Skills/`: computational, mathematical, and
  physical function libraries.
- `Tools/`: lossless character-grid file parsing and
  writing.
- `Reasoning/`: link learning (`LinkLearning.cs`) and the
  local inference runtime (`Inference/`, see section 8a).
- `IngestionPipeline/`, `ExGenPipeline/`, and
  `Reasoning/Reasoning_1.cs`: empty placeholder classes.
  No ingestion or generation logic exists yet.

`GraphSynchronization` protects core state and mutable
foundation objects with a shared synchronization lock.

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
- Opening or streaming a validated checkpoint also
  initializes the core.
- Loading a checkpoint does not inject missing defaults.
- `ResetCore()` clears registries, graph indexes,
  presentations, caches, and disk handles.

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
- **`SentenceBox`:** ordered word IDs and a sense ID.
  Dictionary-based construction sorts positions.
- **`SenseBox`:** sentence membership, leading and
  trailing words, and finite position metrics.
- **`UsageBox`:** ordered, deduplicated sentence IDs.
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

### Conversation containers

- `ConversationText` maps `UInt128` IDs to strings.
- `ConversationSymbolic` maps `UInt128` IDs to symbol
  ID sequences.
- Range additions snapshot and validate all input
  before mutation.
- Sequential ID allocation is checked for overflow.
- Symbol sequences reject `Guid.Empty` and are copied
  defensively.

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
settings are persisted with checkpoints.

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
- 1 million maximum collection items.
- 4,096 maximum cached records per partition in paged mode.

Function scalar records support `BigInteger`, `Fraction`,
Foundation `Vector2`/`Vector3`, `Complex`, `double[]`, and
`int[]` in addition to the original scalar types. Extended
values use bounded, tagged encodings. `GetDiskStoreDiagnostics()`
reports partition counts/sizes, cache hit/miss totals, and
the most recent validation error for an attached store.

Writes stage checkpoint files in a sibling directory,
validate the output, and then replace the destination.

### Streaming and merge

- `StreamTrustedDictionariesToDisk(...)` writes a
  checkpoint.
- `OpenDiskStore(...)` validates and pages records on
  demand with bounded LRU caches.
- `MaterializeDiskStore()` loads paged records into
  mutable in-memory dictionaries.
- `FlushTrustedDiskStore()`, `CompactTrustedDiskStore()`,
  and `ValidateDiskStore()` manage attached stores.
- Imports can replace current state or merge into it.
  Merge validates identities, reconciles container
  memberships, references, nodes, links, and layouts
  before installing state. Shared conversation and session
  IDs must have identical content, or the merge is
  rejected. Link costs follow the layout merge preference
  (`BaseWins` or `IncomingWins`).
- A `LinkCosts` record for an unknown assertion is skipped
  on load and on merge. Each skip calls `Debug.WriteLine`
  and adds a message to `LRD_Core.StoreWarnings`, which is
  cleared on each load or merge.
- Format version 1 loads read-only and can be upgraded
  atomically to version 2.

---

## 7. Tools and UI

### Character-grid file tool

`Tool_1` reads files into a rectangular character grid
and writes them back through `FileGridDocument`.

- Supported encodings: UTF-8, UTF-16 LE/BE, UTF-32
  LE/BE, and Latin-1.
- BOMs, strict UTF validation, binary fallback, and
  explicit encoding overrides are supported.
- Text rows preserve line-ending characters and logical
  row lengths. Binary fallback preserves byte values.
- Writers validate before replacing the destination and
  use a temporary sibling file for safe replacement.

### WPF launcher

`MainWindow` provides the top-level launcher. The
**Launch Core** action initializes `LRD_Core` and updates
the running status.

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

---

## 8a. Local inference runtime

`OPEN_LRD.Reasoning.Inference` is a pure C# decoder for a
small transformer shape (RMSNorm, RoPE, GQA, SwiGLU).
Weights are int8 with fp32 scales per group of 128 columns (`QMat`,
D22 in `.plans/ReasoningLayer2.md`).
No external packages and no `unsafe` code are used.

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
- `ILocalModel`: interface used by tests and callers.

`BpeTokenizer` implements byte-level BPE with a
caller-supplied merge table. The Phi-4-mini-reasoning
vocabulary and the versioned weight-file loader are not
yet present. The runtime cannot yet run a real model end
to end. Benchmarks live in `RCBench/`, which
compiles the production sources. Its `*.cs.old` files are
superseded copies kept for reference.

---

### Output gate

Model output is checked before it leaves the system. RC
turns and `StageRcAnswer` are gated. A blocked turn ends
the RC run with `OutputBlockedException`. Rules come from
`output-gate.json` next to the executable.

- `InitializeCore(expectedOutputGateSha256)` reads the
  file once, verifies its SHA-256 in constant time, and
  builds an immutable gate. A missing, mismatched, or
  invalid file fails init and leaves the core unchanged.
  The parameterless `InitializeCore()` initializes without
  a gate; RC runs refuse on such a core.
- `ResetCore()` clears the gate. RC runs need a fresh
  init.
- There is no reload API. Rules are fixed for the process.
- Every RC turn is checked as it is decoded. A match ends
  the run with `OutputBlockedException` (rule, path,
  token index and ID, trigger text), and the block is
  logged to `OutputGate.Blocks`. Rules whose match could
  exceed the window are rejected at load.
- Pattern rules are defense in depth. They do not stop a
  manipulated model from producing text no rule lists.
  Never execute model output without a parser and an
  allowlist.

## 9. Core API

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
mutable storage.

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

---

## 10. Smoke tests

`OPEN-LRD.SmokeTests` is a console runner with no external
test framework. It covers:

- core identity, lifecycle, concurrency, and graph
  invariants;
- node layout, provenance, and presentation behavior;
- checkpoint paging, integrity, merge, and migration;
- foundation validation, conversations, functions, and
  expression parsing;
- lossless file parsing and writing;
- mathematics, numerical methods, statistics,
  optimization, and graph algorithms;
- units, measurement, physics, and extreme scalars;
- link learning, physics simulation (VecN, integrators,
  FFT, N-body), and the inference runtime (kernels,
  attention, KV paging, prefix caching, batched decoding).

The suite currently reports 468 passed, 0 failed. With
`--scale-gate` it runs two more heavy checks (470 total):
the seeded 10k-node/100k-link calibration and a worst-case
search benchmark with tie-heavy and parallel-edge graphs.

Store load benchmark (opt-in, Release recommended):

```bash
dotnet run -c Release --project \
  OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj -- \
  --store-bench 1000000 5
```

Results are recorded in `.plans/Benchmark.md`.

Run the suite with:

```bash
dotnet run --project \
  OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj
```

## License and attribution

OPEN-LRD is licensed under the GNU General Public License v3 (`LICENSE.txt`).
Third-party training and evaluation data remain under their own licenses (MIT and
CC BY-SA 4.0); see `THIRD-PARTY-NOTICES.md` for sources, versions, and usage.
Adapters trained on CC BY-SA data are kept local (gitignored) and are not distributed;
share-alike obligations would apply only if distribution is reconsidered.
GCIDE-derived dictionary content imported into the store remains GPL v3 or later.
