# Additional Tools Plan: AI Access to Internal Dictionary Functions

Status: Draft for sign-off. Detailed appendix for **Step 9: The Trust Path** in
        `CurrentPlan_2.md`. The corpus-wide plan, milestones, and decisions in force
        live there; this file keeps the full tool surface, file list, and test detail.
        Trust approval is satisfied by the two-model consensus gate defined in Step
        9.3-9.4 and/or a Desktop operator confirmation. Concepts contributed by
        `.plans/ConsensusPlan.txt` are adapted to the actual `OPEN_LRD` static
        `GraphSynchronization`, foundation dictionaries, and `NodeLinkProvenance`;
        the older `OpenLRD`/`NodeTrustLevel`/`node.Metadata` examples are not used.
Scope: Give the local AI (Reasoning Cache / tool-calling path) controlled access to the
       internal foundation dictionaries for adding, retrieving, editing, and trusting
       symbols, words, and sentences, plus the senses, usages, groups, and sources those
       operations depend on.
Constraint: Native C# only, no external libraries. Keep the existing fail-closed tool
            pipeline (`ToolCallProtocol`, `ToolRunner`, `ToolAllowlist`,
            `MathFunctionDispatcher`) and the append-only trust rules.

---

## 1. Current Answer: What Access Does the AI Have Today?

Short answer: **read-only, trusted-only, and indirect. It cannot add, edit, or trust
anything.**

The model does not call `LRD_Core` directly. It emits `<tool_call>` blocks that
`ToolRunner` dispatches to public static methods on an allowlisted skills class. The
current path is:

1. `PromptTemplates.ToolInstruction` tells the model which tools exist.
2. `RcDecoder` finds `<tool_call>` blocks with `ToolCallProtocol`.
3. `ToolRunner` checks the SHA-256-verified `OPEN-LRD/Config/tool-allowlist.json`,
   enforces per-run limits, resolves the key through
   `MathFunctionDispatcher.GetFunctionCapabilities()`, coerces arguments, and
   formats a capped `<tool_result>`.
4. `CoreEngineService.LoadKnowledgeTools()` builds the runner when
   `EnableKnowledgeTools` is set or the selected prompt template has a tool subset.

The shipped allowlist has 15 entries: 8 `SymbolicSkills.*`, 2 `SimSkills.*`, and 5
`KnowledgeSkills.*`. The only dictionary/graph access is these five read-only
functions in `OPEN-LRD/Skills/KnowledgeSkills.cs`:

| Tool | What it can do | What it cannot do |
|---|---|---|
| `KnowledgeSkills.SearchSentences` | Read trusted sentences and provenance via `KnowledgeRetriever` (staged text excluded) | Return staged/untrusted text or write |
| `KnowledgeSkills.GetGroupSentences` | Read up to 16 trusted sentences in a trusted `GroupBox` | Add/remove group members |
| `KnowledgeSkills.SearchGraphNodes` | Search trusted node labels/targets/word and sentence text | Return untrusted nodes or create nodes |
| `KnowledgeSkills.GetNodeLinks` | Read trusted incoming/outgoing links | Create, edit, invalidate, or weight links |
| `KnowledgeSkills.FindBestGraphPath` | Read a bounded trusted path | Write, learn, or trust |

Hard limits already in force:

- `ToolRunner.MaximumCallsPerTurn = 8`.
- `ToolRunner.MaximumResultChars = 4_096` (long results are truncated and marked).
- `ToolAllowlist.MaximumEntries = 64`; each entry needs `function`, `writesFiles`, and a
  `maxCallsPerRun` between 1 and 1,000.
- Argument coercion in `ToolRunner.TryConvert` currently supports only `string`, `int`,
  `double`, and `bool`. It does **not** support `Guid`, `char`, enums, or arrays/lists.
- `MathFunctionDispatcher` registers only public static methods on its
  `DispatchSkillTypes` list whose parameter and return types are in
  `DispatchValueTypes` (or `double[]`/`int[]`). Optional, `ref`/`out`, generic, `void`,
  and `params` signatures are rejected.
