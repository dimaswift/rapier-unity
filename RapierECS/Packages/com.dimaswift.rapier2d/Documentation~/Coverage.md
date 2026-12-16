# Scope of the 0.1.0 preview

This is a high-level integration of Rapier 2D 0.36.1. The public surface is defined by Runtime/Descriptors.cs and Runtime/RapierWorld.cs. The host Unity project supplies the Threadmill showcase separately.

| Area | Available | Verification |
| --- | --- | --- |
| World | Multiple contexts, settings, fixed steps, collision refresh, disposal, panic guard, quarantine | Creation, cleanup, invalid frames, refresh before first step |
| ECS | SystemBase, fixed group, cleanup components, buffers, Burst IJobEntity, SubScene baker | Manual and system ticks, stable insertion, removal, retry, parallel writeback. Baker compiled |
| Rigid dynamics | Dynamic, fixed and both kinematic modes, locks, damping, gravity, dominance, sleep, CCD, mass, forces, torques and impulses | Falling contacts, motors, bridge, cart, moving platform, rotor |
| Colliders | Fourteen nonempty geometry choices with rounded variants, mixed compounds, multiple child colliders, sensors, material rules, group filters and one-way hook | All geometry kinds created, queried and removed. Mixed compounds, sensor and filter checks |
| Joints | Fixed, revolute, prismatic, rope, spring and generic, multibody insertion, limits, motors, impulse threshold breakage | All joint types plus a multibody hinge, impact and idle bridge trials |
| Soft dynamics | Grid, disk, rope, polygon, polyline, indexed solid and surface meshes, constraints and FEM, clusters, pinning, elasticity, pressure, self contacts, plasticity, tearing and cutting | FEM and constraint replay, grid cut, topology readback, cluster, radial impulse and mesh validation |
| Control and queries | Character movement, PID/PD, ray, projection, point, bounds, shape, linear and angular casts, contact and sensor pairs, debug lines | Filtered query suite, PID rollback and moving character |
| Networking | Tick envelopes, canonical ordering, local checkpoints, bounded history, digest and replay | Invalid packets, buffer reuse, delayed input and exact same-build replay |

## Remaining scope

- The wrapper exposes selected settings and data. Detailed manifold/solver editing, arbitrary physics callbacks, custom broad phases, low-level body inertia controls, all integration parameters, arbitrary joint frames and multi-axis motor editing, multibody inverse kinematics and direct link manipulation remain outside this API.
- Soft-body custom collision skins, arbitrary edge lattices, per-cell material editing, recovery tuning, soft frame proxy management and complete tear remaps remain unbound. The showcase uses triangulated simulated surfaces and procedural seams. Rigid breakage uses impulse thresholds on existing parts.
- Cast shapes are primitives. Arbitrary query predicates, all shape-pair algorithms, the full debug styling API, profiling counters and native parallel pool control remain unbound. The character helper returns displacement and hits. Gameplay decides how to respond and push other bodies.
- A full feature-by-feature upstream conformance suite, production networking stack, remote host tests, cross-CPU determinism, IL2CPP, mobile, WebGL, Windows and Linux builds are outstanding. The Mac player uses Mono. Additional target builds require compatible native plugins.
- Individual UI controls demonstrate representative use cases. See the API guide for operations exercised through code only. Neither passing tests nor the single-machine timing measurements establish production suitability.

## Test entry points

Run the EditMode assembly Rapier2D.Tests. For a tarball installation add the package name to the project's testables list when running the package tests. Run cargo test --release --locked from Native~ for the native suite. The ignored benchmark is selected with cargo test --release --locked -- --ignored --nocapture. Its setup creates 1000 non-sleeping balls and a floor, warms for 120 ticks and times 300 steps. Unity's ThousandBodies test additionally includes component writeback and job completion. These measurements omit rendering, input transport, checkpoint serialization and gameplay.
