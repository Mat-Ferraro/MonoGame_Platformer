PB01 - Descending Crate Landing Fix

Apply to solution root after PB01 Dynamic Support Rider Fix and Dynamic Support Compile Fix 01. Overwrite the two C# files. This is an incremental replacement-file patch.

Airborne characters now receive solver-traced motion for prospective crate top contacts; the existing moving-floor collision and remaining-tick ride code handles acquisition. Only established support or actual top contact promotes a preview exclusion to the final rigid-body solver. Stationary prospective crates keep their static collision path. No event suppression or particle changes. Existing prediction endpoint / penetration guards remain active.

Tests: six new parameterized instances (drop and jump-return, each Reference, Indexed and Verify). Checks single landing, continuous grounding, matching support plane and velocity, no penetration or false platform stops.

Run from solution root:
  dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~PB01"

Validation: source diff reviewed, archive integrity verified. No .NET SDK available in the authoring environment; build and test execution are not verified. The preview pass may now also run during airborne ticks with crates below the player. Complex simultaneous interactions that change a predicted support endpoint still reject the tick rather than commit inconsistent geometry.
