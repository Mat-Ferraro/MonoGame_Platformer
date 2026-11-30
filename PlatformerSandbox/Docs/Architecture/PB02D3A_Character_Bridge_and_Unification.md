# PB02D3A — Locked-body character bridge and solver migration plan

## Current increment
Rotation-locked boxes in the PB02 contact domain may opt into the Character mask. Their collision geometry is exactly an AABB; the existing kinematic motor therefore remains unchanged. Rotation-enabled boxes and circles still reject the Character mask. The two domains remain isolated for prop/prop contacts.

The angular contact solver accepts staged character AABBs as infinite-mass, frictionless, inelastic boundaries. Existing bounded motor push forces are passed to opted-in boxes. Top contacts reuse WorldSession's existing preview / transient moving-support / final endpoint verification path. The angular preview emits sampled AABB poses at substep boundaries and must not consume any inputs or metrics. Verified rider pairs are omitted from the fixed boundary pass and checked for actual final separation. Initial overlap, changed support endpoints, and final overlap remain faults. The character does not acquire physical mass.

This is a transitional bridge, not certified simultaneous character–angular CCD. Interpolated sample paths approximate the solver's substep movement and positional corrections. Non-rider characters remain staged final-position boundaries; they do not receive a reciprocal physical impulse. A changed prediction rejects the tick rather than accepting penetration. Do not enable Character on rotated shapes by treating their broad-phase bounds as solid.

Rotation Lab crate 15 and Engine Integration Lab crate 19 have Character enabled; other fixtures retain their authored masks. The visible locked-body character toggle and migration control preserve explicit collision masks. Benchmark workload 12 replaces workload 11 for these changed authored interactions.

## Completion path (user priority: unify solvers)
1. D3A: verify locked mixed boxes against the existing motor, including dynamic support, platform compression, deterministic replay, and CPU baseline. Keep PB01 default unchanged.
2. D3B: add motor-facing true shape sweeps and walkable normals; define contact feature/support identity and point velocity (translation plus angular velocity cross lever arm). Test off-center pushing, tilted top support, rolling support, support loss, jumps, impacts and crush. Keep AABB analytical fast path for ordinary terrain and legacy bodies. No fake AABB hitbox around circles or oriented boxes.
3. D4: introduce one shared body/contact/island scheduling contract. Separate shape dispatch, constraints, motion authority and gameplay crush policy from solver selection. Migrate legacy bodies to the shared world via explicit dual-run comparisons, then remove the authored solver-domain choice. An analytical AABB-only island can use a specialized resolution path, but mixed islands must share constraints and commits. Keep symmetric collision masks and exclusions; migrate old authored masks explicitly. Never silently change collision relationships.
4. D5: general resting contact persistence, sleeping/waking, wake propagation through contact islands, and deterministic budget instrumentation. Do not rely on artificial damping to conceal persistent numerical errors.
5. E: run all PB01 and PB02 regressions, long deterministic replays, dedicated labs and integrated showcase, 8/32/64-body CPU scaling and real frame-time benchmarks. Retire the legacy independent solver only after correctness/performance comparison and manual acceptance. The character remains authored kinematic locomotion; dedicated GPU acceleration is optional, never required.

## Validation gates
- No initial or committed penetration in character-solid pairs.
- Preserve intentional collision exclusions and destruction/stop/retreat policies.
- Exactly one landing event per actual landing; preserve grounded state until support is lost.
- Keep old PB01 behavior and timings under comparison; reject invalid states transactionally.
- No source-level or authored dependency on a particular solver in the final public body model.
- Use repeatable CPU timing with preview and retry overhead counted in whole-world timing; do not confuse committed solver counters with total work.

## Verification
C# compilation and execution must be performed on the development machine. Python preflight is not a substitute for C# regression execution. Do not mark PB02D3 or D4 complete from this increment alone.
