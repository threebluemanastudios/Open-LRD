# OPEN-LRD: Current Plan 2

Scope: the remaining work in `CurrentPlan.md` after the real-model pass. Items: D22 group-32 switch (step 0), C9 quality gate, C12 link and penalty learning (separate from LoRA), C10 LoRA training, licensing and attribution, and GCIDE lexicon import. `CurrentPlan.md` remains the record of completed work and active core bridge items (note: `IBatchedPrefillModel` batched prompt prefill in `RcDecoder` and live `RcProgressUpdate` streaming are already completed in `CurrentPlan.md`; the Foundation Box / Node Graph / RC Knowledge Bridge is complete in Stream 4 of `CurrentPlan.md` and Pass 2 of `New_UI_Plan.md`). Background decisions are in `.plans/ReasoningLayer2.md`.

Pass 2 bridge verification: Debug and Release solution builds completed with 0 warnings/errors; 445 smoke tests and 55 Desktop tests passed. Optional real-model benchmarks remained excluded.

## Decisions in force

| Item | Decision |
|---|---|
| Project license | GNU GPL v3 (`LICENSE.txt` replaced with the GPLv3 text, this pass) |
| fp32 decode minimum | 2.90 tok/s across four runs at 16k (replaces the 3.0 goal permanently) |
| Group size (D22) | 32 (step 0). Supersedes 128 |
| C9 reference | Runtime int8 against the dequantized-fp32 reference (the reference built from the runtime's own int8 weights) |
| C12 scope | Link and penalty learning only. LoRA is a separate task (C10) |
| C12 feedback pair (decision A) | Problem node to answer node, staged from non-holdout generated items. Confirmed. |
| C12 reasoning-step nodes | Option (b): reasoning steps appear only as link labels, never as staged nodes. Confirmed. A null result on the label-only variant is accepted. |
| C12 sizes | 200 training items, 50 holdout items, fixed by seed. Confirmed. |
| Label ranking (new path search option) | Implement before any C12 run. Off by default and always optional. Label table has one entry: `step` at bonus ln 2 (2x confidence). Key is the text before the first `:`. Bonus is capped so an edge cost is never negative. Confirmed. |
| C10 training data | Generated corpus and published corpus (both). Targets: option 3 (decision B): reference solutions where they exist (GSM8K, MATH), rejection-sampled model traces otherwise. Holdout excluded from both. Confirmed. |
| Published-corpus licenses | CC BY-SA 4.0 (ARC, DROP) accepted for training use. Attribution and share-alike obligations apply to any distributed adapter |
| Compute | Multi-hour runs acceptable, including overnight for C10 |
| GCIDE import (new) | Scan GCIDE 0.54 (`gcide-0.54/gcide-0.54/CIDE.*`, GPL v3 or later). Import every headword not already an exact Phi-4-mini vocabulary token into the main store's trusted word and symbol dictionaries. Store all definitions in `UsageBox` string lists, each capped at 4 KiB (UTF-8). Multi-word headwords become trusted sentences. Punctuation inside a headword is one word for the whole token. Memory limit 12 GB. No time budget. Format version bump for usage records (older files load with empty definition lists). Checkpoint after each batch and at the end. Confirmed. |
| Adapter distribution (decision C) | Adapters stay in the gitignored model folder. Confirmed. No release until the CC BY-SA question has a legal opinion. |

## Open decisions

All decisions A, B, and C are resolved (see the decisions table). The GCIDE import decisions are also resolved. No open decisions remain.

## Step 0: D22 group-32 switch (prerequisite for C9 and C10)

Reason: group-32 has the lowest measured quantization error that still passes the logit criterion (relative logit RMS 5.14%, top-1 13 of 13). Its fp32 decode minimum was 2.95 tok/s in the random-weight run; the accepted threshold is 2.90.

1. Set `QMat.GroupSize = 32` in `OPEN-LRD/Reasoning/Inference/QMat.cs` (single constant). `ModelConfig` already requires `Hidden` and `Ffn` to be multiples of the group size; both satisfy 32.
2. Rebuild `tools/ModelConverter` and `tools/LogitCheck` from source in Release.
3. Convert `Phi-4-mini-reasoning-BF16.gguf` to `Phi-4-mini-reasoning-GGUF/Phi-4-mini-reasoning-g32.a12`. Check the round-trip line (worst error at most 0.5 step).
4. LogitCheck, quantized mode (no `LOGITCHECK_DEQUANT`). **Pass:** top-1 at every position of the 13-token prompt. Record relative RMS (expected about 5.1%).
5. LogitCheck, dequantized mode. **Pass:** worst max logit difference below 0.01 (the group-128 run gave 0.0004).
6. C6 gate on the real file, four runs each, 16k positions:
   `C6_WEIGHTS=<g32 file> C6_GATE=1 C6_KV=int8` and `C6_KV=fp32`.
   **Gates:** int8 median at least 3.5 tok/s; fp32 minimum at least 2.90 tok/s.
   If fp32 falls below 2.90, stop and report. Do not lower the threshold again.
7. Update tests that assume 128-column groups (for example `TestGroupScalesAgainstDequantized` shapes, `WeightFileTests` `SmallShape` uses 128 and still passes at 32). Run the full smoke suite: expect 412 passed, 0 failed.
8. Record in `Benchmark.md`: the C5 results, the C6 runs (median, min, max per KV mode), and the file size. Update D22 in `ReasoningLayer2.md` and the Track C rows in `CurrentPlan.md` (group size and threshold).
9. Delete the superseded experiment files in `Phi-4-mini-reasoning-GGUF/` (`-g64.a12`, `-g128.a12`) only after step 4 and 6 pass. They are gitignored, about 4 GB each.

## Step 1: Incremental dequantized-fp32 reference (shared by C9 and C10)

The current `Reference.cs` recomputes all positions per call, so it cannot generate text.

1. Add a KV-cached single-token forward to `tools/LogitCheck/Reference.cs` (or a shared module), reading the dequantized int8 weights of the loaded A1.2 file.
2. Test A: incremental logits equal the full forward on prompts of 1 to 64 tokens, relative error at most 1e-4 at every position.
3. Test B: the dequantized reference matches the runtime (fp32 KV) within 1e-3 relative on a 64-token prompt.
4. Measure tokens per second for the reference on the real file and record it. Expected to be far below the runtime; this only needs to be usable for batch evaluation.

## Step 2: C9 quality gate (runtime int8 vs dequantized-fp32 reference)

Goal: show int8 quantization does not degrade task accuracy relative to the same weights in fp32.

1. **Test set.** Items with `Heldout = true` only: generated (arithmetic, percent, unit conversion, modular, sequences, combinations, and the science and logic items) and published GSM8K and MATH. Select 200 items by seed (fixed seed recorded). Store the item IDs and a SHA-256 of the list in a manifest.
2. **Prompting.** Use `RcPrompts.Paper` (the appendix prompts) for the RC loop, or a single-turn prompt for plain generation. Decide one protocol before running and record it.
3. **Decoding.** Greedy (temperature 0) for both models. Cap at 512 new tokens per item. Store full transcripts for both models.
4. **Scoring.** Extract the last `\boxed{}`; if absent, the last number in the answer. Compare with `Normalize.Matches` (relative tolerance 1e-6). Report accuracy with a Wilson 95% interval for each model.
5. **Gate.** Int8 accuracy within 2 percentage points of the fp32 reference. Also report paired disagreements (items right in one model and wrong in the other) with an exact McNemar test.
6. **Tool.** `tools/QualityGate`, a new console project referencing the same runtime sources as LogitCheck. Not part of the default smoke suite. Run explicitly: `dotnet run --project tools/QualityGate -c Release -- <g32.a12> <BF16.gguf> <seed>`.
7. **Record.** Benchmark.md: protocol, item-set hash, accuracies with intervals, disagreement counts, McNemar p-value, runtime per model, and the gate result.
8. **Scope note.** The reference is the dequantized weights, so this measures quantization loss only. GGUF arithmetic is checked separately by C5.

## Step 2b: Label ranking in path search (implement before any C12 run)

Decided: off by default and always optional. One table entry, `step` at bonus ln 2 (a 2x confidence factor). The label key is the text before the first `:`. The bonus is capped so an edge cost is never negative.

1. **Options (`OPEN-LRD/Reasoning/LinkLearning.cs`).** Add `LabelRanking` to `LinkLearningOptions`. Default: disabled, empty table. When enabled, the table maps a key to a bonus. Each bonus must be finite and in (0, ln 2].
2. **Key parser.** `LabelKey(label)` returns the text before the first `:`, or the whole label if there is no `:`. Null or empty labels have no key and get no bonus.
3. **Edge cost (`OPEN-LRD/LRD_Core.cs`).** With ranking on, each edge cost is `max(0, -log w + lambda * cost - bonus)`. The clamp is the agreed cap. With ranking off, the code path and numbers are unchanged.
4. **Score.** `LinkPathSelection.Score` applies the same bonus, so the reported score matches the search.
5. **Tests.**
   - Off by default: existing graph tests give identical results.
   - A labeled two-hop path beats an unlabeled equal-weight path.
   - A bonus larger than the edge cost never gives a negative edge, and the search still returns correct results.
   - Exhaustive comparison (existing brute-force harness) with ranking on.
   - Labels survive save and reload with ranking enabled.
   - Tie-breaking is unchanged.
6. **Record.** Benchmark.md and ReasoningLayer2.md: ranking off by default, the `step` entry, the `ln 2` bonus, and the cap.

## Step 3: C12 link and penalty learning (independent of LoRA; after Step 0 and Step 2b)

Goal: outcome feedback (BP-6, `ApplyOutcomeFeedback`) updates link weights, penalties, and `LinkCosts`; the changes persist and reload; and routing moves in the expected direction on the real model.

0. **Configurations (decided).** Two runs on the same 200 training and 50 holdout items, reported separately:
   - **L0:** reasoning steps as inert link labels, ranking off. A null result is expected and accepted.
   - **L1:** reasoning-step labels with ranking on, using the `step` table entry (Step 2b).
   - **Feedback pair (decision A):** problem node to answer node, staged from non-holdout generated items through the existing `StageRcAnswer` path. Reasoning text is never staged as nodes (option b).
2. **Outcome.** For each scored session (Step 2 scoring, on the training subset only, not the holdout), outcome is 1.0 if correct, 0.0 if not.
3. **Feedback.** One batch per session, in both configurations. Call `ApplyOutcomeFeedback(source, target, outcome, learningRate, options)`. Learning rate and `LinkLearningOptions` are fixed before the run and recorded.
4. **Persistence.** Save the store (format v4) after the run. Reload in a fresh process. Check that weights, penalties, and `LinkCosts` equal the pre-save values exactly.
5. **Routing check.** On a held-out subset of sessions, compare the chosen path (`FindBestLinkPath`) before and after feedback. Count items whose path changed, and check direction: correct items should show higher path confidence after feedback.
6. **Tests.** Add a smoke test with a fake model and a small store: feedback batch, save, reload, and exact equality. This keeps persistence covered in the default suite. The real-model run stays an explicit tool.
7. **Record.** Benchmark.md: the run configuration, the persistence round-trip result, and the routing-change counts.

## Step 4: C10 LoRA training (separate task, after Step 0)

Goal: train fp32 rank-16 adapters on Q, V, O, and the MLP down projection (D15) with the int8 base frozen, on the generated and published corpora, under a manual trigger (D16). Holdout items (Heldout = true) are never used for training.

### 4a. Training data (after decision B)

1. Build a training manifest from non-holdout items of both corpora: problem text, reference answer, source, license.
2. Option (3) of decision B: reference solutions where they exist (GSM8K and MATH step-by-step solutions), rejection-sampled traces otherwise (model generation on training problems, keep those whose `\boxed{}` matches the reference, cap per item).
3. Store the training file under `Generator/out/` (gitignored). Record its SHA-256 and the source license for each item.

### 4b. Backward pass (fp32, reference quality)

1. Implement backward for: RMSNorm (input and gain), RoPE (inverse rotation), causal grouped-query attention (softmax Jacobian; gradients for Q, K, V), SwiGLU, and linear layers.
2. The base weights are int8 and frozen. Only input gradients are needed through the dequantized weights. Adapter gradients are computed for Q, V, O, and down only.
3. Keep this in a separate training module (`OPEN-LRD/Reasoning/Training/`), reference quality first; optimize only after the gradient check passes.

### 4c. Gradient check (mandatory before any training run)

1. Finite differences on the `SmallShape` test model: per block (each backward function) and for the full loss.
2. Use a float64 check path for the finite-difference comparison.
3. **Threshold, fixed before running:** relative error at most 1e-4 for every checked parameter. If any check fails, fix the backward pass; do not start training.
4. Add these checks to the smoke suite (they run on the small shape and are fast).

### 4d. Loss, optimizer, and sweep

1. Loss: next-token cross-entropy on the reasoning and summary turns (targets are the tokens after each prefix).
2. Optimizer: AdamW in fp32, beta1 0.9, beta2 0.999, weight decay 0.01.
3. Learning rate: sweep three values on a training slice held out from the optimization steps (not the test holdout). Choose by validation loss.

### 4e. Cost measurement

1. Measure time and peak memory per step at sequence lengths 512 and 2048 on the real model.
2. Record in Benchmark.md. Use the measurement to set the number of steps and epochs for the planned run.

### 4f. Training loop

1. Manual trigger: `tools/Trainer` command with input manifest, base `.a12` file, output path, rank, and epoch count.
2. Save an adapter with `LoraAdapter.Write` after each epoch, bound to the base file SHA-256 (already enforced on attach).
3. Resume: the loop can start from a saved adapter file (checks the base binding before loading).
4. Log per-step loss and per-epoch validation loss to a file under `Generator/out/`.

### 4g. Evaluation

1. Held-out loss before and after training (on holdout items only).
2. C9 accuracy protocol on the same holdout subset, with and without the adapter, and against the base.
3. Record in Benchmark.md.

### 4h. Fallbacks (D19)

If rank 16 gives no improvement over the base on the holdout, run ranks 32 and 8 with the same data and schedule. Report all three.

**Risk:** gradient bugs in attention and RoPE. The gradient check gates training. Training results are only meaningful if the gradient check passed on the same code version; record the commit or file hashes.

## Step 5: License and attribution

Done in this pass: `LICENSE.txt` replaced with the GNU GPL v3 text.

Still to do:
1. Add `THIRD-PARTY-NOTICES.md` at the repo root listing each data source used for training or evaluation: GSM8K (MIT), MATH (MIT, EleutherAI copy), ARC (CC BY-SA 4.0, Allen Institute for AI), DROP (CC BY-SA 4.0, UCI NLP). Include the dataset URL, the version used (the row counts from the manifests), and how each is used (evaluation, training, or both).
2. Add Phi-4-mini-reasoning attribution (MIT, Microsoft; GGUF conversion by Unsloth) in the same file, with the source file SHA-256 recorded by the converter.
3. Add a short note to `ReadMe.md`: GPLv3 license; third-party data under their licenses; adapters trained on CC BY-SA data carry share-alike obligations when distributed.
4. Confirm the compatibility position before distributing adapters. My understanding is that the Creative Commons compatibility guidance lists CC BY-SA 4.0 as compatible with GPLv3 for one-way incorporation. That is a summary, not legal advice, and whether a trained adapter counts as an adaptation of the source data is not settled by it. Obtain a legal opinion before any release of adapters.
5. Add the license header notice to new source files only if the project already uses headers; it currently does not, so do not add them piecemeal.

## Step 6: GCIDE dictionary import into the trusted word and symbol dictionaries

Goal: scan the GCIDE 0.54 corpus and add its headwords to the main store's trusted word and symbol dictionaries, with definitions kept on each usage. Source: `gcide-0.54/gcide-0.54/CIDE.*` (131,563 entries, 127,282 headwords, 179,491 definitions). License GPL v3 or later, compatible with the project's GPLv3.

Settled decisions are in the decisions table. Summary: exact-match vocabulary exclusion against the Phi-4-mini vocabulary; 12 GB memory limit; no time budget; all definitions stored, 4 KiB cap each; punctuation inside a headword is one word; format version bump.

Trust order (from the core's trust rules): sense, then usage, then symbols, then words. Sentences come last because they need trusted words.

### 6.1 Usage definition list (format change; do first)

Step 0 needs the importer, and the importer needs definition storage, so this comes first.

1. `UsageBox` (`OPEN-LRD/Foundations/UsageBox.cs`) gets a `List<string>` of definitions, with a count and an accessor. Each string is capped at 4,096 UTF-8 bytes. Total per-usage size has no separate cap beyond the existing store label limit (1 MiB).
2. Serialization (`FoundationBinarySerializer.SerializeUsage` and `DeserializeUsage`): bump the usage record version. The reader accepts the previous version and loads an empty definition list. The writer always writes the current version.
3. Partition format: the store format version moves with it (current format 4), following the existing rule that old readers are not required to read new files.
4. Merge: definitions on an incoming usage are added when the usage is new. For a usage that already exists with a different definition list, the merge rejects the conflict, following the existing conversation-conflict rule.
5. Tests (smoke suite):
   - Round trip with definitions, including multi-byte and surrogate-pair text.
   - Per-string cap rejection (4,097 bytes refused; 4,096 accepted).
   - Old-format load gives an empty list.
   - Merge of identical and conflicting definition lists.
   - Store save and reopen keeps definitions.

### 6.2 Step 0: measure on a 10k sample (gate)

1. Fixed-seed sample of 10,000 headwords from the corpus, after the vocabulary exclusion in 6.3. Record the seed and the list hash.
2. Build senses, usages, symbols, and words in a scratch store, in the order from the trust rules. Include definitions.
3. Record per stage: time, peak working set, store size on disk, and checkpoint time. Record the peak against the 12 GB limit.
4. Project linearly to the full 127,282 headwords (or to the post-exclusion count) for time, peak memory, and store size. Write the numbers into Benchmark.md.
5. Gate: if the projected peak memory exceeds 12 GB, stop and report. Do not run the full import. Do not change the design without direction.
6. Record the measurement method, including whether the store is cold or warm (the earlier warm-up lesson applies: report the steady-state and any first-batch cost separately).

### 6.3 Vocabulary filter

1. Load the vocabulary from the converted A1.2 file (`WeightFile.Read` gives `VocabData`, 200,064 tokens). This needs only the vocabulary section, so the loader can skip the tensor data, or use the full read if simpler; record which.
2. Exclude a headword when its exact string equals a vocabulary token.
3. Count and report separately: excluded (exact match), included, and case or leading-space variants (for example a headword whose lowercase form, or `Ġ`-prefixed form, is a token). Variants are included, not excluded. The report is written into the import manifest.

### 6.4 Mapping rules

Single-word headword (no space, no punctuation):
- One trusted sense per entry.
- One trusted usage per entry; its definitions are the entry's `<def>` strings (all senses, in order), each capped at 4 KiB.
- One trusted word per headword, with the mapped part of speech, referencing the sense and usage, and its symbols.
- Symbols: one trusted symbol per distinct character across the whole import. A symbol is created once and shared by all words that use it.

Headword with punctuation or a hyphen (for example `1-dodecanol`, `e.g.`):
- One trusted word for the whole token. Its symbols are the shared character symbols, as above.
- The punctuation is not split into separate words.

Multi-word headword (contains a space):
- One trusted sentence per headword. The sentence's words are the space-separated tokens, each a trusted word (single-word or punctuation-token rule above).
- Whitespace and punctuation between headwords are not separate entries; they are carried in the sentence structure only where the token rule requires it.

Part of speech: map GCIDE `<pos>` to `PartOfSpeech` (note: `PartOfSpeech` is being extended in `CurrentPlan.md` Stream 4 KB-1 with `Whitespace`, `Image`, `Audio`, `Video`, `Model`, and `Punctuation` appended after `Unknown = 10`, with `Function` reserved for mathematical function representations and `Punctuation` for sentence structure). The mapping is listed in the manifest. Entries whose class has no clear mapping get a stated default (for example `prop. n.` maps to Noun; `imp. & p. p.` and similar participle forms map to Verb). Entries with no `<pos>` use Unknown and are not trusted as words, since `CanTrustWord` requires a final classification; they are counted and reported.

Definitions with entities or markup (`<qex>`, `<sn>`, `<source>`): strip the markup to plain text before storing. Record the stripping rule in the manifest. The raw entry is not stored.

### 6.5 Import into the main store, in batches

1. Batch size and checkpoint interval are set from the Step 0 measurement, so that peak memory stays under 12 GB.
2. Order inside each batch: senses, usages, new symbols, words, then sentences.
3. A checkpoint after each batch, and one at the end. Each checkpoint must validate on reopen.
4. Resumability: the importer records the last completed batch in its manifest, so an interrupted run resumes from that batch.
5. The import runs into the main store (not a scratch store), as decided.

### 6.6 Verification

1. Counts match the manifest: senses, usages, symbols, words, sentences, definitions, and the excluded and variant counts.
2. Every trusted word's symbols are trusted.
3. Every trusted sentence's words are trusted.
4. Every usage's definitions respect the 4 KiB cap.
5. The store validates on reopen, and the checksums of every partition match.
6. A sample of 100 random words is checked by hand against the corpus (headword, part of speech, and one definition).

### 6.7 Documentation

- Benchmark.md: the 10k measurement, the projection, the peak memory against 12 GB, and the final numbers.
- ReasoningLayer2.md: the import rules, the vocabulary filter, and the format bump.
- CurrentPlan_2.md: this step's status as each sub-step completes.

### 6.8 Order inside this step

1. 6.1 (format change and tests).
2. 6.3 (vocabulary filter), needed by 6.2.
3. 6.4 (mapping, as code).
4. 6.2 (the 10k measurement and projection). Stop here if the gate fails.
5. 6.5 and 6.6 (full import and verification), only after the gate passes.
6. 6.7 (documentation) as each sub-step completes.

This step is independent of Steps 0 to 5 for its code, but its full import changes the main store, so run it when no other store-dependent run is in progress (C12 and the RC runs read the same store).

## Order of work

1. Step 0 (group-32): gates Steps 1 to 4, since every measurement depends on the final file.
2. Step 2b (label ranking): independent of the group-32 work and the C9 reference, so it can run in parallel with Steps 0 and 1. It must pass before any Step 3 run.
3. Steps 1 and 2 (reference, then C9) after Step 0.
4. Step 3 (C12) after Steps 0 and 2b. Both L0 and L1 configurations.
5. Step 4 (C10) after Step 0 and Step 1. Training targets follow decision B (option 3).
6. Step 5 in parallel with any step. It must be complete before any adapter is distributed.
7. Step 6 (GCIDE import): 6.1, then 6.3, then 6.4, then the 6.2 gate, then 6.5 and 6.6. It runs without the group-32 work, but its full import changes the main store, so it waits for any store-dependent run to finish.

## Milestones

| # | Milestone | Done when |
|---|---|---|
| M1 | Group-32 file passes LogitCheck and C6 gates | Step 0.4, 0.5, 0.6 recorded |
| M2 | Incremental reference matches full forward | Step 1.2 and 1.3 pass |
| M3 | C9 gate result recorded | Step 2.7 in Benchmark.md |
| M3a | Label ranking implemented, off by default, all tests pass | Step 2b.5 recorded |
| M4 | C12 persistence round trip (smoke) and real-model routing run | Step 3.6 and 3.7 |
| M5 | Backward pass passes gradient check | Step 4c.3 |
| M6 | First training run and evaluation | Step 4g recorded |
| M7 | Attribution complete | Step 5.1 to 5.3 |
| M8 | Usage definition format (6.1) passes its tests | Step 6.1.5 recorded |
| M9 | 10k measurement and projection within 12 GB | Step 6.2 recorded in Benchmark.md |
| M10 | Full GCIDE import verified and checkpointed | Step 6.6 recorded |

## Risks

- **Group-32 fp32 margin is small.** The random-weight minimum was 2.95 against the 2.90 threshold. A bad run fails the gate; report, do not move the threshold.
- **Reference speed.** The incremental reference may still be slow for 200 items at 512 tokens. Measure first (Step 1.4); reduce the item count if needed and say so.
- **Gradient bugs.** Mitigated by the gradient check gate.
- **License.** CC BY-SA obligations for adapters are a legal question, not a technical one. No adapter is distributed until Step 5.4 is answered.
