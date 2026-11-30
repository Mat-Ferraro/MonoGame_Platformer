PB02 CONSOLIDATED SURFACE / CHARACTER / RESTING BODY CANDIDATE

Baseline: PlatformerSandbox_PB02_Surface_Full_Aligned.zip +
PB02_Reset_Respawn_Safety_Fix.zip (user manually accepted).
This is a full source project. Extract into a fresh project directory, preserving
existing local changes and benchmark captures in a separate backup. Do not apply
older patches over it. Generated bin/obj/.vs, git metadata and historical
benchmark captures are excluded.

Primary validation level: TEST / SURFACE INTERACTION LAB.
* All ten existing bodies are character-solid. Shapes use actual convex
  geometry, not the AABB envelope. Character collision can be disabled per body.
* Surfaces 8101-8107: static ramp/circle/capsule, translating ramp/capsule,
  translating tilting box, oscillating rotating disk.
* Surfaces 8108-8115: an authored concave valley built from eight independently
  registered convex pieces with matching top endpoints. Not a general compound
  collider with shared identity or internal-edge suppression.
* Choose SELECT SURFACE, PROBE X POSITION and DROP PLAYER AT SURFACE to place
  the player above the chosen current pose. The safe respawn API rejects blocked
  placements. MAX WALKABLE ANGLE controls the actual motor as well as the probe.
* ALLOW BODY SLEEP and REST STATE appear in the selected body's panel;
  SLEEPING BODIES shows the total. R/T and visible reset still restart the lab.
* Existing level-selection cleanup and Engine Integration Lab preserved.

Architecture:
* CharacterMovementController retains its original analytical path in worlds
  without shaped geometry. Shaped worlds automatically use the experimental
  upright surface locomotion path. Uses existing horizontal and reference jump
  profiles (including release); bounded contact projection, tangent movement,
  ground adhesion and prescribed contact-point velocity. Expected opposing
  closing-contact crushes return outcomes. Strict unresolved penetration remains
  a fault. Shaped respawn validates actual geometry; a blocked crush respawn
  stages death/retry rather than spawning in a body.
* Shaped worlds automatically activate the shared rigid-body domain before
  installing fixtures. The old solver remains for legacy worlds/non-solid demos.
* Dynamic character-solid shapes publish true pose traces. The character uses
  those paths; endpoints are verified before commit. Contact pushes queue
  bounded force and lever-arm torque for the next tick. Preview and commit
  currently solve separately, so this is not simultaneous two-way coupling and
  may increase CPU cost. No player mass or force-driven character controller.
* Opt-in sleeping is limited to isolated stationary boxes/circles with full
  flat static floor support. It suppresses gravity/idle velocity constraints
  while sleeping and wakes on forces, impacts or lost support. Collision
  geometry remains registered. Stacks, curved supports and moving platforms
  remain active; polygons do not sleep yet.

Validation (Windows, solution root):
  dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~PB02SurfaceLocomotionTests"
  py Tools\pb02_surface_validate.py
  py Tools\pb02_surface_validate.py --quick
The script retains the original full regression/build and CPU timing reports.
Python preflight: 19 existing + 8 surface checks passed on the packaging host.
C# SDK unavailable on packaging host; C# build/tests/live behavior unverified.

Outstanding acceptance gates:
- Validate new actual player path and all prior regression cases, including
  repeated kicks, slope/valley seams, support loss, and crush recovery.
- True compound-body identity with internal seams, exact capsule primitive,
  arbitrary platform path/continuous rotation, simultaneous full character/body
  constraint solve, general sleeping islands, permanent legacy-solver retirement
  and automatic analytical island scheduling. Not implemented in this candidate.
- Existing AABB-only levels retain original motor/collision domain and opt-in
  migration, so the accepted Engine Integration Lab has not been silently
  switched to an unvalidated character path. Add representative shaped surfaces
  there only once the new lab passes.
- The new path uses bounded adaptive discrete contact projection, not a proof
  of continuous collision detection under arbitrary speeds. Legacy assistance
  features such as ledge/ceiling correction are not yet ported to the new path.
- Measure full-world CPU costs on target hardware before making it permanent.
