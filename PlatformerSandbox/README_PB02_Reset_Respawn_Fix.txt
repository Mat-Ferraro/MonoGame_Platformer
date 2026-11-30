PB02 RESET / RESPAWN SAFETY FIX
Baseline: PlatformerSandbox_PB02_Surface_Full_Aligned.zip
Extract into the solution root, replacing existing files. No earlier patch is needed.

R was a player-only respawn, not a world reset. A live character-solid prop is
adapted to a static AABB in the motor, so a blocked spawn can raise the reported
initial overlap error. The supplied trace does not identify the exact collider.

R and T now both request the normal full level restart in Physics Interaction,
Rotation, Surface Interaction and Engine Integration labs. The UI hints reflect
this. The lifecycle panel still offers REQUEST RESPAWN when manual respawn is
available. Outside these labs R/U retain player-only behavior, with a live
spawn-clearance check before construction. An occupied spawn reports the blocker
and leaves committed state unchanged. Strict direct RespawnPlayer APIs and
initialization validation remain strict; errors now include collider ID and bounds.

Targeted checks:
 dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~PB02ResetRespawnTests|FullyQualifiedName~GameLevelSelectionTests|FullyQualifiedName~SharedWorldClockTests"
Full regression and DesktopGL build:
 py Tools\pb02_surface_validate.py

Manual: in the Surface Interaction Lab disturb the props, walk away, press R,
and verify a clean restart with original player, bodies and platform phases.
Repeat after moving a character-solid crate into the spawn area and in Rotation,
Physics Interaction and Integration labs. Test T and the visible reset button.
Outside physics labs, verify R still respawns only the player. If a spawn is
blocked, verify that the world continues and the window title identifies the blocker.

Local verification: 25/25 Python preflight tests passed; C# SDK unavailable, so C#
compilation, the new tests, and interactive reset behavior are not yet verified.
