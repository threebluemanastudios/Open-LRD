# AGENTS.md

## Build and verify
- .NET 10. The solution file is `OPEN-LRD.slnx`, not `.sln`.
- Full build: `dotnet build OPEN-LRD.slnx`
- Non-Windows build requires Windows targeting: `dotnet build OPEN-LRD.slnx -p:EnableWindowsTargeting=true`
- Cross-platform smoke suite: `dotnet run --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj`
- Desktop/WPF tests (Windows/STA only): `dotnet run --project OPEN-LRD.Desktop/Tests/OPEN-LRD.Desktop.Tests.csproj` (on WSL/Linux, compile-check via `dotnet build` or run with Windows `dotnet.exe`).
- Model inspector tests (standalone): `dotnet run --project tools/ModelInspector.Tests/ModelInspector.Tests.csproj`
- Shared model-format tests (standalone): `dotnet run --project OPEN-LRD.ModelFormats.Tests/OPEN-LRD.ModelFormats.Tests.csproj`
- HardInspector tests (standalone): `dotnet run --project tools/HardInspector.Tests/HardInspector.Tests.csproj`
- No test framework (`dotnet test` is unused) and no single-test filter. Runners execute a fixed `RunAll` list; report the printed pass count rather than hard-coding counts in docs.
- Warnings are errors (`TreatWarningsAsErrors=true`) with `GenerateDocumentationFile=true` and `.editorconfig` setting `CS1591 = warning`. Every public type/member needs XML `<summary>` docs (only `Desktop.Tests` suppresses `1591`).
- Opt-in smoke modes: `--scale-gate` (or `OPEN_LRD_RUN_SCALE_GATE=1`), `--dispatch-diag`, and `REAL_MODEL=1 REAL_MODEL_A12=<path>` (combine with `--real-model-only` to skip the rest of the suite; `REAL_MODEL_RC_FULL=1` for full RC budget).
- There is no CI workflow; verification is local `Debug`/`Release` builds plus the console test runners.

## Structure and boundaries
- `OPEN-LRD.ModelFormats/` is the shared, UI-free `net10.0` model file-format library (`OPEN_LRD.ModelFormats`). It owns GGUF/safetensors/A12 header reading, GGML block decoding, streaming tensor reads, and tensor-role mapping. It must not reference `OPEN-LRD`, Desktop, or any tool. `OPEN-LRD` references it; `tools/ModelInspector`, `ModelConverter`, `LogitCheck`, and `HardInspector` reference it instead of recompiling format sources.
- `OPEN-LRD/` is a UI-free `net10.0` class library (`OPEN_LRD` root namespace with an underscore, despite hyphenated directory/project names). Most domain types (`LRD_Core`, `WordBox`, `SymbolBox`, `UsageBox`, `Node`) are `internal` and exposed to Desktop/tests via `InternalsVisibleTo`.
- `OPEN-LRD.Desktop/` is the `net10.0-windows` WPF app (`OPEN_LRD.Desktop`). It excludes `Tests/**` from its own compile items; `OPEN-LRD.Desktop/Tests/` is a separate `Exe` project.
- Strict MVVM rules in `OPEN-LRD.Desktop`: zero business logic in `.xaml.cs` code-behind, and zero `System.Windows.*` references in `ViewModels/` (`CommandRequeryHook` bridges `CommandManager`). Headless `--sim <run.json>` mode enters through `OPEN-LRD.Desktop/App.xaml.cs` (`SimEntry`).
- `ReadMe.md` sections 2 and 7 still describe the legacy single-project WPF layout (`ReadMe2.md` is newer); trust `.csproj` files over prose.
- Core entry point is singleton `LRD_Core.Instance`; registry and query APIs require `InitializeCore(...)`. `GraphSynchronization` guards shared state.
- Trusted identities and memberships are append-only (`FreezeIdentity()`). Structural links (`HasSense`, `HasUsage`, `Contains*`, `LeadingWord`, `TrailingWord`) are derived from foundation membership—never create or edit them via semantic-link APIs.
- Wrap multi-object core mutations in `BeginReasoningWriteBatch()` / `BeginReasoningTransaction()` or `SuspendPresentationRecalculation()` so 3D node presentations recalculate once and failed writes leave no partial state.

