PB02D2 - mixed rigid-body contacts (opt-in shared contact lane)
Apply over PB02D1_Repeated_Kick_Performance_Fix.zip. Extract full replacement files into the solution root.

Design:
- Existing AngularDynamic category now admits rotation-locked rectangular bodies in addition to rotating boxes/disks. The same contact graph, impulse solver and positional projection operate on both. A locked body has finite inverse mass but exactly zero inverse inertia; its committed angle, angular speed and pending angular inputs stay zero.
- The legacy Dynamic lane (including PB01 player-interactive crates and support prediction) is unchanged. It deliberately does NOT collide across lanes. To participate in a mixed chain, author a rotation-locked box with UseAngularContacts=true, RotationEnabled=false, ShapeKind=Box, CollisionMask="Terrain, AngularDynamic" (add Platform to opt into moving platform contact). Dynamic and Character masks are invalid in the shared lane. A locked crate is not a static obstacle.
- For runtime experiments, PB01 SELECT BODY / CONTACT SOLVER switches a locked crate between the lanes, remapping its prop mask and retaining terrain/platform bits. Character collision is explicitly turned off and may be reenabled only in PB01. Migration is blocked near the player and if the new solid pairs overlap. Changes are runtime only; reset restores authored settings.
- Shared-lane platform compression uses existing StopPlatform precedence, staged Destroy retry and world retreat. Pair exclusions and mask checks remain symmetric. The PB02D1 substep sizing and projection stagnation optimizations remain in place.
- Mixed contact samples/tick is a count of sampled manifold points during the last committed solve, not unique impacts. Discarded retries are excluded.

Manual:
- Restart ROTATION LAB, go right beyond disk 13; disk 14 starts moving toward locked crates 15 and 16. In SELECT ROTATING / MIXED BODY select 14 and kick right, or select 15/16 and kick left. Lock is shown in shape/rotation, angular controls are hidden, and locked bodies have turquoise outlines. Toggle MIXED PROP COLLISION and ACTUAL CONTACT OVERLAY. Reset between comparisons. The player passes through shared-lane props; this is intentional until D3.
- ENGINE INTEGRATION LAB: locked crate 19 and disk 20 (near the far right raised terrain) exercise mixed impacts alongside the existing lights and physics fixtures. Existing PB01 bodies have unchanged settings. Graphical benchmark workload version 11.

Validation:
  dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~PB02D2MixedBodyTests"
  dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~PB02|FullyQualifiedName~PB01"
  py Tools\pb01_validate.py --tier quick --headless
New tests: reciprocal mixed impacts, off-center torque, mixed stack, free platform push, mixed compression and rollback/Destroy, world retreat, masks/exclusions, registration order across spatial modes, both authored levels, and 8/32/64-body scaling. PB02D2_mixed_scaling.csv is saved when PS_PB02_REPORT_DIR or PS_PB01_REPORT_DIR is set. Python test_pb01.py: 19 passing, including authored shape/mask preflight. C# compilation/runtime and real performance measurements are pending: no .NET SDK available in the authoring environment.

Limitations: This is not transparent cross-solver coupling or full migration of PB01 character-interactive bodies. D3 must extend actual character contacts/support paths before migrating them. Mixed contacts share PB02's adaptive discrete solver (not certified CCD); stacks can exhibit jitter and dense contact chains can reach strict numerical budgets. No joints or sleeping state. No new dedicated GPU dependency.