- `CoreEngineService.ExpectedToolAllowlistSha256`, `tools/QualityGate/Runner.cs`, and
  `tools/QualityGate/Program.cs` pin the allowlist hash. Any allowlist edit breaks all
  three until updated.

The mutating dictionary APIs exist on `LRD_Core`, but no allowlisted skills class
exposes them. Section 2 inventories that surface.

---

## 2. Internal Dictionary API Inventory

### 2.1 Retrieve

`LRD_Core` already exposes read APIs that a tool layer can wrap:

- Symbols: `GetTrustedSymbolBox`, `GetUntrustedSymbolBox`,
  `GetTrustedSymbolChar`, `GetTrustedSymbolID`, `GetTrustedSymbolIDs`,
  `GetSymbolsByTrustedWordID`, `GetTrustedSymbolsBySenseID`,
  `GetTrustedWordsContainingSymbol`.
- Words: `GetTrustedWordBox`, `GetUntrustedWordBox`, `GetWordByGuid`,
  `GetTrustedWordsBySenseID`, `GetTrustedWordsByUsageID`,
  `GetTrustedSentencesContainingWord`.
- Sentences: `GetTrustedSentenceBox`, `GetUntrustedSentenceBox`,
  `GetTrustedSentencesBySenseID`, `GetWordsFromTrustedSentenceID`,
  `GetTrustedGroupsContainingSentence`.
- Text: `ReconstructWordText`, `ReconstructSentenceText`, `GetTextFromWordID`,
  `GetTextFromSentenceID`.
- Dependencies: `GetTrustedSenseBox`, `GetTrustedUsageBox`, `GetTrustedGroupBox`,
  `GetTrustedSourceBox`; `GetTrustedSenseIds`, `GetTrustedUsageIds`;
  `GetTrustedSourcesContainingGroup`.
- Enumeration: `GetUntrustedSymbolIds`, `GetUntrustedWordIds`,
  `GetUntrustedSentenceIds`, `GetTrustedTargetIds`, `GetTrustedNodeIds`,
  `GetUntrustedNodeIds`, `GetTrustedNodes`.

### 2.2 Add / Stage

Staging is the normal, reversible path. Boxes live in untrusted dictionaries until an
explicit trust call.

- Factories: `GetNewSymbolBox(char, Guid)`, `GetNewWordBox(List<Guid>, Guid, Guid,
  PartOfSpeech)`, `GetNewSentenceBox(List<Guid>, Guid, bool)`.
- Stage: `SetUntrustedSymbol`, `SetUntrustedWord`, `SetUntrustedSentence`,
  `SetUntrustedNode`.
- Text: `ConversationCodec.StageText(string, Guid?)` (internal, untrusted),
  `LRD_Core.StageRcAnswer` (untrusted, output-gated), and
  `LRD_Core.StageTrustedText(string)` (trusted via `RcTextSenseId`/`RcTextUsageId`).
- Trusted containers: `AddTrustedSense`, `AddTrustedUsage`, `AddTrustedGroup`,
  `AddTrustedSource`, `AddTrustedSymbol`, `AddTrustedWord`, `AddTrustedSentence`,
  `AddTrustedFunction`.
- Membership: `AddSentenceToTrustedGroup`, `AddGroupToTrustedSource`.

### 2.3 Edit

Editing is intentionally limited to untrusted boxes. Trusted identities are frozen.

- Symbol: `SetUntrustedSymbolSenseID`, `SetUntrustedSymbolChar`,
  `UpdateUntrustedSymbol`; box methods `SetSenseID`, `SetSymbolChar`.
- Word: `SetUntrustedWordSenseID`, `SetUntrustedWordSymbols`,
  `SetUntrustedWordUsageID`, `SetUntrustedWordPartOfSpeech`,
  `UpdateUntrustedWord`; box methods `SetSymbols`, `SetSenseID`, `SetUsageID`,
  `SetPartOfSpeech`.
- Sentence: `SetUntrustedSentenceSenseID`, `SetUntrustedSentenceWords`,
  `UpdateUntrustedSentence`; box methods `SetWords`, `SetSenseID`.
