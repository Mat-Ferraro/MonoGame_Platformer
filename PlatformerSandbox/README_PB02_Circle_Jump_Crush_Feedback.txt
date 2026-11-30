PB02 - Circle Jump, Surface Performance and Crush Feedback
Baseline: PlatformerSandbox_PB02_Consolidated_Surface_Character.zip

Install: extract this incremental archive into the solution root and overwrite
all included files. It contains full replacement files only. No changes to
level content or solver selection defaults are required.

Surface motor:
- exact downward AABB/circle probe instead of iterative conservative advancement
- steep side contacts use horizontal separation/velocity response; ascending
  side contacts do not manufacture an extra vertical launch
- no ground reacquisition during the ascending authored jump
- predicted body poses remain interpolated; physical linear/angular velocities
  are interpolated separately for surface response and jump inheritance
- local pair step limits, geometric pose travel bound for current trace leg,
  distant trace sample boundaries skipped using conservative full-trace envelope
- repeated ground query removed; terrain shapes and polygon normals reused;
  repeated unchanged projection pass stops but final validation remains strict
- PLAYER SUBSTEPS / SPEED visible in the Surface Interaction Lab panel

Lifecycle:
- normal authored gameplay death -> fixed-world red/orange fragment + dust
  burst, dead body excluded, wait 60 committed simulation ticks (1 second at
  60 TPS), safe spawn retry, existing respawn flash
- no change to explicit Throw, Manual, None or benchmark Immediate policies
- death visual applies to all committed PlayerDied events, not just crush
- paused simulation freezes gameplay time and particles

Testing:
  dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~PB02SurfaceLocomotionTests|FullyQualifiedName~PB02SurfaceTests|FullyQualifiedName~WorldCrushRespawnTests|FullyQualifiedName~P04GameplayParticlePresenterTests"
  py Tools\pb02_surface_validate.py

New circle regression emits PB02_circle_jump_-1.csv and PB02_circle_jump_1.csv
under PS_PB02_REPORT_DIR (set by the validation script), measuring full synthetic
world tick time, substeps, height and vertical speed. This is not an in-game
FPS measurement. Compare on the same machine and power configuration.

Manual: approach static circle 8102 from both sides, hold direction, jump,
repeat with jump release; check player height, speeds, substeps and update ms.
Ride shaped platforms and repeat crate pushes; crush player in a physics lab,
observe death burst and delayed respawn. Repeat plugged/unplugged in Release.

Verification: 28 Python authored-content/tooling checks passed. C# build and
runtime tests could not be executed here (no dotnet SDK). The screenshot does
not isolate the exact source of the stall; separate preview/commit rigid-body
solves still exist. The surface motor remains adaptive discrete, not certified
continuous collision detection. No blanket speed cap, reduced solver accuracy,
or exception suppression was introduced.
