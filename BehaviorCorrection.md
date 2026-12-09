# Behavior Correction: Phi-4-mini Code Prompt Boilerplate

Status: **Phase 1 implemented (Pass 53) and live calculator comparison completed (2026-12-06).** The unwanted GitHub/README/CI/HTML/upload marker pattern did not recur in raw, Chat, Code, or RC Paper runs, so Phase 3 DPO is not indicated by the accepted trigger. The secondary check for exactly one fenced Python block failed; that formatting residual is separate from the original boilerplate issue.

## Problem

A Direct Single-Turn Prompt asking for a simple Python calculator produced a
GitHub/README/CI-style response containing `<br>`, `<blockquote>`, multiple repository
links, Travis CI, SendGrid, Scraper/S3 links, and upload instructions before hitting the
token limit.

The generated links and instructions are hallucinated. Do not visit or act on them.

## Findings

- No `.lora` adapter or training checkpoint currently exists in the repository.
- The behavior is therefore consistent with base **Phi-4-mini-reasoning** continuation,
  not OPEN-LRD training.
- The input used Direct Single-Turn Prompt with:
  - Max Tokens `1000`
  - Temperature `0.7`
  - Top-P `0.8`
  - Seed `61205`
  - Use Chat Template **unchecked**
- The current Direct Prompt implementation only recognizes ChatML special tokens
  (`<|im_start|>` / `<|im_end|>`), but Phi-4-mini uses:
  - `<|system|>`
  - `<|user|>`
  - `<|assistant|>`
  - `<|end|>`
- Consequently, Direct Prompt currently cannot frame Phi prompts as instruction-tuned
  chat turns, even when the checkbox is enabled.

This is the highest-value bug to fix before training an adapter.

## Accepted decisions

1. Implement **Option 1 — runtime suppression** first.
2. Implement **Option 3 — DPO preference training** only if runtime controls still leak
   the pattern.
3. Code generation must use an **explicit template choice**, not automatic intent
   detection.
4. DPO must be an `--objective dpo` mode inside `tools/Trainer`.
5. DPO preference-pair count:
   - Pilot: **200 pairs**
   - Target: **500 pairs**
   - Expand to **1,000** only if the unwanted-marker rate remains above ~5%
6. Conservative code stop sequences are enabled by default:
   - `<br`
   - `<blockquote`
   - `## Usage`
   - `###`
7. URL stop sequences (`https://`, `http://`) are **optional**, because valid code may
   contain URLs.
8. Training time may be very long.

---

# Phase 1 — Direct Prompt correctness

## 1. Fix Phi chat framing

Files:

- `OPEN-LRD.Desktop/Services/CoreEngineService.cs`
- `OPEN-LRD.Desktop/Models/EngineModels.cs`
- `OPEN-LRD.Desktop/ViewModels/Workbench/DirectPromptViewModel.cs`
- `OPEN-LRD.Desktop/Views/NlpWorkbenchWindow.xaml`

Plan:

- Detect Phi chat specials in the loaded tokenizer.
- When chat mode is enabled, format the prompt as:

```text
<|user|>{user prompt}<|end|><|assistant|>
```

- When a system instruction/template is present:

```text
<|system|>{instructions}<|end|><|user|>{user prompt}<|end|><|assistant|>
```

- Keep ChatML (`<|im_start|>` / `<|im_end|>`) as a fallback when present.
- Rename the UI option from **Use ChatML** to **Use Chat Template**.
- Add a test using a tokenizer with Phi specials to verify the exact formatted prompt.

## 2. Add explicit Direct Prompt template selection

Add a **Prompt Template** dropdown to the Direct Single-Turn Prompt tab:

- `Chat`
- `Code`

Add `PromptTemplateId` to `DirectPromptOptionsDto`.

Add a `code` entry to `PromptTemplates.cs`:

- Category: `code`
- Free-form answer protocol, not `\boxed{}`
- No RC summary loop
- Instructions:

```text
Return only one Python code block.
Do not include tests, setup instructions, CI, deployment, uploads, HTML, links,
external services, or repository instructions unless explicitly requested.
Stop immediately after the code block.
```

The RC math/Paper template must not be used for code generation.

## 3. Add text stop sequences

Files:

- New helper in `OPEN-LRD/Reasoning/` such as `StopSequenceMatcher.cs`
- `OPEN-LRD/Reasoning/RcDecoder.cs`
- `OPEN-LRD.Desktop/Services/CoreEngineService.cs`
- `OPEN-LRD.Desktop/Models/EngineModels.cs`

Plan:

- Add optional `StopSequences` to `DirectPromptOptionsDto`.
- Add optional stop sequences to `RcRunOptionsDto` and `RcConfig` for completeness.
- Check the decoded completion tail token-by-token.
- Stop before the matched sequence and trim it from output.
- Return `StopReason = "stop-sequence"`.

Default Code-mode sequences:

```text
<br
<blockquote
## Usage
###
```

Optional user-enabled link stops:

```text
https://
http://
```

URL stops must not be enabled by default because valid code can contain URLs.

## 4. Code-mode sampling defaults

For Code mode, recommend and/or preselect:

- Temperature: `0.1–0.2`
- Top-P: `0.9`
- Max Tokens: `400–600`
- Chat Template: enabled
- Boilerplate stop sequences: enabled
- URL stop sequences: optional

Sampling changes reduce the pattern but do not eliminate it by themselves.

## 5. Phase 1 verification

Run the exact calculator prompt through:

