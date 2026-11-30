# PB02 — Remaining implementation and acceptance plan

## 1. Baseline and scope

Baseline: the user reports all prior patches applied and tested, including `PB02D_Consolidated_Integration_Candidate.zip`. The reconstructed source matches all 24 files in that final patch. The existing 19 Python PB01 tooling tests passed in the reconstructed tree. C# execution and a comparison with the user's actual working tree were not performed in this environment (no .NET SDK). The experimental unified contact domain is accepted for manual testing, not yet the permanent default. No runtime code changes are included in this preparation document.

The completion target is one authoritative physical collision environment for static terrain, prescribed kinematic platforms and dynamic rigid bodies, with an upright custom kinematic character controller. All shapes share geometry, contact policy, identity and motion sampling. Internal algorithm dispatch may use specialized fast paths; authored objects must not select a solver. No new joints, ropes or springs are in scope.

## 2. Current source constraints

| Source | Current constraint | Required change |
|---|---|---|
| `Simulation/Physics/RotatedCollision.cs` | `RotatedShapeKind` has Box and Circle only; constant-velocity sweep | Extend the existing geometry contract, not a separate physics library; provide validated shape definitions, witnesses, feature IDs and motion-aware casts |
| `Simulation/Physics/PhysicalBody.cs` | Definitions carry half extents; snapshots reject angular motion on non-dynamic bodies | Decouple local shape, pose, mass and motion authority; permit prescribed angular platform motion |
| `Simulation/Collision/Detection/StaticAabbCollider.cs`, `SpatialColliderSet.cs` and `Gameplay/World/WorldDefinition.cs` | Registered terrain is AABB-based | Shape-aware collider records and spatial envelopes; keep existing grid importer/rectangle adapter |
| `Simulation/MovingPlatforms/MovingPlatformTrajectory.cs`, `MovingPlatformSample.cs` | Samples expose only AABB, linear velocity and time; authored path is linear ping-pong; support traces contain AABBs | Sample rigid transforms and point velocity at authoritative times, including motion discontinuities; retain old constructor compatibility |
| `Simulation/CharacterMotor/CharacterMovementController.cs`, `UnifiedAcceleratedKinematicStepper.cs`, `SteerableJumpMotor.cs`, `Simulation/Collision/Detection/UnifiedCollisionEventScheduler.cs` | Axis-aligned contact/support assumptions | Shape-aware casts and walkable normals; share movement profiles, events and transactional timeline |
| `Gameplay/World/WorldSession.cs` | Support preview, rider exclusions and expected endpoints use AABBs | Pose/shape-aware support trace, temporal reconciliation, complete tick transaction; do not compare old and new poses as simultaneous |
| `Simulation/Physics/DynamicBodyWorld.cs`, `AngularContactSolver.cs`, `DynamicContactSolver.cs` | Separate solver categories; opt-in migration routes solids to angular contacts | One collision filter model and conservative potential-contact island dispatch; single authoritative commit |
| `Gameplay/Content/LdtkLevelImporter.cs`, `Source/Game1.PB01.cs`, `Source/Gyms/LdtkLevelRenderer.cs`, `Content/Levels/` | Existing authoring/debug paths use current fixtures | Shape and trajectory authoring, actual geometry drawing, visible test controls |

Paths beginning Simulation/ or Gameplay/ refer to the existing PlatformerSandbox.Simulation and PlatformerSandbox.Gameplay projects.

## 3. Implementation work packages (ordered internal gates, consolidated delivery goal)

### D3B.1 — Shared geometry and pose

Extend existing box and circle queries to triangles/convex polygons, capsules and compound shapes. Validate winding, degeneracy, finite coordinates, mass properties and conservative bounding envelopes. Represent concave geometry as one body with stable convex children; suppress internal-edge contacts and merge duplicate seam contacts. Curves may be exact circles/capsules or bounded-error convex approximations for authored arbitrary curves; artwork and collision must use the same representation. Use deterministic feature IDs, witnesses and normal orientation, and explicitly return indeterminate when a sweep cannot certify hit/miss. Do not use broad-phase bounds as physical contact geometry.

Test geometry pairs in both orders, containment, rotated edge/corner cases, tangent contacts, seam crossing, high-speed/rotation-only sweeps and invalid authoring. AABB-only cases retain the analytical path.

