# Babel observer: C# / .NET 10 implementation plan

## Research question and delivery order

Can temporary habituation, boredom and renewed interest produce organized exploration in an organism with limited attention and persistent experience? Compare that behavior to random action selection. Later test habitual preferences and sequence frequency separately. Repetition alone does not demonstrate learning, understanding or truth. A negative result is useful.

Build M0–M7 first. Stop for a reproducibility and calibration review before enabling M8–M9. M10 runs both the initial and extended comparisons. Each milestone includes a verification gate. The observer gets mechanical operations, not predefined semantic relationships, pattern rewards, dictionaries, embeddings, task solutions or access to researcher metrics. Never execute library text as code.

## M0 — Scaffold, configuration and replay contract

1. Create standalone `ObserverExperiment/Babel` and `ObserverExperiment/Babel.Tests` console projects targeting `net10.0`. Leave `OPEN-LRD.slnx` alone. Only the tests reference Babel, via ProjectReference and InternalsVisibleTo. No OPEN-LRD code, external packages, unsafe code or runtime network access. Enable nullable, warnings as errors and documentation generation; document public APIs with XML summaries.
2. Organize Babel into `Configuration`, `Library`, `Information`, `Environment`, `Actions`, `Organism`, `Simulation`, `Research` and a thin `Program.cs`. Keep simulation headless. Tests use a fixed `RunAll` console runner with named failures, printed pass count and nonzero exit on failure.
3. Bind the following defaults via System.Text.Json. Apply defaults, JSON, then explicit CLI overrides. Reject unknown fields and invalid combinations before creating any run files. Save the effective configuration, variant flags, code revision, platform, runtime, sampler and format versions.

```json
{
  "seed": 1, "variant": "C", "runCycles": 100000,
  "alphabet": "ABC", "profile": "uniformLength", "minLength": 1, "maxLength": 8,
  "lengthPersistence": 0.5, "maxReadLength": 64, "maxAddressBits": 4096,
  "libraryCacheCapacity": 4096, "workingSlots": 8, "maxSlotElements": 256,
  "symbolAttention": 64, "structuralAttention": 2048, "retrievalBudget": 32,
  "maxResolutionDepth": 64, "maxResolutionSteps": 4096, "fingerprintSymbols": 16,
  "maxCandidatesPerCycle": 128, "perKind": 4, "positionsPerSlot": 4,
  "initialStimulation": 0.5, "sensitivity": 0.12, "boredomRate": 0.12,
  "decayRate": 0.005, "habituationLearningRate": 0.35, "habituationRecoveryRate": 0.0005,
  "noveltyFloor": 0.05, "habitLearningRate": 0.1, "sequenceMinLength": 2, "sequenceMaxLength": 4,
  "dimensionWeights": {"operation": 0.35, "input": 0.20, "interaction": 0.25, "output": 0.20},
  "baseWeights": {}, "observeInternalState": false,
  "initialNotebookCapacity": 128, "historyPageSize": 1024,
  "checkpointInterval": 1000, "snapshotInterval": 10000, "exportDirectory": "runs"
}
```

Validate: unsigned 64-bit seed; positive checked counts, intervals and budgets; slots >= 2; alphabet has at least two unique non-surrogate UTF-16 characters in declared order. Require `0 <= minLength <= maxLength`, sampler ranks within address bit cap, bounded .NET allocations, `fingerprintSymbols <= symbolAttention`, `2 <= sequenceMinLength <= sequenceMaxLength <= 8`. Reject nonfinite numbers. Rates and initial stimulation in [0,1], novelty floor positive, four dimension weights positive, known action weights positive (missing = 1). Require total candidate cap >= enabled kinds times perKind. Allocation hints are not memory limits. Use checked `long` cycles and IDs, `BigInteger` library addresses and logical symbol positions/lengths, `int` only for bounded buffers and immediate element indices. Fail explicitly on overflow or unavailable storage.

### Randomness

Use versioned xoshiro256** with SplitMix64 initialization (unchecked ulong arithmetic). Separate streams for library draws, candidate addresses, operands/positions, continuation, operation and parameter selection. Seed each from SplitMix64(seed XOR stable numeric stream tag); persist tags and all four words per stream. No System.Random, randomized string hashes, dictionary iteration order, parallel reductions or diagnostic draws. Promise bitwise replay for the same build/runtime/platform; test portability separately.