1. Direct Prompt, raw mode
2. Direct Prompt, Chat template
3. Direct Prompt, Code template
4. RC Paper template for comparison

Pass criteria:

- No `<br>` / `<blockquote>` / README / CI / upload text.
- Output is one clean Python code block.
- Calculator behavior is correct.
- Math/RC output is unchanged.

If Phase 1 removes the behavior on repeated trials, DPO is optional.

### 2026-12-06 result

- Raw Direct: no markers, 0 fenced Python blocks, stopped after 31 tokens with a function list.
- Chat template: no markers, 0 fenced Python blocks, hit the 1000-token cap.
- Code template: no markers, 0 fenced Python blocks, hit the 500-token cap.
- RC Paper: no markers, 0 fenced Python blocks, 4 turns.
- Decision: the original leak is suppressed; the conditional DPO phase is not triggered. A separate code-format/template follow-up would be required for fenced-block compliance. Full table in `Benchmark.md`.

---

# Phase 3 — DPO preference training inside `tools/Trainer`

## 1. Preference dataset

Create a gitignored preference JSONL under `Generator/out/`.

Schema:

```json
{
  "Id": "code-calculator-001",
  "Prompt": "Generate a simple python calculator...",
  "Chosen": "```python\n...\n```",
  "Rejected": "<verbose HTML/README/CI response>",
  "Source": "curated-or-model-generated",
  "License": "project-generated"
}
```

Data plan:

- Pilot: **200 pairs**
- Target: **500 pairs**
- Fallback: **1,000 pairs** only if needed
- 50–100 unique code prompts
- 3–10 variants per prompt
- Use actual base-model generations as rejected examples where possible
- Keep 10% held out for preference validation
- Include 10–20% general/chat prompts to avoid degrading normal behavior
- Mask prompt tokens; compute loss only on response tokens
- Record SHA-256, source, and license

Rejected examples should contain the unwanted pattern naturally. Chosen examples should
be concise, valid, and verified.

## 2. DPO math

Files:

- `OPEN-LRD/Reasoning/Training/TrainingModel.cs`
- New `OPEN-LRD/Reasoning/Training/DpoMath.cs`

Add to `TrainingModel`:

- `SequenceLogProbability(tokens, targets)` without allocating the full
  `tokens × vocabulary` matrix.
- `BackwardWithTokenWeights(weights)` that generalizes the current SFT backward pass.
  - SFT uses `1 / validTargets`.
  - DPO uses the per-sequence `dL/dlogp`.

DPO objective:

```text
chosenRatio   = logp_policy(chosen)   - logp_reference(chosen)
rejectedRatio = logp_policy(rejected) - logp_reference(rejected)
margin        = beta * (chosenRatio - rejectedRatio)
loss          = -log(sigmoid(margin))
```

Gradient weights:

```text
chosenWeight   = -beta * sigmoid(-margin)
rejectedWeight = +beta * sigmoid(-margin)
```

Reference log-probabilities come from the frozen base model. Precompute or cache them per
pair; they do not change during training.

## 3. Trainer changes

Extend `tools/Trainer`:

- `--objective sft|dpo`
- `--preferences <jsonl>`
- `--beta 0.1`

Reuse:

- `LoraParameters`
- `AdamW`
- `LoraAdapter.Write`
- `TrainingCheckpoint`
- Adapter and checkpoint resume

Add objective and beta to the checkpoint config hash so SFT and DPO checkpoints cannot be
mixed.

Pilot settings:

```text
rank        16
alpha       16
beta        0.1
lr          5e-7, 1e-6, or 5e-6
epochs      1
max-seq     512
accum       8
pairs       200
```

Use one epoch over more diverse pairs rather than many epochs over a small repeated set.

## 4. Evaluation

Compare:

1. Base model
2. Base + Phase 1 runtime controls
3. Base + DPO adapter

Metrics:

- Unwanted-marker rate:
  - `<br`
  - `<blockquote`
  - `github.com`
  - `travis`
  - `sendgrid`
  - `## Usage`
  - upload/deployment/instruction text
- Single-code-block compliance
- Python syntax validity
- Calculator unit tests
- Response length
- C9 math/RC regression check

Success target:

- Unwanted-marker rate below ~5%
- No math/RC regression
- Adapter detach restores base behavior

## 5. Tests

- DPO loss/gradient finite-difference test
- Small-shape DPO backward gradient check
- Preference JSONL loader and prompt-mask tests
- Objective binding in checkpoint/resume
- Trainer dry-run and one synthetic DPO step
- Desktop tests for Phi chat framing, Code template, and stop sequences
- Release build, smoke **510/512**, and Windows Desktop tests

---

# Recommended execution order

1. Fix Direct Prompt Phi chat framing.
2. Add explicit Chat/Code template selection.
3. Add conservative stop sequences; keep URL stops optional.
4. Re-run the exact calculator prompt.
5. If the template still appears, build the **200-pair pilot**.
6. Implement and run DPO with 200 pairs.
7. Expand to **500 pairs** if the marker rate is not below target.
8. Use **1,000 pairs** only if required.
9. Run full evaluation and regression checks.

# Success criteria

- Code prompts return a clean code block without README/CI/upload boilerplate.
- Phi chat formatting is correct and covered by tests.
- Code mode is an explicit user choice.
- Conservative stop sequences are on by default in Code mode.
- URL stopping remains optional.
- DPO adapter detaches cleanly and does not damage math/RC behavior.