### D3B.2 — Shape-aware character motion

Keep the character upright and kinematic; retain existing acceleration, jump profiles, wind, external velocity, collision assists and timing behavior on flat surfaces. Introduce motor-facing shape casts, a walkable-normal classifier and stable support record (body ID, feature/child ID, local contact anchor and world normal). Use contact-point velocity `v + omega x r`, rather than the body center velocity alone. Preserve ground contact across compatible seams, distinguish a true landing from a change of support, and bound ground snap by distance and relative motion. Release support when jumping, leaving a crest, crossing a ledge or exceeding the walkable slope. Treat steep surfaces as non-walkable; do not force a rider to stick to undersides. Use real witness points for bounded player pushes that may produce torque, and retain existing crush/gameplay policies. Reconcile predicted and resolved motion at matching times; bounded retries or explicit diagnostic fault, never silent overlap.

Proposed configurable starting defaults: maximum walkable slope 45 degrees; upright character; world-vertical jump; tangent-relative ground speed; bounded adhesion enabled; steep sliding enabled; support velocity inheritance enabled. The exact snap distance, hysteresis and friction-dependent behavior require tests and tuning; do not bake them into a geometry query. Preserve flat-ground PB01 behavior as a regression gate.

### D3C — Universal static and kinematic shapes

Use identical local collision geometry for fixed terrain, moving platforms and dynamic bodies. Extend platform motion samples with transform, linear/angular velocities, time and trajectory segment identity. Preserve existing ping-pong travel; support horizontal, vertical, diagonal, multi-waypoint and curved paths, plus continuous/oscillating rotation and simultaneous translation/rotation. Explicitly partition time at reversals/waypoints and use conservative sweeps or bounded motion segments. Validate authored curves and rotational sweeps. A round rotating platform may have unchanged collision geometry but nonzero contact-point velocity.

Riders inherit appropriate contact motion without transform parenting. Crates and disks roll, slide, tip and ride under physical forces. Platform motion remains prescribed: mass or friction alone does not stop it. Genuine geometric blockage uses StopPlatform or Destroy, and character crush uses existing gameplay policies. Retreat must remain possible in the unobstructed translational or angular direction. Pause, timeout, reverse and staged recovery operate on the prescribed path, not an arbitrary teleport. Initial/final and intermediate separation checks must use actual shape geometry.

### D4B — Permanent unified collision scheduling

Separate collision identity/masks, shape and motion authority from internal algorithm selection. Build candidate contact components from conservatively swept bounds, including relevant prescribed boundaries and character support/push interactions. Use the PB01 analytical fast path only for components proven eligible (axis-aligned, rotation-locked, compatible contacts) over the scheduled interval. Route mixed/uncertain components through the general solver, merging or rescheduling if interactions can cross component boundaries. A shared static floor alone need not join otherwise independent islands. Do not solve interacting bodies independently or silently miss future contacts. Deterministic component/constraint ordering and one staged world commit, including input consumption and gameplay events.

Keep legacy baseline selectable for development comparisons until parity is demonstrated. Migrate authored body masks explicitly, preserve pair exclusions and intentional sensors/ghosts, and remove author-facing solver selection after acceptance. Default to unified mode only after the full regression and performance gate; retire independent legacy lane, not useful analytical algorithms. Both paths must return expected obstruction/crush outcomes rather than throw. Genuine non-progress, invalid state and unrecoverable faults still generate diagnostics.

### D5 — Resting contacts, sleep and wake

Implement persistent contact IDs and stabilization across multiple supports and stacks. Sleep only when an entire eligible island remains below configurable linear/angular thresholds for a dwell time, is stably supported and has no pending input or changing boundary. Wake on force, impulse, torque, contact with an awake/moving body, platform movement, support removal, material/shape edits or relevant gravity change. Propagate wake deterministically before resolution; include sleep state in rollback and replay. Sleeping bodies remain collidable. Do not sleep free-falling or rolling bodies merely because their speed is small, and do not use global damping to hide jitter. Add total CPU cost, awake/sleep counts, substeps, pair/island counts, projection passes, preview/retry costs and worst-tick diagnostics.

### E — Authoring and final acceptance