- Dependencies: `SenseBox` metric setters, leading/trailing word membership;
  `GroupBox.AddSentence`; `SourceBox.SetSourceName`, `AddGrouping`.
- Removal/rollback: `RemoveUntrustedSymbol`, `RemoveUntrustedWord`,
  `RemoveUntrustedSentence`, `RemoveUntrustedNode`,
  `RemoveUntrustedFunction`.

### 2.4 Trust

- `ConvertUntrustedSymbolToTrusted`, `ConvertUntrustedWordToTrusted`,
  `ConvertUntrustedSentenceToTrusted`, `ConvertUntrustedSentenceSubgraphToTrusted`,
  `ConvertUntrustedFunctionToTrusted`,
  `ResolveOrPromoteUntrustedSentenceAndAddToTrustedGroup`.
- Trust is append-only. `FreezeIdentity()` makes a trusted identity immutable.
- Dependency rules enforced by `CanTrustWord`, `CanTrustSentence`, `HasTrustedSense`,
  and the `AddTrusted*` guards:
  - A symbol needs a complete `(char, sense)` identity and a trusted sense.
  - A word needs complete `(symbols, sense, usage, part-of-speech)` identity; all
    symbols, the sense, and the usage must be trusted. `PartOfSpeech.Unknown` cannot
    be trusted.
  - A sentence needs a complete `(words, sense)` identity; all words and the sense
    must be trusted.
  - A group needs every member sentence trusted. A source needs every member group
    trusted.

### 2.5 Rules a tool layer must preserve

- Structural links (`HasSense`, `HasUsage`, `Contains*`, `LeadingWord`,
  `TrailingWord`) are derived from membership. Never create or edit them through
  semantic-link APIs.
- Untrusted identities are editable; trusted identities are frozen and append-only.
- Multi-object mutations must use `GraphSynchronization` and the existing
  `BeginReasoningWriteBatch()` / `BeginReasoningTransaction()` /
  `SuspendPresentationRecalculation()` patterns so presentation recalculation runs
  once and a failed write leaves no partial state.
- `MathFunctionDispatcher` functions must remain deterministic or carry
  `[FunctionCapability(isDeterministic: false)]`; non-deterministic results cannot
  become trusted `FunctionBox` results. Dictionary reads and writes are
  non-deterministic and must carry the attribute.
- The output gate must run before model-authored text becomes trusted.

---

## 3. Why a Raw 1:1 Mapping Is Not Acceptable

Exposing every `LRD_Core` method directly would be wrong for four reasons:

1. **Signature mismatch.** `ToolRunner` cannot pass `Guid`, `char`, enums,
   `List<Guid>`, or optional/default arguments today. `MathFunctionDispatcher` also
   rejects `List<Guid>`, enums, and optional parameters. A direct `AddTrustedWord`
   wrapper cannot be registered or invoked as-is.
2. **Trust escalation.** A model could invent text and immediately trust it into
   permanent memory, contradicting the project's "permanent knowledge is protected"
   rule. Trust must be a distinct, explicit, audited action, not a side effect of
   "add".
3. **Dependency ordering.** Trusting a word with an untrusted sense, usage, or symbol
   fails. A raw API returns a bare `false`; the model needs a diagnostic that names
   the missing dependency.
4. **Blast radius.** A 64-entry allowlist and an 8-call turn budget are the only
   brakes. Bulk text, recursive subgraph promotion, group/source assembly, and
   deletion need quotas and staged-only defaults.

---

## 4. Proposed Tool Surface

Add one new skills class: `OPEN-LRD/Skills/DictionarySkills.cs` (`public static`,
`OPEN_LRD.Skills` namespace), registered by adding `typeof(DictionarySkills)` to
`MathFunctionDispatcher.DispatchSkillTypes`. All functions return short, bounded,
human-readable strings so `ToolRunner` behavior stays unchanged. IDs are passed as
GUID strings. ID lists are passed as comma- or semicolon-separated strings in v1 (see
decision D3). `PartOfSpeech` is passed as its enum name, case-insensitive.

### 4.1 Tier R: Read (safe, always eligible)

