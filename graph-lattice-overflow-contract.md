# Graph-lattice testbed — refined overflow redistribution contract

Status: **proposed; agreed in conversation 2026-12-14.** This amends the
"PhysicsSim graph-lattice testbed (proposed)" section of
`C:\Users\three\source\repos\OPEN-LRD\CurrentPlan_2.md` (lines ~164-270).
Recorded here because Plan mode restricts writes to this directory; fold into
`CurrentPlan_2.md` when switching out of Plan mode.

Source: user clarification of the saturation/overflow semantics and the
follow-up decision that redirected load propagates as wave flux ("splash").

## Decisions

1. **Canonical load channel.** One component of the node vector `x_i`
   (configurable index, default the last component, e.g. `[3]` in the `D = 4`
   prototype) is the scalar load channel. All redirected overflow is a
   **scalar** added to that component only, so the signed sum
   `S_j = sum_d x_j,d` changes by exactly the transferred amount. Wave
   components are never modified by redistribution.

2. **Splash propagation (confirmed).** Redirected load is not inert ballast:
   in later ticks the canonical component participates in the wave law's flux
   computation like any other component, so overflow visibly re-radiates as
   wave flux — the desired "splash" effect. An inert-ballast variant, if ever
   wanted, must be an explicit config flag, not a silent default.

3. **Capacity-aware cascade.** Each receiving node `j` accepts at most
   `1 - S_j` of positive excess (respectively `-1 - S_j` of negative excess).
   Excess beyond that is re-split among the remaining capacity-available
   neighbors, weighted by `1/C_ij`, in ascending `C_ij` order; if all direct
   neighbors are full the residual cascades outward up to a bounded hop /
   iteration cap. Unabsorbable residual is reported as a per-tick diagnostic
   and never silently clamped or dropped, so total-load conservation holds
   exactly modulo the reported residual.

4. **Dynamic cost, frozen per tick.** `C_ij` is computed by the routing-cost
   law from current node loads (rising as an endpoint approaches `+/-1`) once
   per tick *before* the overflow pass and held constant during the cascade,
   keeping each tick deterministic. Costs are clamped to `[C_min, C_max]` with
   `C_min > 0` so `1/C_ij` weights stay finite. Cost-update timing (pre-wave
   vs. post-wave state) is a config setting recorded in the run hash.

## Per-tick algorithm

1. Wave law computes proposed loads `S_i' = S_i + dS_i` into the next buffer
   (synchronous double buffer).
2. Each node accepts `clamp(S_i', -1, +1)`; excess `e_i = S_i' - clamp(...)`
   is positive at the `+1` bound, negative at `-1`. Opposite-sign flux is
   accepted automatically because it moves `S_i` away from the bound.
3. Out-of-bounds nodes are processed in ascending index order, redirecting
   `e_i` to capacity-available neighbors in ascending `C_ij` order, split by
   `1/C_ij` weights, each neighbor capped at its remaining capacity.
4. Remainder after a neighbor fills is re-split among the rest; if all direct
   neighbors are full, residual cascades outward up to the bounded cap.
5. Residual left after the cap is written to the per-tick overflow-residual
   diagnostic. Swap buffers.

## Consequence

Because `C_ij` rises with load, saturated regions are both capacity-limited
and high-cost, so overflow naturally prefers low-load, low-cost paths — the
"geodesic bending" behavior emerges from the same mechanism rather than a
separate rule. Distinct weight functions are intentional: `w_ij ~ 1/C_ij^2`
for wave dispersion, `1/C_ij` for overflow splitting.

## Blueprint fix

The `D = 4` prototype component `[3]` is the **canonical scalar load channel**
(absorbs redirected overflow and re-radiates it as wave flux); the dynamic
routing cost `C_ij` lives on **edges**, not in the node vector. (The earlier
plan text listed `[3]` as "edge routing cost C", which conflated the two.)

## Tests for this contract

Blocking at `+1` and `-1`; opposite-sign acceptance; capacity-aware `1 - S_j`
splitting; lowest-cost diversion; cascade ordering; all-saturated full-residual
reporting with conservation error equal to the residual; `C_min` clamping;
bit-identical deterministic replay from the same seed.
