# CM02F — Swimming and diving implementation candidate

## Installation
Apply the ZIP at the PlatformerSandbox project root, over the accepted CM02E ladder-clearance fix. Only new or changed full replacement files are included. Do not remove any existing project files.

## Architecture
- `WaterVolume` is a non-solid LDtk entity imported through the existing movement-zone registry. The authored profile is immutable and staged with the existing character motor. No dynamic player or fluid simulation.
- Water is detected from positive body overlap on fixed ticks. Entry threshold is 18%, retained threshold 8%; greatest overlap wins and ties use lowest authored ID. Submersion is area fraction, not just feet or center.
- Surface/underwater modes use the same true-shape surface solver. Swimming velocity is applied once per tick, then solid contacts clip velocity through chronological substeps. Swimming does not grant ground jump charges. Water exit uses the existing launch path and suppresses re-entry while departing upward. Entry interrupts dash, dive, and attachment transport; surface grab can hand off to a reachable existing attachment.
- Y is up. Neutral vertical input receives authored net buoyancy and exponential drag; deliberate up/down controls target swimming velocity. Surface swimming holds the body center at or below the waterline; jump is the intentional upward exit. Horizontal shore exit is ordinary movement on the next fixed tick. Currents are velocities, not position teleports; swimming speed is relative to the current. Positive buoyancy floats, zero is neutral, negative sinks. Entry detection and boundary transitions are tick sampled rather than analytically scheduled fluid-boundary events.
- Water does not change rigid-body gravity, materials, or collision filters. The aquatic challenge uses the existing DynamicBodies.json sidecar and shared contact domain. No water rendering shaders, oxygen, combat or water-specific VFX.

## Validation
Open Select Level > Aquatic Movement Labs. Controls use the existing movement keys/stick, up/down, jump, dive and grab. Help remains collapsible. Water volumes have a blue tint, waterline, and current arrow. Tuning permits enabling/disabling swimming and scaling swim speed.

| Level | Manual acceptance |
|---|---|
| Swimming | Walk off the bank, swim both directions, release horizontal input, float, reverse smoothly, jump back onto a bank. |
| Diving | Hold down to submerge, use dive, swim up, release input for buoyant rise; test the underwater ledges/floor. |
| Water Currents | Drift in opposing horizontal and downward currents, swim against them and cross their shared boundaries. |
| Water Transitions | Fall from the high ledge, jump out onto islands, walk off again, dive to submerged ledges, repeat at high speed. |
| Aquatic Challenge | Enter water, swim against props and moving platform, reach the rope with grab and ladder with grab/up, dismount to elevated terrain and one-way platform; test repeated transitions. |

Run from project root:

```powershell
python Tools/test_cm02.py
dotnet test --filter FullyQualifiedName~CM02AquaticMovementTests
dotnet test
$env:PS_CM02_BENCHMARK_DIR = "$PWD\TestResults\CM02F"
dotnet test --filter FullyQualifiedName~DeterministicReplayAndBoundedSubsteps
```

The workload CSV compares a dry run with two deterministic aquatic runs (divide the aquatic elapsed time by two for an approximate per-world cost; no machine-independent latency claim). Existing full test suite remains the regression gate. The Python content suite was executed and passed 15 tests. The .NET SDK and complete project build metadata are not available in the preparation environment, so no C# build/test result or gameplay performance claim is made. This is an implementation candidate pending local compilation and manual acceptance.
