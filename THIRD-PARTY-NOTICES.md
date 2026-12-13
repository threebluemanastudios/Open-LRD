# Third-party notices

OPEN-LRD is licensed under the GNU General Public License v3. See `LICENSE.txt`.
This file records the third-party data and models the project uses, their licenses,
and how each is used. It is not legal advice.

## Training and evaluation data

| Source | License | Use | Working set |
|---|---|---|---|
| GSM8K (`openai/gsm8k`) | MIT | Evaluation and training (reference solutions) | 8,792 items |
| MATH (`EleutherAI/hendrycks_math`) | MIT | Evaluation and training (reference solutions) | 12,496 items |
| ARC (`allenai/ai2_arc`) | CC BY-SA 4.0, Allen Institute for AI | Evaluation and training | 7,787 items |
| DROP (`ucinlp/drop`) | CC BY-SA 4.0, UCI NLP | Evaluation and training | 86,935 items |
| Generated RC corpus | Project-generated (no third-party data) | Evaluation and training | 200,000 items |

The published corpus contains 116,010 items in total, with 2,257 marked held out.
The generated corpus contains 200,000 items, with 3,930 marked held out.

Corpus manifests and hashes:

- `Generator/out/published-manifest.json`, `published.jsonl` SHA-256
  `0c9c787f30cd85f1ea3f36328ecc29cc22669bf1fecb489001399849be2a717b`.
- `Generator/out/manifest-seed1.json`, `generated-seed1.jsonl` SHA-256
  `00bdd705e48c3f9b815388642ba9168d9939ec89bc0619e051029b579e4c2b4d`.

CC BY-SA 4.0 sources (ARC and DROP) carry attribution and share-alike obligations.
Any adapter trained on them would carry those obligations if distributed. Adapters are
currently used for local training and evaluation only, are kept in gitignored model
folders, and are never committed or distributed.

## Model

| Source | License | Notes |
|---|---|---|
| Phi-4-mini-reasoning (Microsoft) | MIT | Base model |
| GGUF conversion (Unsloth) | MIT | `Phi-4-mini-reasoning-BF16.gguf`, SHA-256 `58f7fb0c1ba81a477d2dea7f7f0aeb45ca914837558d9dfa48212688e553b90b` |

The converted A1.2 weight file records the source hash and license in its header.

## Model format reference tables

| Source | License | Notes |
|---|---|---|
| llama.cpp (`ggml-org/llama.cpp`, `ggml/src/ggml-common.h` lookup tables) | MIT | Packed IQ-family grid/sign tables in `OPEN-LRD.ModelFormats/Gguf/GgmlLookupTables.cs` are copied verbatim from upstream (SHA-256 of the source header at generation time is recorded in the file header). Block layouts and dequantization semantics follow upstream `ggml-quants.c`. |

## Dictionary

| Source | License | Notes |
|---|---|---|
| GCIDE 0.54 (`gcide-0.54/gcide-0.54/CIDE.*`) | GPL v3 or later | Imported into the main store's trusted lexical dictionaries |

GCIDE-derived dictionary content imported into the main store remains under
GPL v3 or later. See `gcide-0.54/gcide-0.54/COPYING` for the full text.
