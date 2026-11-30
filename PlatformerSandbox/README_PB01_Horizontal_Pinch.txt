PB01 - Horizontal player/prop pinch recovery candidate
Install: extract into solution root, overwrite. Assumes Dynamic Support Rider and Compile Fix 01 were applied. Includes the Descending Crate Landing changes in WorldSession and PB01CharacterPropTests.

Behavior: a horizontal authored platform squeezing a character against a platform-solid StopPlatform prop triggers the existing transactional platform obstruction retry, with the configured recovery timeout. The player and prop are preserved. Other classified player crushes retain the existing character lifecycle policy; Destroy on an opposing prop does not automatically destroy that prop when the character, rather than the prop, is crushed. Free character side impacts and prop pushing remain on their original paths. This is conservative character/prop coupling, not a new force-driven character solver.

Actual contact-boundary detection handles persistent opposite faces, including sequential contacts. Analytical moving impacts and bounded overlap resolution use exact authoritative contact faces. The strict starting penetration validator remains unchanged; an added final moving-geometry guard rejects an invalid motor endpoint before commit. No exception-text matching or broad suppression.

Regression additions: six mirrored/three spatial-mode world cases (180 ticks from world tick 16200); two direct actual-impact classifications; one strict initial-penetration case. Existing direct rider, descending crate landing, prop friction and reverse recovery tests retained.

Run from solution root:
  dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~PB01"
  dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release

Validation: source review, ZIP integrity only. No .NET SDK available; compile and runtime tests not run. The exact screenshot call stack and collider coordinates were unavailable, so the candidate addresses a concrete contact-classification gap rather than claiming a reproduced crash. If it persists, supply full Call Stack and export report ZIP. Dynamic support prediction mismatches remain separately guarded.
