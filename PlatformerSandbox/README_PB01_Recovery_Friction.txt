PB01 - Blocked platform timeout and simultaneous terrain friction

Apply to the PlatformerSandbox solution root (the directory containing PlatformerSandbox.sln). All five .cs files are complete replacements based on PlatformerSandbox(2).zip. No earlier directional recovery patch is required. Back up or commit first.

Changes:
- StopPlatform only on existing compression classification; free bodies are pushed.
- After a 250 ms default simulation-time obstruction pause, reverse the current ping-pong leg and resume. Per-platform lab options: HOLD, 100 MS, 250 MS, 500 MS, 1 S, 2 S. Manual Pause cancels auto-recovery; manual Reverse releases obstruction pause. Two blocked directions retry at the configured interval, not in an infinite same-tick loop. At authored endpoints the existing trajectory only permits the inward leg.
- Apply existing material friction to secondary inward terrain contacts before inelastic constraint closure. Character boundaries retain their no-friction policy. No global damping or material tuning. Zero gravity / zero normal impulse or zero friction can intentionally permit coasting. Secondary restitution and full stack load distribution remain outside scope.
- No character motor, level, fixture, material or rendering changes. Recovery options are runtime-only; they reset with the WorldSession. Previous tick rollback granularity unchanged.

Validation:
- Run from solution root: dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~PB01"
- Added 8 parameterized cases (3 spatial friction modes, 1 released chain, 2 recovery directions, 1 hold/manual pause, 1 free grounded chain push).
- Run the existing PHYSICS_INTERACTION_LAB: choose 250 MS recovery and StopPlatform on bodies. Test wall pushing and retreat, elevator downward obstruction and ascent, wood/stone slowing to rest after push release, ice sliding farther, and manual hold and Destroy behavior. Use selected body's VELOCITY and PLATFORM RECOVERY ATTEMPTS to observe.
- The ZIP and source paths were checked; .NET SDK is not installed in this environment, so C# compilation, regression execution, and interactive validation were not performed.
