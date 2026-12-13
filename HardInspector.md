# OPEN-LRD: HardInspector plan

Scope: a new standalone integrity-validation tool, `tools/HardInspector/`, that deep-scans model checkpoint files (GGUF, safetensors, and the engine's `.a12` A1.2 weight format) for corruption, tampering, adversarial backdoors, and steganographic payloads. It complements `tools/ModelInspector` (plan C2a), which remains the fast header-only inspector; HardInspector adds an opt-in weight-space and non-weight-region scan. Status: **implemented through Pass 54 (2026-12-05).** Shared formats, initial GGUF/safetensors/A12 deep scans, and tests are in place; deferred decoders and the deep-scan benchmark remain.

## Revision history

- **2026-12-04:** initial plan accepted.
- **2026-12-05:** **Option A accepted.** A shared, UI-free `OPEN-LRD.ModelFormats` library now owns GGUF/safetensors/A12 file-format reading, GGML block decoding, and tensor-role mapping. HardInspector references that library instead of carrying its own `TensorStream`/`A12Reader`. ModelInspector is refactored into a thin reporting CLI over the same library. This also supplies the format foundation for the deep-visualization plan. Decisions H1, H2, H11, H14, and H15 are revised below; new decisions H16-H18 record the shared-layer contract.
- **2026-12-05:** Sphere-first visualizer and scalable collision layout plan accepted and recorded below. It does not change H1-H18.
- **2026-12-05:** **Pass 54:** safetensors deep weight statistics added (streamed bounded rows, F64/F32/F16/BF16, integer/bool, F8 E4M3/E5M2), HF-style tensor-role/layer mapping added, and safetensors cross-layer drift enabled. HardInspector tests now 15.

## Decision checklist (sign-off record)

Status: **accepted (2026-12-04), revised for Option A (2026-12-05).** All rows answered by the requester; this section is the sign-off record.

| ID | Question | Decision |
|---|---|---|
| H1 | Extend `tools/ModelInspector` in place or a new standalone tool? | **Revised accepted (Option A):** New standalone `tools/HardInspector/` (+ `tools/HardInspector.Tests/`), own `.csproj` files, not added to `OPEN-LRD.slnx` (matches the `tools/*` rule, B14). It `ProjectReference`s the new shared `OPEN-LRD.ModelFormats/OPEN-LRD.ModelFormats.csproj`, not `ModelInspector` and not the `OPEN-LRD` runtime. `ModelInspector` is refactored to reference the same format library; its report model and CLI remain unchanged. |
| H2 | Which formats? | **Revised accepted:** `.gguf` (v2/v3), `.safetensors`, `.a12` (A1.2). Format readers live in `OPEN-LRD.ModelFormats`, not inside HardInspector. Pickle/checkpoint extensions (`.bin/.pt/.pth/.pkl/.pickle/.ckpt/.h5/.joblib`) are refused, same list as ModelInspector. The `.a12` reader is read-only: magic `LRDA12\0\0`, version 1, JSON header capped at 64 MiB, exact tensor-table validation against the implied plan, SHA-256 trailer verified **before** any field is parsed. It mirrors `WeightFile.ParseHeader` semantics but adds no runtime dependency. |
| H3 | Supervised baseline or unsupervised? | **Accepted:** Unsupervised only (outlier/anomaly). No golden stats file, no pinned baseline; detection is robust statistics within the file plus hard sanity bounds. |
| H4 | Threat model | **Accepted:** All three: (a) corruption/bit-flips, (b) adversarially modified weights (backdoors), (c) steganographic payloads in non-weight regions (padding, gaps, metadata, tokenizer). |
| H5 | Spectral granularity | **Accepted:** Both per-tensor row/column norm distributions and cross-layer comparisons (per-layer feature vectors across all layers), plus per-head spectral-norm probes on attention-shaped tensors. |
| H6 | Statistical checks | **Accepted:** Any that indicate backdoors or hidden payloads: moments (mean/RMS/std/min/max/kurtosis), NaN/Inf, dead/constant rows and columns, quant-scale statistics, embedding row-norm outliers (trigger-token probe), layer-wise drift. |
| H7 | Classifier | **Accepted:** Deterministic, threshold-based, hand-rolled (zero NuGet). Robust z = (x − median) / (1.4826·MAD) per feature family plus hard bounds. Tunable `--sensitivity` (default 0.5): suspect at z > 8 − 6·sensitivity, warn at half that. Severities `info` / `warn` / `suspect`. |
| H8 | Deep scan default? | **Accepted:** Opt-in `--deep`. Default invocation is the header-only pass with ModelInspector exit semantics (0/1/2/3). |
| H9 | Exit code for integrity findings | **Accepted:** New code **4** when `--deep` produces any finding at or above `--fail-on` severity (default `suspect`). Report is always written. |
| H10 | Performance budget | **Accepted:** Unknown; design for it: one sequential streaming pass for moments/norms, power-iteration spectral estimates only on seeded sampled blocks capped by `--max-tensor-bytes` (0 = full scan). Wall-clock to stderr; benchmark recorded in `Benchmark.md` with a warm-up discard pass. |
| H11 | v1 dequantization coverage | **Revised accepted:** Coverage is inherited from `OPEN-LRD.ModelFormats`, so HardInspector v1 supports the shared standard set: F32, F16, BF16, Q4_0, Q4_1, Q5_0, Q5_1, Q8_0, Q8_1, Q2_K, Q3_K, Q4_K, Q5_K, Q6_K, Q8_K, plus integer and F64 tensors as raw integer/float statistics. IQ1/IQ2/IQ3/IQ4, TQ, MXFP4, and NVFP4 types are decoded by the shared decoder (backlog completed 2026-12-11; see below). The historical interleaved variants (Q4_0_4_4/4_8/8_8, IQ4_NL_4_4/4_8/8_8) remain unsupported: upstream llama.cpp removed them from GGUF files, so no current files use them. Safetensors: F64/F32/F16/BF16, F8 E4M3/E5M2, and integer/bool decoded to numeric statistics; unknown dtypes skipped and noted. `.a12`: int8 group-32 QMat (`w[r,c]·scale[r, c/32]`) and f32. |
| H12 | Report contents | **Accepted:** Findings table (severity, check, tensor/region, value, threshold) plus a summary histogram (counts by severity and check family). No per-tensor stats dump. |
| H13 | Determinism | **Accepted:** Hard requirement. Fixed default seed (`--seed` to override), fixed iteration orders, invariant culture, no time-based logic; two runs on the same file must produce byte-identical markdown (tested). |
| H14 | Tests | **Revised accepted:** `OPEN-LRD.ModelFormats.Tests/` is the new console runner for shared-format correctness: synthetic GGUF/safetensors/A12 builders, per-quant golden vectors, streaming-read parity, architecture-role maps, malformed headers, and determinism. `tools/HardInspector.Tests/` stays the integrity runner: tamper fixtures (injected outlier row, zeroed layer, non-zero GGUF padding, duplicate/control-char tokenizer token, corrupted `.a12` trailer, quant-scale spike), deterministic markdown, and exit-code tests 0/1/2/3/4. `tools/ModelInspector.Tests/` remains the header/report regression suite. |
| H15 | Plan/docs location | **Accepted:** This file (`HardInspector.md`, repo root). At implementation time also add a `ReadMe2.md` §12 tools entry, an `AGENTS.md` test-run line, and update `AGENTS.md` for the shared format project and dependency direction. |
| H16 | Shared format-layer ownership | **Accepted (Option A):** New `OPEN-LRD.ModelFormats/` class library (`net10.0`, `RootNamespace` `OPEN_LRD.ModelFormats`, zero NuGet, warnings-as-errors, XML docs). It has no project references and never depends on `OPEN-LRD`, Desktop, or any `tools/*` project. It owns GGUF header/table parsing, GGML type tables and block dequantization, streaming tensor reads, safetensors headers, A12 header/trailer verification, caps, and architecture/tensor-role mapping. |
| H17 | Dependency direction and consumers | **Accepted (Option A):** `OPEN-LRD.ModelFormats` is referenced by `OPEN-LRD` (core), `OPEN-LRD.Desktop` transitively, `tools/ModelInspector`, `tools/ModelConverter`, `tools/LogitCheck`, and `tools/HardInspector`. HardInspector still has no reference to the runtime or graph. `tools/QualityGate` and `RCBench` adopt the reference only when they need format readers. |
| H18 | Deep-visualization relationship | **Accepted (Option A):** Deep visualization consumes the same format layer for direct GGUF inspection, quantized row reads, architecture maps, and A12 metadata. HardInspector findings may later appear as an optional read-only overlay, but the visualizer must not invoke HardInspector or depend on its report to render. Runtime tracing remains independent of this tool. |

## Shared format layer (Option A)

Project:

```text
OPEN-LRD.ModelFormats/
  OPEN-LRD.ModelFormats.csproj
  Limits.cs
  ModelFormatException.cs
  Gguf/
    GgufReader.cs          // header, metadata, tensor table, offsets
    GgmlType.cs            // codes, block sizes, element counts
    GgmlBlockDecoder.cs    // block bytes -> float rows
    GgufTensorReader.cs    // streaming row/range reads for every supported type
  Safetensors/
    SafetensorsReader.cs   // header only
  A12/
    A12HeaderReader.cs     // read-only header and tensor table
    A12TrailerVerifier.cs  // SHA-256 trailer before parsing
  Architecture/
    TensorRole.cs          // canonical roles: embedding, attn_q, attn_k, ...
    ArchitectureMap.cs     // metadata + tensor names -> roles for phi3/llama/mistral/qwen2
    ModelDescriptor.cs     // config, vocabulary, roles, provenance
```

Dependency direction:

```text
OPEN-LRD.ModelFormats  <-  OPEN-LRD (core)  <-  OPEN-LRD.Desktop
        ^
        +-- tools/ModelInspector, ModelConverter, LogitCheck, HardInspector
```

Rules:

- `OPEN-LRD.ModelFormats` must not reference `OPEN-LRD`, Desktop, or any tool.
- `HardInspector` gets format access only through this library; it does not compile `OPEN-LRD/Reasoning/Inference/*.cs`.
- `ModelInspector` keeps its `ModelReport`, `Inspector`, `Expected`, and CLI behavior, but its format-reading code moves into the shared library.
- `ModelConverter` and `LogitCheck` replace their `<Compile Include="../ModelInspector/Inspection/*.cs" />` entries with a `ProjectReference` to `OPEN-LRD.ModelFormats`.
- The runtime `WeightFile` remains authoritative for full `.a12` model loading. `A12HeaderReader` is a read-only header/trailer verifier for tools; a later hardening pass may refactor `WeightFile` to consume it, but that is not a prerequisite for HardInspector.
- The shared library never writes model files. Payload reads are explicit and bounded.

Minimum API shape:

```csharp
GgufHeader      GgufReader.Read(string path, bool keepStringArrays = false);
GgufTensorReader.Open(string path, GgufHeader header);
                reader.ReadRow(GgufTensor tensor, int row, Span<float> destination);
                reader.ReadRows(GgufTensor tensor, int startRow, int count, Span<float> destination);
                reader.ReadElements(GgufTensor tensor, long elementOffset, Span<float> destination);

void            GgmlBlockDecoder.Decode(uint ggmlType, ReadOnlySpan<byte> block, Span<float> destination);
int             GgmlBlockDecoder.ElementsPerBlock(uint ggmlType);
int             GgmlBlockDecoder.BytesPerBlock(uint ggmlType);

A12Header       A12HeaderReader.Read(string path);   // verifies trailer before exposing fields
ModelDescriptor ArchitectureMap.Describe(GgufHeader header);
```

Migration order (must land before HardInspector implementation):

1. Create `OPEN-LRD.ModelFormats` and add it to `OPEN-LRD.slnx`.
2. Move `GgufReader`, `SafetensorsReader`, `Limits`, and the inspection exception into the library; update `ModelInspector` and `ModelInspector.Tests`.
3. Add the `GgmlType` table and `GgmlBlockDecoder` for the H11 v1 set; add golden-vector tests.
4. Add `GgufTensorReader` streaming reads and parity tests against small synthetic files.
5. Add `A12HeaderReader`/trailer verification and tests.
6. Add `ArchitectureMap`/`TensorRole` for `phi3`, `llama`, `mistral`, and `qwen2`; keep unsupported architectures descriptor-only.
7. Switch `ModelConverter` and `LogitCheck` to the project reference; verify their existing GGUF/A12 paths still pass.
8. Add the `OPEN-LRD` core reference and the initial deep-visualization static-model consumer.
9. Build HardInspector on the shared library.

Decoder backlog **completed (2026-12-11)**: IQ1_S, IQ1_M, IQ2_XXS, IQ2_XS, IQ2_S, IQ3_XXS, IQ3_S, IQ4_NL, IQ4_XS, TQ1_0, TQ2_0, MXFP4, and NVFP4 are implemented in `OPEN-LRD.ModelFormats` (`GgmlBlockDecoder` + `GgmlLookupTables`, tables copied from upstream llama.cpp `ggml-common.h`, MIT — see `THIRD-PARTY-NOTICES.md`), with golden-vector tests in `OPEN-LRD.ModelFormats.Tests` (40 passed) cross-validated against the BF16 originals of the same tensors in local IQ GGUF files. The historical interleaved variants (Q4_0_4_4/4_8/8_8, IQ4_NL_4_4/4_8/8_8) were removed upstream from GGUF and remain descriptor-only. A warm-up-discarded deep-scan benchmark on the IQ4_NL GGUF is recorded in `Benchmark.md` (23.6 s, byte-identical repeat reports).

## CLI

```
HardInspector <model.(gguf|safetensors|a12)> [--deep] [--sensitivity 0.5] [--max-tensor-bytes N] [--seed N] [--fail-on info|warn|suspect] [--out <report.md>] [--append <file.md>]
```

- No `--deep`: header-only pass (hash, structural checks), exit 0 ok / 1 refused or invalid / 2 usage / 3 shape mismatch.
- `--deep`: adds the integrity scan; exit **4** when any finding has severity ≥ `--fail-on` (default `suspect`). `--out` writes atomically, `--append` appends, same as ModelInspector.

## Relationship to the deep-visualization plan

Both projects use the same `OPEN-LRD.ModelFormats` layer, so they do not duplicate quant math or tensor-role mapping:

| Capability | HardInspector | Deep visualization |
|---|---|---|
| GGUF header/table | shared | shared |
| GGML row dequantization | shared | shared |
| A12 header/trailer | shared | shared (runtime load stays in `WeightFile`) |
| Architecture roles | shared | shared |
| Streaming payload reads | shared | shared |
| Statistics, anomaly scoring, integrity report | HardInspector only | not used |
| Vocabulary/tensor/layer graph, UI, runtime traces | not used | visualization only |

The visualizer may optionally read a HardInspector report as a read-only integrity overlay, but it must not run the scan automatically or depend on it. HardInspector must not load the runtime, construct graph nodes, or write to the store.

## Sphere-first visualizer plan (2026-12-05)

This section records the accepted deep-visualization UX and layout plan. It does not change H1-H18; it consumes the shared `OPEN-LRD.ModelFormats` layer and the existing Visualizer/Core graph APIs. HardInspector remains an independent integrity tool and is never required to render the visualizer.

### Sphere-first decisions

| ID | Question | Decision |
|---|---|---|
| S1 | Default navigation model | **Accepted:** Sphere-first overview for Standard and Semantic views. Solid primary spheres with floating labels; nodes and links hidden until a leaf sphere is selected. |
| S2 | Focused sphere rendering | **Accepted:** The selected sphere becomes a translucent shell **plus** a wire outline so the interior boundary stays readable while nodes are revealed. |
| S3 | Leaf reveal policy | **Accepted:** Reveal all nodes in the selected leaf. Apply an explicit configurable safety ceiling only for extreme leaves, and report `Showing N of M` rather than silently truncating. Default ceiling: 25,000 nodes. |
| S4 | Snapshot cap | **Accepted:** The 5,000-node snapshot cap no longer limits overview or leaf rendering. Overview uses a lightweight full-store index; leaf nodes and links load on demand. `MaxNodes` remains only as a legacy parameter for non-sphere-first modes. |
| S5 | Neighbor reveal in leaf mode | **Accepted:** Cross-cluster neighbor reveal fetches neighbors on demand. Keep the existing 32-neighbor bound and require explicit per-hop action. |
| S6 | 64-sphere render cap | **Accepted:** Keep the cap. If a bucket has more sub-clusters than available slots, render the top N by node count, tie-broken by key, and keep every sub-cluster reachable through the focus dropdown. |
| S7 | Collision and overlap prevention | **Accepted:** Replace the small-graph-only spacing pass with a deterministic spatial-hash collision solver that runs at every scale. Preserve bucket boundaries, deterministic ordering, and fixed hashes. |
| S8 | Link clearance at scale | **Accepted:** Keep link clearance bounded separately from node collision resolution. Large leaves skip or sample link clearance rather than paying O(E x N). |

### Behavior

**Overview**
- Render primary layout buckets as solid spheres.
- Draw floating labels with bucket name, full node count, and link count.
- Hide all nodes and links.
- Show optional aggregate spokes/beams according to the existing layout controls.

**Primary sphere focused**
- Make the primary sphere a translucent shell plus wire outline.
- If the bucket has persisted sub-clusters, show those as solid spheres with floating labels.
- Keep nodes hidden.
- If the bucket has no sub-clusters, treat it as a leaf and reveal its nodes.

**Leaf sphere focused**
- Make the leaf sphere a translucent shell plus wire outline.
- Reveal all nodes and internal links in that leaf, subject to S3.
- Show node labels according to the existing label mode.
- Report `Showing N of M nodes` when the ceiling truncates the leaf.
- Allow `Load more` or a higher ceiling to reveal the remainder.

**Overview restored**
- Clear scoped nodes and links.
- Restore solid spheres and sphere labels.

### Service API additions

Add to `ICoreEngineService`:

```csharp
Task<VisualizerOverviewDto> BuildVisualizerOverviewAsync(
    CancellationToken cancellationToken = default,
    IProgress<VisualizerSnapshotProgressDto>? progress = null);

Task<VisualizerScopeDto> GetVisualizerScopeAsync(
    VisualizerScopeRequest request,
    CancellationToken cancellationToken = default,
    IProgress<VisualizerSnapshotProgressDto>? progress = null);

Task<VisualizerNeighborResultDto> GetVisualizerNeighborsAsync(
    IReadOnlyList<Guid> frontierNodeIds,
    int maxNeighbors,
    CancellationToken cancellationToken = default);
```

```csharp
string BucketKey,
string? ClusterKey,
int MaxNodes,
int MaxLinks,
int Offset = 0
```

`VisualizerScopeDto` returns `Nodes`, `Links`, `TotalNodeCount`, `TotalLinkCount`, and `IsTruncated`.

### Overview index

Cache a `VisualizerGraphIndex` in `CoreEngineService` during overview refresh:

- bucket key to node IDs
- bucket plus cluster key to node IDs
- sub-cluster counts per bucket
- bucket centers, radii, and full counts
- aggregated inter-cluster link counts

Build the index from the existing presentation, derivation, and layout path, but do not convert every node into a `VisualizerNodeDto`. Invalidate it on `StateChanged` and Refresh Graph.

### Scoped leaf loading

- Fetch only the selected leaf's node IDs.
- Build `VisualizerNodeDto` through the existing conversion logic, extracted from `BuildGraphSnapshotAsync`.
- Fetch only links whose endpoints are in scope.
- Return total counts and truncation state.
- Cancel stale requests when focus changes.

### On-demand neighbor reveal

1. The user inspects a node and requests the next neighbor hop.
2. The ViewModel calls `GetVisualizerNeighborsAsync`.
3. The service queries only links incident to the frontier nodes.
4. The result is capped at the existing 32-neighbor limit.
5. The ViewModel appends neighbor nodes and links to the current scope and reruns `ApplyFilters`.
6. Cross-cluster reveal markers keep the fetched nodes visible.

No full-store link load is permitted for this path.

### Sphere rendering and labels

In `Graph3DControl`:

- Add `AppendSolidSphere(...)` beside `AppendWireSphere` (`Graph3DControl.cs:994`).
- Add `ShowClusterSpheres` (default `true`) and focused sphere key dependency properties.
- Render non-focused spheres as opaque solid meshes.
- Render the focused sphere as a translucent diffuse mesh with `BackMaterial`, plus a wire outline.
- Keep wireframe-only rendering available as a fallback style.
- Keep the focused sphere visible after node reveal so the boundary remains readable.

Labels:

- Keep `DrawMacroHubBadges` for primary spheres (`Graph3DControl.cs:1779`).
- Add sub-cluster labels with cluster name and node count.
- Add `ShowSphereLabels` (default `true`).
- Hide node labels while nodes are hidden; restore them in leaf mode.

Picking and framing:

- Existing ray-sphere picking remains valid.
- Prioritize sphere picks over hidden nodes.
- Extend framing bounds to include the focused sphere and revealed node bounds.

### 64-sphere cap

- Primary spheres are always included.
- Available sub-cluster slots are filled by node count descending, then key ascending for determinism.
- If more sub-clusters exist than slots, show the top N and report:
  `Showing 48 of 120 sub-cluster spheres; use the focus list for the rest.`
- `AvailableClusterFocus` contains every sub-cluster, not just the rendered top N.

### Collision-free layout

The current layout runs spacing and link-clearance passes only when the whole graph has at most 256 nodes (`NodeLayoutCalculator.cs:213-216`). Above that, only random sampling and neighbor attraction run, so nodes can converge and overlap.

Replace the small-graph-only node spacing pass with a deterministic spatial-hash solver:

1. Group nodes by bucket.
2. Required separation: `0.55 * (sizeA + sizeB) + 0.4`.
3. Build a 3D spatial hash per bucket with cell size based on the largest node size plus margin.
4. Iterate nodes in stable ID order; inspect the 27 neighboring cells.
5. Push overlapping pairs apart by half the overlap; use a deterministic direction when positions coincide.
6. Clamp each node to `bucketRadius * PositionFill - nodeSize`.
7. Repeat for a fixed maximum pass count, stopping early when no overlap remains.
8. If overlap remains, expand the bucket radius once using a capacity calculation and rerun, or place remaining nodes on deterministic shell layers.

Run order:

```text
initial sampling
neighbor attraction passes
collision solver
optional bounded link clearance
collision solver again
final clamp
```

Scaling rules:

- Remove the `ordered.Length <= MaxNodesForQuadraticRefinement` guard around node collision resolution.
- Keep a separate lower threshold for link clearance.
- Preserve determinism: stable node ordering, fixed hashes, fixed pass counts, invariant culture.
- Add layout diagnostics for tests: overlap pair count, worst overlap ratio, iterations used.
- Add a bucket capacity pre-check using node sizes and exclusion volumes so a bucket can be expanded deterministically before the solver runs.

### Files likely to change

Core/layout:

- `OPEN-LRD/Foundations/NodeLayoutCalculator.cs`
- new collision solver file if split out
- `OPEN-LRD/Foundations/NodeLayoutOptions.cs` if a new ceiling or packing option is exposed
- `OPEN-LRD/LRD_Core.cs` for scoped layout/index helpers
- `OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj` if a new source file is added

Desktop service and models:

- `OPEN-LRD.Desktop/Services/ICoreEngineService.cs`
- `OPEN-LRD.Desktop/Services/CoreEngineService.cs`
- `OPEN-LRD.Desktop/Models/EngineModels.cs`
- `OPEN-LRD.Desktop/Tests/Mocks/MockCoreEngineService.cs`

Visualizer:

- `OPEN-LRD.Desktop/ViewModels/Visualizer/VisualizerViewModel.cs`
- `OPEN-LRD.Desktop/Views/Controls/Graph3DControl.cs`
- `OPEN-LRD.Desktop/Views/VisualizerWindow.xaml`

### Tests

Layout:

- A bucket with more than 256 nodes resolves node-node overlaps.
- Synthetic 500-10,000-node buckets produce zero or bounded overlap after the solver.
- Repeated runs produce identical positions.
- Collision resolution respects bucket boundaries.
- Existing small-graph spacing and link-clearance tests remain unchanged.
- Large-graph link clearance is skipped deterministically or runs through a bounded path.

Visualizer:

- Overview shows spheres and labels with `VisibleNodes` empty.
- Primary focus with sub-clusters keeps nodes hidden.
- Leaf focus reveals nodes and reports the correct `Showing N of M`.
- Focused sphere state produces a translucent shell plus wire outline.
- Return to overview restores solid spheres and hides nodes.
- The 64-sphere cap shows the top-count sub-clusters and keeps the rest in `AvailableClusterFocus`.
- On-demand neighbor reveal adds nodes and links without loading the full store.
- Stale scope requests are cancelled when focus changes.

Service:

- Overview counts match the full store, not the 5,000 snapshot.
- Scope loading works above 5,000 nodes.
- Scope truncation reports `IsTruncated` and correct totals.
- Neighbor queries are bounded, deterministic, and scoped.

Verification:

```text
dotnet build OPEN-LRD.slnx
dotnet run --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj
dotnet build OPEN-LRD.Desktop/Tests/OPEN-LRD.Desktop.Tests.csproj
dotnet run --project OPEN-LRD.Desktop/Tests/OPEN-LRD.Desktop.Tests.csproj
```

Run layout benchmarks in `Release`, discard the first pass as warm-up, and record the result in `Benchmark.md`.

### Risks

- **Collision solver cost:** spatial hashing keeps it near O(N), but very large leaves still need cancellation and the S3 safety ceiling.
- **Transparency sorting:** WPF may sort translucent meshes incorrectly; the wire outline and wire-only fallback are the mitigation.
- **Dual layout paths:** keep one authoritative `NodeLayoutCalculator` so presentations, scope results, and tests never diverge.
- **Neighbor reveal growth:** keep the existing 32-neighbor cap and require explicit per-hop action.
- **Bucket radius changes:** expanding a bucket radius changes macro sphere spacing. Re-run bucket placement deterministically after any expansion.

## Architecture (build order)

1. `OPEN-LRD.ModelFormats/OPEN-LRD.ModelFormats.csproj` — shared format library per H16-H18; add to `OPEN-LRD.slnx`; zero NuGet; XML docs; warnings-as-errors.
2. Shared reader migration — move GGUF/safetensors/limits code, refactor `ModelInspector`, update tool project references; behavior-preserving tests.
3. `GgmlType.cs` and `GgmlBlockDecoder.cs` — H11 type set, block geometry checks, bounds checks, golden-vector tests.
4. `GgufTensorReader.cs` — streaming row/range reads, row-stride validation, cancellation-friendly batch reads.
5. `A12HeaderReader.cs` / `A12TrailerVerifier.cs` — read-only header and trailer verification before parsing.
6. `ArchitectureMap.cs` / `TensorRole.cs` — canonical roles for `phi3`, `llama`, `mistral`, `qwen2`; used by HardInspector `CrossLayer` and the visualizer.
7. `tools/HardInspector/HardInspector.csproj` — `net10.0` Exe, `ProjectReference` to `../OPEN-LRD.ModelFormats/OPEN-LRD.ModelFormats.csproj`; `Program.cs` with arg parsing, exit codes, atomic report writing (mirror ModelInspector's `Program.cs`).
8. `WeightStats.cs` / `SafetensorsWeightStats.cs` — per-tensor feature extraction over `GgufTensorReader` and streamed safetensors rows: moments, NaN/Inf, dead/constant rows/cols, row/column norm arrays with median/MAD, seeded power-iteration spectral-norm estimate on sampled blocks, per-head spectral norms for attention shapes, quant-scale stats.
9. `CrossLayer.cs` — per-layer feature vectors grouped by `TensorRole` (`blk.N.attn_*`, `ffn_*`, norms, embedding), robust-z layer outliers, embedding row-norm outliers.
10. `RegionChecks.cs` — non-weight regions: GGUF alignment padding bytes, unaccounted data gaps (GGUF and safetensors), metadata anomalies, tokenizer anomalies (duplicate/control-char/empty tokens, merges referencing unknown tokens), `.a12` trailer mismatch and `groupSize != 32`.
11. `AnomalyClassifier.cs` — H7 scoring, severity assignment, deterministic ordering.
12. `HardReport.cs` — findings table + summary histogram markdown (H12), deterministic rendering (H13).
13. `OPEN-LRD.ModelFormats.Tests/` — H14 shared-format fixtures; run with `dotnet run --project OPEN-LRD.ModelFormats.Tests/OPEN-LRD.ModelFormats.Tests.csproj`.
14. `tools/HardInspector.Tests/` — H14 integrity fixtures and assertions; run with `dotnet run --project tools/HardInspector.Tests/HardInspector.Tests.csproj`.

## Conventions in force

Zero NuGet packages, pure C# (`System.Runtime.Intrinsics` and `System.Text.Json` allowed), no `unsafe`/`AllowUnsafeBlocks`. Warnings are errors with mandatory XML `<summary>` docs on every public type/member. All file-derived counts/lengths/offsets are capped before allocation (extend the shared `Limits` pattern). The tool never writes to the input file. The shared library never depends on the runtime.

Build and verify:

```text
dotnet build OPEN-LRD.ModelFormats/OPEN-LRD.ModelFormats.csproj
dotnet build OPEN-LRD.slnx
dotnet build tools/ModelInspector/ModelInspector.csproj
dotnet build tools/ModelConverter/ModelConverter.csproj
dotnet build tools/LogitCheck/LogitCheck.csproj
dotnet build tools/HardInspector/HardInspector.csproj
dotnet run --project OPEN-LRD.ModelFormats.Tests/OPEN-LRD.ModelFormats.Tests.csproj
dotnet run --project tools/ModelInspector.Tests/ModelInspector.Tests.csproj
dotnet run --project tools/HardInspector.Tests/HardInspector.Tests.csproj
```
