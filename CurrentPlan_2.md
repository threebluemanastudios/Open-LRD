# OPEN-LRD: Current Plan 2

Scope: the future work remaining after the real-model pass; completed slices are recorded in `CurrentPlan.md`. Items: D22 group-32 switch (step 0, done), C9 quality gate and category capability report, C12 link and penalty learning (separate from LoRA), C10 LoRA training, licensing and attribution, full GCIDE lexicon import (no vocabulary exclusion), `.a12` vocabulary & BPE merge graph import + GCIDE lexical cross-linking (code done; CLI/chaining remain), zero-copy AVX2 weight/similarity projection (done), and 4-mode Cluster/Hub Sphere 3D Visualizer expansion (substantially done); the Step 9 trust path: AI dictionary tools plus two-model consensus promotion (draft detail in `AdditionalTools.md`, concepts from `.plans/ConsensusPlan.txt`). `CurrentPlan.md` remains the record of completed work and active core bridge items (note: `IBatchedPrefillModel` batched prompt prefill in `RcDecoder` and live `RcProgressUpdate` streaming are already completed in `CurrentPlan.md`; the Foundation Box / Node Graph / RC Knowledge Bridge is complete in Stream 4 of `CurrentPlan.md` and Pass 2 of `New_UI_Plan.md`). Background decisions are in `.plans/ReasoningLayer2.md`.

Pass 2 bridge verification: Debug and Release solution builds completed with 0 warnings/errors; 445 smoke tests and 55 Desktop tests passed at that time. Optional real-model benchmarks remained excluded. After the current importer/parser/prompt/reference/C9-tool/CLI-trigger changes, the default smoke suite is **497 passed, 0 failed** and `--scale-gate` is **499 passed, 0 failed**; real-model tests remain gated by `REAL_MODEL`. Do not hard-code 412, 445, 454, 456, 460, 464, 467, or 469.

## Decision checklist (sign-off gate)

Status: **accepted (2026-12-03) for sections A-F; section G (Step 9 trust path) is proposed.** Every A-F row is marked accepted or resolved; section G rows are pending. This checklist is the sign-off record. Rows can still be overridden by ID (for example `override B3`). Section A and section C rows are closed before the step in *Blocks*; section B rows are closed when that step starts; section G rows close before Step 9 code starts. Standing decisions that change are recorded in *Decisions in force*.

### A. Open questions carried from the earlier audit

| ID | Question | Recommended answer | Blocks |
|---|---|---|---|
| A1 | GCIDE senses | **Resolved:** one shared `GCIDESense` for the whole import (paired with one shared `A12ModelSense` for `.a12`). | — |
| A2 | C12 routing: reframe M4, or add category hubs? | **Accepted:** Reframe M4 to "selected edge weight and path confidence move in the expected direction"; report path-change counts as expected zero. Keep decision A; do not add hub nodes. | Step 3.5, M4 |
| A3 | C9 scope: ARC/DROP holdout in or out? | **Accepted:** Include published ARC and DROP holdout items; report overall and per answer type (`number`, `choice`, `span`, `text`). | Step 2.1, M3 |
| A4 | C10 published solutions: extend `import_published.py` or join sources? | **Accepted:** Join `Generator/sources/{gsm8k,math}.jsonl` to `published.jsonl` by row index for holdout and license; do not rewrite the published corpus. | Step 4a.1 |
| A5 | Benchmark repeats acceptance rule | **Accepted:** Ratify "every one of 2-3 separate sessions has minimum ≥ 2.90 tok/s". The three recorded sessions (2.99/2.90/2.97) already satisfy it. | Step 0.8, M1 |

**A1 note (sense-scoped symbols).** A shared `GCIDESense` is a namespace, not a per-character reservation: `SymbolIdentityKey` is `(char, sense)`, so the same character can later be trusted under another sense alongside the shared one (already exercised by `CoreIdentityTests.FactoriesUseSenseAwareIdentities`). Re-sensing an already-trusted symbol is not supported, and `GetTrustedSymbolID(char)` returns null once a character has more than one sense, so use `GetTrustedSymbolIDs(char)`. The GCIDE importer must build symbols with `GetNewSymbolBox(char, senseId)` — never key them by character alone — and treat a duplicate identity as "already trusted".

### B. Decisions deferred in prose, by step

| ID | Decision | Recommended answer | Blocks |
|---|---|---|---|
| B1 | Where the shared incremental reference lives | **Accepted; implemented 2026-12-04 (Pass 31):** `tools/Shared/IncrementalReference.cs`, compiled into `LogitCheck` and the smoke suite with `<Compile Include>`; keep reference and training code out of the core assembly. `QualityGate` will include the same file. | Step 1.1 |
| B2 | Reference batching vs item count | **Accepted:** Measure first (1.4). If 200 items × 512 tokens exceeds about 4 hours, batch up to 8 items per pass; only cut the item count if it still exceeds about 8 hours. Record the decision. | Step 2.1 |
| B3 | C9 prompt/template shape | **Accepted; registry implemented 2026-12-04 (Pass 30), Desktop dropdown pending:** Versioned core template registry with entries `paper` (default, existing text), `word`, `math`, `physics`, and `chat`; each carries id/version/SHA-256, category, reasoning and summary prompts, answer protocol (`boxed` or `free`), and a tool subset. Desktop exposes a category dropdown; `QualityGate` selects the template recorded per item in the manifest and never prompts interactively. **C9-A** (gating) uses the tool-free `boxed` protocol; **C9-B** (non-gating) runs the `math`, `physics`, and `chat` templates. | Step 2.2 |
| B4 | Per-type "enough items" floor | **Accepted:** C9-A per-type gate applies at n ≥ 30 items; types below 30 are reported descriptively. C9-B category cells are always descriptive only. | Step 2.5 |
| B5 | Are span F1 and text symbolic equality required? | **Accepted:** Report both, but gate only on normalized exact match. | Step 2.4-2.5 |
| B6 | Fixed seed values | **Accepted:** One seed constant `20261203` for the C9 item draw and the 6.2 10k GCIDE sample; record both list hashes. | Steps 2.1, 6.2 |
| B7 | C12 hyperparameters (3.0a) | **Accepted:** Accept as written: λ 1.0, MaxCost 10.0, threshold 0.5, step 0.2, decay 0.5, MaxHops 4, 1,000,000 relaxations, lr 0.05, one pass, initial weight 0.5. Sensitivity runs stay non-gating. | Step 3.0a |
| B8 | POS and shared identity for promoted problem/answer text | **Accepted:** Append `PartOfSpeech.Text = 17` (no store bump) for promoted text words. Wire one shared `RcTextSense` and one shared `RcTextUsage` so identical text dedups across sessions; review any `PartOfSpeech` switch for the new value. | Step 3.0b |
| B9 | Store target for the C12 run | **Accepted:** Run on a copy of the main store under `.Storage/`; keep the main store for the GCIDE and `.a12` imports. C9 is read-only and C10 writes adapters only. | Step 3.4 |
| B10 | Definition of "path confidence" for M4 | **Accepted:** `exp(-totalCost)` of the selected path; expect it to rise for outcome 1.0 and fall for 0.0. | Step 3.5 |
| B11 | C10 run settings (set after 4e) | **Accepted:** Pre-fill: seq 512, batch 1, gradient accumulation 8, 1 epoch on the pilot, LR sweep {1e-4, 3e-4, 1e-3}, AdamW wd 0.01. Change only if 4e says memory or time requires it. | Step 4d-4f |
| B12 | Adapter evaluation vs prefill | **Accepted:** Document single-token-forward adapter evaluation; do not add adapter support to `Decoder.Prefill*` in this pass. | Step 4g.3 |
| B13 | Checkpoint sidecar format | **Accepted:** `<adapter>.ckpt` with a JSON header (base SHA-256, step, epoch, seed, LR, config hash) plus float32 AdamW moment blobs; the adapter file stays the resume entry point. | Step 4f.3 |
| B14 | Are new tools added to `OPEN-LRD.slnx`? | **Accepted:** Keep `QualityGate`, `GcideImporter`, and `Trainer` out of the solution, matching the current `tools/*` rule; add smoke coverage only for code compiled into `SmokeTests`. | Steps 2.6, 4f, 6 |
| B15 | GCIDE POS mapping table | **Accepted:** Accept the recommended map; compound classes use the first recognized token; record the raw POS string per entry. | Step 6.4 |
| B16 | `<altname>`/`<altnpluf>` headwords | **Accepted:** Defer them; count and report only. Not part of M10. | Step 6.4, M10 |
| B17 | GCIDE batch size and manifest location | **Accepted:** Set batch size from the 6.2 measurement; write the manifest to `Generator/out/gcide-import-manifest.json` (gitignored) and copy counts and hashes into `Benchmark.md`. | Steps 6.5, 6.7 |
| B18 | `.a12` usage box shape | **Accepted:** One shared `A12VocabUsage`; derive byte/subword/special categories in the ViewModel instead of storing three usages. | Step 7.2.1 |
| B19 | `.a12` batch size and idempotency | **Accepted:** 25,000 items per batch; idempotency from deterministic token GUIDs plus existing-link dedup, with a first/last-token presence probe and the `SourceBox`; no separate completion record. | Step 7.2.4 |
| B20 | Cross-linker trigger | **Accepted:** Auto-chain at the end of either import when the other corpus is present, plus an explicit "Re-run cross-linking" action; idempotent via deterministic link provenance. | Step 7.3.1 |
| B21 | Cluster/Hub partition rules | **Accepted:** `.a12` specials/bytes by 1,000-ID bands; `.a12` subwords by first decoded ASCII letter (`a`-`z`, other); GCIDE by mapped POS; layers 0-31 as 32 hubs; core/user knowledge as one. Threshold 2,500 nodes, at most 64 spheres, default budget 2,000. | Step 8.2 |
| B22 | Are tensor/layer nodes persisted or virtual? | **Accepted:** Virtual ViewModel nodes generated from `TensorSummary`; only vocabulary, BPE, and lexicon nodes persist in the store. | Steps 7.1, 8.1 |
| B23 | Performance acceptance criterion | **Accepted:** No FPS gate. Gate on overview frame ≤ 33 ms and zoom-in reveal ≤ 500 ms on the 16-logical-processor reference machine; record in `Benchmark.md`. 60 FPS stays a goal. | Step 8.4 |
| B24 | Task category taxonomy and manifest field | **Accepted:** Add `Category` (`word`, `math`, `physics`, `chat`) to the item and manifest. Derive it from `Item.Generator` for generated items and from dataset plus rule for published items (GSM8K -> `word`, MATH -> `math`, ARC/DROP -> `word`); never infer it at run time. | Steps 2.1, 2.2 |
| B25 | Chat protocol and metric | **Accepted:** Chat uses the direct-prompt path with `answerProtocol: free` (no `\boxed{}` stop, no summary loop) and is excluded from the C9 accuracy gate. C9-B reports format/refusal compliance only until a scored chat metric exists. | Steps 2.2, 2.5 |
| B26 | Physics item binding | **Accepted:** Physics requires sim-authored items with a per-item `{sim_config}` placeholder and a recorded expected value; `SimSkills` is n-body-only and the existing Ohm/series/density/kinetic items do not use it. Leave the physics C9-B run deferred until those items exist; sandbox and clean the sim output root in the meantime. | Steps 2.2, 2.6 |
| B27 | Deterministic decoding for C9 | **Accepted; implemented 2026-12-04 (Pass 30):** Allow temperature 0 (argmax) in `RcConfig` and `Sampler` so both C9-A and C9-B run greedily through the same path; the greedy branch is smoke-tested. | Step 2.3 |
| B28 | Tool instruction ownership and budget | **Accepted; implemented 2026-12-04 (Passes 30/32):** the `<tool_call>` instruction lives in the core registry. `QualityGate` records per-category limits (`math` 768, others 512) and pins the tool-allowlist and output-gate hashes in the manifest. Sim-config hashes stay deferred with physics (B26). | Steps 2.2, 2.6 |

### C. Gaps not previously captured

| ID | Gap | Recommended answer | Blocks |
|---|---|---|---|
| C1 | Duplicate GCIDE headwords vs "one usage per headword" (131,563 entries, 127,282 headwords) conflicts with the 6.1.4 merge-reject rule | **Accepted:** Aggregate entries by `(headword, mapped POS)` before inserting: concatenate `<def>` strings in corpus order, drop exact duplicates, then create one usage and one word per group with deterministic GUIDs. Document this as "one usage per headword and POS". | Step 6.4-6.5 |
| C2 | BPE `PartOf` and `lexicon_match:`/`tokenizes_to:` links are non-structural, so `FindBestLinkPath` will traverse them and change RC/C12 results | **Accepted; implemented 2026-12-03 (Pass 6):** Default-exclude labels with prefixes `bpe_merge:`, `lexicon_match:`, and `tokenizes_to:` from graph search and `LinkPathSelection.Score`; an explicit empty `excludedLabelPrefixes` list opts in. Keep links in the graph and renderable. Covered by the imported-label path-search/score test and the full RC-containing smoke suite. | Steps 7.2-7.3, 3 |
| C3 | Step 6.2.3 needs `.a12` tokens resident, but 7.2 imports them and the order of work runs 6.2 first | **Accepted:** Reorder: 7.1 -> 6.4 mapping code -> 7.2 (synthetic test, then `.a12` import) -> 6.2 combined gate -> 6.5/6.6 full GCIDE -> 7.3 cross-link -> Step 8. | Steps 6.2, 7.2 |
| C4 | Entries with no/Unknown POS: "import all headwords" vs "not trusted as words" | **Accepted:** Still create the shared sense, the usage with definitions, and character symbols; skip the trusted word (and any sentence needing it); count as `skipped_word_unknown_pos` in the manifest. | Step 6.4 |
| C5 | Step 5.1-5.3 are listed as "Still to do" but the progress log marks them done | **Accepted:** Mark them done in the Step 5 text (M7 already records them); no code change. | Documentation |

### D. Pending actions (not decisions)

| ID | Action | Note |
|---|---|---|
| P1 | Step 0.3: record the `g32.a12` provenance check | **Done 2026-12-04 (payload-hash semantics verified):** the full container SHA from `Get-FileHash` is `25d59017946e6f5a5aca5705f04b26e6c9fc85c067b6d92ec7d8afb1dfba61a4`, but `WeightFile.FileSha256` intentionally hashes serialized content before the final 32-byte checksum trailer. `GcideImport --verify-a12-only` strictly checked that payload digest against the pinned `667c38cad7c781d3aa9bcd78363d137c730aec99997b009c38e2a72096e16912`; the actual payload digest matched and the embedded trailer checksum validated. This is the same `FileSha256` reported by `LogitCheck`/`WeightFile`, so the local container has the pinned benchmark payload; the earlier full-container comparison was not apples-to-apples. The recorded BF16 source hash remains consistent. This establishes payload identity, not independent converter reproducibility. |
| P2 | Step 0.9: delete `-g64.a12` and `-g128.a12` | **Done 2026-12-03:** both were deleted (about 8 GB); only `Phi-4-mini-reasoning-g32.a12` remains. |
| P3 | Step 5.4: legal opinion on CC BY-SA adapters | **Resolved 2026-12-04:** adapters are used for local training/evaluation only, stay in the gitignored model folder, and are never committed or distributed. No legal opinion is required unless distribution is reconsidered. |
| P4 | Re-measure the smoke count after the next full run | **Done 2026-12-03:** default suite prints 460 passed, 0 failed; `--scale-gate` prints 462. Use the printed count; do not hard-code an older value. |
| P5 | Raise `PartitionedBinaryStore.MaximumRecordsPerPartition` from 5,000,000 to 10,000,000 | **Done 2026-12-03:** `OPEN-LRD/Persistence/PartitionedBinaryStore.cs` now reads `10_000_000`. No format change; old files stay readable. Part of 6.1. |