```text
NextDouble = (NextUInt64() >> 11) / 2^53
Below(n): require n>0; return 0 if n=1
    draw unsigned bytes in fixed little-endian order; mask to bitLength(n-1)
    retry until candidate < n; return candidate
Pick(sortedItems, weights, stream):
    require nonempty and finite positive weights
    t = stream.NextDouble() * sequentialSum(weights)
    return first item whose cumulative weight > t, else last item
```

Gate: build with zero warnings, round-trip defaults, reject invalid inputs, freeze PRNG test vectors and check independent stream restoration. Use one continuation draw and two selection draws each cycle even for singleton groups. Variable sampling retries are local to their own streams. Divergent organisms need not consume identical operands.

## M1 — Virtual library and addressing

Order strings by length then alphabet rank. With `ABC`, indices 0, 1, 4, 5, 12, 13 map to empty, A, AA, AB, CC, AAA. Implement `LengthOf`, `CharAt`, `IndexOf`, `FirstIndexOfLength`, bounded `ReadWindow`. Keep enumeration internal to the environment.

```text
First(L) = (k^L - 1)/(k - 1)
IndexOf(value): rank=0; for c in value: rank=rank*k+checkedAlphabetRank(c)
    return First(value.Length)+rank
Decode(i): reject negative or over-budget address
    L=0; start=0; size=1
    while i >= start+size: start+=size; size*=k; L++
    return L, i-start
CharAt(i,p): (L,r)=Decode(i); require 0<=p<L
    return alphabet[(r / k^(L-1-p)) mod k]
```

Use integer powers with checked bounded exponents. Cache decoded entries by index (LRU); charge identical logical costs on hit and miss. No uniform sampler exists over all finite strings. Default draws L uniformly from inclusive bounds then `First(L)+Below(k^L)`. Geometric profile starts at min and increments while below max and draw < persistence. With min 0 and persistence .5 half the draws are empty. Also support minimal (uniform 1–2), sequential (cycle through configured blocks), and increasing complexity (uniform up to `min + floor((max-min)*cycle/runCycles)` with cycles starting at 1). Record actual lengths. Directed reads use supplied addresses independently of sampling bounds; enforce resource caps. All reads retain source index, offset and extent.

Gate: 10,000 random round trips through 256-bit addresses, boundaries First(L) ± 1 for L=0..12 including rejection of -1, invalid symbols/positions, deterministic sampler bounds, independent check of digit extraction against iterative base conversion.

## M2 — Universal objects and time

Define distinct `readonly record struct` wrappers for ObjectId, RevisionId and EventId over long. Use immutable sequences of elements, copied on write. Assign IDs deterministically. Store origins separately from equality. `Create` returns ObjectId; `AppendRevision` returns RevisionId everywhere. Verify revision ownership. Use an abstract record for Element and separate derived records without an inherited fixed length property.

```text
Element = Symbol(c) | LibraryWindow(index,offset,length) | Live(object)
        | Revision(object,revision) | AsOf(object,cycle) | Frozen(valueId,cycle)
        | Slice(source,offset,length) | Event(eventId) | Field(recordId,index)
RevisionRecord = (id, object, commitCycle, immutableSequence, originatingEvent)
```

`Frozen` references immutable values under their original observation clock. Event records and fields expose ordinary sequences (M3). Whole Live follows growth and shrinkage. Revision selects stored structure; nested Live follows the caller's clock. AsOf pins the entire dependency view. Use newest revision committed at or before the clock, with one atomic action per cycle. Nested explicit clocks may move backward only; reject future targets, nonexistent objects and wrong-owner revisions. Validate on write and resolution. No mutation in resolver.

```text
Resolve(ref, clock, path, budget):
    charge steps and structural work before every visit, including empty nodes
    for AsOf or Frozen: require ref.clock <= clock; clock=ref.clock
    select explicit revision if specified and visible, else latest visible at clock
    key=(source kind, source ID, selected revision, clock)
    reject active-path repeat or depth overflow; push key
    expand children lazily under clock; pop key in finally
    charge one symbol before yielding each literal or library character
```

Use shared budgets across cursors. A bounded slice selects `[offset,offset+length)` of the source at resolution time; return InvalidRange if source shrinks below it, never silently shorten. Validate range before exposing successful result. Do not confuse immediate `ElementCount` with resolved `SymbolCount`. For `[Live(A),Live(B)]` holding ABC and DEF, these are 2 and 6. Length traversal can fail. Cache lengths only for immutable contexts with equivalent budget accounting.

```text
Locate(sequence,p,clock): reject p<0
    for each immediate element e at index j:
        n=MeasuredLength(e,clock) or propagate failure
        if p<n: return (j,p)
        p-=n
    return OutOfRange
```