| Registry key | Underlying call | Notes |
|---|---|---|
| `DictionarySkills.GetSymbol` | `GetTrustedSymbolBox` then `GetUntrustedSymbolBox` | `id, char, sense, trusted/staged, reconstructed text` |
| `DictionarySkills.GetWord` | `GetWordByGuid` | `id, sense, usage, pos, symbols, text, trust state` |
| `DictionarySkills.GetSentence` | `GetTrustedSentenceBox` then `GetUntrustedSentenceBox` | `id, sense, words, text, trust state` |
| `DictionarySkills.GetSense` | `GetTrustedSenseBox` | counts and membership summaries |
| `DictionarySkills.GetUsage` | `GetTrustedUsageBox` | sentence count, definition count |
| `DictionarySkills.GetGroup` | `GetTrustedGroupBox` | name, sentence count, sentence IDs |
| `DictionarySkills.ListSymbolsBySense` | `GetTrustedSymbolsBySenseID` + untrusted scan | bounded |
| `DictionarySkills.ListWordsBySense` | `GetTrustedWordsBySenseID` + untrusted scan | bounded |
| `DictionarySkills.ListSentencesBySense` | `GetTrustedSentencesBySenseID` + untrusted scan | bounded |
| `DictionarySkills.ListWordsByUsage` | `GetTrustedWordsByUsageID` | bounded |
| `DictionarySkills.ListSentenceWords` | `GetWordsFromTrustedSentenceID` | bounded |
| `DictionarySkills.ReconstructText` | `ReconstructSentenceText` | output-gated? read only, so no |

`KnowledgeRetriever`-backed `SearchSentences`/`SearchGraphNodes` remain the preferred
fuzzy search. The new read functions add exact-ID and membership inspection.

### 4.2 Tier S: Stage / Add (untrusted, opt-in)

| Registry key | Underlying call | Notes |
|---|---|---|
| `DictionarySkills.StageSymbol` | `GetNewSymbolBox`, `SetUntrustedSymbol` | creates or returns existing trusted/staged identity |
| `DictionarySkills.StageWord` | `GetNewWordBox`, `SetUntrustedWord` | requires existing symbol IDs; `pos` required |
| `DictionarySkills.StageSentence` | `GetNewSentenceBox`, `SetUntrustedSentence` | requires existing word IDs |
| `DictionarySkills.StageText` | `ConversationCodec.StageText` | tokenizes text into untrusted symbol/word/sentence; output-gated |
| `DictionarySkills.StageSense` | `new SenseBox`, `AddTrustedSense` | **trusted immediately**: separate opt-in (see D4) |
| `DictionarySkills.CreateUsage` | `new UsageBox`, `AddTrustedUsage` | **trusted immediately**: separate opt-in |
| `DictionarySkills.AddSentenceToGroup` | `AddSentenceToTrustedGroup` | append-only |
| `DictionarySkills.AddGroupToSource` | `AddGroupToTrustedSource` | append-only |

### 4.3 Tier E: Edit / Remove (staged only)

| Registry key | Underlying call |
|---|---|
| `DictionarySkills.EditSymbolSense` | `UpdateUntrustedSymbol` |
| `DictionarySkills.EditWordIdentity` | `UpdateUntrustedWord` |
| `DictionarySkills.EditWordSymbols` | `SetUntrustedWordSymbols` |
| `DictionarySkills.EditWordUsage` | `SetUntrustedWordUsageID` |
| `DictionarySkills.EditWordPartOfSpeech` | `SetUntrustedWordPartOfSpeech` |
| `DictionarySkills.EditSentenceSense` | `UpdateUntrustedSentence` |
| `DictionarySkills.EditSentenceWords` | `SetUntrustedSentenceWords` |
| `DictionarySkills.RemoveStaged` | `RemoveUntrustedSymbol` / `Word` / `Sentence` |

Editing a trusted ID returns an error result that states the identity is frozen and
append-only. It never silently creates a new staged copy.

### 4.4 Tier T: Trust (explicit, audited, approval-gated)