Add Surface Interaction Lab and extend Engine Integration Lab. Retain Physics Interaction Lab and Rotation Lab regressions. LDtk authors shape and motion independently, with compatible defaults for existing levels. Visible collapsible controls for slope settings, actual shape, normals, support ID, contact-point velocity, platform playback, rotation lock, masks, crush behavior, sleep state, reset and diagnostics. Render physical geometry accurately and distinguish decorative non-solid art. Add relevant lighting fixtures to the integration showcase; keep CPU-compatible defaults. Version new graphical workloads separately from the accepted baseline.

## 4. Dedicated Surface Interaction Lab stations

| Station | Required scenarios |
|---|---|
| Flat/slope transitions | 15/30/45/60/75-degree slopes in both directions, steep-limit crossing, stopping, reversal, jumping |
| Convex and concave | Circle crest, capsule end, compound bowl, transitions at seams, low and high speed |
| Moving ramp | Horizontal/diagonal travel, walking against/with motion, push locked crate and disk |
| Curved elevator | Ascending/descending, land mid-descent, ride on platform and on a crate carried by it |
| Tilting platform | Oscillation across slope threshold, upright rider, sliding/rolling bodies, jump/departure |
| Rotating disk | Contact-point transport and friction; no spurious shape movement due solely to spin |
| Compound moving shape | Continuous seam handling and mixed body contacts |
| Compression station | Translation and rotation obstruction, free retreat, Hold/StopPlatform/Destroy, character Death/Respawn |
| Mixed stress | Locked and rotating bodies, high speed, stacks, repeated kicks, sleep and wake |

The integrated showcase must combine representative shaped terrain, a moving ramp or curved lift, a tilting platform, player, ordinary and rotating props, wind, lighting, audio, particles and existing camera/scene behavior. No hidden shortcuts.

## 5. Automated and manual acceptance gates

- Geometry: positive gap, touching and penetration; symmetry; conservative sweeps (no false Miss); stable contact features and seams; both exact and approximated curves.
- Locomotion: walk both ways, idle, reverse, jump, land exactly once, maintain/release support appropriately, ceilings/walls, steep limit, curved crest/valley, all old PB01 regressions. No collider/visual mismatch.
- Kinematic/dynamic: all body/shape combinations subject to authored filters, moving and rotating supports, indirect support, off-center pushing and mixed chains. No unhandled legitimate interactions or expected first-chance compression/crush exceptions under normal policies.
- Determinism: Reference, Indexed and Verify modes; registration-order invariance; compare stable body states, events, contact identity and sleep state; failed tick rollback including inputs and platform state.
- Run full C# suite, 10,000-tick mixed replays per selected mode/fixture, and dedicated stress scenarios for repeated kicks, long stacks and fast impacts. Measure actual state at comparable simulation times. Same-mode deterministic replays should match; old/new algorithms need defined behavioral invariants and tolerances, not necessarily bitwise equality.
- Performance: 8/32/64-body scaling (locked, angular, mixed, sleeping); mean/P95/max world tick time, allocation, preview/retry, island/candidate/iteration counts. Compare identical old/new workload and settings on the same machine, separate graphical workload versions, VSync and uncapped runs. Establish measured acceptance thresholds from the baseline before default migration; no dedicated GPU requirement. Investigate any severe slowdown, particularly the previous ~2 FPS repeated-kick failure. Do not claim parity without data.
- Manual: both dedicated and integrated labs; confirm physical artwork alignment, genuine landing events, correct directional obstruction recovery and stable rest/wake. Preserve strict fault logging and release-resilient policy, not blanket exception suppression.

## 6. Baseline commands (run locally from solution root)

```powershell
dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release
py Tools\pb01_validate.py --tier quick --headless
```

For the final acceptance package, `py Tools\pb01_validate.py --tier full` should include the expanded PB02 stress and scaling coverage; keep graphical window in focus. Archive baseline results before switching default solver. Optional source control checkpoint: commit the already accepted source and use an agreed tag such as `pb02d-pre-surface-unification`; do not overwrite a pre-existing tag.

## 7. Exit criteria

PB02 is complete only when shape-aware character movement and universal shapes/motion work, all eligible bodies inhabit one collision environment, internal fast paths are automatic, no normal gameplay path uses exception-driven recovery, sleep/wake and rest are stable, existing PB01 functionality is preserved, and all local automated/manual correctness and performance gates are satisfied. This document is a preparation plan, not an implementation or a claim that remaining changes have been tested.