Structural equality compares ordered immediate descriptors exactly. For resolved equality advance two lazy cursors in lockstep. Each step returns Symbol, End or Error. Check errors FIRST: return Undetermined(reason) on exhaustion, bad range, cycle, missing target or depth failure. Only two clean Ends mean Equal. One clean End against a symbol or unequal symbols means Different. Keep first differing position. No partial materialization on error.

Gate: A=ABC, B=[Live(A)] at cycle 1 (prepare fixture at cycle 0 if needed); grow A to ABCDEF then shrink to X. Check B follows both changes, AsOf(B,1) stays ABC, explicit B revision follows current A, fixed three-symbol slice fails after shrink. Test nested snapshots, foreign revisions, self-cycle, shared DAG, deep empty trees, exact-budget end, simultaneous cursor failure and identical text with different structure.

## M3 — Working space, notebook and recallable history

Start empty at cycle 0. Slots hold immutable sequences plus stable binding generations incremented on replacement. Use lowest free destination. Notebook revisions are selective, history automatic. Keep every event recoverable in append-only pages with a durable immutable value store, including values never written to the notebook. Summaries and fingerprints are indexes only.

```text
Event(t) = [cycle, action, parameters, preInputs, outputs, slotChanges,
            notebookChanges, status, costs, internalBefore, internalAfter]
preInputs = frozen bindings at t-1; outputs = frozen bindings at t
slotChanges = tuples(slot, oldGeneration, oldValue, newGeneration, newValue)
notebookChanges = tuples(object, priorRevision?, newRevision)
```

Encode fields in fixed documented order. Lists are sequences of field references; leaf metadata uses canonical invariant text (decimal IDs, round-trip doubles, stable action tags) with typed provenance retained for address reuse. Selecting an input field returns its frozen value, not a printed ID. Keep event links backward only. Recall copies a handle to an earlier committed event; opening and selecting fields uses normal attention. The observer may copy, split, compare and reuse retrieved values, never overwrite source records. Store internal state in the research trace always; omit internal fields from observer-facing event views when introspection is off. When enabled expose stimulation before/after and prior action, not experiment scores. Treat this as a separate intervention.

Gate: read an unsaved value, release it, recall its event, select output, reopen it, compare and create a notebook object. Repeat after revision changes and process restart. Verify gap-free IDs and no current/future recall or mutable aliasing.

## M4 — Executor and resource accounting

One chosen primitive per cycle. Inputs must be occupied; an action producing a new slot needs a free destination unless explicitly in-place. Reject known-invalid proposals before selection. Runtime resolution failures remain recorded experiences. Stage changes, check all limits, then commit together or leave slots and notebook untouched. Consumed budgets and failed attempts remain in history.

| Kind | Domain and effect |
|---|---|
| SampleLibrary | Draw only after selection; put bounded window in free slot. |
| ReadLibrary | Use known or supplied index, neighbor ±1 or prior offset; validate index and offset; read up to maxReadLength. |
| ReadLibraryRange | Consecutive positive count limited by free slots and retrieval budget; one window each. |
| Copy / Release | Duplicate binding into free slot / clear occupied slot. |
| Inspect | Return address, descriptor, immediate count or measured symbol count as ordinary field in free slot. |
| SelectElement / SelectSymbol | Immediate index returns one descriptor intact; symbol position yields one resolved symbol in free slot. |
| Combine | Append ordered immediate descriptors, including possible self-pair, into free slot if within cap. |
| DivideElements / DivideSymbols | Interior split only; replace source with left and put right in free slot. For symbols use bounded slices over frozen input. |
| CompareStructure / CompareContent | Compare two slots; record status and mismatch position in accessible event. |
| Materialize | Resolve completely to literals in place only when attention and element cap suffice. |
| Create / Modify | Copy slot into new notebook object / append revision to existing object; expose resulting address via event. |
| Open | Select Live, Revision or AsOf for a valid target; put reference in free slot. |
| Expand | Open one structural level of a record or reference into free slot, preserving pinned child clocks. |
| Recall / RecallRange | Earlier event or consecutive range of earlier event handles into free slot; bound count by retrieval and element caps. |
| ObserveInternalState | Only when enabled; return visible state in free slot. |
| Wait | Always available; no external effect. |

Generate direct target parameters from accessible addresses, catalog samples and valid nearby indices. Catalog access returns handles only; sample dense IDs by ordinal without scanning storage. Recall and notebook access remain possible after every slot has been released. Do not invent semantic query operators.

