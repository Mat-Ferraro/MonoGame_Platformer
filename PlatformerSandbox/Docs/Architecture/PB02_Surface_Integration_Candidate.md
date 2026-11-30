# PB02D3B / D3C — shared convex geometry and rigid-body surface candidate

Baseline: user-accepted PB02D Consolidated Integration Candidate. This patch is an incremental source candidate, not the completed PB02 milestone.

## Implemented
- Immutable centroid-centered convex polygons, mass properties, bounds, true SAT/clipped polygon contacts and polygon/circle contacts. Existing analytic box and circle queries remain. Rounded capsule hulls use explicit chord error (0.005 world units for authored static/platform capsules). General concave/compound shapes and exact capsule contacts are not implemented.
- Shaped static obstacles and prescribed kinematic trajectories share `RotatedShape` with dynamic bodies. Shaped platforms can translate and oscillate in angle simultaneously, and contact impulses use the actual point velocity. The existing ping-pong timing, pause/reverse, obstruction outcomes and transactional recovery are retained. Continuous rotation, arbitrary motion paths and multi-waypoint trajectories are not added here.
- Shaped obstacles/platforms are explicitly rigid-body-only. The analytical character motor still receives ordinary AABBs and locked dynamic support. It rejects shape-only data instead of treating a broad-phase bound as a real collider. `CharacterSurfaceQuery` provides a frozen-pose downward probe and walkability classification for the next character motor integration; this is NOT locomotion, slope adhesion, rotational support, or character crush on shaped geometry.
- Surface Interaction Lab is available from level select and starts in the existing experimental shared rigid-body domain. Seven shape stations (8101–8107), ten props, real shape outlines, selectable query probe and angular/point velocity readout. Existing Integration Lab has a new triangular body (21); workload version 13. Existing legacy solver/mode still present; automatic fast paths and sleeping/waking remain outstanding.
- Material Showcase and Light Types Lab removed from the visible menu only. LDtk projects and direct-launch paths remain for historical visual regressions. Keep the maintained performance, quality, scalability, movement, physics, rotation and integration labs plus connected cavern.

## Manual acceptance for this candidate
1. Launch TEST / SURFACE INTERACTION LAB. Check visual outlines match the shapes; ordinary locked crate 1 remains player-interactive.
2. Inspect static ramp 8101, circle 8102 and rounded capsule 8103. Observe disks 2–4 roll/slide and fall from real geometry, rather than floating on an envelope.
3. Observe disks 5–8 with moving ramp 8104, curved elevator 8105, translating/tilting platform 8106 and oscillating disk 8107. Pause, reverse and resume using the existing platform controls. Check transfer of momentum, contact geometry and stability.
4. Select surfaces in the ground-query panel, change probe position and maximum walkable angle. Inspect normal and green/orange hit outline; a probe is not the actual player. Passing through shaped surfaces as player is currently expected.
5. Kick triangular body 9 and rounded body 10. Check that they rotate and collide on their actual hulls. In the Engine Integration Lab, check new triangle 21 and repeat ordinary PB01 push/ride/crush cases in both legacy and experimental unified mode.
6. Verify older menu entries are absent; all retained destinations launch. Repeat rapid kicks and monitor performance/exception diagnostics.

## Automated gates
`py Tools\pb02_surface_validate.py` runs the old and new Python authored-content checks, full C# suite and DesktopGL build. `--quick` limits C# to PB01/PB02 and level-menu tests. `--preflight-only` only runs content/tooling tests. Report location: `Benchmarks/PB02Surface/<timestamp>/`; TRX, build/test log, and `PB02_surface_query_scaling.csv` when the benchmark test runs. Surface query benchmark is CPU-only and does not measure full motor or frame performance.

New C# tests cover convex hull mass/validation, true contact witnesses, empty envelope corners, slope query threshold, circle curvature, capsule error, sweep, translation/rotation playback and point velocity, disk on slope, rotational momentum transfer, unsupported legacy domain rejection, authored replay and query scaling. Full C# compilation and execution are required on the target developer machine. No SDK available in package preparation environment; 25 Python checks passed. Do not treat this candidate as acceptance of actual player slope/curve movement.

## Remaining completion requirements
Integrate actual character shape sweeps, tangent locomotion, bounded snap, support contact identity and velocity, transitions, crush and push/torque. Extend to compound/concave surfaces with seam handling. Generalize trajectory authoring and rotational obstruction. Remove independent collision domains after correctness/performance gates, then sleeping/waking and final stress acceptance. Preserve kinematic player and CPU-compatible defaults.
