PB02A — Angular motion foundations (incremental replacement patch)
Apply over PB01-R4 Showcase Visual Clarity and Neutral Support/Wind fixes.
Extract into solution root, overwrite listed files. Do not revert prior PB01 changes.

Build in Visual Studio. Level Select > TEST / ROTATION LAB.
Open the collapsible panel. Try angular impulses, torque, center versus offset impulse,
compare body 1 vs 2 inertia (reset between experiments), and body 4 damping.
Outlined NON-SOLID fixtures intentionally do not collide. No solid boxes rotate yet.
Engine Integration Lab has an additional labelled free-spin fixture near spawn.
Graphical workload version 8; compare only like workloads.

Run dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~PB02AngularMotionTests"
Run py Tools\pb01_validate.py --tier quick --headless for all regressions and scaling CSVs.
Use --tier full for extended replays and graphics. No changes to PB01 collision equations or character motor.
See Docs/Architecture/PB02A_Angular_Motion.md for contract and roadmap.

Validation: Python preflight and numerical/static checks in preparation environment; .NET SDK unavailable.
C# compile, actual test outcomes and live rendering require local verification.