### E. Already settled, no action

Group 32 (M1 passed), store format 4 with the appended usage-definitions field, C9 reference = dequantized int8 weights, label ranking off by default with `step`/ln 2, C12 = 200/50 items with direct problem-to-answer pairs, one shared `A12ModelSense` + `GCIDESense` + shared symbol boxes, adapters in the gitignored model folder, the four view modes, and the three slider ranges.

### F. Optimization review (2026-12-03)

**Accepted (2026-12-03).** Added by the 2026-12-03 plan review and incorporated into the step text below (tagged F1-F9). Rows can still be overridden by ID.

| ID | Area | Recommended answer | Blocks |
|---|---|---|---|
| F1 | Quick wins in the next build pass | **Accepted:** Apply P5 (`MaximumRecordsPerPartition` 5M -> 10M), record the P1 `g32.a12` provenance, delete the P2 `-g64`/`-g128` files (~8 GB), and re-measure the P4 smoke count. | Housekeeping; Steps 6.1, 7 |
| F2 | Sequencing of no-store-dependency work | **Accepted:** Start Step 7.1 code and the Step 8 ViewModel/control work against a synthetic `.a12` now, on a parallel track (neither touches the main store; the 8.4 tests already use a synthetic model). Run the 6.2 10k measurement early on its scratch store, between benchmark sessions on the reference machine. | Steps 6-8 |
| F3 | Step 1 reference performance | **Accepted; implemented 2026-12-04 (Pass 31):** `ReferencePrefix` caches the shared template/system prefix once and replays only item suffixes; weights stay int8 and are dequantized one row at a time through `Kernels.DotRowAvx2`, so no full fp32 matrix is materialized. Real-file reference speed is 2.205 tok/s single-threaded. | Steps 1, 2 |
| F4 | C9-A wall clock and statistical power | **Accepted:** Early-stop generation when a closed `\boxed{}` is parsed (greedy decoding makes the boxed content deterministic once the brace closes; 512 stays the hard cap). After Step 1.4, raise the C9-A item count above 200 if reference speed allows — B2's reduction rule applies only to time pressure. | Step 2 |
| F5 | 6.5 presentation recalculation | **Accepted:** Recalculate presentation once at completion, not per checkpoint (store validation still runs per checkpoint). Aligns 6.5 with 7.2.4. | Step 6.5 |
| F6 | 7.1 top-K fallback | **Accepted:** If the exact parallel AVX2 scan misses the <15 ms target, use a two-stage scan — int8-quantized embedding approximation to shortlist ~10,000 candidates, then exact fp32 AVX2 rescore — so the final top-$K$ ranking stays exact. | Step 7.1 |
| F7 | 7.3 cross-linker cost | **Accepted:** Build hash maps once (`Dictionary<string, int>` surface string -> token ID, plus a lowercased map for case variants) and do O(1) lookups per GCIDE headword, instead of a 127k x 200k scan. | Step 7.3 |
| F8 | Step 8 at scale | **Accepted:** Persist the B21 cluster partition at import time so the Visualizer reads it instead of recomputing per session; compute live top-$K$ once per focus change (cached in the inspector), not per frame; zoom-in replaces meshes rather than accumulating them. | Step 8 |
| F9 | 6.2 gate fallback | **Accepted:** If the combined GCIDE + `.a12` projection exceeds 12 GB, import into the disk-paged store (`OpenDiskStore` / `MaterializeDiskStore`) rather than redesigning. Decide before the gate runs so a failure does not stall. | Step 6.2 |

### G. Trust path decisions (Step 9, proposed)

**Proposed 2026-12-05; not yet accepted.** Full rationale is in Step 9.11 and
`AdditionalTools.md`. Rows T1-T12 must be accepted or overridden before Step 9 code
starts. T1-T8 cover the dictionary tools; T9-T12 cover the consensus trust gate.

| ID | Area | Recommended answer | Blocks |
|---|---|---|---|
| T1 | Dictionary tool shape | Many small typed tools, not one broad tool. | 9.1-9.3 |
| T2 | Add vs trust | Add/stage is untrusted; trust is a separate explicit action. | 9.3-9.4 |
| T3 | ID-list encoding | Delimited string in v1; extend dispatch types later. | 9.1 |
| T4 | AI-created senses/usages | Not in v1; use existing trusted IDs. | 9.3 |
| T5 | Approval source | Two-model consensus and/or Desktop operator confirmation; headless deny. | 9.4 |
| T6 | Bulk `TrustText` | Defer; trust staged sentence subgraphs one at a time. | 9.4 |
| T7 | Allowlist schema | v2 `effect` field in `tool-allowlist.json`. | 9.1 |
| T8 | Delete staged entries | Yes, staged only; trusted deletion out of scope. | 9.3 |
| T9 | Consensus threshold/diversity | `>= 0.80`, two distinct model families. | 9.4 |
| T10 | Lock/network ordering | Snapshot, await outside, commit under `GraphSynchronization`. | 9.3-9.4 |
| T11 | Credential storage | Environment/DPAPI only; gitignored config; redact everywhere. | 9.5 |
| T12 | Failure policy | Missing key/timeout/parse/disagreement -> `UNCERTAIN`/untrusted. | 9.3-9.4 |

## Completed work and remaining status

Completed slices from this plan (F1 housekeeping, Step 7.1, the Step 7.2/7.3 code, checklist C2, Desktop import actions, Visualizer modes 1-3, cluster/A12 partitions, attribution samples, cross-cluster reveal, GCIDE POS parser/pipeline/corpus reader, outcome-feedback persistence, B27 greedy decoding, the B3/B28 prompt registry and shared tool instruction, the Step 3.0b `StageTrustedText` helper, the shared `Normalize` scorer, the Step 1 `IncrementalReference`, the C9 `QualityGate` harness, and the Step 7 CLI/import-chaining triggers) are recorded in `CurrentPlan.md` Passes 3-49, with benchmark details in `Benchmark.md`. The default smoke suite currently prints **510 passed, 0 failed**; `--scale-gate` prints **512 passed, 0 failed**.

Remaining future work:

- **Step 1 (incremental dequantized reference):** done 2026-12-04 (Pass 31). `tools/Shared/IncrementalReference.cs` matches the full forward over 1..64 tokens (worst `6.36e-6`), matches the runtime fp32 KV path on 64 tokens (worst `2.46e-5`), and runs at 2.205 tok/s on the real file. `tools/QualityGate` compiles it.
- **Step 2 / C9:** the registry (B3), shared tool instruction (B28), temperature-0 decoding (B27), shared `Normalize`, the Step 1 reference, the `tools/QualityGate` harness, and the Desktop category dropdown are done (Passes 30-32/34). Remaining: the full 200-item C9-A run and the C9-B category run. Pilots only so far; no gate result is claimed.
- **Step 3 / C12:** decisions A2 and B7 are accepted; `StageTrustedText` (Step 3.0b) and the artifact-independent persistence test are done (Passes 28/30). Remaining: the real-model direction run.
- **Step 4 / C10:** 4a, 4b, 4c, the AdamW part of 4d, and the forward-only/cost-harness part of 4e are done (Passes 35-38). `tools/TrainingData` builds the non-holdout manifest; `TrainingModel` is the fp64 reference backward with an optional checkpointed path; finite-difference checks pass; `AdamW` has update/convergence/moment-restore coverage; `tools/TrainingMeasure` recorded forward memory and a 32-token training step. C10 implementation is complete (Passes 43-45): adapter export, `tools/Trainer` with checkpoint/resume/logging and LR sweep, `tools/TrainingSamples` rejection sampling, optimized parallel training math, and `tools/TrainingEval` for held-out loss/C9-A with or without an adapter. Remaining are long-running executions: the 500-item sampling pilot, the LR sweep, 512/2048 step measurements, the full training run, and held-out/C9-A evaluation. B11 settings are pre-filled.
- **Step 5:** 5.1-5.3 and 5.6 are done. 5.4 is resolved for the current plan: adapters are local-only, gitignored, and never distributed, so no legal opinion is required unless distribution is reconsidered.
- **Step 6:** complete (Passes 39). The corrected 10k gate passes at a 9.61 GiB projection with `DOTNET_GCConserveMemory=9`; the full corpus imported into `.Storage` (peak 9.38 GiB) and passed paged reopen/relationship verification. Remaining work is outside Step 6: full-corpus entity-fallback cleanup and later Visualizer partitions.
- **Step 7:** implemented. 7.1, the 7.2 importer, the 7.3 cross-linker/UI/CLI triggers, C2, the CLI vocabulary trigger, A12-import auto-chaining, and GCIDE-import auto-chaining are done. The full Step 6.5 import enabled the pipeline `autoCrossLink` hook.
- **Step 8:** all four modes, A12/GCIDE cluster partitions/focus, macro overlays, the three sliders, and full-store node/link/cluster counts are implemented. Remaining: full-token layer attribution beyond the 64-seed budget, live similarity beyond eight seeds, broader tensor-to-cluster attribution, high-value landmarks outside the loaded snapshot, and real-model/full-store performance.
- **Step 9 (trust path):** draft only; no code yet. `AdditionalTools.md` defines the dictionary tool surface (read, stage/edit, trust tiers) and `.plans/ConsensusPlan.txt` contributes the two-model consensus gate. Remaining: ratify the Step 9 decisions, then implement the tool plumbing, `ExternalModelClient`, `ConsensusEvaluator`, `TrustPromotionService`, audit record, Desktop approvals, and tests. Trusted dictionary writes stay disabled until this step lands.

## Decisions in force

