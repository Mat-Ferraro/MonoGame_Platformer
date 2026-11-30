PB01-R4: Neutral moving support + wind zero-time loop fix

Apply over PB01_R4_Showcase_Visual_Clarity and preceding PB01 patches.
Only character motor endpoint normalization, watchdog diagnostic and regression tests changed.
At neutral/reversal zero personal velocity, compare exact world transport sum before reconstructing personal velocity. No epsilon, watchdog limit changes, collision bypass, or time skipping.

Tests (from solution root):
  dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~MovingSupportWindCruiseRegressionTests|FullyQualifiedName~MovingPlatformSubResolutionRideTests"
  dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~PB01"
  py Tools\pb01_validate.py --tier quick --headless

Numerical reproduction verified for both signs; C# compile/runtime not executed in packaging environment.