Reset budgets once per cycle. Charge one structural unit per descriptor examined/copied or candidate constructed, one retrieval per logical store fetch, one resolution step per traversal or cursor advance, one symbol per resolved symbol, including output sampling. Reserve at most half structural/retrieval resources for proposals; use bounded metadata only there. Pre-index immediate descriptors on creation; charge construction, avoid free rescans. Unknown lengths permit speculative positional attempts; record failure if invalid. Bound candidate generation attempts even on duplicates. Never let instrumentation or cache layout change costs. Hard capacity failures abort the experiment explicitly rather than discarding memory.

Gate: exercise every action, full and empty workspace, invalid splits, equal split/recombine contents, directed address revisit, revision creation, stale slice rejection, failed atomic writes and all budget limits. A billion-symbol reference must not grant free access to its contents.

## M5 — Proposal generation and controls

```text
Generate(state):
    reserve Wait and feasible recovery actions (Release or SampleLibrary)
    visit enabled kinds in deterministic rotating order
    sample bounded distinct operand tuples from stable ordered domains
    for positions include valid boundaries then sample interior up to positionsPerSlot
    enforce M4 preconditions, proposal budgets, perKind and total caps
    deduplicate then sort by stable kind tag, slots, mode, target, position
```

Use at most `4*perKind` attempts per kind. Include self-combination. Do not resolve unchosen outputs. Candidate visibility must not depend on motivation flags. Keep one operation from dominating simply because it has more parameters.

| Variant | Operation prior | Habituation | Stimulation | Habits | Sequences |
|---|---|---|---|---|---|
| A0 | Uniform | off | off | off | off |
| A1 | Configured | off | off | off | off |
| B | Configured | on | off | off | off |
| C | Configured | on | on | off | off |
| D | Configured | on | on | on | off |
| E | Configured | on | on | on | on |

With empty baseWeights A0 and A1 are identical by design. For prior experiments preregister overrides and use them unchanged from A1 through E. Test uniform-over-candidates only as a separately labeled diagnostic.

## M6 — Boredom and renewed interest

### Signatures and habituation

Use domain-tagged, length-prefixed canonical keys. Keep raw identity available to Inspect, separate from structural shape (element kinds and lengths without allocated IDs) and observed content. For inputs use cached bounded observations from previous exposure, falling back to known shape. Do not refresh by resolving candidates. Interaction key = action kind, mode, ordered input features and relative position/extent parameters; exclude output, random draw, absolute event numbers and incidental storage IDs. Output keys use actual observed symbols up to fingerprintSymbols, completion marker and length if known. For comparison use outcome status; for a failed attempt use reason rather than fabricated content. No output dimension for Wait. Do not reward unique timestamps or allocated IDs. Log prefix truncation. A prefix match is only approximate familiarity. Verify canonical feature bytes on hash collision; never infer full equality from a digest.

```text
Peek(key,t):                         # read only
    if disabled or absent: return 1
    h = strength * exp(-recoveryRate*(t-lastEncounter))
    return 1-h
Commit(key,t):                       # executed experience only
    n=Peek(key,t)
    store strength=1-n+learningRate*n, lastEncounter=t, encounters+=1
```

Use habituationRecoveryRate and habituationLearningRate respectively. Compute all novelties before any Commit, then commit each distinct tagged key once. Input dimension = mean over present inputs. Omit absent dimensions and divide by sum of included weights. Operation always exists. Disabled habituation yields 1 and no records. Anticipated novelty uses operation, inputs and interaction only. Experienced novelty adds actual output when available. Use pre-action features for both calculations, even if a slot was overwritten. Output observation uses remaining budget; incomplete observation must not roll back a successful action.

### Selection and stimulation

```text
Select(candidates,S):
    u=continuationStream.NextDouble()
    if stimulation enabled and previous action exists:
        p=linearInterpolate([(0,.05),(.25,.20),(.5,.50),(.75,.80),(1,.95)], S)
        partition by same kind OR same surviving operand binding (slot,generation)
        choose continuing group if u<p else switching group; fallback if empty
    else use entire set
    for each remaining candidate c:
        q[c]=noveltyFloor + anticipatedNovelty(c) if habituation else 1
    for each represented kind k:
        w[k]=prior[k]*mean(q[c]*HabitFactor(c) for c of k)*SequenceBoost(k)
    k=Pick(kinds,w,operationStream)
    return Pick(candidatesOf(k), q*HabitFactor, parameterStream)

Update(S,N):
    if stimulation disabled: return S
    gain=sensitivity*N*(1-S)
    loss=(boredomRate*(1-N)+decayRate)*S
    return clamp(S+gain-loss,0,1)
```