## Test, config, and tooling gotchas
- `OPEN-LRD.SmokeTests` has **no** `ProjectReference` to `OPEN-LRD`; it compiles engine files via explicit `<Compile Include>` entries in `OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj`. Add any new `OPEN-LRD/` source file there if smoke tests compile or exercise it.
- `RCBench/`, `Generator/`, and `tools/*` (`ModelInspector`, `ModelInspector.Tests`, `ModelConverter`, `LogitCheck`, `TokenizerConformance`, `HardInspector`, `HardInspector.Tests`) are not in `OPEN-LRD.slnx`. Build/run them from their own `.csproj`. `OPEN-LRD.ModelFormats.Tests` is also standalone.
- `RCBench`, `tools/LogitCheck`, and `tools/ModelConverter` set `EnableDefaultCompileItems=false` and compile `OPEN-LRD/Reasoning/Inference/*.cs` directly. Rebuild them after changing inference code (`QMat.GroupSize` is the single quantization group constant, currently `32`).
- Zero external NuGet packages across runtime and tests. Keep C# pure (`System.Runtime.Intrinsics` and `System.Text.Json` are fine); do not add `unsafe` or `AllowUnsafeBlocks`.
- Store format (`PartitionedBinaryStore`) is v4, with readers accepting v1–v3. Disk-paged (`OpenDiskStore`) and legacy v1 stores are read-only until `MaterializeDiskStore()` / `UpgradeLegacyDiskStore()`. Do not bump the store format version for an appended record field; use the versioned trailing-field pattern in `FoundationBinarySerializer`.
- Materialize enforces a process working-set budget, checks cancellation at partition and record batches, and reuses validated persisted presentations instead of recalculating them. Desktop derives the budget from available physical memory; `OPEN_LRD_MATERIALIZE_MEMORY_LIMIT_MB` overrides it. Desktop operations append to `store-operations.log` next to the executable.
- `OPEN-LRD/Config/{output-gate,tool-allowlist,sim-skills}.json` copy to build output. Both `OutputGate` and `ToolAllowlist` are fail-closed and SHA-256 verified at load. Note: `OPEN-LRD.Desktop/Services/CoreEngineService.cs` pins `ExpectedToolAllowlistSha256`—update that constant whenever `tool-allowlist.json` changes.
- `.gitignore` ignores `*.editorconfig`, though root `.editorconfig` is tracked (`git add -f` is required if adding another).

## Benchmarks
- Always discard the first pass as warm-up (absorbs JIT tiering, CPU frequency scaling, and cold caches), then record a subsequent pass from a `Release` build in `Benchmark.md`. Never use `Debug` timings for decisions.
- `RCBench` C6 already runs an untimed pre-pass plus `C6_WARMUP` discarded runs (default `1`); keep `C6_WARMUP >= 1` (`C6_BLOCKS=12` is the gate config on 16 threads). Note: `LogitCheck` against the BF16 GGUF under 12 GB WSL needs `DOTNET_GCConserveMemory=9`.
- Smoke benchmarks (`--store-bench`, `--merge-bench`, `--recalc-bench`, `--link-path-bench`) do not all auto-discard a warm-up run; run an explicit discard invocation first, e.g. `dotnet run -c Release --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj -- --store-bench 1000000 5`.

## Repository hygiene
- Ignored/untracked local directories—do not edit or rely on in tests: `.plans/`, `.Storage/`, `Generator/out/`, `Generator/sources/`, `Phi-4-mini-reasoning-GGUF/`, `Open-LRDv1.0/`, `bin/`, `obj/`.
- `.plans/` holds untracked design history referenced by `ReadMe.md` and is absent in fresh clones. Active work is tracked in `CurrentPlan_2.md`; completed core/UI milestones are in `CurrentPlan.md` and `New_UI_Plan.md`.
