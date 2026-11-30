### Phi-4-mini-reasoning-BF16.gguf

| Item | Value |
|---|---|
| Format | GGUF v3 |
| File size | 7,680,694,944 bytes |
| SHA-256 | `58f7fb0c1ba81a477d2dea7f7f0aeb45ca914837558d9dfa48212688e553b90b` |
| Header size | 8251680 bytes |
| Tensors | 196 |
| Parameters (known shapes) | 3,836,021,856 |
| Tensor bytes (known types) | 7,672,443,264 |

**Metadata**

| Key | Value |
|---|---|
| `general.architecture` | phi3 |
| `phi3.rope.scaling.attn_factor` | 1.1902381 |
| `general.type` | model |
| `general.name` | Phi-4-Mini-Reasoning |
| `general.finetune` | reasoning |
| `general.basename` | Phi-4-Mini-Reasoning |
| `general.quantized_by` | Unsloth |
| `general.size_label` | mini |
| `general.license` | mit |
| `general.license.link` | https://huggingface.co/microsoft/Phi-4-mini-instruct-reasoning/resolve/main/LICENSE |
| `general.repo_url` | https://huggingface.co/unsloth |
| `general.base_model.count` | 1 |
| `general.base_model.0.name` | Phi 4 Mini Reasoning |
| `general.base_model.0.organization` | Microsoft |
| `general.base_model.0.repo_url` | https://huggingface.co/microsoft/Phi-4-mini-reasoning |
| `general.tags` | array of 5 (element type 8) |
| `general.languages` | array of 1 (element type 8) |
| `phi3.context_length` | 131072 |
| `phi3.rope.scaling.original_context_length` | 4096 |
| `phi3.embedding_length` | 3072 |
| `phi3.feed_forward_length` | 8192 |
| `phi3.block_count` | 32 |
| `phi3.attention.head_count` | 24 |
| `phi3.attention.head_count_kv` | 8 |
| `phi3.attention.layer_norm_rms_epsilon` | 1E-05 |
| `phi3.rope.dimension_count` | 96 |
| `phi3.rope.freq_base` | 10000 |
| `general.file_type` | 32 |
| `phi3.attention.sliding_window` | 262144 |
| `general.quantization_version` | 2 |
| `tokenizer.ggml.model` | gpt2 |
| `tokenizer.ggml.pre` | gpt-4o |
| `tokenizer.ggml.tokens` | array of 200064 (element type 8) |
| `tokenizer.ggml.token_type` | array of 200064 (element type 5) |
| `tokenizer.ggml.merges` | array of 199742 (element type 8) |
| `tokenizer.ggml.bos_token_id` | 199999 |
| `tokenizer.ggml.eos_token_id` | 199999 |
| `tokenizer.ggml.unknown_token_id` | 3251 |
| `tokenizer.ggml.padding_token_id` | 200018 |
| `tokenizer.ggml.add_bos_token` | false |
| `tokenizer.ggml.add_eos_token` | false |
| `tokenizer.chat_template` | {{ '<\|system\|>Your name is Phi, an AI math expert developed by Microsoft.' }}{% for message in messages %}{% if message['role'] == 'system' %} {{ message['content'] }}{% if 'tools' in message and message['tools'] is not none %}{{ '<\|tool\|>' + message['tools'] + '<\|/tool\|>' }}{% endif %}{% endif %}{% endfor %}{{ '<\|end\|>' }}{% for message in messages %}{% if message['role'] != 'system' %}{{ '<\|' + message['role'] + '\|>' + message['content'] + '<\|end\|>' }}{% endif %}{% endfor %}{% if add_generation_prompt %}{{ '<\|assistant\|>' }}{% else %}{{ eos_token }}{% endif %} |

**Tokenizer**

| Item | Value |
|---|---|
| Vocabulary size (tokenizer.ggml.tokens) | 200064 |
| Merges (tokenizer.ggml.merges) | 199742 |
| tokenizer.ggml.model | gpt2 |
| tokenizer.ggml.pre | gpt-4o |
| tokenizer.ggml.bos_token_id | 199999 |
| tokenizer.ggml.eos_token_id | 199999 |
| tokenizer.ggml.padding_token_id | 200018 |
| tokenizer.ggml.unknown_token_id | 3251 |

**Shape checks (Phi-4-mini-reasoning, D1 and D13)**

