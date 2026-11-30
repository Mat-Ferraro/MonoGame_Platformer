PB02D1 - repeated-kick performance fix
Apply over PB02D1_Angular_Platform_Integration.zip. Full replacement files only.

Changes:
- Circular spin no longer contributes to geometric substep sizing (it remains in contact-point velocity and orientation integration).
- Determine adaptive step size from each potentially interacting pair's relative translational and box rotational speed, and that pair's minimum half extent. Reject a distant pair only if the AABB axis gap exceeds the conservative possible closure in the proposed step. Preserve 240 Hz maximum step, per-pair 10% feature travel, platform turn boundaries, solid-box rotation budget, 512 substep watchdog, all 16 velocity iterations and 64 projection pass limit.
- Exact full-pass position fixed point routes directly to the existing unresolved-contact checks; it does not suppress a penetration, lower its tolerance or change crush policy.
- Cache immutable shape axes, radius and bounds; share terrain shapes and platform samples across contact pairs. Circle shape cache ignores angle.
- Rotation panel shows last committed dynamic step milliseconds, projection passes, and selected body velocity. These counters exclude discarded world retries; frame update time and the repeat-kick test's full world step timing include those retries.

Validation on target:
  dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~PB02D1KickPerformanceTests|FullyQualifiedName~PB02PlatformAngularTests"
  dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~PB02|FullyQualifiedName~PB01"
  py Tools\pb01_validate.py --tier quick --headless

New test workload: five kicks of +/-5 on authored disk 13, two ticks apart, with 360 ticks of follow-up in each direction. CSV files PB02D1_kicks_left.csv and PB02D1_kicks_right.csv in the existing report directory include full world mean/p95/max timings, peak committed substeps/projection passes, speed, stops and recoveries. No machine-specific timing assertions.

Manual: restart Rotation Lab, choose 13, issue five KICK RIGHT/LEFT actions quickly. Watch FPS/TPS, selected velocity, ANGULAR CONTACT POINTS / SUBSTEPS, LAST DYNAMIC MS / PROJECT PASSES, and platform stops/recovery. Compare with contact/geometry overlays disabled if needed. Repeat with body directly under platform 8003 and on open floor. Verify crush retreat, rolling and normal momentum.

Limitations: the reported 2 FPS has not been profiled on the user's machine; this patch removes identified workload amplification rather than asserting a measured FPS recovery. Angular solver remains adaptive discrete, not certified CCD. All-pairs candidate creation and the global committed substep loop remain. The exact fixed-point check does not detect every stagnating island or oscillation. .NET SDK unavailable in authoring environment; C# compilation/runtime/benchmark results pending. Existing Python tooling tests: 18 passed. No change to PB01 solver, materials, kick magnitudes or authored levels.