| Registry key | Underlying call |
|---|---|
| `DictionarySkills.TrustSymbol` | `ConvertUntrustedSymbolToTrusted` |
| `DictionarySkills.TrustWord` | `ConvertUntrustedWordToTrusted` |
| `DictionarySkills.TrustSentence` | `ConvertUntrustedSentenceToTrusted` |
| `DictionarySkills.TrustSentenceSubgraph` | `ConvertUntrustedSentenceSubgraphToTrusted` |
| `DictionarySkills.TrustText` | `LRD_Core.StageTrustedText` (deferred; see D6) |

Every trust function must:

1. Run the output gate over any text being promoted.
2. Verify every dependency and return the missing set instead of a bare `false`.
3. Require the approval policy in `DictionaryToolPolicy` (Section 5). In the integrated
   trust path the decision is produced by `ConsensusEvaluator` (two distinct model
   families) and/or the Desktop operator confirmation, never by the local model itself.
4. Emit an audit record: tool key, argument hash, result, new trusted IDs, timestamp,
   and run/session ID.
5. Be idempotent: trusting an already-trusted identity reports `already-trusted` and
   changes nothing.

### 4.5 Deliberately out of scope

- Creating or editing semantic `NodeLink` edges (use existing reasoning/link APIs).
- `Node` label/alias/metadata editing; `FunctionBox` trust; checkpoint or store
  operations.
- Bulk import or GCIDE re-ingestion from a tool call.
- Deleting trusted identities.

---

## 5. Safety and Trust Policy

### 5.1 Three capability tiers

Add `DictionaryToolEffect { Read, Stage, Trust }` metadata to the tool layer. The
policy is fail-closed:

- **Read** works whenever knowledge tools are enabled.
- **Stage/Edit** require `EnableDictionaryStageTools = true` (Desktop option; default
  false). In headless `QualityGate` runs, default false unless a manifest opts in.
- **Trust** requires `EnableDictionaryTrustTools = true` **and** an
  `IDictionaryTrustApproval` implementation. In the Desktop that is a modal
  confirmation listing the exact text and dependency IDs. In headless runs the
  approval sink is absent, so trust calls are refused. A tool cannot self-approve.

Recommended plumbing: a `DictionaryToolPolicy` resolved by
`CoreEngineService.LoadKnowledgeTools()` and supplied to `ToolRunner`. If adding a
constructor parameter is undesirable, use an ambient `AsyncLocal`/static guard set for
the run; a missing guard means deny. Do not rely on prompt instructions for safety.

In the integrated **Trust Path** (`CurrentPlan_2.md` Step 9), the approval sink is
backed by `TrustPromotionService`:

1. snapshot the staged candidate and trusted context synchronously;
2. run the deterministic dependency/output-gate pre-check;
3. call `ConsensusEvaluator` with two distinct model families outside the graph lock
   (or prompt the Desktop operator when consensus is disabled);
4. commit under `GraphSynchronization.Execute` only when the result is
   `PROMOTE_ELIGIBLE`, re-checking the candidate's definition hash;
5. write a `TrustPromotionRecord` and return the outcome.

Missing key, timeout, malformed JSON, cancellation, a direct conflict, or a score below
0.80 returns `UNCERTAIN`/`RETAIN_UNTRUSTED`; the candidate stays staged.

### 5.2 Quotas

- Trust calls: at most 10 per run and 1 per turn.
- Stage calls: at most 50 per run.
- Edit/remove: at most 50 per run.
- `StageText`/`TrustText` text: at most 4,096 characters per call (align with
  `ToolRunner.MaximumResultChars` and the output-gate payload budget).
- List results: at most 16 items per call.
- Reject empty IDs, `Guid.Empty`, duplicate IDs, unknown enum names, and ID lists over
  64 entries with a clear error result.

### 5.3 Audit and observability

Add `DictionaryToolAudit` (in-memory ring buffer plus an optional append-only line in
the existing `.logs` directory, matching the visualizer exception log). Record before
and after state:

```
{ runId, turn, tool, argsHash, effect, ok, trustedIdsAdded, stagedIdsAdded,
  removedIds, message, timestampUtc }
```

Never log full definitions or text unless a diagnostic flag is set.

