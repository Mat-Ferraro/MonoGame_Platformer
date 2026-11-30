PB01 - Landing Handoff and Horizontal Pinch Recovery

Prerequisite: PB01_Descending_Crate_Temporal_Boundary_Fix (and preceding patches).
Extract into the solution root, overwrite the four C# source files; the fifth is a new test file.

The jump motor now reports actual integrated time and validates against geometry at landing, not future geometry. The parent processes the remaining interval on a staged controller when moving geometry exists and the rider has no moving support, preserving existing moving-support carry and static-only landing behavior. Confirmed closing horizontal corridors at rejected endpoints become CharacterCrushException, preserving the existing WorldSession StopPlatform retry path. Other overlaps remain strict faults with improved diagnostics.

Tests: dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~PB01LandingWallHandoffTests"
Then run all PB01 tests and the full suite.

Validation: ZIP/source inspection and numerical fixture timeline check only. The .NET SDK is not installed in the analysis environment; compilation and runtime testing were not performed. The user supplied stack trace does not include collision coordinates or the exact movement sequence, so the reported incident is not confirmed fixed. No exception suppression, fault policy change, or new penetration tolerance.
