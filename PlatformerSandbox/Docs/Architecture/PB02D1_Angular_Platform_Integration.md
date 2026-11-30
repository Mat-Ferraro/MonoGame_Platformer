# PB02D1 — Angular body / prescribed platform coupling

## Scope
PB02D is divided into independently validated increments. D1 adds opt-in platform interactions for the angular lane. The PB01 character motor and linear dynamic solver retain their collision geometry and response rules. Rotating bodies remain non-solid to the player and ordinary PB01 props; D2/D3 must provide actual two-way mixed-body and character support coupling rather than using a rotated envelope as a solid shape.

## Motion and ownership
- Angular body settings may include `Platform` in their mask. Existing fixtures without this mask remain unchanged. Runtime configuration validates the actual rotated shape against live platform bounds.
- The authoritative `MovingPlatformTrajectory` is sampled at the start and end of each angular substep. Adaptive step size considers the fastest platform as well as body motion; substeps are limited by authored turnaround times. At an impact on the endpoint of a leg, the preceding leg velocity is used; the next substep samples the new leg.
- A platform is an infinite-mass prescribed boundary. Its linear velocity participates in normal and tangential relative contact velocity. Contact point impulses affect the angular body, not the authored path. The platform contact material is `Default`, as in PB01.
- Isolated static-floor resting stabilization is not used for platform support. The body must remain responsive to support movement and contact impulses.
- Initial and final rotated geometry are checked, with the existing angular penetration tolerance. Adaptive discrete collision detection is not guaranteed continuous rotational CCD.

## Compression and transactions
If positional projection exhausts its budget, the solver examines the unresolved contact island. It classifies platform compression only if an active moving boundary closes into the island and an opposing boundary is present. This is conservative; not all arbitrary multi-axis constraint jams are classified. Unclassified failures remain strict faults. A `StopPlatform` member takes precedence; WorldSession retries the uncommitted tick with the offending platform paused using the existing configurable recovery timeout. All-Destroy islands stage deletion and retry from original inputs with fewer bodies. No body, deletion, metrics or pending impulses commit before both lanes succeed. Legacy support previews do not run the angular solver.

`PlatformContacts` now includes angular manifold contact-point samples in addition to legacy impact counts; do not interpret it as unique contact pairs. Existing angular contact/substep metrics remain. Workload 10 establishes a new graphical baseline.

## Authored fixtures
Rotation Lab: #11 box rides platform 8001 (x32–36); #12 disk is pushed by wall 8002 (x40–41, then +4); #13 disk is trapped beneath descending platform 8003 (x48–52), default StopPlatform. All three have platform collision enabled. Engine Integration Lab: #18 box rides platform 8003 (x64–68). All earlier fixtures retained. The visible Reset Rotation Lab command restarts the level, including platform playback, rather than reinstalls bodies at a potentially conflicting intermediate position.

## Validation
Build the solution and run `dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~PB02PlatformAngularTests"`, then all PB02 and PB01 tests. Run `py Tools\pb01_validate.py --tier quick --headless` and after manual acceptance `py Tools\pb01_validate.py --tier full`. The new scaling test writes PB02D1_platform_scaling.csv to the report directory (8/32/64 bodies, mean/p95 time, allocation, platform contact samples, substeps). Validate the three stations, toggling collision, StopPlatform/Destroy, pause/reverse, and all earlier PB01/02 interactions. Python test tooling is runnable without .NET; C# compilation and runtime must be validated on Windows. No GPU acceleration required.