### 5.4 Untrusted input

All tool arguments are model output and therefore untrusted. Treat them as data only:
parse IDs strictly, never evaluate expressions, never treat a string as a path, and
never allow a tool name to choose a type or method by reflection. The existing
`ToolRunner` name-to-registry lookup already avoids arbitrary reflection; keep it.

---

## 6. Runtime Changes Required

### 6.1 Argument coercion (`ToolRunner.TryConvert`)

Extend, without weakening exact-match rules:

| Target | Accepted JSON | Rule |
|---|---|---|
| `Guid` | string | `Guid.TryParse`, reject `Guid.Empty` |
| `char` | string | exactly one UTF-16 code unit; reject empty/longer |
| enum | string | `Enum.TryParse(..., ignoreCase: true)`, require `Enum.IsDefined` |
| `double[]` / `int[]` | array | existing exact numeric conversion |
| `string[]` | array of strings | for future list parameters |

`List<Guid>` stays encoded as a delimited string in v1 because
`MathFunctionDispatcher.IsSupportedDispatchType` rejects it. Alternatively, extend
`DispatchValueTypes` with `Guid[]` and make list parameters `Guid[]`; that is a larger
change with persistence and hashing implications and is **not** recommended for v1.

### 6.2 Registry discovery

- Add `typeof(DictionarySkills)` to `DispatchSkillTypes`.
- Keep every function `public static` with explicit, non-optional parameters and a
  `string` return.
- Mark each with `[FunctionCapability(isDeterministic: false)]` so it is excluded from
  trusted `FunctionBox` promotion and from the scalar expression allowlist.
- Confirm `GetDiscoveryDiagnostics()` does not list any intended `DictionarySkills`
  method as unsupported. Add a smoke check for this.

### 6.3 Allowlist schema

Prefer schema version 2:

```json
{
  "version": 2,
  "tools": [
    { "function": "DictionarySkills.GetWord", "effect": "read", "writesFiles": false, "maxCallsPerRun": 50 },
    { "function": "DictionarySkills.StageSentence", "effect": "stage", "writesFiles": false, "maxCallsPerRun": 20 },
    { "function": "DictionarySkills.TrustSentence", "effect": "trust", "writesFiles": false, "maxCallsPerRun": 10 }
  ]
}
```

Keep version 1 readable. Unknown fields remain rejected. `ToolAllowEntry` gains an
`Effect` property; `ToolRunner` enforces it against `DictionaryToolPolicy`. If schema
versioning is deferred, ship a separate hash-pinned `dictionary-tool-policy.json` with
the same strict-load pattern. Either way, update all pinned SHA-256 constants:
`OPEN-LRD.Desktop/Services/CoreEngineService.cs`,
`tools/QualityGate/Runner.cs`, and `tools/QualityGate/Program.cs`. The QualityGate
manifest already publishes `ToolAllowlistSha256`; add a policy hash if a second file is
introduced.

### 6.4 Prompt text

Update `PromptTemplates.ToolInstruction` to list the enabled tiers only. Do not
advertise trust tools when the policy is off; advertise a compact example for stage and
read. Keep the instruction under the existing token budgets.

### 6.5 Desktop options

Add to the RC/direct-prompt options DTO and ViewModel:

- `EnableDictionaryStageTools` (default false).
- `EnableDictionaryTrustTools` (default false), disabled unless stage is on.
- Confirmation dialog for trust calls, showing reconstructed text and dependency IDs.

The existing `EnableKnowledgeTools` remains the master switch for all tool use.

---

## 7. Tests

Add `OPEN-LRD.SmokeTests/DictionaryToolTests.cs` and register it in `Program.cs`.
Add every new `OPEN-LRD/` source file to the explicit `<Compile Include>` list in
`OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj`.

### 7.1 Unit and smoke coverage

1. **Registry:** `DictionarySkills.*` keys are discoverable; unsupported signatures are
   absent; no duplicate keys; all intended methods carry the non-deterministic
   attribute.
2. **Argument conversion:** `Guid`, `char`, enum, delimited ID list, and invalid values
   (empty GUID, multi-character char, unknown enum, oversized list).
