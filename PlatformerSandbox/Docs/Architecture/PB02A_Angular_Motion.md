# PB02A — Angular motion foundation

PB01 remains the translation and contact baseline. The character is still kinematic. All old fixtures are rotation-locked by default. PB02A adds true angular integration to `DynamicBodyWorld`; rotation-enabled bodies must have collision mask `None`. This is a deliberately non-solid intermediate capability, not rotated collision support.

## Contract
- World coordinates Y-up; positive angles and angular velocity are counter-clockwise. Radians and radians/sec. Orientation wraps to [-π, π].
- Center of mass = box center, uniform rectangular lamina, I = m(w²+h²)/12. The material/mass definition remains authoritative. Editing mass preserves velocity rather than angular momentum (an explicit developer edit).
- Torque and angular impulse are queued for one successful step. Offset force/impulse uses a world-axis lever arm relative to the current center (cross product r × F or r × J); center force/impulse has zero angular contribution. The caller may transform a local offset via AngularMotion.TransformOffset.
- Semi-implicit integration: ω' = (ω + J/I + τΔt/I) exp(-dΔt); θ' = wrap(θ + ω'Δt). Angular damping is independent of material linear damping. Free spin is not rolling friction. A failed step leaves pending angular inputs and committed state unchanged. Support previews do not integrate or consume angular inputs.
- Existing axis-aligned collision bounds remain unchanged; a separate tight rotated AABB is used for presentation culling and detached observation. It is not a new narrow-phase collider. A non-solid rotation fixture is outlined and labelled. Static, platform and character snapshots cannot have angular motion.
- Collision-mask validation prevents enabling solid rotation by accident. Locking rotation explicitly resets angular pose and inputs. No automatic rotational contact response yet.

## Acceptance
Dedicated Rotation Lab: four fixtures, selectable IDs, different inertia, damping and initial angular speeds; visible torque and impulse controls, reset, grid toggles. Integrated Engine Integration Lab adds non-solid fixture 15 near the start. All PB01 bodies, geometry and lights preserved. Workload 8 supersedes workload 7 for graphical baselines.

Run `dotnet test .\PlatformerSandbox.Tests\PlatformerSandbox.Tests.csproj -c Release --filter "FullyQualifiedName~PB02AngularMotionTests"`, then the entire suite. `py Tools\pb01_validate.py --tier quick --headless` also runs the PB02 tests and captures their scaling CSV under each mode. For a dedicated baseline, set `PS_PB02_REPORT_DIR` to an output directory; scaling compares 8/32/64 non-solid bodies, locked vs rotating, and records CPU mean/P95 and allocations. Full tier executes 10,000 replay ticks per spatial mode. Compare like-for-like data on the same machine. No machine-specific performance thresholds.

## Next increments (proposed)
PB02B: oriented rectangle/circle geometry, broad-phase bounds and narrow-phase manifolds; conservative continuous collision handling and deterministic geometry tests.
PB02C: angular contact impulses, restitution/friction at contact points, stable resting and stacking, terrain/body interactions; preserve PB01 locked-body path.
PB02D: rotating props with moving platforms and kinematic player, support normal rules, crush, LDtk and presentation integration, dedicated & mixed stress replays.
PB02E: final validation and baseline. Hinges/joints and arbitrary convex polygons only when gameplay needs justify them. Rotation cannot be enabled on solid props until the collision and support behavior are actually implemented and validated.
