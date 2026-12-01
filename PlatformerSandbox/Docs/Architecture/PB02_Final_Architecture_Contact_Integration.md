# PB02 final architecture candidate — contact integration

Baseline: PB02 Consolidated Closeout Candidate + Closeout Compile Fix 01, manually accepted. Workload version 14. Incremental replacement files only. No level menu changes; legacy regression assets retained.

## Contact resolution

Surface-aware character movement remains kinematic. The motor traverses the prepared shape trace and reports a true contact witness. The world stages its bounded horizontal push requests as `SurfaceCharacterPush` values. After validating all prepared shape and character endpoints, the dynamic solver converts each accepted request to an impulse (force times fixed step), adds its linear and angular momentum, and resolves velocity constraints on the touching rigid-body island before committing. No second positional integration, no force queued after commit, no change to predicted pose. Fixed terrain and moving platform boundaries are included; restitution is disabled for this sustained-force pass. No mass or unrestricted contact impulse is assigned to the player. Position movement due to the new velocity begins on the following integration interval. This is split velocity coupling, not a simultaneous continuous two-way positional solve. Force duration uses the full fixed tick, consistent with prior bounded-force input semantics, rather than contact-duration integration.

All endpoint updates are on detached staged states, so an invalid endpoint or blocked platform cannot consume character pushes. Destroyed bodies are skipped. Pair exclusions and filters are respected. Push-connected sleeping bodies wake together. An impulse may not propagate through a gap until a subsequent geometric collision. Constraints are bounded to the existing 16 velocity passes. Exact convergence may stop a pass early. No relaxed tolerances, velocity-limit increases, or GPU dependency.

## Collision domain

Automatic selection now also applies to runtime body Add and Configure, not just initial authoring. A new solid body requiring angular contacts promotes the whole existing world transactionally. Invalid new configuration or overlap rejects both the edit and promotion. Active rider migration is still conservatively rejected. Normal automatic mode no longer exposes manual migration; explicit comparison worlds retain it. Pure rectangular worlds keep the analytical solver. Non-solid demonstrations remain separate, without collision relationships. A genuinely shared collision domain in mixed worlds is not the same as automatic per-island analytical CCD dispatch; the latter is outstanding.

## Velocity islands

Actual manifold constraints are grouped by connected mutable body nodes; static and kinematic boundaries never connect two otherwise separate islands. Stable constraint order is maintained inside each island. Per-node scratch lists are reused within a solve. Stop only after an entire pass produces exactly zero change to every accumulated impulse. This preserves the maximum iteration budget and numerical convergence criteria. Existing adaptive substeps and position projection remain global, and contact constraints are still rebuilt at each stage. No persistent warm-start cache. An empty legacy character pass is avoided in fully shared worlds. CPU savings must be measured; the extra endpoint pass has a cost on push ticks.

## Validation

Surface Interaction Lab bodies 14 (locked crate) and 15 (rotating disk) start touching near x=107.5 and 108.5, beyond the stack. Both use Ice to make momentum transfer visible. Select **DROP PLAYER NEAR PUSH CHAIN** and push right. The last-tick contact impulses/points and velocity constraint visits are visible; inspect body speed and spin using the existing body controls. Reset with R. Continue testing existing curved ramps, rotating supports, steep slope, dash, crush/death/respawn and sleep station. Engine Integration Lab continues to exercise mixed rigid bodies and all existing systems; it still uses the rectangular character path. No new level entry is required.

`dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~PB02FinalArchitectureTests|FullyQualifiedName~PB02SurfaceLocomotionTests|FullyQualifiedName~PB02CloseoutCandidateTests"`

`py Tools\pb02_surface_validate.py` runs all tests and DesktopGL build. New `PB02_contact_island_scaling.csv` records 8/32/64 bodies, mean/P95 time, allocation and measured constraint visits against the calculated fixed-16-pass visit budget (not a measured old runtime). Existing prepared solve and surface-query benchmarks remain. Python preflight 19 + 12 passed; no .NET SDK here, C# tests and build unexecuted.

## Remaining acceptance gates

- Simultaneous character/body positional constraints and time-of-contact force integration, including rotating character-solid props in rectangular worlds.
- General compound/concave rigid bodies and moving platforms with shared mass/inertia and internal seam handling.
- Automatic per-island analytical CCD dispatch and eventual retirement of independent legacy solver paths; comparison path retained for regression.
- General rotating/compound contact island sleeping, persistent manifold cache and warm starting; not included here.
- Full C# correctness, first-chance exceptions, deterministic replay, and CPU benchmarks on integrated/battery-powered systems.

Do not mark PB02 complete until required runtime behavior and regression/performance criteria are validated.