3. **Read:** trusted and staged lookups; missing IDs return `null`/empty text; result
   length is bounded; list functions cap at 16.
4. **Stage:** create symbol, word, and sentence; reuse of existing trusted identity;
   repeated staging is idempotent; unknown dependency IDs are refused.
5. **Edit:** all staged edit entry points; editing trusted IDs is refused; duplicate
   identity conflict is refused; invalid word/sentence sequences are refused.
6. **Trust dependencies:** word trust fails with clear missing symbol/sense/usage
   diagnostics; sentence trust fails with missing words/sense; successful trust freezes
   the identity and creates the canonical trusted node; structural links exist and are
   derived.
7. **Trust policy:** without approval, trust is refused and graph state is unchanged;
   with approval, it succeeds; approval cannot be supplied by the model; audit record
   is written.
8. **Remove:** removing staged entries cleans indices and nodes; removing trusted IDs is
   refused.
9. **Text:** `StageText` produces an untrusted sentence and is idempotent; `TrustText`
   (if enabled) is output-gated and idempotent; oversized text is refused.
10. **Atomicity:** an injected failure mid-batch leaves no partial staged or trusted
    state.
11. **Quotas:** per-run and per-turn limits; 8-call turn cap; result truncation.
12. **Allowlist:** version 1 and 2 load; effect values are enforced; missing effect is
    rejected in v2; hash mismatch fails closed.
13. **Decoder integration:** a scripted `RcDecoder` emits a read call and a stage call
    and receives both results; a trust call without approval returns an error result.
14. **Desktop:** stage/trust toggles default off; off means the tools are not loaded;
    the trust confirmation is required; hash constants match the shipped file.

### 7.2 Verification commands

```text
dotnet build OPEN-LRD.slnx
dotnet run --project OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj
dotnet run --project OPEN-LRD.Desktop/Tests/OPEN-LRD.Desktop.Tests.csproj
```

Run the QualityGate build separately after changing the allowlist hash. Report the
printed pass count rather than hard-coding totals.

---

## 8. Implementation Phases

### Phase 0: Decisions and sign-off

Resolve Section 10. No code until D1-D6 are accepted.

### Phase 1: Pipeline plumbing

- Extend `ToolRunner.TryConvert` for `Guid`, `char`, enums, and string lists.
- Add `DictionarySkills` to `DispatchSkillTypes`; verify discovery.
- Add `DictionaryToolEffect` metadata and effect enforcement in `ToolRunner`.
- Add `DictionaryToolPolicy` and fail-closed defaults.
- Tests 1, 2, 11, 12.

### Phase 2: Read-only tools

- Implement Tier R.
- Add allowlist entries, update prompt text, and update hash pins.
- Tests 3, 14 (read-only case).

### Phase 3: Stage and edit tools

- Implement Tier S (except sense/usage creation) and Tier E.
- Run the output gate over `StageText` input before staging; gate any model-authored
  text before it can later be trusted.
- Add batch/transaction wrapping and audit records.
- Add Desktop stage toggle.
- Tests 4, 5, 8, 10.

### Phase 4: Trust tools

- Implement Tier T with dependency diagnostics, output gating, approval sink, and
  quotas.
- Add Desktop trust toggle and confirmation dialog; absence of approval denies in
  headless runs.
- Tests 6, 7, 9, 13.

### Phase 5: Documentation and release

- Update `ReadMe.md` (sections 8b and 12), `CurrentPlan_2.md`, and this plan's status.
- Record the allowlist/policy hashes in the QualityGate manifest.
- Run full builds, smoke suite, Desktop tests, and a manual RC tool run.

---

## 9. Expected Files

Added:

- `OPEN-LRD/Skills/DictionarySkills.cs`
- `OPEN-LRD/Skills/DictionaryToolPolicy.cs`
- `OPEN-LRD/Skills/DictionaryToolAudit.cs` (or a small internal audit sink)
- `OPEN-LRD.SmokeTests/DictionaryToolTests.cs`
- `AdditionalTools.md`

Modified:

