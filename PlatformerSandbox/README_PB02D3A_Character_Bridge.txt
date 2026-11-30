PB02D3A — Locked mixed-body character coupling
Apply over PB02D2 Mixed Body Contacts. Extract into solution root.
Rotation Lab: crate 15 now blocks and can be pushed by the player; crate 16 remains an opt-in comparison. Disk 14 can receive momentum through crate 15 but still has no direct player collision.
Engine Integration Lab: crate 19 is enabled. The rotation panel exposes CHARACTER COLLISION for locked boxes. Use existing character push force controls and move away before changing contact solver.
Run: dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~PB02D3LockedCharacterTests"
Then: dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~PB02|FullyQualifiedName~PB01"
Then: py Tools\pb01_validate.py --tier quick --headless
Graphical workload version is 12. See Docs/Architecture/PB02D3A_Character_Bridge_and_Unification.md for scope and migration gates.
Limitations: no direct player collision with oriented boxes or circles; sampled support paths are approximate; changed preview endpoints reject the tick. No C# SDK available during package preparation, so compilation and test execution are pending.
