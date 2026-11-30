PB02D3A stabilization: platform/rigid-body compression outcomes
==============================================================
Prerequisite: PB02D3A Locked Character Bridge, after PB02D2.
Extract over the solution root. Five C# replacement/new files, plus this README.

Normal WorldSession.Step no longer throws PlatformPropCompressionException for
classified rigid-body obstruction, including both angular and analytical solvers,
preview passes and the Destroy/StopPlatform policy loops. Expected obstruction
returns PlatformCompression, and WorldSession retries with paused playback as
before. Unresolved numerical faults still throw. Failed attempts must not commit
body states, queued inputs, events, or counters. The existing public Advance and
PreviewSupportMotion throwing wrappers remain for strict/legacy direct callers;
normal world stepping uses TryAdvance and TryPreviewSupportMotion instead.

CharacterCrushException is still thrown by the character motor and caught by
existing gameplay policies. Horizontal character pinches that become platform
obstructions return a result from WorldSession instead of a second exception.
Migration of character crush detection through all analytical scheduler layers
is a separate outstanding task; do not hide it with debugger settings. The
stale process ID startup ArgumentException is unrelated and unchanged.

Test from solution root:
  dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~PB02D3CompressionOutcomeTests"
  dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~PB02|FullyQualifiedName~PB01"
Seven new test instances count first-chance platform compression exceptions on
the test thread, verify rollback and destroy policy, and exercise recovery and
Rotation Lab. Existing explicit throwing API tests remain unchanged.

Validation: existing Python PB01 suite 19/19 passed. Source inspection and ZIP
integrity checked. No .NET SDK in this environment; compilation and C# execution
unverified. No geometry, force, damping, or timing settings changed.