- `OPEN-LRD/Skills/MathFunctionDispatcher.cs`
- `OPEN-LRD/Skills/ToolAllowlist.cs` (only if schema v2 is accepted)
- `OPEN-LRD/Reasoning/Tools/ToolRunner.cs`
- `OPEN-LRD/Config/tool-allowlist.json`
- `OPEN-LRD/Config/dictionary-tool-policy.json` (only if a separate policy file is
  accepted)
- `OPEN-LRD/Reasoning/PromptTemplates.cs`
- `OPEN-LRD.Desktop/Services/CoreEngineService.cs`
- `OPEN-LRD.Desktop/Models/EngineModels.cs`
- `OPEN-LRD.Desktop/ViewModels/Workbench/RcReasoningViewModel.cs` and/or
  `DirectPromptViewModel.cs`
- `tools/QualityGate/Runner.cs`
- `tools/QualityGate/Program.cs`
- `OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj`
- `OPEN-LRD.SmokeTests/Program.cs`
- `ReadMe.md`
- `CurrentPlan_2.md`

---

## 10. Decisions to Ratify

The sign-off table is now **Section G of `CurrentPlan_2.md`** (IDs T1-T12). The
dictionary-tool rows below map to T1-T8; T9-T12 add the consensus gate, network
ordering, credential storage, and failure policy. Keep this table only as the detailed
rationale and record any accepted outcome in `CurrentPlan_2.md`.

| ID | Decision | Recommended answer |
|---|---|---|
| D1 | One broad dictionary tool or many small typed tools? | Many small, typed tools. Keeps strict argument checks and clear per-tool limits. |
| D2 | Should "add" trust automatically? | No. Add/stage is untrusted; trust is a separate tier. |
| D3 | How are ID lists encoded? | Delimited string (`a,b,c`) in v1 because `List<Guid>`/`Guid[]` are not dispatchable. Extend the registry later if needed. |
| D4 | Can the AI create senses/usages? | Not in v1. It must use existing trusted sense/usage IDs discovered through read tools. Revisit with a separate approval-gated capability. |
| D5 | Where does trust approval live? | Desktop modal plus an `IDictionaryTrustApproval` injected per run; headless defaults to deny. |
| D6 | Is `TrustText` (bulk trusted text) allowed? | Defer to a later phase. v1 trusts existing staged sentence subgraphs only, one sentence at a time. |
| D7 | Allowlist schema v2 with `effect`, or a separate policy file? | Prefer v2 `effect` in `tool-allowlist.json`; it keeps one hash-pinned artifact and one loader. |
| D8 | Should the AI be allowed to delete staged dictionary entries? | Yes, Tier E, staged only, with a per-run quota. Trusted deletion stays out of scope. |

---

## 11. Acceptance Criteria

- The AI can retrieve, add, edit, remove staged, and explicitly trust symbols, words,
  and sentences through allowlisted tools.
- Trusted identities remain append-only and immutable; editing a trusted ID returns an
  explicit refusal and mutates nothing.
- Trust calls require dependency completeness, an output-gate pass for text, and an
  out-of-band approval sink; headless runs cannot self-approve.
- All mutating calls are atomic: a failure leaves no partial staged or trusted state and
  no derived structural-link inconsistency.
- Every write is audited with tool key, argument hash, effect, outcome, and IDs.
- Read tools default on; stage/edit and trust default off and are controlled by Desktop
  options. Prompt text advertises only enabled tiers.
- The allowlist and any policy file remain fail-closed, hash-verified, and under the
  64-entry/1,000-call limits. Every pinned hash is updated together.
- Existing 15 tools, knowledge retrieval, RC decoding, sim tools, and trusted-only
  behavior continue to pass unchanged.
- Full solution and test builds have zero warnings and zero errors; the smoke and
  Desktop suites report all checks passing.

---

## 12. Non-Goals

- Free-form graph editing beyond dictionary boxes.
- Editing or deleting trusted identities.
- Creating semantic links from tools.
- Bulk GCIDE import or checkpoint/store administration from tools.
- Training, LoRA, model, or simulation changes.
- Changing the append-only trust model or the structural-link derivation rules.
