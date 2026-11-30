PB02C — Flat box resting-contact stabilization

Apply over PB02C_Angular_Collision_Response.zip at the solution root.
Only AngularContactSolver.cs and PB02AngularContactTests.cs are replaced.

The existing sequential contact solver leaves small pose/velocity residuals
when boxes settle on flat terrain. A bounded resting-contact correction now
canonicalizes nearly stationary boxes on a single fully supporting horizontal
terrain face (angle within 0.002 radians of a quarter turn, linear speed <=
0.02 world units/sec, angular speed <= 0.02 rad/sec and corner speed <= 0.02).
Requires downward gravity, friction, actual contact, no queued external input,
no other active contact, and non-overlapping corrected geometry. It does not
add a sleep state, modify global damping, change PB01 or freeze circles.
Stacks, multiple terrain contacts, and partial ledge support remain unchanged.

Run:
  dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~PB02AngularContactTests"
  dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~PB02"

Manual: reset Rotation Lab, select #5, let it settle, apply +/-1 angular impulse,
wait for it to settle again and verify its pose is stable. Apply kick or tip;
verify it immediately moves again. Confirm circles still roll, stacks still
support bodies, and PB01 interactions are unchanged.

Validation: an independent floor-only numerical model reproduced residual
pose drift in both impulse directions and had identical final 600 modeled
states after stabilization. This is not C# execution. The .NET SDK is not
available in the authoring environment; build and test execution are pending.