| Item | Expected | Found | Result |
|---|---|---|---|
| Architecture (general.architecture) | phi3 | phi3 | match |
| Hidden (embedding_length) | 3072 | 3072 | match |
| Layers (block_count) | 32 | 32 | match |
| Query heads (attention.head_count) | 24 | 24 | match |
| KV heads (attention.head_count_kv) | 8 | 8 | match |
| FFN width (feed_forward_length) | 8192 | 8192 | match |
| Context (context_length) at least the plan cap | >= 16384 | 131072 | match |
| Rotated dims (rope.dimension_count) | 96 | 96 | match |
| LongRoPE long factors (rope_factors_long.weight length) | 48 | 48 | match |
| Vocabulary (tokenizer.ggml.tokens count) | 200064 | 200064 | match |
| token_embd.weight shape (GGUF order: hidden, vocab) | [3072, 200064] | [3072, 200064] | match |
| Fused attention QKV tensors (blk.N.attn_qkv.weight) shape [3072, 5120] | 32 | 32 | match |
| Fused gate/up tensors (blk.N.ffn_up.weight) shape [3072, 16384] | 32 | 32 | match |
| Down projection tensors (blk.N.ffn_down.weight) shape [8192, 3072] | 32 | 32 | match |
| Tied LM head (no output.weight tensor) | true | true | match |

**Tensor types**

| Type | Count | Bytes |
|---|---|---|
| BF16 | 129 | 7,671,644,160 |
| F32 | 67 | 799,104 |

**Tensors**

Shape is in GGUF order (innermost dimension first).

| Name | Type | Shape | Bytes |
|---|---|---|---|
| `rope_factors_long.weight` | F32 | [48] | 192 |
| `rope_factors_short.weight` | F32 | [48] | 192 |
| `token_embd.weight` | BF16 | [3072, 200064] | 1,229,193,216 |
| `blk.0.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.0.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.0.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.0.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.0.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.0.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.1.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.1.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.1.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.1.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.1.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.1.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.10.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.10.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.10.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.10.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.10.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.10.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.11.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.11.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.11.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.11.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.11.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.11.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.12.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.12.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.12.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.12.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.12.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.12.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.13.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.13.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.13.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.13.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.13.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.13.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.14.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.14.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.14.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.14.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.14.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.14.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.15.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.15.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.15.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.15.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.15.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.15.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.16.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.16.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.16.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.16.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.16.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.16.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.17.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.17.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.17.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.17.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.17.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.17.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.18.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.18.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.2.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.2.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.2.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.2.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.2.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.2.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.3.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.3.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.3.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.3.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.3.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.3.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.4.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.4.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.4.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.4.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.4.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.4.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.5.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.5.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.5.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.5.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.5.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.5.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.6.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.6.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.6.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.6.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.6.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.6.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.7.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.7.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.7.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.7.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.7.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.7.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.8.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.8.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.8.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.8.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.8.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.8.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.9.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.9.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.9.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.9.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.9.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.9.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.18.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.18.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.18.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.18.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.19.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.19.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.19.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.19.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.19.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.19.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.20.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.20.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.20.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.20.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.20.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.20.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.21.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.21.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.21.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.21.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.21.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.21.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.22.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.22.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.22.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.22.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.22.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.22.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.23.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.23.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.23.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.23.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.23.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.23.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.24.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.24.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.24.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.24.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.24.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.24.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.25.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.25.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.25.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.25.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.25.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.25.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.26.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.26.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.26.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.26.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.26.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.26.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.27.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.27.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.27.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.27.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.27.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.27.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.28.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.28.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.28.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.28.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.28.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.28.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.29.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.29.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.29.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.29.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.29.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.29.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.30.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.30.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.30.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.30.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.30.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.30.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `blk.31.attn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.31.ffn_down.weight` | BF16 | [8192, 3072] | 50,331,648 |
| `blk.31.ffn_up.weight` | BF16 | [3072, 16384] | 100,663,296 |
| `blk.31.ffn_norm.weight` | F32 | [3072] | 12,288 |
| `blk.31.attn_output.weight` | BF16 | [3072, 3072] | 18,874,368 |
| `blk.31.attn_qkv.weight` | BF16 | [3072, 5120] | 31,457,280 |
| `output_norm.weight` | F32 | [3072] | 12,288 |

