PB01 - Dynamic support rider fix (candidate)
===========================================
Apply to the solution root, replacing the files at their existing relative paths.
Based on PlatformerSandbox(2).zip plus PB01_Platform_Recovery_and_Ground_Friction.zip.
Includes the previous patch's complete replacement files; no separate patch required.

Root cause: character motor saw the supporting dynamic prop as stationary for
its tick, and prop solver saw the rider as an immovable endpoint. This created
false compression on ascent and repeated loss/reacquisition of floor support
on descent.

Candidate changes:
- Predict the chronological path of a prop supporting a character using the
  existing coupled solver, without committing body state, impulses, or metrics.
- Present that path to the rider's existing moving-floor controller. Preserve
  the kinematic controller and normal takeoff/walk-off semantics.
- Exclude only the supported prop/rider pair from the stationary character
  boundary adapter for that tick; the rider motor handles that pair instead.
- Retain side blocking against all other character/prop pairs, true platform
  compression, timed recovery, and material-based ground friction.
- Recheck the support endpoint and excluded pair for penetration before commit.

Validation: C# SDK not installed here. Package integrity checked; C# compilation
and runtime tests have NOT been run. New regression tests exercise three spatial
modes on a vertical elevator for 240 ticks plus jump, direct platform rider
beside a crate, and horizontal crate compression against a player.

Limitations: targeted to a rider already in exact top-face support at tick start.
General mid-tick airborne landing on a moving prop and fully simultaneous
multi-character/prop coupling remain separate work. Preview uses initial
character boundaries for other pairs; final pass uses staged endpoints and
push forces. If the support endpoint differs, the tick is rejected, not committed.
The check is endpoint-based; not a proof of identical intermediate trajectories.
Preview adds a second prop solve on ticks with riders. No global VFX suppression,
no character conversion to dynamic body, no material or level changes.

Run from solution root:
  dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~PB01"

Manual checks: Physics Interaction Lab: stand next to a crate on the lift,
stand on the crate and ride at least three complete cycles, jump off and land,
walk off, verify no repeated landing particles, and repeat horizontal obstruction
and ground friction tests. Export report ZIP if faults persist.
