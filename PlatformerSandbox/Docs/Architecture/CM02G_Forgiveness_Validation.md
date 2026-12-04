# CM02G — movement forgiveness and integration candidate

## Apply

Baseline: project text snapshot + CM02E_Pole_Vault_Ladder_Clearance_Fix + CM02F_Swimming_and_Diving. Copy only the replacement/new files from this archive over that baseline. No original engine integration level is overwritten. New content is discovered using the existing LDtk catalog; all five new labs are under Advanced Movement Labs (scrollable).

## Design decisions

- Existing `BufferedJumpInput` and wall grace remain authoritative; no duplicate jump buffer. File configuration supplies 0.10 s coyote time and 0.12 s jump buffer; direct library callers with unspecified settings keep their world defaults. Changing timing resets queued jump state.
- Dash buffer: 6 future fixed updates (100 ms at 60 Hz), consumed only when the ordinary dash is eligible; queued dash uses aim at execution, is cleared by jump, entering water or attachment, cancellation and input-context boundaries. A fresh valid dash may still detach an attachment. Invalid dash cannot detach a rope or ladder.
- Held-grab buffer: 9 future fixed updates (150 ms); a held early grab may retry a valid target. Release cancels it; no delayed auto-grab from a released tap. Existing climb contact, rope line of sight and body-path checks stay in place. Rope staging sees the same pending grab window. Ladder/rope contact climb remains held-axis based. Climb regrab delay remains 12 ticks by default. Ledge tolerance default remains 0.25 world units.
- Ceiling correction: at most one per ordinary jump by default, 15% of current width (configurable to 25%). Static axis-aligned roof underside only, two shape-swept legs, no correction near moving geometry. No blanket ground-step snap or curved-surface assist added. The old non-surface assistance policy is unchanged.
- Existing momentum semantics intentionally retained: swing release tangent, climbing release boost, support velocity, swimming current/exit; invalid dash no longer releases a constraint. No wholesale movement-state-machine rewrite. Full transition matrix remains manual verification work.
- Input settings: existing CM02 tuning panel -> INPUT BINDINGS. Unused curated keyboard keys and pad buttons only; menu/developer controls are reserved. Horizontal direction threshold and aim deadzone adjustable. Digital direction remains digital; no new proportional ground speed. Vertical arrow alternatives and D-pad are fixed. Remap saves to `%LOCALAPPDATA%/PlatformerSandbox/Settings/input.json`; restore defaults from panel. Normal menu navigation is not remapped. Settings errors fall back to defaults or display save failure. Input boundaries clear queued actions, and advanced action buttons must be released before rearming.
- Engine integration clone retains original visual/lighting/particle authoring and rigid-body fixtures, adds a water volume, a swing and one-way platform; original remains untouched. Art assets must already exist in the local project. Lighting is permitted on the clone, not enabled on ordinary graybox CM02 labs. No new audio assets are required.

## Validation

1. `python Tools/test_cm02.py` (16 tests passed in preparation environment; content only).
2. `dotnet test --filter FullyQualifiedName~CM02ForgivenessTests` (not run here; no .NET SDK).
3. `dotnet test` (not run here).
4. `$env:PS_CM02_BENCHMARK_DIR="$PWD\TestResults\CM02G"`; `dotnet test --filter FullyQualifiedName~DeterministicMixedInputReplayAndWorkload` records baseline/candidate fixed-tick workloads. Baseline uses CM02F-equivalent disabled new assist options, not a separately compiled historical binary. Compare multiple runs; no performance claim until measured locally.

## Manual acceptance (new labs)

- Movement Forgiveness: walk off a ledge and jump just before/after the grace window; early landing jump; ceiling edge correction on/off; blocked wide roof does not allow passage. Try dash during cooldown and after expiration. Check debug HUD queue and corner counts.
- Attachment Forgiveness: press and hold grab slightly early; release before reaching target; repeat with window off; check ladder, pole, rope, grapple, zip and ledge acquisition and line-of-sight rejection.
- Momentum Transitions: swing/jump/dash, climb to other support, current/land transitions. Invalid dash on attachment must not detach. Repeat with assistance off.
- Advanced Traversal: traverse the mixed route with water, wall, rope, one-way and moving platform, including death/respawn. Test crouch clearance, aerial charges and repeated transitions.
- CM02 Engine Integration: inspect lights/particles, moving platforms, dynamic props, water and attachments together; compare baseline Engine Integration Lab and confirm no regression. Validate actual rendering/lighting performance on local GPU.
- Input: select keyboard and gamepad with F8, change bindings in tuning panel, check the reference, restart and verify persistence, restore defaults; verify held controls after pause, disconnect, device change, and panel capture do not generate a new advanced action. Check reserved keys and duplicate bindings are not offered.

## Remaining acceptance / limits

The .NET SDK and complete binary art assets are not available in the preparation environment. The C# build, unit tests, actual level navigation, all manual behaviors and rendering are not verified. The new fixtures are focused graybox layouts; an exhaustive obstacle course including every mechanic and a complete cross-state coverage matrix remain follow-up acceptance tasks. Generic wall/ledge corner corrections beyond the implemented conservative ceiling path, arbitrary chord remapping, full analog speed control and controller-specific UI navigation remapping are not implemented. Treat this as a candidate rather than CM02 sign-off.
