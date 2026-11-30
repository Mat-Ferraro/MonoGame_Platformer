PB02B — Rotated Collision Geometry
Apply over PB02A_Angular_Motion_Foundations at the solution root. Full replacement source files and additive files included. No changes to PB01 or PB02A integration equations, authored content or collision masks.

1. Rebuild solution in Visual Studio.
2. dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~PB02"
3. TEST / ROTATION LAB: select body, enable PB02B CONTACT PROBE, choose target box/circle, angle, distance, apply angular/linear impulses. Look for accurate shape contact, normals and predicted hit outline, not AABB-only contact. Repeat on integrated showcase body 15.
4. py Tools\pb01_validate.py --tier quick --headless

New geometry queries are intentionally non-solid. PB02C is the next step for collision-generated torque and physical collision response. See Docs/Architecture/PB02B_Rotated_Collision_Geometry.md for contracts, limits, and benchmark CSV.

Packaging: original PB01 source archive plus chronological patches through PB02A. No local user changes after PB02A available. Python tooling suite 16/16 passes; independent numerical checks pass; C# SDK unavailable, build/test/live rendering unverified.
