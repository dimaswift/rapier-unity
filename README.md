# Rapier 2D for Unity Entities

**`com.dimaswift.rapier2d`** is a Unity Package Manager package for fixed-step 2D physics with stable IDs, batched commands and local rollback. It ships with the Rust bridge, a macOS ARM64 plugin, EditMode tests and an optional SubScene baker. Threadmill is a separate 3D demo driven by the same 2D simulation.

[Install and run an example](RapierECS/Packages/com.dimaswift.rapier2d/README.md) · [API](RapierECS/Packages/com.dimaswift.rapier2d/Documentation~/API.md) · [Networking](RapierECS/Packages/com.dimaswift.rapier2d/Documentation~/Networking.md) · [Coverage](RapierECS/Packages/com.dimaswift.rapier2d/Documentation~/Coverage.md) · [Play Threadmill](RapierECS/README.md)

![Threadmill running a motorized toy cart and deformable toys](RapierECS/Documentation/Threadmill.png)

## Compatibility

| Component | Preview 0.1.0 |
| --- | --- |
| Unity | 6000.7.0f1 |
| ECS | Entities and Collections 6.7.0, Burst 2.0.0 |
| Physics | Rapier 2D 0.36.1, single precision, enhanced determinism, sequential solver |
| Tested platforms | Apple silicon macOS Editor and Mono standalone player |
| Native toolchain | Rust 1.97.1, pinned dependencies in `Cargo.lock` |

The existing plugin is ready to use on the tested platform. Other targets require native builds and validation. Cross-architecture replay and IL2CPP remain unverified. The package can run without URP, the Input System or a network transport.

## Add the package to a game

In Unity Package Manager, choose **Install package from Git URL** and paste the pinned URL.

```text
ssh://git@github.com/dimaswift/rapier-unity.git?path=/RapierECS/Packages/com.dimaswift.rapier2d#v0.1.0
```

The path selects the UPM package within the repository. Git needs read access via SSH. For a local install or migration from the earlier preview, see the [package guide](RapierECS/Packages/com.dimaswift.rapier2d/README.md). It includes a complete ECS example and a direct native-world example. The clean-install checks compile and run those examples.

## Run the demo

```sh
git clone git@github.com:dimaswift/rapier-unity.git
cd rapier-unity/RapierECS
```

Open the **RapierECS** directory in Unity Hub, open `Assets/Scenes/Threadmill.unity` and press Play. The package is already embedded. Use **1–9** to change stages and **Space** for the selected action. **H** switches the physics rate between 60 and 120 Hz, **I** toggles interpolation and **G** shows collision geometry.

| Try | What to look for |
| --- | --- |
| **2** then **Space** | Cutting a pinned FEM grid creates separate deformable pieces. |
| **3** then **Space** | A falling weight breaks the bridge's impulse-limited joints. |
| **5** then **F** | A repeatable throw makes it easy to compare interpolation and fixed rates. |
| **7** then **Space** | Two simulations compare checkpoint bytes after correcting a delayed command. |
| **9** then **B** | A benchmark sweeps 250–4,000 awake beads at both rates. |

The [demo guide](RapierECS/README.md) covers the other stages, clock behavior, CLI builds, SolidCraft sources and performance measurements.

## How a tick works

1. The game assigns stable IDs and submits a command buffer for one fixed tick. The ECS system collects topology changes in ID order and sorts commands by sequence and body ID.
2. The [managed world](RapierECS/Packages/com.dimaswift.rapier2d/Runtime/RapierWorld.cs) sends the batch through a checked [native interface](RapierECS/Packages/com.dimaswift.rapier2d/Native~/src/ffi.rs). Each context owns its Rapier state.
3. The [simulation system](RapierECS/Packages/com.dimaswift.rapier2d/Runtime/RapierSimulationSystem.cs) publishes motion, transforms, events and tick number. It uses a Burst job for writeback.
4. The renderer can interpolate completed poses locally. Gameplay reads the authoritative state. For prediction, keep game-state history and a tick-indexed input journal alongside trusted local physics checkpoints.

The integration supports rigid bodies, continuous collision detection, sensors, material rules, compound colliders, scene queries, impulse and multibody joints, break thresholds, character movement, PID control, deformables and cutting. The [coverage matrix](RapierECS/Packages/com.dimaswift.rapier2d/Documentation~/Coverage.md) tracks unbound features, including detailed solver hooks, multibody IK and complete soft-body tear remaps.

## Reproduce the checks

Run these commands from `RapierECS` on an Apple silicon Mac. Set `UNITY_EDITOR` to the path to `Unity.app` if the editor is installed outside the standard Hub directory. The checks use separate Unity projects. A first import can take several minutes.

```sh
python3 Tools/package.py
./Tools/check-package.sh
./Tools/check-package.sh --git
./Tools/check-embedded.sh
python3 Tools/check-peers.py
./Tools/build-demo.sh --capture
python3 Tools/check-flight.py
```

| Check | Evidence under `RapierECS/Builds` |
| --- | --- |
| Tarball and pinned Git installation | `consumer.xml` and `git-consumer.xml` with the package tests and three README examples |
| Embedded integration | `tests.xml` with EditMode results |
| Loopback | `peer-authority.log` and `peer-prediction.log` with 64 corrections over 1,280 ticks |
| Standalone player | `qa.log`, stage screenshots and `Captures/stress.csv` |
| Projectile spacing | `Flight/window-summary.csv` and per-frame CSVs. Add `--fullscreen` for the fullscreen trace. |

The loopback check runs two local Unity processes. Each validates the full state digest after every correction. A game still needs transport, input authorization and replication of its own structural changes. See the [rollback contract](RapierECS/Packages/com.dimaswift.rapier2d/Documentation~/Networking.md) before integrating a network session.

For Rust tests, native rebuild instructions and ABI troubleshooting see [native development](RapierECS/Packages/com.dimaswift.rapier2d/README.md#native-development) and [troubleshooting](RapierECS/Packages/com.dimaswift.rapier2d/Documentation~/Troubleshooting.md). Dependency licenses are collected in [Third Party Notices](RapierECS/Packages/com.dimaswift.rapier2d/Third%20Party%20Notices.md).
