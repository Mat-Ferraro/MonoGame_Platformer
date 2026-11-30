PB01 - Descending Crate Temporal Boundary Fix
Apply after PB01_Horizontal_Player_Pinch_Fix.zip. Extract into the solution root.

The motor already sweeps selected moving props using their predicted chronological trajectory. The final prop pass uses the character end-of-tick box as a fixed boundary. An airborne character can enter the old volume of a descending crate without touching the crate at any common time. The previous top-contact-only exemption fails in this situation.

Add a one-tick boundary exemption only for predicted descending top candidates that started above the crate, finish above its predicted top, overlap its old box, and have no non-top contact with it. The existing endpoint equality and final pair separation checks remain mandatory. No support is assigned and no event is suppressed. Normal side contacts and strict initial penetration checks remain intact.

Initial coupled penetration faults now include world time, dynamic body ID, counterpart category/ID and bounds. Temporary character-boundary IDs are solver-local.

Existing six landing cases and authored lab replay are unchanged. Added three one-tick airborne clearance cases and one genuine initial-boundary penetration rejection case.

Run from the solution root:
 dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~PB01"

Validation: source diff and archive integrity checked. No .NET SDK in this environment; build, unit tests and manual lab replay not executed. The new exemption uses the existing predicted endpoint verification, not an independent full trajectory equivalence check. If the authored replay still fails, provide the expanded exception message to identify the actual pair.