Disabled factors equal 1. No jitter or unconditional decay. Default constant novelty .05, .5 and 1 should converge respectively to .048, .48 and .96. These are calibration checks, not predicted behavioral results. Test alternating familiar/unfamiliar blocks and log saturation before choosing final parameters.

### Integrated cycle

```text
for t = lastCommitted+1 through runCycles:
    reset budgets; capture pre-state and immutable input bindings
    action=Select(Generate(state),S); retain pre-action context keys
    result=StageAndValidate(action); observe bounded result
    N=experiencedNovelty(preKeys,result); nextS=Update(S,N)
    stage habituation commits, optional habit and sequence updates
    atomically persist changes, event, RNG state and next clock
    publish state including nextS, previous action and current bindings
    record research data; checkpoint at configured boundaries
```

Gate: unchosen proposals leave no memory; candidate score independent of future output; missing dimensions finite; duplicated inputs committed once; habituation decreases novelty and recovers with inactivity. Disabled stimulation stays fixed. On fixed synthetic groups of sizes 20 and 5 verify continuation near .50 at S=.5 across 10,000 trials (±.03); test endpoints and fallback. Test uniform kind selection with unequal parameter counts; default A0/A1 histories match.

## M7 — Persistence and research instrumentation

Use a versioned append-only paged log with atomic commit boundaries. Snapshot at a committed cycle via temporary file and atomic rename. Include effective config, schema and RNG versions, complete stream states, ID counters, slot generations and values, revision index, sampler cursor, cached observer features, internal state, all learning tables, recent actions, metrics windows, and the complete immutable value/history prefix or durable location, byte boundary and digest. Never truncate accessible history. Verify prefix before restore, reject corruption and fork into a new output directory. Rebuild performance-only caches. Crash recovery ignores uncommitted tails.

For reproducibility serialize events with fixed field order, little-endian fixed-width integers, length-prefixed unsigned big integers and UTF-8 strings, explicit null tags, IEEE double bits and sorted keys. Chain SHA-256 over prior digest (initially 32 zero bytes) plus length-prefixed canonical event. Exclude paths, wall clock and dashboard data. Compare uninterrupted 10,000 cycles against restore at 9,000 plus 1,000, including recall from before the snapshot. Repeat with dashboard/export toggled and cache capacity changed.

Write `runs/{profile}/{variant}/{seed}/` containing `genome.json`, `metadata.json`, full `history.bin` and referenced value pages, `snapshot.bin`, `metrics.csv`, `actions-sample.csv`, `summary.json`. Refuse accidental overwrite. Document stable CSV headers. Report every checkpointInterval and final partial window once. Console dashboard reads committed metrics only. Support pause, single-step, inspect and clone via headless engine APIs. No research code may spend observer budgets or affect decisions.

Record per window: action counts and entropy in bits, most frequent consecutive action-kind 5-gram share (NA if fewer than five), stimulation distribution and saturation, mean experienced novelty, switches when both groups available, unique interaction keys, sampled lengths, slot occupancy, attention and retrieval costs, failures by reason, notebook objects/revisions and recall success. Record repeated unchanged workspace runs and Wait/Release loops. Measure hierarchy via cycle-safe bounded traversal and report cap hits separately. Count distinct persistent objects used in successful later non-copy transformations on at least two different cycles; distinguish mere Open from functional reuse. Avoid repeated whole-history scans.

**Initial stop gate:** run A0/A1/B/C smoke trials. Inspect zero-output churn, stuck policies, novelty saturation, storage growth and reproducibility. Freeze settings before comparative runs. Record negative results. Do not silently tune against reporting seeds.

## M8 — Optional signed habits (D)

Use a pre-action context of kind, mode and ordered operand shapes, independent of outcome. Read without inserting during selection. After execution:

```text
preference += habitLearningRate*((nextS-S)-preference)
uses += 1
HabitFactor = 1 + .9*clamp(preference,-1,1)*min(1,uses/10)
```

Unseen or disabled = 1. Verify positive and negative deltas change preference in opposite directions, factors stay positive and disabling the mechanism reproduces C.

## M9 — Optional sequence frequency (E)

After selection, count every completed action-kind suffix of length 1 through sequenceMaxLength, including unigrams. For each length n from sequenceMinLength through maximum, consider the previous n-1 kinds as prefix when available. Denominator counts only prefixes with an observed successor.

