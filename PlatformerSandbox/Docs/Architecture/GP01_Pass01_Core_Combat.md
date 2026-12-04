# GP01 Pass 01 — Core combat and melee

## Baseline and installation
Incremental full-file replacements against the supplied PlatformerSandbox(5) snapshot plus CM02E ladder fix, CM02F, CM02G, and CM02G compile fix, in that order. User reported CM02G provisionally good. No C# compilation was possible in the preparation environment. Extract over the current project root. Build before running the labs.

## Runtime contract
- `CombatWorld` is framework-independent, fixed-tick gameplay logic. Player, scripted enemies and dummies share profiles, attacks, hit policies, resistance rules and stable IDs. Health is separate from physical geometry. Combat uses positive-Y-up coordinates.
- `WorldPlayerCommand.CombatInput` and `CombatHealing` are semantic inputs; `WorldSession.Step` advances combat exactly once after a successful physical commit. `WorldStepResult.CombatEvents` contains the committed outcome batch; ordinary snapshots do not replay it. The physics rollback transaction does not yet encompass combat; a combat exception after physics commit is fatal rather than rolled back. Combat is opt-in for these levels only. `WorldCombatAdapter` currently binds physical player ID 1 to the combatant; script/dummy positions are independent. Lethal player hits queue the existing death lifecycle on the next physics tick, with 45-tick respawn delay in combat labs. Health restores on committed respawn, with temporary immunity. Other levels retain their prior lifecycle settings.
- `CombatProfile` includes team, max HP, hurtbox scale, invulnerability ticks and case-sensitive custom damage type multipliers (0 immune, 0.5 resistance, >1 weakness). Health clamps to [0,max]. No friendly fire; dead targets cannot be healed. One hit per target per attack, including immune contact. Hits are collected before damage and resolved in stable source/target ID order: mutual lethal attacks trade, competing hits may be denied by earlier immunity/death. This is an explicit deterministic policy, not a global player-first override.
- Startup, active and recovery are configurable integer ticks. Facing locks on start (including scripted opponents). Buffered attack keeps the direction at press time and expires after its configured interval. Jump/dash requests can cancel recovery if enabled; movement is otherwise unrestricted. Input boundaries clear buffers. These are request-based cancellations, not yet accepted-action/state-dependent cancellation; attack combos and advanced movement gating remain Pass 02.
- Rectangular combat volumes are independent of the motor. Translated AABBs use relative swept overlap over the committed tick; if posture size changes, maximum endpoint extents are conservative. Static and moving rectangular obstacles use an endpoint center-line obstruction check. This is not an exact continuous world/shape occlusion solver; rotating/curved terrain, dynamic props, exact attack contact points, authored polygonal hitboxes and multi-hit windows remain future work. Feedback is at target center, not exact contact.
- Player outgoing reach scale 1.10; player hurtbox scale 0.90; enemy outgoing scale 0.90; enemy hurtbox scale 1.10 (per-fixture overrides possible). Physical colliders unchanged. Geometry toggle sets both scales to 1.0 for comparison. Default player startup/active/recovery = 2/4/6 ticks (33/67/100 ms); scripted standard enemy 27/9/27 (450/150/450 ms). Player input buffer 7 ticks and post-hit immunity 45 ticks. No new physics motor or AI subsystem.
- Authored fixtures use `Content/Physics/GP01Combat.json`, keyed by LDtk scene ID, with world-space target centers and dimensions. LDtk authors level collision/spawn, while the JSON authors combatants. Scene preparation loads and validates the sidecar before activating the scene. A visual LDtk Combatant entity importer is deferred.
- Presentation reads only committed events. Graybox warning/active regions, health bars, hit flash, radial spark marks and distinct cue IDs provide early feedback. Cues reuse the existing test WAV samples; not final audio. No hitstop, knockback, recoil, full animation or VFX pipeline integration yet. Disabling impact feedback suppresses audio/flash/sparks, not functional attack visuals, and does not change gameplay state.

## Controls and tuning
Main menu > Select Level > Combat Labs. J / right trigger attacks by default; hold up/down for vertical attack, otherwise horizontal aim or last facing. Keyboard/gamepad binding screen includes AttackKey and PadAttack. Legacy configurations with occupied right trigger choose the first valid unused button. J is reserved for attack rather than movement remapping. F1/Back opens controls, Tab/LB opens the existing lab tuning panel; choose Combat Tuning. Toggle geometry, hitbox debug and feedback; tune player timing and buffer, enemy windup, and recovery cancellation; heal 25 HP; R/T restarts encounter. Settings edits to attack definitions cancel the current attack. Combat tuning is scene-local, input bindings persistent. Scripts continue while game is running; use a safe position to tune.

## Manual acceptance
1. Combat Basics: strike normal, resistant and immune targets. Verify 10, 5 and 0 damage respectively; heal and cap HP, take repeated scripted hits, observe immunity, defeat enemy and player, confirm player respawn and no duplicate death.
2. Hit Detection: low and elevated dummies, adjacent targets, wall between attacker and target, and high-speed approach. One swing may strike multiple targets once each. Check actual red boxes vs green hurtboxes; test all four directions.
3. Hitbox Forgiveness: repeat near-boundary attacks with geometry ON/OFF. Player outgoing/receiving advantage should be visible without changing physical movement. Third dummy intentionally has a smaller hurtbox.
4. Melee Combat: move/jump and strike in all directions, test early attack input and recovery cancel with jump/dash. Verify no phantom attack after focus/remap/pause/device change.
5. Attack Telegraphing: observe quick/normal/heavy scripted windups, warning region, locked direction, active window and counterattack recovery. Step away before contact; adjust windup to compare.
6. Combat Challenge: traverse elevated platforms and attack the mixed dummies; verify previous movement features remain intact and restart clears combat state. Stationary targets are nonblocking combat fixtures, not physical bodies. Full integration with mobile enemies and props is later.
7. Toggle impact feedback: no change to damage, timing or hit geometry; swing/hit/immune/death sounds differ in the baseline test samples.
8. Check keyboard and gamepad mappings, pause and reset behavior, then run all prior movement labs.

## Automated checks
From the repository root:
```
python Tools/test_gp01.py
python Tools/test_cm02.py
dotnet test --filter FullyQualifiedName~GP01CoreCombatTests
dotnet test
```
For a repeatable headless 64-target workload and CSV:
```
$env:PS_GP01_BENCHMARK_DIR = "$PWD\TestResults\GP01P01"
dotnet test --filter FullyQualifiedName~DeterministicCombatWorkload
```
The workload logs candidate checks and elapsed CPU time for repeated identical input. It is not a GPU/render benchmark, does not establish a performance threshold, and has not run here. Pairwise scan is intentionally simple for small encounters; broad-phase indexing and stress optimization are deferred. Python preflight validates the six LDtk fixtures, positions, references, profile defaults and cue sample references. It is not a C# compiler. No final runtime or balance acceptance is claimed.

## Next pass
Pass 02: advanced attacks and physical reactions (knockback/recoil/pogo, charged and combo attacks, stun/stagger/poise, committed movement integration and more flexible attack tracking). Keep Pass 01 behavior as the regression baseline. Later passes add defensive/ranged mechanics, full combat juice and performance/integration.