| Item | Decision |
|---|---|
| Project license | GNU GPL v3 (`LICENSE.txt` replaced with the GPLv3 text, this pass) |
| fp32 decode minimum | 2.90 tok/s in every four-run session at 16k (replaces the 3.0 goal permanently) |
| Group size (D22) | 32 (step 0). Supersedes 128 |
| C9 reference | Runtime int8 against the dequantized-fp32 reference (the reference built from the runtime's own int8 weights) |
| C9 protocol (new) | **C9-A (gating):** single-turn, tool-free prompt with a final `\boxed{}`; non-numeric answer types (`number`, `choice`, `span`, `text`) are in scope and scored per type. **C9-B (non-gating capability report):** category templates from the registry; `math` may call `SymbolicSkills.*`, `physics` may call `SimSkills.*` once sim-bound items exist, and `chat` is free-response and excluded from the accuracy gate. |
| Prompt templates (new 2026-12-03) | Versioned core registry (`paper`, `word`, `math`, `physics`, `chat`) with per-entry id/version/SHA-256, answer protocol, and tool subset. Desktop exposes a category dropdown; `QualityGate` selects per item from the manifest. Tool instructions live in core, not in Desktop. |
| Store format (new) | Do not bump the store format version; keep 4. Usage definitions are an appended, versioned trailing field, so old records load with empty definitions. Raise `PartitionedBinaryStore.MaximumRecordsPerPartition` from 5,000,000 to 10,000,000 for unified GCIDE + `.a12` link headroom (no format change). |
| C12 scope | Link and penalty learning only. LoRA is a separate task (C10) |
| C12 feedback pair (decision A) | Problem node to answer node, staged from non-holdout generated items. Confirmed. |
| C12 reasoning-step nodes | Option (b): reasoning steps appear only as link labels, never as staged nodes. Confirmed. A null result on the label-only variant is accepted. |
| C12 sizes | 200 training items, 50 holdout items, fixed by seed. Confirmed. |
| Label ranking (new path search option) | Implement before any C12 run. Off by default and always optional. Label table has one entry: `step` at bonus ln 2 (2x confidence). Key is the text before the first `:`. Bonus is capped so an edge cost is never negative. Confirmed. |
| C10 training data | Generated corpus and published corpus (both). Targets: option 3 (decision B): reference solutions where they exist (GSM8K, MATH), rejection-sampled model traces otherwise. Holdout excluded from both. Confirmed. |
| Published-corpus licenses | CC BY-SA 4.0 (ARC, DROP) accepted for training use. Adapters stay local-only and gitignored; attribution/share-alike obligations would apply only if an adapter were ever distributed |
| Compute | Multi-hour runs acceptable, including overnight for C10 |
| GCIDE import (revised 2026-12-03) | Scan GCIDE 0.54 (`gcide-0.54/gcide-0.54/CIDE.*`, GPL v3 or later). **No vocabulary exclusion filter**: import all GCIDE headwords into the main store's trusted word, sentence, and symbol dictionaries alongside `.a12` tokens. Use **one shared GCIDE sense** (`GCIDESense`) so character `SymbolBox`es are shared across all GCIDE words without colliding with `.a12` tokens. Store all definitions in `UsageBox` string lists, each capped at 4 KiB (UTF-8). Multi-word headwords become trusted sentences. Punctuation inside a headword is one word for the whole token. Memory limit 12 GB. No time budget. Store format stays 4. Checkpoint after each batch and at the end. Confirmed. |
| GCIDE importer location (new) | `OPEN-LRD/Gcide_Importer/`, with a public facade in the core assembly and a thin `tools/GcideImporter` console that only parses CLI arguments. Required because `UsageBox`/`WordBox`/`SymbolBox` are internal. |
| `.a12` vocabulary & BPE merge import (new 2026-12-03) | Hybrid persistence + zero-copy weights (`OPEN-LRD/Model_Importer/`): import all 200,064 `.a12` tokens into the v4 store as trusted `WordBox`es (`PartOfSpeech.Model`, shared `A12ModelSense` + shared `SymbolBox`es + shared `A12VocabUsage`), and import all 199,742 BPE merges as ranked `PartOf` `NodeLink`s (`label = "bpe_merge:<rank>"`, weight $1 - \text{rank}/\text{mergeCount}$). Triggered via an explicit Desktop/CLI import action with progress + cancel, plus an optional auto-sync toggle on `.a12` load if not yet imported. Confirmed. |
| GCIDE $\leftrightarrow$ `.a12` cross-linking (new 2026-12-03) | Import both corpora without conflict (`A12ModelSense` + `PartOfSpeech.Model` vs `GCIDESense` + mapped lexical `PartOfSpeech`) and run a deterministic cross-linking pass: exact/leading-space/case matches wire `Synonym` links (`1.0` exact, `0.95` variant); multi-subword GCIDE words wire `PartOf` (`"tokenizes_to:<pos>"`) from constituent `.a12` tokens via `ByteLevelTokenizer.Encode`. Confirmed. |
| `.a12` weights & token similarity (new 2026-12-03) | Keep all 3.84B scalar weights strictly in flat `QMat` int8 + group-32 scale buffers (zero scalar edge duplication in `LRD_Core`). Compute exact top-$K$ token embedding cosine similarities on demand using cached row norms (`float[200064]`) and parallel AVX2 dot products (`Kernels.DotRowAvx2`), plus on-demand summaries for the 290 model tensors (9 per layer + 2; the older draft said 194) and attached `.lora` adapters. Confirmed. |
| Visualizer view modes & cluster spheres (new 2026-12-03) | Keep the existing rendering mode (`Mode 0: Standard Knowledge Graph`) and add three selectable `.a12` modes (`Mode 1: Projected Semantic & Layer Links`, `Mode 2: Tensor & Layer Architecture + Vocab`, `Mode 3: Token-to-Token Links & Weights Only`). Scale to ~330k–460k nodes via Overview Cluster/Hub Spheres: selecting a sphere in 3D or via a `Cluster / Hub Focus` dropdown zooms the camera into the sphere to reveal its contents, paired with a `Return to Overview` control. Additional sliders (`Min Weight / Similarity Threshold`, `Top-K Semantic Neighbors`, `Cluster Node Budget`) are permitted in View Settings alongside the existing 3 sliders. Confirmed. |
| Trust path tool tiers (new 2026-12-05) | Three tiers: **Read** (default), **Stage/Edit** (opt-in, untrusted only), **Trust** (opt-in plus out-of-band approval). Add is not trust; trust is a separate audited action. |
| Trust path promotion (new 2026-12-05) | Every untrusted-to-trusted promotion runs: deterministic dependency pre-check, output gate for text, two-model consensus outside the graph lock, then a write-lock commit that re-checks the staged identity. Missing key, timeout, parse failure, or disagreement retains the candidate as untrusted/quarantined. |
| Trust path consensus (new 2026-12-05) | Two distinct model families (for example Gemini plus an OpenAI/Anthropic/open-weights model via OpenRouter). Strict JSON verdicts; `AgreementScore` weights 0.60 verdict alignment, 0.25 confidence harmony, 0.15 claim/contradiction; promote only on two `APPROVE` results at `>= 0.80` with no direct conflict. Thresholds live in one constant. |
| Trust path network rules (new 2026-12-05) | `HttpClient`/`System.Text.Json` only. Snapshot before the call, await outside `GraphSynchronization` (the lock is synchronous, non-reentrant, and forbidden across `await`), commit inside `GraphSynchronization.Execute`, and never hold a lock across network I/O. |
| Trust path credentials (new 2026-12-05) | API keys come from environment variables or DPAPI-protected local config; never source, logs, prompts, manifests, or graph data. Endpoint/model/limit configuration is a gitignored hash-pinned file. |
| Adapter distribution (decision C) | Adapters stay in the gitignored model folder and are used for local training/evaluation only. They are never committed or distributed, so no legal opinion is required; revisit only if distribution is reconsidered. |

## Resolved decisions

This section is superseded by the **Decision checklist** at the top of this file; the rows there are the single source of truth for sign-off. Decisions A, B, and C remain resolved (see the decisions table), as are the GCIDE import, `.a12` vocabulary/weight projection, and Visualizer cluster-mode decisions.

- **GCIDE senses (checklist A1):** resolved in favor of one shared `GCIDESense`.
- **C12 routing (A2), C9 scope (A3), C10 published solutions (A4), benchmark repeats (A5):** all accepted 2026-12-03 (see section A of the checklist); no further sign-off is required.

## Step 0: D22 group-32 switch (prerequisite for C9 and C10)

Reason: group-32 has the lowest measured quantization error that still passes the logit criterion (relative logit RMS 5.14%, top-1 13 of 13). Its fp32 decode minimum was 2.95 tok/s in the random-weight run; the accepted threshold is 2.90.

1. Set `QMat.GroupSize = 32` in `OPEN-LRD/Reasoning/Inference/QMat.cs` (single constant). `ModelConfig` already requires `Hidden` and `Ffn` to be multiples of the group size; both satisfy 32.
2. Rebuild `tools/ModelConverter`, `tools/LogitCheck`, and `RCBench` from source in Release.
3. Convert `Phi-4-mini-reasoning-BF16.gguf` to `Phi-4-mini-reasoning-GGUF/Phi-4-mini-reasoning-g32.a12`. Check the round-trip line (worst error at most 0.5 step). A `g32.a12` file already exists (4.33 GB); verify its hash and provenance first and reuse it if it matches the current converter, rather than reconverting.
4. LogitCheck, quantized mode (no `LOGITCHECK_DEQUANT`). **Pass:** top-1 at every position of the 13-token prompt. Record relative RMS (expected about 5.1%).
5. LogitCheck, dequantized mode. **Pass:** worst max logit difference below 0.01 (the group-128 run gave 0.0004).
6. C6 gate on the real file, four timed runs each, 16k positions:
   `C6_WEIGHTS=<g32 file> C6_BLOCKS=12 C6_GATE=1 C6_KV=int8` and `C6_KV=fp32`.
   **Gates:** int8 median at least 3.5 tok/s; fp32 minimum at least 2.90 tok/s. RCBench now prints and enforces the correct gate for each KV mode and discards `C6_WARMUP` runs (default 1) before the timed set. Twelve row blocks gave the most stable fp32 minimum on this 16-logical-processor machine; see `Benchmark.md`.
   Repeat the fp32 four-run block in two or more separate sessions and record every run. Accept only if every session's minimum is at least 2.90.
   If fp32 falls below 2.90 in any session with warm-up enabled, stop and report. Do not lower the threshold again.
7. Update tests that assume 128-column groups (for example `TestGroupScalesAgainstDequantized` shapes, `WeightFileTests` `SmallShape` uses 128 and still passes at 32). Run the full smoke suite: use the printed count (460 measured on 2026-12-03; re-measure rather than hard-coding 412, 445, or 454), 0 failed.
8. Record in `Benchmark.md`: the C5 results, the C6 runs (median, min, max per KV mode, and every repeat session), and the file size. Update D22 in `ReasoningLayer2.md` and the Track C rows in `CurrentPlan.md` (group size and threshold). Correct the stale "group 128 final/done" statements in `Benchmark.md` and `ReasoningLayer2.md`; they currently contradict this decision.
9. Delete the superseded experiment files in `Phi-4-mini-reasoning-GGUF/` (`-g64.a12`, `-g128.a12`) only after step 4 and 6 pass. They are gitignored, about 4 GB each.

**Result (2026-12-02):** steps 4 and 5 pass. The first C6 pass had int8 at 3.74 tok/s median and fp32 at 2.73 minimum (below 2.90). Investigation found the single-token matvec was running the four-input kernel and doing four redundant dot products per row. A batch-1 fast path cut matvec from about 182 to about 160-172 ms, and a discarded warm-up run removed cold-pass effects. With `C6_BLOCKS=12`, fp32 passed three of three sessions (min 2.99, 2.90, 2.97; medians 3.27, 3.01, 3.22) and int8 passed at 4.42 median. Both gates pass. Step 9 was not run. See `Benchmark.md` for the full table.

## Step 1: Incremental dequantized-fp32 reference (shared by C9 and C10)

Status 2026-12-04: **done** (Pass 31). `tools/Shared/IncrementalReference.cs` provides a KV-cached single-token forward, `ReferencePrefix` replay, and a `FullForward` validation path. On the real Phi-4-mini A12/BF16 pair, incremental vs runtime fp32 KV worst relative error is `2.458e-5` (threshold `1e-3`), incremental vs full forward over 1..64 tokens is `6.363e-6` (threshold `1e-4`), and the single-threaded reference runs at 2.205 tok/s. See `Benchmark.md`.

The original `Reference.cs` recomputes all positions per call, so it cannot generate text without O(n^2) work per token.

1. Add a KV-cached single-token forward to `tools/LogitCheck/Reference.cs` (or a shared module), reading the dequantized int8 weights of the loaded A1.2 file. Put the code in a shared source file so both `LogitCheck` and `QualityGate` compile the same reference. Dequantize one layer at a time (never materialize all fp32 weights) and reuse `Kernels.DotRowAvx2` for the matvecs instead of the scalar loops in `Reference.MatVecAll` (F3).
   - **Prefix KV caching (F3):** all C9 items share the same template/system prefix. Cache that prefix's KV once and replay only the item-specific suffix, so per-item attention cost is roughly O(prefix + item) instead of O((prefix + item)^2).
2. Test A: incremental logits equal the full forward on prompts of 1 to 64 tokens, relative error at most 1e-4 at every position.
3. Test B: the dequantized reference matches the runtime (fp32 KV) within 1e-3 relative on a 64-token prompt.
4. Measure tokens per second for the reference on the real file and record it. Expected to be far below the runtime; this only needs to be usable for batch evaluation. Before committing to 200 items × 512 tokens, estimate the wall time and add cross-item batching or reduce the item count if needed.

## Step 2: C9 quality gate and category capability report (runtime int8 vs dequantized-fp32 reference)

Status 2026-12-04: **harness implemented** (Pass 32); full runs pending. `tools/QualityGate` selects the deterministic 200-item held-out manifest, runs both models with greedy decoding, scores every answer type, and writes transcripts plus a gate/category report. The full manifest (seed `20261203`) is 200 items, list SHA-256 `6c6c226eafcce2d84de0ce1cf2b4484c693673ea2160c56a9f6051751a2eefae`, with 50 items per answer type (math 77, word 111, physics 12). Pilots on the real model pass the pipeline checks but are not gate results.

Goal: **C9-A** shows int8 quantization does not degrade task accuracy relative to the same weights in fp32. **C9-B** separately reports how category templates and allowlisted tools behave; C9-B is not gating.

C9 is split so the quantization measurement stays clean:

- **C9-A (gating):** one tool-free `boxed` protocol on the 200-item holdout set, both models, per answer type.
- **C9-B (non-gating):** the `math`, `physics`, and `chat` registry templates; paired per category; chat is scored on format/refusal only.

1. **Test set.** **[Implemented 2026-12-04 (Pass 32):]** `tools/QualityGate/C9Items.cs` loads the generated and published JSONL, filters `Heldout`, maps `Category`, and selects 200 items by the fixed seed with per-answer-type stratification. The manifest records item IDs, categories, per-type counts, and a list SHA-256. Items with `Heldout = true` only: generated (arithmetic, percent, unit conversion, modular, sequences, combinations, and the science and logic items) and published GSM8K, MATH, ARC, and DROP. Select 200 items by seed (fixed seed recorded), stratified by answer type. Add a `Category` field (`word`, `math`, `physics`, `chat`) to every item and the manifest: derive it from `Item.Generator` for generated items and from the dataset for published items (GSM8K -> `word`, MATH -> `math`, ARC/DROP -> `word`). Store the item IDs, categories, and a SHA-256 of the list in the manifest. C9-B reuses the same items per category; chat needs a separate small set once one exists. After Step 1.4, raise the C9-A item count above 200 if the reference speed (with F3/F4) allows — B2's reduction rule applies only to time pressure (F4).
2. **Prompting.** **[Implemented 2026-12-04 (Passes 32/34):]** `QualityGate` selects `paper` for C9-A and the manifest category template for C9-B; the Desktop RC run-options dropdown records the selected template id. Physics stays deferred (B26). Add `OPEN-LRD/Reasoning/PromptTemplates.cs` with a versioned registry. Entries: `paper` (today's Appendix N text, the default and the `word` behavior), `word`, `math`, `physics`, and `chat`. **[Implemented 2026-12-04 (Pass 30):]** the registry records id/version/category/prompts/protocol/tool subset/SHA-256 and owns the shared `<tool_call>` instruction; `CoreEngineService` now consumes it. The Desktop category dropdown now records the selected registry id (Pass 34). Each entry records id, version, SHA-256, category, reasoning prompt, optional summary prompt, answer protocol (`boxed` or `free`), and tool subset. The Desktop `ComboBox` binds to this registry and records the chosen ID in the run options (a thin ViewModel binding with a Desktop test that the selection is recorded); `QualityGate` selects the template recorded per item and never prompts interactively. Record every selected template ID and hash in the manifest.
   - **C9-A:** the tool-free `word`/`paper` template. Resolve the `paper` registry entry; do not read `RcPrompts.Paper` directly, so the hash and version come from the manifest.
   - **C9-B math:** reasoning prompt that permits `SymbolicSkills.*` and includes the shared `<tool_call>` instruction from core.
   - **C9-B physics:** reasoning prompt that permits `SimSkills.RunSimulation` and `SimSkills.ReadResultSummary` and injects the item's `{sim_config}`. Deferred until sim-bound items exist (B26).
   - **C9-B chat:** direct-prompt path (no RC loop) with no `\boxed{}` requirement, no summary loop, and no reference answer; format/refusal compliance only.
3. **Decoding.** Greedy (temperature 0) for both models and both parts. Add a temperature-0 argmax branch to `RcConfig`/`Sampler` (they previously rejected a non-positive temperature) and smoke-test it. **[Implemented 2026-12-04 (Pass 30):]** temperature 0 selects the argmax greedily (lowest index on ties); negative values are still rejected. C9-A caps at 512 new tokens per item as a hard cap, but generation stops as soon as a closed `\boxed{}` is parsed — greedy decoding makes the boxed content deterministic once the closing brace is emitted (F4). C9-B uses per-category limits sized for tool calls and results, recorded in the manifest. Store full transcripts for both models, including tool calls and normalized tool results.
4. **Scoring.** **[Implemented 2026-12-04 (Pass 32):]** `tools/QualityGate/C9Scoring.cs` extracts the last `\boxed{}`, applies the per-type fallback, scores number/choice/span/text, computes token F1, Wilson intervals, and an exact McNemar test. C9-A: extract the last `\boxed{}`; if absent, use the answer-type fallback (last number for numeric, last choice letter for choice, last line for span/text). Score per `AnswerType`:
   - `number`: `Normalize.Matches` (relative tolerance 1e-6).
   - `choice`: case-insensitive exact match to the key.
   - `span`: whitespace/punctuation/case-normalized exact match; report exact accuracy and optional token F1.
   - `text`: normalized string match; optionally symbolic equality after stripping `$`, `\left`, and `\right`.
   Report overall accuracy and per-type accuracy with a Wilson 95% interval for each model. Move `Normalize` out of `Generator/Program.cs` into a shared source file so `QualityGate` can compile it. **[Implemented 2026-12-04 (Pass 30):]** it now lives in `OPEN-LRD/Reasoning/Normalize.cs`; `Generator.csproj` includes it and the smoke suite covers it.
   C9-B: use the same scorer for `word` and `math`; for `physics` compare the reported value against the item's expected value; for `chat` report format/refusal compliance only and no accuracy.
5. **Gate.** **[Implemented 2026-12-04 (Pass 32):]** `GatePass` requires the full 200-item selection with no context skips, an overall delta at most 2 points, and per-type deltas at most 2 points for types with at least 30 items; smaller runs are labeled `PILOT`. C9-A: int8 accuracy within 2 percentage points of the fp32 reference on the overall metric and on each answer type with enough items. Report paired disagreements (items right in one model and wrong in the other) with an exact McNemar test. Note that 200 items gives roughly a ±6 to ±7 point Wilson half-width, so treat the 2-point gate as descriptive and lean on McNemar for significance; category splits are descriptive because four categories leave roughly a dozen items per cell. C9-B: paired per-category report of answer accuracy, tool-call parse rate, argument validity, and tool errors; no gate.
6. **Tool.** **[Implemented 2026-12-04 (Pass 32):]** `tools/QualityGate` is the new console project. `--mode gate` runs runtime int8 and the dequantized reference; `--mode category` runs paired paper-baseline and category-template runs with the allowlisted tool loop. It writes `manifest.json`, `gate-report.json`/`category-report.json`, and transcript JSONL. Usage: `dotnet run --project tools/QualityGate -c Release -- <g32.a12> <seed> --mode gate|category`. The original requirement follows: `tools/QualityGate`, a new console project referencing the same runtime sources as LogitCheck. Not part of the default smoke suite. Run explicitly: `dotnet run --project tools/QualityGate -c Release -- <g32.a12> <seed> --mode gate|category`. The tool compiles the core registry and the shared tool-instruction text. `SimSkills` writes go to a per-run sandbox root that is cleaned between models. The BF16 GGUF is not needed because the reference is built from the runtime's own int8 weights.
7. **Record.** **[Partial 2026-12-04 (Pass 32):]** `Benchmark.md` records the full manifest hash and pilot timings/pipeline checks; the full C9-A gate and C9-B category results remain. Benchmark.md: C9-A protocol, item-set hash, accuracies with intervals, disagreement counts, McNemar p-value, runtime per model, and the gate result; C9-B per-category item counts, template IDs and hashes, tool-call and tool-error counts, paired accuracy, and the note that it is non-gating.
8. **Scope note.** The C9-A reference is the dequantized weights, so it measures quantization loss only. GGUF arithmetic is checked separately by C5. C9-B measures template and tool behavior on the runtime, not quantization loss.

## Step 2b: Label ranking in path search (implement before any C12 run) — done 2026-12-02

Decided: off by default and always optional. One table entry, `step` at bonus ln 2 (a 2x confidence factor). The label key is the text before the first `:`. The bonus is capped so an edge cost is never negative.

1. **Options (`OPEN-LRD/Reasoning/LinkLearning.cs`).** Add `LabelRanking` to `LinkLearningOptions`. Default: disabled, empty table. When enabled, the table maps a key to a bonus. Each bonus must be finite and in (0, ln 2]. `LinkLearningOptions` has one positional constructor used in about 32 places, so add the ranking as an optional constructor parameter or a second overload; do not break the existing call sites.
2. **Key parser.** `LabelKey(label)` returns the text before the first `:`, or the whole label if there is no `:`. Null or empty labels have no key and get no bonus.
3. **Edge cost (`OPEN-LRD/LRD_Core.cs`).** With ranking on, each edge cost is `max(0, -log w + lambda * cost - bonus)`. The clamp is the agreed cap. Add the edge label to `SearchEdge` and carry the label and the clamped effective cost into `LinkPathCandidate`; the current `SearchEdge` stores only from/to/assertion/weight/cost and the candidate stores no label, so `Score` cannot otherwise apply the bonus. With ranking off, the code path and numbers are unchanged.
4. **Score.** `LinkPathSelection.Score` applies the same bonus, using the label and clamped cost carried by the candidate, so the reported score matches the search exactly.
5. **Tests.**
   - Off by default: existing graph tests give identical results.
   - A labeled two-hop path beats an unlabeled equal-weight path.
   - A bonus larger than the edge cost never gives a negative edge, and the search still returns correct results.
   - Exhaustive comparison (existing brute-force harness) with ranking on.
   - Labels survive save and reload with ranking enabled.
   - Tie-breaking is unchanged.
6. **Record.** Benchmark.md and ReasoningLayer2.md: ranking off by default, the `step` entry, the `ln 2` bonus, and the cap.

## Step 3: C12 link and penalty learning (independent of LoRA; after Step 0 and Step 2b)

Goal: outcome feedback (BP-6, `ApplyOutcomeFeedback`) updates link weights, penalties, and `LinkCosts`; the changes persist and reload; and the selected edge weight/confidence moves in the expected direction on the real model.

0. **Configurations (decided).** Two runs on the same 200 training and 50 holdout items, reported separately:
   - **L0:** reasoning steps as inert link labels, ranking off. A null result is expected and accepted.
   - **L1:** reasoning-step labels with ranking on, using the `step` table entry (Step 2b).
   - **Feedback pair (decision A):** problem node to answer node, staged from non-holdout generated items through the existing `StageRcAnswer` path. Reasoning text is never staged as nodes (option b).
0a. **Fixed values (recommended, record them).** `CostWeight` (lambda) 1.0, `MaxCost` 10.0, `PenaltyThreshold` 0.5, `PenaltyStep` 0.2, `PenaltyDecay` 0.5, `MaxHops` 4, `MaxRelaxations` 1,000,000, `learningRate` 0.05, one feedback pass (one call per session), initial edge weight 0.5. Report a non-gating sensitivity check at learning rates 0.01 and 0.2.
0b. **Graph construction.** The decided path cannot be built from `StageRcAnswer` alone: it stages untrusted text only, `RcSession` has no problem node, and `FindBestLinkPath` requires trusted endpoints. Promote problem and answer subgraphs to trusted (assign POS and a shared usage first; `ConversationCodec` creates words with `Unknown` and the default usage), then create one labeled problem-to-answer edge per session. Add a small public core helper (for example `StageTrustedText`) so the harness does not duplicate this pipeline. **[Implemented 2026-12-04 (Pass 30):]** `LRD_Core.StageTrustedText` appends `PartOfSpeech.Text = 17`, uses shared `RcTextSenseId`/`RcTextUsageId`, stages atomically through a reasoning batch, and is idempotent; a labeled edge can then be added with `AddReasoningLink`. Keep the reasoning text in the RC session and use `step` as the edge label.
2. **Outcome.** Score the 200 non-holdout generated training items with the same C9-A single-turn protocol and answer-type scorer as Step 2, in a separate pass (Step 2 itself scores holdout only). Outcome is 1.0 if correct, 0.0 if not.
3. **Feedback.** One batch per session, in both configurations. Call `ApplyOutcomeFeedback(source, target, outcome, learningRate, options)`. Use the fixed values in 0a and record them.
4. **Persistence.** Save the store (format v4) after the run. Reload in a fresh process. Check that weights, penalties, and `LinkCosts` equal the pre-save values exactly. `LinkCosts` persistence already exists, so this is a verification step rather than new code.
5. **Routing check.** With the decided direct problem-to-answer pair there is exactly one path per session, so path-change counts will be zero and L0/L1 are indistinguishable. Unless the topology changes (category hub nodes; see checklist A2), reframe this milestone as "the selected edge weight and path confidence move in the expected direction" for correct and incorrect items, and report path-change counts as expected zero.
6. **Tests.** Add a smoke test with a fake model and a small store: feedback batch, save, reload, and exact equality. This keeps persistence covered in the default suite. The real-model run stays an explicit tool.
7. **Record.** Benchmark.md: the run configuration, the persistence round-trip result, and the routing-change counts.

**Artifact-independent persistence test [Done]:** `CoreDiskStreamingTests.OutcomeFeedbackCheckpointRoundTrip` constructs a two-sense trusted graph, applies one outcome-feedback update, saves/reloads a small v4 checkpoint in a fresh core, and checks bit-identical link weight/path score plus exact `LinkCost` base/penalty equality. This tests the core persistence contract without requiring an inference model; the configured training/evaluation run and real-model direction check remain open.

## Step 4: C10 LoRA training (separate task, after Step 0)

Goal: train fp32 rank-16 adapters on Q, V, O, and the MLP down projection (D15) with the int8 base frozen, on the generated and published corpora, under a manual trigger (D16). Holdout items (Heldout = true) are never used for training.

### 4a. Training data (after decision B)

Status 2026-12-04: **manifest and rejection sampler done (Passes 36/45)**. `tools/TrainingData` joins `Generator/out/published.jsonl` to `Generator/sources/{gsm8k,math}.jsonl` by config/split/row index, excludes `Heldout`, keeps the source license, and records which items still need rejection sampling. The generated full manifest has 113,753 items (20,864 with reference solutions, 92,889 needing sampling), list SHA-256 `1bc521c72c2a3d1059a99c463771dccbd168122a8db0258d8008c6a6bc4ea6cf`; it is under gitignored `Generator/out/`. `tools/TrainingSamples` runs the deterministic rejection sampler and records the acceptance rate; the 500-item pilot run remains.

1. Build a training manifest from non-holdout items of both corpora: problem text, reference answer, source, license.
2. Option (3) of decision B: reference solutions where they exist (GSM8K and MATH step-by-step solutions), rejection-sampled traces otherwise (model generation on training problems, keep those whose `\boxed{}` matches the reference, cap per item). `published.jsonl` stores only the answer and drops the GSM8K/MATH solution text, so either extend `import_published.py` to keep a `Solution` field and re-run it, or (recommended) read the solutions directly from `Generator/sources/{gsm8k,math}.jsonl` and join to `published.jsonl` by row index for holdout and license.
   Rejection sampling defaults: greedy or low-temperature, at most 512 new tokens, four samples per problem, accept only traces whose boxed answer passes the shared answer-type scorer, cap at one or two accepted traces per item. Run a 500-item pilot first (record the acceptance rate); if acceptance falls below 10%, switch to a few-shot solution prompt or accept non-boxed solution text, and record the fallback. Define the turn mapping: reasoning turn = full solution or trace, summary turn = the final answer line. Mask prompt tokens in the loss.
3. Store the training file under `Generator/out/` (gitignored). Record its SHA-256 and the source license for each item.

### 4b. Backward pass (fp32, reference quality)

Status 2026-12-04: **implemented as an fp64 reference (Passes 35/38)** in `OPEN-LRD/Reasoning/Training/`. `TrainingModel` freezes the int8 base and produces LoRA gradients for Q, V, O, and down; `TrainingMath` also exposes the standalone block functions. `TrainingModel(checkpointed: true)` omits per-layer activation storage and recomputes one layer during backward, with identical loss/logits/gradients on the test shape. The optimized fp32 path remains future work.

1. Implement backward for: RMSNorm (input and gain), RoPE (inverse rotation), causal grouped-query attention (softmax Jacobian; gradients for Q, K, V), SwiGLU, and linear layers.
2. The base weights are int8 and frozen. Only input gradients are needed through the dequantized weights. Adapter gradients are computed for Q, V, O, and down only.
3. Keep this in a separate training module (`OPEN-LRD/Reasoning/Training/`), reference quality first; optimize only after the gradient check passes.

### 4c. Gradient check (mandatory before any training run)

Status 2026-12-04: **passes (Pass 35)**. `C10GradientTests` uses central differences and checks RMSNorm (input and gain), RoPE, causal GQA attention, SwiGLU, dense linear, and every adapter parameter of the full loss on a compact shape. The tolerance is the planned relative `1e-4` (with a small absolute floor). A zero-adapter forward also matches `Decoder` logits, so the check is testing the same topology as inference.

1. Finite differences on the `SmallShape` test model: per block (each backward function) and for the full loss.
2. Use a float64 check path for the finite-difference comparison.
3. **Threshold, fixed before running:** relative error at most 1e-4 for every checked parameter. If any check fails, fix the backward pass; do not start training.
4. Add these checks to the smoke suite (they run on the small shape and are fast).

### 4d. Loss, optimizer, and sweep

Status 2026-12-04: **implemented (Passes 36/45)**. AdamW is tested; `tools/Trainer --lr-sweep` sweeps `1e-4,3e-4,1e-3` on a training slice with a held-out validation slice and writes the result JSON. The actual sweep run remains.

1. Loss: next-token cross-entropy on the reasoning and summary turns (targets are the tokens after each prefix).
2. Optimizer: AdamW in fp32, beta1 0.9, beta2 0.999, weight decay 0.01.
3. Learning rate: sweep three values on a training slice held out from the optimization steps (not the test holdout). Choose by validation loss.

### 4e. Cost measurement

Status 2026-12-04: **forward-only measurement done (Pass 37); checkpointed training path added (Pass 38)**. `tools/TrainingMeasure` measured 512 at 268.7 s (1.905 tok/s, 116.7 MB forward delta) and 2048 at 1699.2 s (1.205 tok/s, 519.5 MB forward delta) on the real int8 base. `TrainingModel(checkpointed: true)` now stores only layer boundaries and recomputes one layer at a time; a rank-16 32-token step takes 420 s (140 s forward) with a 14.9 MB step delta. The fp64 reference is too slow to scale to 512/2048. Pass 45 parallelized the hot int8 matvec, embeddings, logits, and embedding-gradient loops; a 16-token synthetic step dropped from ~190 s to ~90 s with identical loss. 512/2048 measurements and full-cache/checkpointed parity remain unchanged; the full cache path still matches on the test shape.

1. Before implementing backward, measure forward-only peak working set at 512 and 2048 on the real model. Keep the base int8 and dequantize one layer at a time instead of materializing all fp32 weights, and use activation checkpointing at layer boundaries, batch size 1, and gradient accumulation.
2. Measure time and peak memory per step at sequence lengths 512 and 2048 on the real model.
3. Record in Benchmark.md. Use the measurement to set the number of steps and epochs for the planned run.

### 4f. Training loop

Status 2026-12-04: **implemented (Passes 43-45)**. `LoraParameters.ToAdapter` produces a base-bound fp32 `LoraAdapter`; `tools/Trainer` runs the manual loop with accumulation, AdamW, per-step/per-epoch JSONL logging, adapter saves, and a JSON-header `.ckpt` sidecar with float32 moments and config/base binding. Resume restores both adapter parameters and optimizer state. `--lr-sweep` is also available. Remaining: the long-running sampling/sweep/training/evaluation executions.

1. Manual trigger: `tools/Trainer` command with input manifest, base `.a12` file, output path, rank, and epoch count.
2. Save an adapter with `LoraAdapter.Write` after each epoch, bound to the base file SHA-256 (already enforced on attach).
3. Resume: the loop can start from a saved adapter file (checks the base binding before loading). Persist AdamW moments, the step count, the seed, and the base hash in a sidecar checkpoint; adapter-only resume is not a true resume because it loses optimizer state. Record the commit and file hashes for the run.
4. Log per-step loss and per-epoch validation loss to a file under `Generator/out/`.

### 4g. Evaluation

Status 2026-12-04: **implemented (Pass 45)**. `tools/TrainingEval` selects held-out C9 items, generates with greedy decoding using single-token `Forward` (the adapter-safe path), scores C9-A accuracy, and optionally computes held-out answer-token loss before/after an adapter. The actual 200-item run remains.

1. Held-out loss before and after training (on holdout items only).
2. C9-A accuracy protocol on the same holdout subset, with and without the adapter, and against the base.
3. Record in Benchmark.md. Note that `Decoder.Prefill*` refuses to run while an adapter is attached, so either add adapter support to the prefill paths or document that adapter evaluation uses single-token forward.

### 4h. Fallbacks (D19)

Status 2026-12-04: **tooling ready (Pass 45)**. `tools/Trainer --rank 32|8` and `tools/TrainingEval --adapter` run the fallback comparison; the actual runs remain.

If rank 16 gives no improvement over the base on the holdout, run ranks 32 and 8 with the same data and schedule. Report all three.

**Risk:** gradient bugs in attention and RoPE. The gradient check gates training. Training results are only meaningful if the gradient check passed on the same code version; record the commit or file hashes.

## Step 5: License and attribution

Done in this pass: `LICENSE.txt` replaced with the GNU GPL v3 text.

Still to do:
1. Add `THIRD-PARTY-NOTICES.md` at the repo root listing each data source used for training or evaluation: GSM8K (MIT), MATH (MIT, EleutherAI copy), ARC (CC BY-SA 4.0, Allen Institute for AI), DROP (CC BY-SA 4.0, UCI NLP). Include the dataset URL, the version used (the row counts from the manifests), and how each is used (evaluation, training, or both).
2. Add Phi-4-mini-reasoning attribution (MIT, Microsoft; GGUF conversion by Unsloth) in the same file, with the source file SHA-256 recorded by the converter.
3. Add a short note to `ReadMe.md`: GPLv3 license; third-party data under their licenses; adapters trained on CC BY-SA data are local-only and gitignored, with share-alike obligations applying only if distribution is reconsidered.
4. **Adapter distribution (resolved 2026-12-04).** Adapters are used for local training and evaluation only. They stay in the gitignored model folder, are never committed, and are never distributed, so the CC BY-SA compatibility question does not need a legal opinion for this plan. Revisit it only if distribution is ever reconsidered. If it is, the Creative Commons compatibility guidance lists CC BY-SA 4.0 as compatible with GPLv3 for one-way incorporation, but whether a trained adapter counts as an adaptation is not settled by that summary and would need legal advice.
5. Add the license header notice to new source files only if the project already uses headers; it currently does not, so do not add them piecemeal.
6. Record the GCIDE source (GPLv3 or later) in `THIRD-PARTY-NOTICES.md` and note that GCIDE-derived dictionary content imported into the main store is GPLv3.

## Step 6: Full GCIDE dictionary import into the trusted word, sentence, and symbol dictionaries (no vocabulary exclusion)

Goal: scan the GCIDE 0.54 corpus and add **all** of its headwords to the main store's trusted word, sentence, and symbol dictionaries, with definitions kept on each usage, and cross-link matching entries to `.a12` vocabulary tokens (Step 7). Source: `gcide-0.54/gcide-0.54/CIDE.*` (131,563 entries, 127,282 headwords, 179,491 definitions). License GPL v3 or later, compatible with the project's GPLv3.

Settled decisions are in the decisions table. Summary (revised 2026-12-03): **no vocabulary exclusion filter** (all GCIDE headwords are imported alongside the 200,064 `.a12` tokens); one shared `GCIDESense` across the entire GCIDE import; 12 GB memory limit; no time budget; all definitions stored, 4 KiB cap each; punctuation inside a headword is one word; the store format stays 4, usage records gain an appended versioned field, and `PartitionedBinaryStore.MaximumRecordsPerPartition` is raised from 5,000,000 to 10,000,000 for combined GCIDE + `.a12` link headroom.

Importer location: `OPEN-LRD/Gcide_Importer/` as internal classes, with a public facade in the core assembly (for example `GcideImport.Run(GcideImportOptions)`) and a thin `tools/GcideImporter` console that only parses arguments and references the core project. The facade is required because `UsageBox`, `WordBox`, and `SymbolBox` are internal.

Trust order (from the core's trust rules): sense, then usage, then symbols, then words. Sentences come last because they need trusted words.

### 6.1 Usage definition list (usage-record field; do first) — done 2026-12-02

The 6.2 measurement needs the importer, and the importer needs definition storage, so this comes first.

1. `UsageBox` (`OPEN-LRD/Foundations/UsageBox.cs`) gets a `List<string>` of definitions, with a count and an accessor. Each string is capped at 4,096 UTF-8 bytes. Total per-usage size has no separate cap beyond the existing store label limit (1 MiB).
2. Serialization (`FoundationBinarySerializer.SerializeUsage` and `DeserializeUsage`): do not bump the store format version. Append a versioned trailing field after the existing sentence list: `u32 DefVersion = 1`, `u32 count`, then `count` entries of `u32 byteLength + UTF-8 bytes`. The reader treats a payload with no trailing bytes as an old record and loads an empty list; if bytes remain, it reads the version and rejects an unknown version. Validate `count`, each string at most 4,096 UTF-8 bytes, and the cumulative size against the existing 1 MiB label limit. The writer always emits the current field. The existing reader already ignores unknown trailing bytes, so old builds can still open new files (without definitions).
3. Partition format: keep `CurrentFormatVersion = 4` and `SortedIndexFormatVersion = 4`. Raise `MaximumRecordsPerPartition` in `PartitionedBinaryStore.cs` from 5,000,000 to 10,000,000 (no format migration needed).
4. Merge: definitions on an incoming usage are added when the usage is new. For a usage that already exists with a different definition list, the merge rejects the conflict, following the existing conversation-conflict rule. Keep definition order deterministic (GCIDE sense order) so an idempotent re-import or resume produces an equal list.
5. Tests (smoke suite):
   - Round trip with definitions, including multi-byte and surrogate-pair text.
   - Per-string cap rejection (4,097 bytes refused; 4,096 accepted).
   - Old-format payload with no trailing bytes loads an empty list.
   - Truncated trailing field and unknown version are rejected as malformed.
   - Oversized count or cumulative size is rejected.
   - Merge of identical and conflicting definition lists.
   - Store save and reopen keeps definitions.

### 6.2 Measurement gate: 10k sample

Status 2026-12-04: **gate passed (Pass 39)**. The corrected 10k run uses `DOTNET_GCConserveMemory=9`, retains unknown-POS usages/definitions/symbols, and defers presentation recalculation across the whole import. It projects **10,321,308,533 bytes (9.61 GiB)**, within 12 GiB. A 40k cross-check projected 9.05 GiB. See `Benchmark.md`.

1. Fixed-seed sample of 10,000 headwords from the full GCIDE corpus (no `.a12` vocabulary exclusion). Record the seed and the list hash.
2. Build the shared `GCIDESense`, usages, shared character symbols, words, and multi-word sentences in a scratch store, in the order from the trust rules. Include definitions.
3. Record per stage: time, peak working set, store size on disk, and checkpoint time. Also measure combined steady-state footprint when the 200,064 `.a12` vocabulary tokens (Step 7) are resident in the same store. Record the peak against the 12 GB limit.
4. Project linearly to the full 127,282 headwords (plus the 200,064 `.a12` tokens) for time, peak memory, and store size. Write the numbers into `Benchmark.md`.
5. Gate: if the projected peak memory exceeds 12 GB, stop and report. Do not run the full import. Do not change the design without direction.
6. Record the measurement method, including whether the store is cold or warm (the earlier warm-up lesson applies: report the steady-state and any first-batch cost separately).

### 6.3 Vocabulary overlap reporting & cross-link preparation (replaces exclusion filter)

Status 2026-12-04: **full-corpus counts done (Pass 39)**. The full import recorded 131,576 headwords: 9,316 exact token matches, 15,298 variants, 102,504 unmatched/multi-subword, and 4,458 multi-word. The earlier bounded-sample limitation is closed.

**Partial implementation:** `GcideA12CrossLinker.AnalyzeOverlap` provides a non-mutating, cancellable report using the same decoded exact/case/leading-space lookup and byte-level encoding rules as the cross-linker. Synthetic smoke coverage checks exact, variant, unmatched/multi-subword, multi-word, empty, repeatability, and cancellation cases. The bounded actual-corpus facade now writes overlap data in its sidecar manifest; the 10k sample's overlap numbers are in the recorded preliminary manifest, not a full-corpus count.

1. **[Done]** `WeightFile.ReadHeaderAndVocab(string path, string? expectedSha256 = null)` in `OPEN-LRD/Reasoning/Inference/WeightFile.cs` reads `ModelConfig`, `VocabData`, `WeightSource`, tensor table metadata, and `FileSha256` without allocating the 4.33 GB tensor payload.
2. **[Design settled; bounded importer done]** Do not exclude GCIDE headwords that match `.a12` vocabulary tokens; import every valid headword. `GcideImportFacade`/`GcideImportPipeline` implement the bounded path.
3. **[Done for full corpus]** `GcideA12CrossLinker.AnalyzeOverlap` reports exact decoded-token, leading-space/case-variant, multi-subword, multi-word, empty, and unmatched-single-word counts. The full import manifest records 131,576 headwords: 9,316 exact, 15,298 variant, 102,504 unmatched/multi-subword, and 4,458 multi-word.

### 6.4 Mapping rules

Status 2026-12-04: **full-corpus import done (Pass 39)**. The full manifest records 221 raw-to-mapped POS rows, 6,750 unknown-POS headwords (kept for usages/definitions/symbols), and 8,058 legacy-webfont fallbacks. The fallback count is recorded, not treated as clean special-entity coverage.

**Headword source.** Parse `<ent>` for the canonical headword; it is the clean ASCII form without pronunciation or syllabification marks. Do not parse `<hw>` for the literal word: it contains markers such as `Aa*ron"ic` and `Aard"-wolf``. Fall back to `<hw>` only if `<ent>` is absent, and strip the markers. Treat each `<ent>` as a separate headword; when several `<ent>` precede one `<mhw>`, they share that definition block. Do not import `<altname>`/`<altnpluf>` as headwords initially; count and report them. Record the `<ent>` and `<hw>` counts in the manifest.

Single-word headword (no space, no punctuation):
- One shared trusted sense (`GCIDESense`) for the whole GCIDE import (settled 2026-12-03).
- One trusted usage per headword; its definitions are the entry's `<def>` strings (all senses, in order), each capped at 4 KiB.
- One trusted word per headword, with the mapped part of speech, referencing `GCIDESense`, its `UsageBox`, and its symbols. (Because `.a12` model tokens use `A12ModelSense` and `PartOfSpeech.Model`, `WordIdentityKey` never collides between GCIDE and `.a12`.)
- Symbols: one trusted symbol per distinct character under `GCIDESense`, created once and shared by all GCIDE words.

Headword with punctuation or a hyphen (for example `1-dodecanol`, `e.g.`):
- One trusted word for the whole token. Its symbols are the character symbols.
- The punctuation is not split into separate words. This requires a GCIDE-specific token builder; do not use `ConversationCodec.Tokenize`, which splits punctuation into separate tokens. Document that these trusted words intentionally differ from normal text tokens.

Multi-word headword (contains a space):
- One trusted sentence per headword. The sentence's words are the space-separated tokens, each a whole-token trusted word (the rules above), built by the GCIDE-specific builder rather than the normal tokenizer.
- Whitespace and punctuation between headwords are not separate entries; they are carried in the sentence structure only where the token rule requires it.

Part of speech: map GCIDE `<pos>` to `PartOfSpeech` (`PartOfSpeech` already includes `Whitespace`, `Image`, `Audio`, `Video`, `Model`, and `Punctuation`). Recommended map: `n.`, `prop. n.`, `n. pl.` → Noun; `v.`, `v. t.`, `v. i.`, `v. t. & i.` → Verb; `a.`, `adj.`, `adj. prenom.`, `comp.`, `superl.` → Adjective; `adv.` → Adverb; `pron.` → Pronoun; `prep.` → Preposition; `conj.` → Conjunction; `interj.` → Interjection; `p. pr. & vb. n.`, `imp. & p. p.`, `p. p.`, `pret.`, `3d sing. pres.` → Verb. For compound classes (`a. & n.`, `adv. & a.`, `v. t. & i.`) pick the first recognized token and record the raw POS. No recognized token or no `<pos>` → Unknown; such entries are counted, reported, and not trusted as words, since `CanTrustWord` requires a final classification. Put the full raw-to-mapped table in the manifest.

**Mapper implementation [Partial Step 6.4]:** `GcidePartOfSpeechMapper.Map` implements the listed aliases, matches case-insensitively after trimming, picks the first recognized `&` component (then falls back to explicitly listed full compound aliases), and returns both the verbatim raw value and matched code. Missing/unsupported values return `Unknown` with `IsRecognized=false`. Synthetic smoke tests cover all listed codes, compounds, unknowns, and raw-value retention. The bounded actual-corpus manifest records raw-to-mapped POS counts; full-corpus manifest totals remain open.

**XML entry parser and corpus reader [Partial Step 6.4]:** `GcideEntryParser.Parse` accepts a well-formed XML entry, emits all canonical `<ent>` values (sharing the entry's POS/definitions), and uses `<hw>` only when no `<ent>` exists. The fallback removes documented `*` and `"` pronunciation markers while preserving ordinary punctuation/hyphens. Definitions include nested `<as>` text, exclude `q`, `qex`, `xex`, `source`, `pr`, `ety`, `fld`, and nested `pos`, ignore XML comments, and collapse whitespace. `GcideCorpusReader` adapts actual CIDE 0.54 paragraph nesting, legacy `<br/`, SGML `&lt;entity/` forms via `webfont.txt`, and legacy byte encodings. It successfully traversed the local full corpus while selecting the Step 6.2 sample; its aggregate source hash also covers `webfont.txt`. Synthetic tests cover reader/parser behavior. Full special-entity coverage is not yet clean: 1,109 entity instances in the 10k sample used the manifest-recorded plain-name fallback.

Definitions with markup: strip comments `<-- ... -->`, then take the text inside `<def>` only, including nested `<as>` (semantically part of the sense) and excluding `<q>`, `<qex>`, `<xex>`, `<source>`, `<pr>`, `<ety>`, and `<fld>`. Also handle nested `<pos>` inside `<def>` (irregular derivatives) by excluding the POS text from the definition. Collapse whitespace and trim. Record the stripping rule in the manifest. The raw entry is not stored.

### 6.5 Import into the main store, in batches

Status 2026-12-04: **done (Pass 39)**. Full import to `.Storage`: 124,199 parsed entries, 124,826 trusted headwords, 126,543 words, 1,569 sentences, 1,712,714 stored definitions, 125 batches/groups, peak 10,076,000,256 bytes (9.38 GiB), store 690,841,566 bytes, 73.3 minutes. `SuspendPresentationRecalculation()` now spans the whole import (one final pass), and the GCIDE↔A12 cross-linker runs at completion.

**Full-corpus import [Done Pass 39]:** `GcideFullImportFacade` imports the A12 vocabulary, parses the full corpus, and runs the resumable `GcideImportPipeline` with whole-import presentation suspension and GCIDE→A12 auto-cross-linking. It writes a resumable store and manifest, then verifies counts/relationships, definition caps/markup, and paged reopen. The installed `.Storage` store has 124,826 trusted headwords, 126,543 words, 1,569 sentences, 1,712,714 definitions, and 125 groups; peak was 9.38 GiB. The bounded `RunMemoryGateSample` path remains available for future measurements.

1. Batch size and checkpoint interval are set from the 6.2 measurement, using `SuspendPresentationRecalculation()` across batches so presentation recalculates **once at completion** (store validation still runs at each checkpoint) and peak memory stays under 12 GB (F5, matching 7.2.4).
2. Order inside each batch: shared sense (first batch), usages, new symbols, words, then sentences, attached to the `Dictionary` / `GCIDE` provenance `SourceBox` and `GroupBox`.
3. A checkpoint after each batch, and one at the end. Each checkpoint must validate on reopen.
4. Resumability: the importer records the last completed batch in its manifest, so an interrupted run resumes from that batch. Also record the file and byte offset (or headword index) per batch so a restart does not re-scan from the beginning.
5. The import runs into the main store (not a scratch store), as decided.

### 6.6 Verification

Status 2026-12-04: **passed (Pass 39)**. Paged reopen validated the v4 store and checksums; counts matched the manifest; every trusted word's symbols and every sentence's words resolve; definitions respect the 4 KiB cap and contain no raw `<def>`/comment markup; 100 sampled words had nonempty text. A second verification of the installed `.Storage` store passed.

1. Counts match the manifest: senses, usages, symbols, words, sentences, definitions, and the `.a12` overlap counts (exact, variant, multi-subword).
2. Every trusted word's symbols are trusted.
3. Every trusted sentence's words are trusted.
4. Every usage's definitions respect the 4 KiB cap.
5. The store validates on reopen, and the checksums of every partition match.
6. A sample of 100 random words is checked by hand against the corpus (headword, part of speech, and one definition).
7. Sampled definitions contain no raw markup, comment fragments (`<--`), or pronunciation markers.

### 6.7 Documentation

Status 2026-12-04: **updated (Pass 39)**. `Benchmark.md` records the corrected 10k/40k projection, full import, and re-verification. `CurrentPlan.md` Pass 39 records the completed sub-steps.

- `Benchmark.md`: the 10k measurement, the combined GCIDE + `.a12` projection, the peak memory against 12 GB, and the final numbers.
- `CurrentPlan.md`: record each sub-step here once it completes (matches this file's split: completed work in `CurrentPlan.md`, future work here).

### 6.8 Order inside this step

1. 6.1 (format change and tests — done, plus `MaximumRecordsPerPartition = 10_000_000` check).
2. 6.3 (header-only reader, overlap analyzer, and full-corpus overlap counts done).
3. 6.4 (POS mapper, parser, corpus reader, unknown-POS handling, corrected 10k gate, and full-corpus import done; 8,058 legacy entity fallbacks remain recorded).
4. 6.2 (the corrected 10k measurement and projection) — passed at 9.61 GiB.
5. 6.5 and 6.6 (full import and verification) — complete; `.Storage` installed and verified.
6. 6.7 (documentation) — complete.

This step is complete. The full import changed the main `.Storage` store; other store-dependent runs should now start from that imported state. `DOTNET_GCConserveMemory=9` is part of the accepted procedure on this machine.

## Step 7: `.a12` vocabulary & BPE merge graph import, GCIDE lexical cross-linking, and zero-copy weight projection

Goal: make the `.a12` model's 200,064 vocabulary tokens, 199,742 BPE merge relationships, GCIDE lexical counterparts, and 3.84B quantized tensor weights inspectable and navigable in `LRD_Core` and the Visualizer without duplicating scalar weights in RAM.

### 7.1 Header-only reader, single-token decode, and zero-copy `ModelWeightInspector` (`OPEN-LRD/Reasoning/Inference/`)

Status 2026-12-03: items 1, 2, and 3 are implemented and tested. The two-stage fallback uses an AVX2 int8 sign-projection shortlist followed by exact fp32 rescoring.

1. **`WeightFile.ReadHeaderAndVocab`:** verify file SHA-256 trailer and JSON header, returning `(ModelConfig Config, VocabData Vocab, WeightSource Source, IReadOnlyList<TensorSummary> Tensors, string FileSha256)` without allocating the 4.33 GB tensor payload.
2. **`ByteLevelTokenizer` helpers:** add `DecodeSingleToken(int tokenId)` (safe UTF-8 decode with byte-hex fallback for partial UTF-8 byte tokens) and raw BPE token string access so every token (`0..200,063`) exposes both its exact GPT-2 byte-unicode key (distinguishing `"cat"` vs `"Ġcat"`) and its readable text.
3. **`ModelWeightInspector` (zero-copy over `WeightModel` + optional `LoraAdapter`):**
   - Keeps all 3.84B int8 weights and group-32 fp32 scales strictly in `DecoderWeights` (`QMat` arrays).
   - Precomputes/caches one `float[Vocab]` array (~800 KB) of dequantized L2 row norms for `Embedding` (`[200064 x 3072]`).
   - **On-demand AVX2 top-$K$ token similarity:** given a token ID (or small focus set), uses parallel `Kernels.DotRowAvx2` across `Embedding` rows to return exact top-$K$ cosine-similarity neighbors above a configurable threshold in `< 15 ms` with zero permanent graph allocations. If the exact scan misses 15 ms, fall back to a two-stage scan — int8-quantized embedding approximation to shortlist ~10,000 candidates, then exact fp32 AVX2 rescore — so the final top-$K$ ranking stays exact (F6).
   - **Tensor & layer architecture summaries:** computes deterministic metadata and magnitude statistics (shape, byte size, RMS norm, min/max/mean group-32 scale, and attached `.lora` rank-16 `A`/`B` Frobenius norms) for all `9 * Layers + 2` tensors (290 for Phi-4-mini: `blk.0`..`blk.31` `attn_q/k/v/output`, `ffn_gate/up/down`, `attn_norm`, `ffn_norm`, `token_embd`, `output_norm`), plus optional per-token projection norms on demand. The original draft's "194" omitted the ninth tensor per layer.

### 7.2 `.a12` vocabulary & BPE merge importer (`OPEN-LRD/Model_Importer/`)

Status 2026-12-04: items 1-3 and item 4 are implemented and tested (`A12VocabImporter`, `A12DeterministicIds`, `A12ImportFacade`). Desktop actions, the session-scoped auto-sync toggle, and the CLI trigger (`GcideImport --import-a12-vocab`) are implemented. When GCIDE words are already present, the import auto-chains the lexical cross-linker.

1. **Provenance & shared boxes:**
   - Deterministic `SourceBox` (`Model: <file> [<sha256[..8]>]`) and `GroupBox` (`A12 Vocabulary`) keyed by `FileSha256`.
   - One shared trusted `SenseBox` (`A12ModelSense`) so all distinct GPT-2 byte-unicode characters across the 200,064 tokens share ~300 canonical `SymbolBox`es.
   - Shared `UsageBox` (`A12VocabUsage`, or 3 category usages: `ByteToken`, `SubwordToken`, `SpecialToken`) so 200,064 empty usage boxes are not allocated while `WordIdentityKey` remains unique via each token's unique symbol sequence (`VocabData` enforces unique token strings).
2. **Trusted `PartOfSpeech.Model` words (`200,064`):**
   - Each token `id` (`0..200,063`) becomes a trusted `WordBox` with `PartOfSpeech.Model` (`= 15`), ordered `SymbolBox`es of `Vocab.Tokens[id]`, and deterministic GUID derived from `(FileSha256, tokenId)`.
   - Readable summary/label includes token ID, decoded text, and raw BPE form when different. **[Done]** via `A12VocabImporter.DescribeToken`; no node label is stored per token, so the node count stays at one node per token rather than growing with label variants.
3. **Ranked BPE merge links (`199,742` merges → `399,484` directed links):**
   - For each merge `(Left, Right) -> Left + Right` at `rank` (`0..199,741`), wire trusted `NodeLink`s `Left -> Merged` and `Right -> Merged` with `NodeRelationType.PartOf`, label `"bpe_merge:<rank>"`, and normalized rank confidence $w = \text{clamp}(1.0 - \frac{\text{rank}}{\text{mergeCount}}, 10^{-4}, 1.0)$.
4. **Trigger, batching, and idempotency:**
   - Batched inside `SuspendPresentationRecalculation()` (e.g., 25,000 items per batch) with cooperative `CancellationToken` and `IProgress` reporting; recalculates presentation once at completion. **[Done]** — default batch size `25,000`.
   - Idempotent check via `SourceBox` / token identity index so re-running or loading an already-imported `.a12` skips duplicate work cleanly. **[Done]** — deterministic per-file IDs plus `IsTrustedIdRegistered` and existing-identity fallbacks.
   - Exposed as an explicit **"Import .a12 Vocab & Merges to Graph"** action in Desktop (`ToolsWindow` & `NlpWorkbenchWindow` Tab 3) and CLI, plus an opt-in **"Auto-sync vocabulary to graph on .a12 load"** toggle. **[Done]** — both Desktop actions, the session-scoped Tab 3 toggle, and the CLI trigger are implemented; the CLI import auto-chains GCIDE links when a GCIDE source is present.

### 7.3 Deterministic GCIDE $\leftrightarrow$ `.a12` lexical cross-linker

Status 2026-12-04: implemented and tested in `OPEN-LRD/Gcide_Importer/GcideA12CrossLinker.cs`. Explicit API invocation, exact/variant lexical links, subword links, GCIDE-sense discovery, and the CLI trigger (`GcideImport --cross-link-gcide`) are done. A12 vocabulary import auto-chains the cross-linker when a GCIDE source is present. The Desktop UI trigger is implemented (Pass 34). GCIDE-import auto-chaining is enabled with the full Step 6.5 import; checklist C2 ignores the three import-label prefixes by default with an explicit opt-in.

1. Runnable whenever both GCIDE entries and `.a12` vocabulary nodes exist in `LRD_Core` (automatically chained at the end of the `.a12` import when a GCIDE source is present, or invoked explicitly). The GCIDE-import side of automatic chaining ran during the full Step 6.5 import. Build the match tables as hash maps once — `Dictionary<string, int>` decoded surface string -> token ID, plus a lowercased map for case-variant matches — then do O(1) lookups per GCIDE headword instead of a 127k x 200k scan (F7). **[Done]** for explicit invocation; indexing also skips specials and byte-hex fallback tokens and keeps the lowest token id per surface.
2. **Exact & variant lexical links:**
   - Exact decoded surface string match between a GCIDE `WordBox` and an `.a12` `PartOfSpeech.Model` `WordBox` wires `NodeRelationType.Synonym` with weight `1.0` and label `"lexicon_match:exact"`. **[Done]**
   - Leading-space (`Ġ` / `" word"`) or case-only variant match wires `NodeRelationType.Synonym` with weight `0.95` and label `"lexicon_match:variant"`. **[Done]**
3. **Subword tokenization links:**
   - Single-word GCIDE headwords with no single-token match are encoded via `ByteLevelTokenizer.Encode(headword)`; each constituent `.a12` `PartOfSpeech.Model` token wires `NodeRelationType.PartOf` (`Token -> GcideWord`, weight $1.0 / \text{subwordCount}$, label `"tokenizes_to:<index>"`). **[Done]**
4. Result: inspecting or retrieving any `.a12` token surfaces its GCIDE part of speech and `UsageBox` definitions, and inspecting any GCIDE word surfaces its exact tokenization and BPE merge ancestry. **[Done]**

### 7.4 Verification (Step 7)

Status 2026-12-03: the header-reader, single-token decode, inspector, and synthetic `.a12` vocabulary/BPE import + v4 store round-trip tests are implemented. The mini-GCIDE cross-link tests are also implemented (`GcideA12CrossLinkerTests`).

1. Smoke tests (`OPEN-LRD.SmokeTests`, with new `<Compile Include>` entries in `OPEN-LRD.SmokeTests.csproj`):
   - `WeightFile.ReadHeaderAndVocab` matches `WeightFile.Read` metadata/vocab and rejects corrupt files.
   - `ByteLevelTokenizer.DecodeSingleToken` handles printable, `Ġ`-prefixed, special, and raw byte tokens without throwing.
   - `ModelWeightInspector` AVX2 cosine similarity matches a scalar float64 reference within `1e-5` and returns deterministic top-$K$ rankings; tensor/LoRA summaries match known shapes. Implemented in `OPEN-LRD.SmokeTests/ModelWeightInspectorTests.cs`.
   - Synthetic `.a12` vocab + BPE merge import round-trips through v4 `PartitionedBinaryStore` save, validate, and reopen with exact node, link, and definition counts. **[Done]** in `OPEN-LRD.SmokeTests/A12VocabImporterTests.cs`.
   - Synthetic mini-GCIDE words plus an imported `.a12` vocabulary wire exact, case/leading-space variant, and subword links; re-running is idempotent, and the links round-trip through v4 save, validate, and reopen. **[Done]** in `OPEN-LRD.SmokeTests/GcideA12CrossLinkerTests.cs`.

## Step 8: 4-mode 3D Visualizer, Overview Cluster/Hub Spheres, and scale controls (`OPEN-LRD.Desktop`)

Goal: allow seamless visual exploration of ~330k–460k nodes, BPE merge chains, GCIDE links, 290 transformer tensors (9 per layer + 2), and live AVX2 embedding similarity weights at 60 FPS in WPF `Viewport3D`.

Status 2026-12-04: all four view modes are selectable. Mode 0 remains the default; Mode 1 hides structural/BPE links, supports selected-token and bounded eight-seed cluster similarity, projects virtual layer hubs, and supports selected-token plus bounded 64-token layer attribution from loaded projection norms; Mode 2 projects loaded-model tensor/layer statistics and links `token_embd` to persisted A12 sub-cluster hubs; Mode 3 shows Model-POS nodes/BPE edges and supports selected-token and bounded cluster similarity. Focused inspection reveals direct neighbors and offers explicit one-hop-at-a-time transitive expansion, sharing the 32-neighbor loaded-snapshot cap. A12 sub-cluster keys persist; bounded sub-cluster spheres and a loaded-snapshot macro overlay with top-weighted landmarks render/pick, with eased focus framing. Full-cluster attribution beyond 64 layer seeds, traversal beyond the loaded snapshot, broader tensor-to-cluster attribution, live similarity beyond eight seeds, high-value landmarks outside the loaded snapshot, and full-store performance remain open. GCIDE POS/initial partitions are persisted (Pass 40), and truncated snapshots now report full-store node/link/cluster counts (Pass 41).

### 8.1 Four selectable Visualizer View Modes

Status 2026-12-04: all four selectors exist. Modes 0 and 3 have working base filtering; Mode 1 filters structural/BPE links, supports selected-token plus bounded cluster Top-K, projects virtual layer hubs and selected-token or bounded 64-token layer norms from loaded model data; Mode 2 displays virtual tensors/layers and token-embedding links to persisted A12 vocabulary-cluster hubs. Full-cluster coverage, broader tensor/vocabulary attribution, and real-model performance remain incomplete.

Add a `View Mode` selector (Toolbar & View Settings) supporting four modes while keeping the current mode intact as the default:

1. **`Mode 0 — Standard Knowledge Graph` (Default / Existing):**
   - Exact existing rendering behavior (`NodeRepresentation` positions, colors, sizes, structural & semantic `NodeLink`s, optional layout spoke wireframe overlay, optional staged containment links).
2. **`Mode 1 — Projected Semantic & Layer Links` (Combined Hybrid View):**
    - Displays persistent graph clusters (`.a12` tokens, GCIDE words/definitions, user/RC knowledge) alongside virtual model layer hubs, and dynamically projects live AVX2 top-$K$ token cosine-similarity weight beams (`ModelWeightInspector`, on demand, not per frame — F8). **Partial:** selected-token-to-layer links and a deterministic sample of up to 64 visible Model tokens use measured `ProjectionNorms`; full-cluster coverage remains open.
3. **`Mode 2 — Tensor & Layer Architecture + Vocab`:**
    - Renders the `.a12` transformer architecture along a deterministic 3D spine/helix: `token_embd`, `Layer 0` .. `Layer 31` hubs with their 9 component tensors (`attn_q`, `attn_k`, `attn_v`, `attn_output`, `ffn_gate`, `ffn_up`, `ffn_down`, `attn_norm`, `ffn_norm`), `output_norm`, and any attached `.lora` rank-16 adapter tensors—sized and colored by RMS/scale magnitude. **Partial:** the vocabulary-facing `token_embd` tensor links to persisted A12 sub-cluster hubs; other tensor-specific vocab links need an attribution map. Selecting a tensor inspects kind/shape, parameter and payload sizes, RMS, explicit group-32 scale count/min/mean/max, and LoRA factor norms or absence.
4. **`Mode 3 — Token-to-Token Links & Weights Only`:**
   - Filters the scene strictly to `.a12` `PartOfSpeech.Model` token nodes, rendering BPE merge hierarchies (`bpe_merge:<rank>`) and live AVX2 embedding cosine-similarity weight beams without structural `Symbol` / `Sense` / `Usage` edges.

### 8.2 Overview Cluster/Hub Spheres + camera zoom-in reveal + dropdown selector

1. **Deterministic Cluster/Hub partitioning:**
   - **Implemented:** A12 imports persist byte/special 1,000-ID bands and subword first-decoded-ASCII-letter keys; GCIDE imports persist `gcide:pos:<part-of-speech>` word keys and `gcide:initial:<letter>` multi-word sentence keys. The existing `.Storage` store was backfilled in place (126,543 words, 1,569 sentences, 128,112 node presentations, 8 POS keys, 26 initial/sentence keys). The Visualizer offers persisted sub-cluster dropdown entries and up to 64 rendered/pickable spheres when a loaded primary bucket exceeds 2,500 nodes; layer 0–31 hubs remain virtual; core/user knowledge remains one primary bucket.
2. **Macro Overview state:**
    - **Partial:** the optional layout overlay renders primary bucket spheres, up to 64 loaded-snapshot title/node-count/link-count badges, up to 32 top-weighted landmark halos, and up to 256 aggregated inter-cluster beams. Truncated snapshots now report full-store node/link totals and persisted cluster-key counts in the status line. Full-store performance and high-value landmarks outside the loaded snapshot are not covered.
3. **Selection & camera zoom-in reveal:**
    - **3D sphere picking [Partial]:** left-clicking a primary or persisted A12 sub-cluster wire sphere in `Graph3DControl` selects that cluster and populates its loaded internal nodes and links up to `ClusterNodeBudget`. The viewport eases to the framed selection. When a node inside the focused scope is inspected, direct neighbors plus an explicit **Reveal Next Neighbor Hop** action expose at most 32 loaded cross-cluster neighbors total. Traversal beyond the snapshot and full-store performance remain open.
    - **Control panel dropdown [Implemented]:** the right-hand `Cluster / Hub Focus` dropdown lists Overview and loaded-snapshot primary/sub-cluster choices with counts; selection runs the same bounded focus and eased framing path.
    - **Return to Overview [Implemented]:** the `Zoom Out to Overview (Backspace)` control restores the current loaded snapshot and macro hub view.

Persist B21 cluster membership at import time so the Visualizer reads it instead of recomputing it per session. **A12 membership is implemented** as a versioned trailing field in the existing node-presentation record. GCIDE membership can now be built on the existing importer but is not yet persisted. Sub-cluster wire-sphere batches are rebuilt from the current focus scope rather than accumulated; focus framing uses an eased 0.4-second camera transition.

### 8.3 Additional View Settings sliders (approved 2026-12-03)

Alongside the existing `Movement Speed`, `Rotation Speed`, and `Mesh Scale` sliders, add three scale/weight sliders in `VisualizerWindow` View Settings:

1. **`Min Weight / Similarity Threshold` (`[0.00, 1.00]`) [Implemented]:** view-only filters weak non-structural, non-staged links; structural links and staged containment remain under their existing toggles. No graph mutations occur.
2. **`Top-K Semantic Neighbors` (`1 .. 32`) [Implemented]:** controls live AVX2 cosine-similarity edges projected from a selected token or from up to eight deterministic Model-token seeds in the current cluster scope in Modes 1 and 3. It is an on-demand action, not a per-frame calculation.
3. **`Cluster Node Budget` (`500 .. 15,000`) [Partial]:** defaults to 2,000 per B21 and bounds focus over the loaded snapshot's selected primary bucket, A12 persisted sub-cluster, or GCIDE POS/initial sub-cluster. Materializing from beyond the snapshot cap and full-store macro counts remain open.

### 8.4 Verification (Step 8)

1. `OPEN-LRD.Desktop.Tests`:
    - ViewModel and smoke tests cover all 4 View Modes, Mode 1 layer hubs, selected-token and bounded 64-token cluster attribution, bounded cluster Top-K, Mode 2 A12 vocabulary-cluster hubs/links and selected-tensor inspection details, primary/persisted `Cluster / Hub Focus`, bounded one-hop cross-cluster reveal (including Mode 3 BPE-only traversal), `Return to Overview`, tensor projections, `MinWeightThreshold`, bounded `ClusterNodeBudget`, deterministic cluster keys, node-presentation save/reopen/legacy compatibility, and bounded macro aggregation/landmarks, and full-store cluster-count summaries for truncated snapshots. Real-model performance and full-store layout coverage remain pending.
   - STA `Graph3DControl` & `VisualizerWindow` lifecycle tests verify primary and persisted sub-cluster sphere rendering/raycast-to-focus dispatch, macro badge and landmark drawing, aggregate beam geometry, intermediate camera motion, final target pose, and immediate reset. ViewModel tests cover the bounded inspected cross-cluster neighbor reveal. Debug and Release builds are the compile gates.

## Step 9: The Trust Path — AI dictionary tools and two-model consensus promotion

Status: proposed. Detailed tool surface, file list, and acceptance criteria are in
`AdditionalTools.md` (repo root). Consensus concepts are adapted from
`.plans/ConsensusPlan.txt`, but the code examples there use an older namespace
(`OpenLRD`), an invented `NodeTrustLevel`/`node.Metadata` model, and a
`ReaderWriterLockSlim`-style `GraphSynchronization` instance. The actual core is
`OPEN_LRD`, `GraphSynchronization` is a **static synchronous** `Monitor`, trust lives in
the foundation dictionaries, and `Node` has no metadata bag. Adapt, do not copy.

Purpose:

- Give the local AI controlled access to the internal dictionary functions for
  retrieving, adding/staging, editing, and trusting symbols, words, and sentences (plus
  the senses, usages, groups, and sources those operations require).
- Route every untrusted-to-trusted promotion through one deterministic trust path:
  dependency pre-check, output gate, two-model consensus, write-lock commit, and audit.
- Keep remote models as **evidence sources, never graph writers**. No remote response
  may call `LRD_Core`, acquire the graph lock, or promote itself.

### 9.1 Principles

1. **Staged by default.** Add/edit create or modify untrusted boxes only. Trust is a
   separate, explicit, audited action.
2. **Model output is untrusted.** Tool arguments, staged text, remote verdicts, and
   rationale are data. Parse strictly; never execute or reflect on them.
3. **No network under the lock.** Snapshot first, await the HTTP/consensus work outside
   `GraphSynchronization`, then re-check and commit inside `GraphSynchronization.Execute`.
   `GraphSynchronization` is synchronous and must not be held across `await`.
4. **Trusted identities are append-only.** `FreezeIdentity()` is permanent. Tools may
   not edit or delete trusted symbols, words, sentences, groups, or sources.
5. **Structural links are derived.** `HasSense`, `HasUsage`, `Contains*`,
   `LeadingWord`, and `TrailingWord` come from membership. Tools never author them
   through semantic-link APIs.
6. **Fail closed.** Missing key, disabled provider, timeout, non-2xx after retries,
   invalid JSON, low score, direct conflict, cancellation, or unknown model means
   `UNCERTAIN` and the candidate stays untrusted. There is no "best effort" promotion.
7. **One commit path.** Local operator approval and two-model consensus both feed the
   same `TrustPromotionService`; neither writes graph state directly.
8. **No new packages.** `System.Net.Http.HttpClient`, `System.Text.Json`, and DPAPI only.

### 9.2 Dictionary tool tiers

`OPEN-LRD/Skills/DictionarySkills.cs` becomes a registered dispatch class
(`DispatchSkillTypes`). All functions are public static, explicit, non-optional,
`string`-returning, and marked `[FunctionCapability(isDeterministic: false)]`.

| Tier | Keys (summary) | Default |
|---|---|---|
| **R: Read** | `GetSymbol`, `GetWord`, `GetSentence`, `GetSense`, `GetUsage`, `GetGroup`, `ListSymbolsBySense`, `ListWordsBySense`, `ListSentencesBySense`, `ListWordsByUsage`, `ListSentenceWords`, `ReconstructText` | On with knowledge tools |
| **S: Stage/Add** | `StageSymbol`, `StageWord`, `StageSentence`, `StageText`, `AddSentenceToGroup`, `AddGroupToSource` | Off (Desktop option) |
| **E: Edit/Remove** | `EditSymbolSense`, `EditWordIdentity`, `EditWordSymbols`, `EditWordUsage`, `EditWordPartOfSpeech`, `EditSentenceSense`, `EditSentenceWords`, `RemoveStaged` | Off (Desktop option) |
| **T: Trust** | `TrustSymbol`, `TrustWord`, `TrustSentence`, `TrustSentenceSubgraph` | Off; requires approval sink |

Existing `KnowledgeSkills` read tools stay unchanged and remain the fuzzy-search path.
`StageSense`/`CreateUsage`/`TrustText` are deferred (see 9.11) because they commit
trusted containers before consensus can evaluate them.

Runtime plumbing required:

- Extend `ToolRunner.TryConvert` for `Guid` (string, reject empty), `char` (one code
  unit), enums (case-insensitive name), and string lists. `List<Guid>`/`Guid[]` are not
  dispatchable today; pass IDs as a delimited string in v1.
- Extend the allowlist with an `effect` field (`read`, `stage`, `trust`) in schema v2,
  or add a hash-pinned `dictionary-tool-policy.json`. Keep version 1 readable.
- Update the three pinned hashes together: `CoreEngineService`,
  `tools/QualityGate/Runner.cs`, `tools/QualityGate/Program.cs`.
- Extend `PromptTemplates.ToolInstruction` only for enabled tiers. Never advertise
  trust tools when the policy is off.

Quotas: trust 10/run and 1/turn; stage 50/run; edit/remove 50/run; text 4,096
characters/call; lists 16 items/call; reject more than 64 IDs.

### 9.3 The trust path

Every candidate, whether staged by the local AI or by a file import, follows the same
five stages.

**Stage 1 — Snapshot (read lock, no I/O).**
Inside `GraphSynchronization.Execute`, verify the candidate exists, is still untrusted,
has a complete identity, and is not already trusted. Reconstruct its text, resolve its
dependencies, and build a bounded `supportingContext` from trusted neighbours, sense,
usage, source, and group membership. Return an immutable DTO; do not leak live boxes.

**Stage 2 — Deterministic pre-check (no lock).**
Reject before any network call when: identity is incomplete; a required sense, usage,
symbol, word, group, or source is missing or untrusted; the text fails the output gate;
the candidate is already trusted; a quota is exhausted; or the claim hash is on the
denylist. Return a named reason, not a bare `false`.

**Stage 3 — Consensus evaluation (no lock).**
Call `ConsensusEvaluator` with the claim, canonical text, and `supportingContext`. Query
two distinct model families in parallel with `Task.WhenAll`, a per-call timeout, and
bounded retries (429/5xx, jitter, at most 2 retries). Each provider must return strict
JSON. No graph objects cross the boundary; only strings and the immutable DTO.

**Stage 4 — Commit (write lock, no I/O).**
Inside `GraphSynchronization.Execute`, re-read the candidate and re-check that it is
still staged and unchanged (compare a definition hash captured in Stage 1). If approved,
call the existing core trust API: `ConvertUntrustedSymbolToTrusted`,
`ConvertUntrustedWordToTrusted`, `ConvertUntrustedSentenceToTrusted`, or
`ConvertUntrustedSentenceSubgraphToTrusted`. If not approved, leave it staged; a direct
conflict may set a `Quarantined` audit status, but there is no new graph trust level.
Recalculate presentation once through the existing batch/suspend helpers.

**Stage 5 — Audit and provenance.**
Write a `TrustPromotionRecord`: candidate kind and ID, claim hash, context hash, tool or
import origin, model provider/model IDs, both verdicts, both confidences, both
normalized claims, contradiction counts, `AgreementScore`, final status, timestamps,
and the trusted IDs added. Persist it in the existing audit/outbox/log pattern; do not
invent `node.Metadata`. For external evidence, create or reuse a trusted `SourceBox`
named for the provider and model, and attach provenance through the existing link APIs
only when a real fact link is committed.

### 9.4 Consensus contract

Strict JSON per model:

```json
{ "verdict": "APPROVE | REJECT | UNCERTAIN", "confidence": 0.0,
  "normalized_claim": "...", "rationale": "...", "contradictions": [] }
```

Deterministic scoring, computed in C# with no model involvement:

- **Verdict alignment (0.60):** same approve or same reject = 1.0; one uncertain plus
  one approve/reject = 0.35; approve vs reject = 0.0; both uncertain = 0.5.
- **Confidence harmony (0.25):** `1 - |confidenceA - confidenceB|`.
- **Claim/contradiction (0.15):** normalized-claim token Jaccard, minus 0.10 per
  contradiction, clamped to a 0.30 maximum penalty.
- `AgreementScore = clamp(0.60*alignment + 0.25*harmony + 0.15*similarity - penalty, 0, 1)`.

Promotion: `both APPROVE && AgreementScore >= 0.80 && no direct conflict`. Otherwise
`RETAIN_UNTRUSTED`; direct conflict records `CONFLICT_QUARANTINE`. Uses two genuinely
distinct model families; two checkpoints from one family are not consensus.

### 9.5 External model client and credentials

Add `OPEN-LRD/Skills/ExternalModelClient.cs` (or `Reasoning/External/`) with:

- A single reused `HttpClient`, 30-45 s timeout, `HttpCompletionOption.ResponseHeadersRead`,
  a maximum response byte count, and a maximum output-token cap.
- OpenAI-compatible `POST /v1/chat/completions` payloads with
  `response_format: { "type": "json_object" }` and `temperature` near 0.1.
- Gemini (`.../v1beta/openai/chat/completions`), OpenAI, and OpenRouter endpoint
  profiles; optional LiteLLM local gateway. Provider/model/endpoint/limits live in a
  gitignored `trust-path.json` (hash-pinned like other configs); **keys never do**.
- Keys from `OPENLRD_REMOTE_API_KEY`/per-provider environment variables or
  DPAPI-protected local config. Redact keys and authorization headers from every log,
  exception, audit record, and tool result.
- Cancellation propagation; transient 429/5xx retry with jitter; 4xx and parse failures
  are terminal `UNCERTAIN`, not retries.

### 9.6 Adaptation notes for `ConsensusPlan.txt`

| ConsensusPlan assumes | Actual integration |
|---|---|
| `OpenLRD` namespace | `OPEN_LRD` |
| Instance `GraphSynchronization` with read/write locks | Static synchronous `GraphSynchronization.Execute`; snapshot/commit synchronously, await outside |
| `NodeTrustLevel` and `node.Metadata` | Trusted/untrusted foundation dictionaries; `TrustPromotionRecord` audit; `NodeLinkProvenance` for links |
| `EnsureProvenanceEdgesInternal` | `AddTrustedLink` / reasoning provenance APIs, only after a real fact is promoted |
| Arbitrary `GraphNode.ClaimOrLabel` | Reconstructed sentence/word text plus sense/usage/source context |
| Duplicate in-flight evaluation | `ConcurrentDictionary<string, Task<TrustPromotionOutcome>>` keyed by definition hash |
| WPF updates inside the coordinator | Return the outcome; marshal UI updates through the Desktop dispatcher |

### 9.7 Expected files

Added: `OPEN-LRD/Skills/DictionarySkills.cs`, `ExternalModelClient.cs`,
`ConsensusEvaluator.cs`, `DictionaryToolPolicy.cs`, `TrustPromotionService.cs`,
`TrustPromotionRecord.cs`; `OPEN-LRD.SmokeTests/DictionaryToolTests.cs` and
`TrustPathTests.cs`; `AdditionalTools.md` (already created).

Modified: `MathFunctionDispatcher.cs` (dispatch list), `ToolRunner.cs` (argument
conversion + effect enforcement), `ToolAllowlist.cs` (v2 effect, if adopted),
`Config/tool-allowlist.json` (+ optional `dictionary-tool-policy.json`/`trust-path.json`),
`PromptTemplates.cs`, `CoreEngineService.cs`, Desktop models/view-models, QualityGate
hash constants, smoke `.csproj`/`Program.cs`, `ReadMe.md`, this plan.

### 9.8 Phases

1. **9.0 Decisions:** ratify 9.11. No code before sign-off.
2. **9.1 Plumbing:** argument conversion, `DictionarySkills` discovery, effect
   metadata, fail-closed policy, allowlist/prompt/hash updates.
3. **9.2 Read tools:** Tier R plus tests; safe to ship first.
4. **9.3 Stage/edit:** Tier S/E, output gate on `StageText`, batch atomicity, audit,
   Desktop stage toggle.
5. **9.4 Trust and consensus:** `ExternalModelClient`, `ConsensusEvaluator`,
   `TrustPromotionService`, approval sink, quotas, provenance, Desktop trust toggle and
   confirmation; headless runs deny trust.
6. **9.5 Verification and docs:** full builds, smoke/Desktop/QualityGate runs, manual RC
   tool run, and documentation updates.

### 9.9 Tests

Registry discovery and rejected signatures; `Guid`/`char`/enum/list conversion; read,
stage, edit, remove, and trust happy paths; missing-dependency diagnostics; trusted-edit
refusal; idempotent staging and trust; identity freeze; atomicity on injected failure;
quotas and result caps; allowlist v1/v2 and effect enforcement; output gate on text;
consensus scoring (all verdict pairs, confidence harmony, contradiction penalty,
thresholds, conflict quarantine, malformed JSON, timeout, 429 retry, cancellation);
credential redaction; snapshot → await → double-check commit with a concurrent trust
race; deny-without-approval; Desktop toggle defaults; scripted `RcDecoder` read/stage
calls and a denied trust call.

### 9.10 Acceptance criteria

- The AI can retrieve and stage/edit symbols, words, and sentences, and can request
  trust, but cannot promote without the configured approval/consensus path.
- No trust occurs on missing dependencies, output-gate failure, network failure,
  malformed verdict, score below 0.80, or direct conflict.
- No graph lock is held across an `await`; concurrent promotion attempts cannot race;
  a stale snapshot cannot overwrite a newer staged edit.
- Trusted identities remain frozen and append-only; structural links stay derived.
- Every promotion has an audit record with both verdicts and the score; keys never
  appear in logs, prompts, manifests, graph data, or tool results.
- Read tools default on; stage/edit and trust default off. Existing 15 tools and all
  current smoke/Desktop/QualityGate behavior pass unchanged.

### 9.11 Decision rationale (IDs T1-T12; sign-off is checklist section G)

| ID | Decision | Recommended |
|---|---|---|
| T1 | One broad dictionary tool or many typed tools | Many typed tools, as in 9.2 |
| T2 | Does add trust automatically | No; staged, then explicit trust |
| T3 | ID-list encoding in v1 | Delimited string; extend dispatch types later |
| T4 | AI creates senses/usages | No in v1; use existing trusted IDs |
| T5 | Approval source | Two-model consensus and/or Desktop operator confirmation; headless deny |
| T6 | `TrustText` bulk promotion | Defer; trust staged sentence subgraphs one at a time |
| T7 | Allowlist schema | v2 `effect` in `tool-allowlist.json` |
| T8 | Delete staged entries | Yes, Tier E; trusted deletion out of scope |
| T9 | Consensus threshold and model diversity | 0.80, two distinct families |
| T10 | Network/lock ordering | Snapshot, await outside, commit under `GraphSynchronization` |
| T11 | Credential storage | Environment/DPAPI only; gitignored config; redact everywhere |
| T12 | Network/parse failure policy | Fail closed to `UNCERTAIN`/untrusted |

## Order of work

1. Step 0 (group-32): **done** (gates Steps 1 to 4).
2. Step 2b (label ranking): **done** (prerequisite for Step 3).
3. Housekeeping + parallel no-store-dependency track (F1/F2): **P1/P2/P4/P5 done** (`MaximumRecordsPerPartition` = 10M, superseded group files deleted, provenance resolved 2026-12-04, smoke currently 510 default / 512 scale-gate). Step 7.1, the 7.2/7.3 code and CLI triggers, the Step 8 ViewModel/control work, and C10 implementation/tooling are done; see `CurrentPlan.md` Passes 3-49.
4. Step 6.2 measurement on the scratch store, early and between benchmark sessions on the reference machine (F2); it gates M9 and may change the import design.
5. Step 2 (C9-A/C9-B with F4 early-stop and item-count flexibility). The template registry, shared tool instruction, temperature-0 decoding, shared `Normalize`, Step 1 reference, `QualityGate`, the 200-item manifest, and the Desktop category dropdown are **done** (Passes 30-32/34); the full C9-A/C9-B runs remain.
6. Step 3 (C12) after Steps 0 and 2b. Both L0 and L1 configurations.
7. Step 4 (C10) after Step 0 and Step 1. Training targets follow decision B (option 3).
8. Step 5 (attribution): **5.1–5.3 and 5.6 done**; 5.4 is resolved because adapters are local-only and never distributed.
9. Step 6 (full GCIDE import, no exclusion) and Step 7.2–7.3 (`.a12` vocabulary & BPE merge import + GCIDE $\leftrightarrow$ `.a12` cross-linking): full main-store imports only when no C12/RC store run is active; presentation recalculates once at completion (F5).
10. Step 8 at scale (4-mode 3D Visualizer, Cluster/Hub Sphere zoom-in + dropdown, and new sliders): builds on Step 7.1–7.3 and the persisted cluster partitions (F8).
11. Step 9 (trust path): after Step 9.0 sign-off. Ship 9.2 read tools first; 9.3 stage/edit stays behind a disabled-by-default Desktop toggle; 9.4 trust/consensus lands only after the audit, approval, credential, and fail-closed tests pass. Step 9 does not block Steps 1-8 and must not run remote calls during a C9/RC benchmark.

## Milestones

| # | Milestone | Done when |
|---|---|---|
| M1 | Group-32 file passes LogitCheck and C6 gates | **Done 2026-12-02**: LogitCheck passes; int8 median 4.42; fp32 min 2.99/2.90/2.97 in three sessions (12 blocks) |
| M2 | Incremental reference matches full forward | **Done 2026-12-04 (Pass 31):** Step 1.2/1.3 pass on the real file; see `Benchmark.md` |
| M3 | C9-A gate result recorded | Harness done (Pass 32); full 200-item run remains. Step 2.7 gate section in Benchmark.md |
| M3a | Label ranking implemented, off by default, all tests pass | **Done 2026-12-02**: Step 2b.5 recorded |
| M3b | C9-B category capability report recorded (non-gating) | Harness/pilot and Desktop dropdown done (Passes 32/34); full category run remains. Step 2.7 category section in Benchmark.md |
| M4 | C12 persistence round trip (smoke) and real-model feedback-direction run | Persistence round trip done (Pass 28); Step 3.7 real-model direction run remains |
| M5 | Backward pass passes gradient check | **Done 2026-12-04 (Passes 35-36);** Step 4c.3 |
| M6 | First training run and evaluation | Step 4g recorded |
| M7 | Attribution complete | **Done 2026-12-02**: Step 5.1 to 5.3 and 5.6 |
| M8 | Usage definition field (6.1) passes its tests | **Done 2026-12-02**: Step 6.1.5 recorded |
| M9 | 10k GCIDE + `.a12` combined memory projection within 12 GB | Step 6.2 recorded in Benchmark.md |
| M10 | Full GCIDE import (no exclusion) verified and checkpointed | Step 6.6 recorded |
| M11 | `.a12` header/vocab reader, `ModelWeightInspector` AVX2 similarity, vocab/BPE import, and GCIDE cross-linker pass tests | **Done 2026-12-03**: Step 7.4 tests recorded (default smoke 476) |
| M12 | 4-mode Visualizer with Cluster/Hub Sphere zoom-in, dropdown, and weight/top-K/budget sliders passes Desktop & STA tests | **Done 2026-12-04**: Step 8.4 tests recorded (Desktop 73); full-store/real-model scale work remains |
| M13 | Trust path: dictionary read/stage/edit tools work; trust requires the fail-closed consensus/approval path; audit, credential-redaction, lock-ordering, and concurrency tests pass | Step 9.9/9.10 recorded; trust tools remain disabled unless the Desktop option and approval sink are both present |

## Risks

- **Group-32 fp32 margin is adequate but sensitive to machine noise.** The first pass missed at 2.73 min. After the batch-1 matvec fast path and discarded warm-up runs, fp32 medians are 3.01-3.27. Twelve row blocks passed three of three sessions; 16 blocks showed one single-run dip to 2.86. Keep the warm-up and the 12-block gate config; do not lower the threshold.
- **C9 power and splitting.** C9-A's 200 items give roughly a ±6 to ±7 point Wilson half-width, so the 2-point gate is descriptive; use McNemar for significance. C9-B category cells are much thinner (about a dozen items), so report them descriptively and never gate on them.
- **Tool and sim determinism in C9-B.** Tool results, sim output paths, and file timings vary between runs. Pin the allowlist and sim-config hashes, sandbox and clean the sim output root, normalize paths in transcripts, and compare the final boxed value (or the reported compliance for chat) rather than the trace.
- **Trust-path self-promotion.** A local model must not be able to approve its own candidate. Mitigate with a separate approval sink, consensus from two distinct model families, deterministic dependency pre-checks, the output gate, per-run trust quotas, and headless deny-by-default. A missing or failed provider is `UNCERTAIN`, never approval.
- **Trust-path deadlock and races.** `GraphSynchronization` is a synchronous global `Monitor` and must never be held across `await` or network I/O. Snapshot first, evaluate outside, then re-check the definition hash under the lock before commit. Coalesce duplicate in-flight evaluations by claim/definition hash so two workers cannot promote the same candidate twice.
- **Trust-path credential leakage.** Remote keys, authorization headers, and full provider payloads must never reach prompts, tool results, audit records, manifests, graph data, or logs. Use environment/DPAPI storage, redact centrally, and keep the endpoint/model config gitignored and hash-pinned.
- **Trust-path audit growth and privacy.** `TrustPromotionRecord` stores verdicts, context hashes, and model IDs, not full definitions or raw prompts. Bound the ring buffer and rotate the append-only log so a long-running RC session cannot grow it without limit.
- **Physics template vs available data.** The sim is n-body-only and the generated physics items are one-step formulas, so a "use the physics sim" template is meaningless until sim-bound items with `{sim_config}` exist. Keeping it deferred avoids a false capability signal.
- **Reference speed / C9 wall clock.** The Step 1.4 measurement is 2.205 tok/s for the single-threaded reference and 5.041 tok/s for the 16-thread runtime fp32 path on the real file. At 200 items x up to 512 tokens x 2 models this remains the longest pole; reduce the item count only under time pressure (B2). With `ReferencePrefix` replay and F4 (early stop on a closed `\boxed{}`), the per-item reference cost is only the suffix plus generation, so the item count may instead be raised for tighter intervals.
- **C12 topology.** The decided direct problem-to-answer pair has one path per session, so path-change counts will be zero. Reframe the milestone or add category hubs (checklist A2).
- **Gradient bugs.** Mitigated by the gradient check gate.
- **Training memory.** Full fp32 weights plus activations may exceed available RAM. Dequantize one layer at a time, use activation checkpointing, and measure forward-only peak memory before implementing backward.
- **Combined GCIDE + `.a12` graph scale (~460k nodes, ~3M+ structural/BPE/lexical links).** Mitigated by sharing `A12ModelSense`, `GCIDESense`, and `A12VocabUsage`, suspending presentation recalculation across batches, raising `MaximumRecordsPerPartition` to 10M, keeping all 3.84B scalar weights in zero-copy `QMat` arrays, computing cosine similarities on demand via AVX2, and gating full import on the Step 6.2 12 GB memory projection.
- **WPF `Viewport3D` triangle budget at 460k nodes.** Mitigated by Step 8.2 Overview Cluster/Hub Spheres with bounded `ClusterNodeBudget` materialization on zoom-in and frozen color-batched `MeshGeometry3D` meshes.
- **License.** Adapters are local-only and gitignored, so CC BY-SA obligations are not triggered by this plan. The compatibility question is deferred unless distribution is reconsidered.