```text
denom=sum(count(prefix+k) for all kinds k)
estimate=count(prefix+candidateKind)/denom if denom>0 else 0
SequenceBoost=1+mean(available estimates)  # 1 for empty set
```

Verify first bigram, overlapping prefixes, unseen suffixes and disabled equivalence to D. Measure repetitive unproductive loops separately. This is frequency reinforcement, not procedure discovery. A later isolated arm may select a past event, substitute current input bindings, validate and repeat its primitive, then progressively test reusable parameterized sequences. Never supply reversal or another target procedure to the organism.

## M10 — Experiment protocol and handoff

Implement `run`, `resume`, `matrix` and `analyze` in the Babel CLI. Resume takes additional cycles and preserves the original scheduler horizon; extending beyond it clamps progression at maxLength and is labeled an extension. Include README with flags, limits, biases and file schema.

```powershell
dotnet build ObserverExperiment/Babel.Tests/Babel.Tests.csproj -c Release
dotnet run -c Release --project ObserverExperiment/Babel.Tests
dotnet run -c Release --project ObserverExperiment/Babel -- run --variant C --seed 1 --cycles 10000 --export runs
dotnet run -c Release --project ObserverExperiment/Babel -- resume --snapshot runs/uniformLength/C/1/snapshot.bin --additional 1000 --export forks
dotnet run -c Release --project ObserverExperiment/Babel -- matrix --variants A0,A1,B,C --seeds 1..10 --cycles 100000 --export initial
dotnet run -c Release --project ObserverExperiment/Babel -- analyze --runs initial
```

1. Use disjoint pilot seeds (e.g. 101–105) to calibrate budgets and boredom. Estimate disk usage before long runs. Use identical profiles and limits within each comparison. Toggle introspection separately. Extend matrix through D/E only after gates pass.
2. Freeze seeds 1–10, 100,000 cycles for initial runs, 1,000,000 for confirmation if feasible. Record any deviations and incomplete runs. Primary measures: eligible switching rate, functional reuse per 1,000 cycles, repeated 5-gram share and action entropy. Treat hierarchy, novelty and raw breadth as descriptive.
3. Analyze every seed, paired differences between adjacent variants, mean, sample SD, range and missing denominators. Seeds, not cycles, are replicates. Report collapse and failures alongside successes. Never choose only the best run.
4. Optional external probes: fork identical saved states, expose matched unfamiliar inputs with permuted symbols, compare operations to first equivalent transformation within a fixed horizon against fresh controls. Count timeouts separately. Repeat after intervening experience for retention. Test memory dependence with separately labeled access-disabled forks, preserving the archival record. Predeclare transformation, horizon and scoring; never feed success labels to selection. Differences in activity alone do not establish transfer.
5. Deliver code, effective configs, CLI README, test runner output with actual pass count, replay digests, artifact paths and report. Distinguish measured behavior from hypotheses. If any gate fails, report the failing seed and cycle before advancing.

## 11. Review findings and required clarifications

Recorded 2026-12-21 after a specification review. The earlier corrections (recall, notebook modification, live/historical references, structural versus content operations, complete history, error-safe comparison, separated anticipated/experienced novelty, corrected stimulation, independent RNG streams, signed habits, unigram recording and snapshot retention) remain part of the plan. The findings below are **open implementation requirements**. An implementing model must not resolve them silently; update this plan and its affected gates before relying on the corresponding behavior.

### Blocking findings

#### R1 — Observer-facing metadata has no defined representation

**Locations:** M2 element model; M3 event encoding; M4 `Inspect`, `ObserveInternalState`, and `ReadLibrary` parameter handling.

The element model defines only `Symbol`, `LibraryWindow`, `Live`, `Revision`, `AsOf`, `Frozen`, `Slice`, `Event`, and `Field`. Several operations must return or consume data outside that union: object/library addresses, descriptors, counts, measured symbol lengths, stimulation values, prior actions, and result statuses. M3 permits “canonical invariant text” for leaf metadata, including decimal IDs, round-trip doubles, and stable action tags, but does not say whether that text is visible to the observer or only internal serialization.

Showing that text would introduce decimal digits, punctuation, and English-like action names outside the library alphabet (for example `ABC`). The observer was intended to discover such notation rather than receive it. Keeping it internal leaves `Inspect` and `ObserveInternalState` without a legal observer-visible element type. It is also unclear how a raw `BigInteger` index is “supplied” to `ReadLibrary`, how “prior offset” is obtained, and how an inspected address becomes an action parameter.

**Required clarification:**

- Distinguish internal persistence serialization from observer-facing values.
- Define typed metadata elements, opaque tokens, or an explicitly declared metadata alphabet; state whether action names and decimal text are exposed.
- Define the representation and provenance of addresses, counts, doubles, descriptors, outcomes, and failure reasons.
- Define how existing window/catalog/event addresses become direct action parameters without adding unstated search or arithmetic capabilities.
- Ensure inspected values can be copied, divided, compared, stored, and later reused through ordinary operations.

**Acceptance:** Metadata returned by every action resolves through the normal element path, never leaks undeclared notation, and cannot be converted into an unlisted capability.

#### R2 — Logical lengths and positions are unbounded

**Locations:** M0 validation; M2 reference, slice, and length rules.

`maxAddressBits` bounds library addresses only. Slice lengths, resolved symbol lengths, and positions are arbitrary `BigInteger` values. Repeated `Combine` (or equivalent slice construction) can grow logical lengths indefinitely; candidate sampling of a position in an unknown-length `Live` reference has no stated distribution or bound. This can cause unbounded arithmetic, memory growth in descriptors/events, and impractical speculative positions.

**Required clarification:**

- Add a bounded maximum bit length for logical lengths and positions (or a symbol-extent cap).
- Require checked addition, multiplication, and conversion at every boundary.
- Cap speculative position sampling for unknown lengths.
- Define rejection/`Undetermined` behavior when a limit is exceeded; do not throw an unlogged exception.
- Confirm the cap does not make valid small values slow to inspect or sample.

**Acceptance:** Tests construct repeated doubling/concatenation and oversized slices, verify deterministic rejection at the cap, and verify no unbounded allocation occurs.

#### R3 — Per-action input/output feature contracts are incomplete

**Locations:** M4 action table; M6 signatures and anticipation/experience novelty.

Novelty and selection depend on exact input and output feature vectors, but only `Wait` (“no output dimension”) and comparisons (outcome status) have explicit output rules. Undefined cases include:

- Whether `DivideElements`/`DivideSymbols`, `Modify`, `ReadLibraryRange`, and `RecallRange` expose every changed/created slot as output or only designated results.
- How `Inspect`, `Open`, `Create`, and `Recall` form output keys for metadata or references.
- Whether `Copy` or `Release` has an output dimension, and whether `CompareStructure`/`CompareContent` include mismatch position.
- Which operands count as inputs for `Create`, `Modify`, `Open`, and direct library reads.
- How truncated, failed, or metadata-only observations are represented in keys and whether their dimensions are omitted.
- Which pre-action context keys are retained for actions with no input slot.

**Required clarification:** Add a table for every enabled `ActionKind` specifying input slots/features, parameter features included in the interaction key, output slots/features, outcome-status handling, absent dimensions, and incomplete-observation behavior.

**Acceptance:** Two independent implementations of the table produce identical feature-key vectors for fixed action examples.

#### R4 — Budget ownership for automatic history and instrumentation is unresolved

**Locations:** M3 event construction; M4 charging/reservation rules; M6 integrated cycle; M7 research rule.

M4 charges a structural unit per descriptor “examined/copied,” while every cycle automatically freezes bindings into immutable events. It is not stated whether the following consume observer budgets:

- copying `preInputs` and `outputs` into event fields;
- serializing/indexing event records or value pages;
- updating cached bounded feature observations used by habituation;
- sampling output features for experienced novelty;
- computing metrics, dashboard values, or checkpoint records.

If automatic recording charges budget, an action can become unaffordable merely because history exists. If it does not, the “per descriptor copied” rule is incomplete. The statement that no research code may spend observer budgets does not define event memory, which is part of the organism.

**Required clarification:** Provide a table of every automatic activity and whether it charges symbol attention, structural attention, resolution steps, retrieval units, or none. State the exact point at which output observation and feature caching occur relative to staging, commit, and the next cycle’s budgets.

**Acceptance:** Enabling/disabling metrics, dashboard, and export cannot change a history hash. Automatic history retention has documented, testable cost behavior.

### Medium-priority findings

#### R5 — Sampler profiles are underspecified

**Locations:** M1 sampler paragraph; M0 configuration and validation.

- The JSON default uses `uniformLength`, while M1 names `minimal`, `sequential`, and `increasing complexity` without exact enum identifiers.
- `minimal` is described as uniform 1–2 while `minLength`/`maxLength` remain configurable; precedence or validation is unstated.
- `sequential` says only “cycle through configured blocks”; block boundaries, address progression, cursor persistence, and overflow behavior are undefined.
- Increasing-complexity horizon behavior on resume/extension needs an exact formula, including cycles after the original horizon.

**Required clarification:** Define exact profile identifiers, formulas, overrides, sampler cursor state, address-space bounds, and restart behavior. Add a deterministic sequence test for each profile.

#### R6 — Proposal generation and the uniform baseline contain undocumented sampling bias

**Locations:** M4 direct target generation; M5 generation and variants.

The plan requires rotating kind order, “stable ordered domains,” neighbor generation, catalog sampling, and bounded candidate caps but does not define these algorithms. Because only a bounded proposal pool is generated, Variant A0 is uniform over the **sampled proposal pool**, not over all valid actions. That action-schema bias is unavoidable but must be stated and specified because all variants share it and it can dominate observed behavior.

**Required clarification:** Define rotation, ordering, proposal sampling, caps, reserved recovery-action accounting, and how notebook/event/library target handles are sampled. Label A0 explicitly as uniform-over-proposals and distinguish it from any exhaustive-action ideal.

#### R7 — Remaining type and addressing gaps

**Locations:** M2 element model; M3 events; M4 direct parameters.

- `ValueId` in `Frozen(valueId, cycle)` is not declared among the ID wrappers.
- `recordId` in `Field(recordId, index)` is not defined.
- The allowed domain of `Slice(source, ...)` is not stated.
- Observer-facing event views omit internal fields when introspection is off, but stable field enumeration/indices are unspecified.
- “Known or supplied index” and “prior offset” need exact extraction rules.

**Required clarification:** Complete the type declarations, source/slice domain, field addressing, hidden-field behavior, and address extraction rules.

#### R8 — Metrics need operational definitions

**Locations:** M7 metrics; M10 primary measures.

Terms such as “eligible switching rate,” “functional reuse,” “stuck policies,” “Wait/Release loops,” and “stimulation saturation” lack formulas. Functional reuse is ambiguous about direct slot use versus nested references, self-use, failed actions, and whether comparison counts. Eligibility for switching is undefined for variants A0/A1/B where stimulation-based continuation partitioning is disabled, making the primary measure unavailable in controls.

**Required clarification:** Define each primary and diagnostic metric with event-time rules and absent-value handling. At minimum, define a uniform adjacent-action switching measure usable across all variants, in addition to the stimulation-specific continuation measure. Define functional reuse precisely enough to be recomputed from exported history.

### Minor findings

- **R9 — A0/A1 default duplication:** With `baseWeights: {}`, both A0 and A1 are identical by design. The default initial matrix includes both, producing no independent contrast unless A1 is given a preregistered configured prior or A0 is omitted from contrast claims.
- **R10 — Novelty expression precedence:** Parenthesize M6 selection as `(noveltyFloor + anticipatedNovelty(c)) if habituation else 1.0`; otherwise “noveltyFloor + anticipatedNovelty if habituation else 1” can be misread as disabling habituation only for the second term.
- **R11 — Snapshot portability and crash recovery:** M7 permits a “durable location” for the history prefix. Specify whether a snapshot is self-contained or requires a verified companion log, how moved/corrupted logs are rejected, and add explicit truncated-tail/partial-snapshot recovery tests to the M7 gate.
- **R12 — Cycle numbering:** State explicitly that initialization is cycle 0, the first committed action is cycle 1, event `t` stores `preInputs` from `t-1` and outputs after `t`, and `AsOf` visibility uses commits at or before the pinned clock. Apply this rule in all action and test examples.
- **R13 — Optional external probes:** M10’s transfer, retention, and memory-dependence probes are too underspecified to implement consistently. Put their exact inputs, scoring, horizon, controls, and timeout rules in a separate preregistered protocol before implementation; do not treat them as part of M0–M9 acceptance.

### Resolution order

1. Resolve R1–R4 before implementing the observer-visible metadata, budgeted executor, history writer, and novelty machinery. Add the corresponding gates to M2, M3, M4, and M6.
2. Resolve R5–R8 before freezing default settings and running any comparative seeds. Add deterministic profile, proposal, type, and metric-definition tests to M0, M5, M7, and M10.
3. Record the minor clarifications in the relevant milestone text before final handoff.

These findings are documentation of open work, not accepted behavior. Once each is resolved, replace its entry with the chosen specification and reference the test that enforces it.
