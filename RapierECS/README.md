# Rapier 2D for Unity Entities and Threadmill

[Install the package](Packages/com.dimaswift.rapier2d/README.md) · [API](Packages/com.dimaswift.rapier2d/Documentation~/API.md) · [Rollback](Packages/com.dimaswift.rapier2d/Documentation~/Networking.md) · [Feature coverage](Packages/com.dimaswift.rapier2d/Documentation~/Coverage.md)

The project contains an isolated UPM package and a playable 3D workshop driven by 2D physics. Version 0.1.0 is a development preview. The supplied native library and the local Mono player target macOS on Apple silicon. The reference editor is Unity 6000.7.0f1 with Entities 6.7.0.

![Threadmill toy cart in the standalone player](Documentation/Threadmill.png)

Generated players, packages and verification reports live under Builds. Run `python3 Tools/archive-source.py` to create `Builds/RapierECS-source.zip` including the Unity project, Rust source, native plugin, test tools and editable SolidCraft models. A source-only checkout can recreate the builds with the commands below.

## Play

Open `Builds/Threadmill.app` after building, or open [the Threadmill scene](Assets/Scenes/Threadmill.unity) and press Play. The scene creates its own Entities world at runtime. It advances Rapier at 60 or 120 fixed steps per second and renders on the XY plane with depth, lights and shadows. The app is locally signed for development.

Use **1–9** to switch stages, **Tab** to cycle and **Space** for the selected action. Drag a dynamic rigid body or click a soft object. **G** shows Rapier geometry. **P** pauses, **.** advances a single tick and **R** resets.

| Key | Stage | Try this |
|---|---|---|
| 1 | Toy cart | Roll the motorized wheels into the soft toy and reverse direction. |
| 2 | Jelly lab | Cut the hanging FEM grid and watch the pieces move independently. Click the pressurized disk or plastic foam. |
| 3 | Snap bridge | Drop the weight onto connected planks. The load breaks joints once their impulse limit is exceeded. |
| 4 | Clockworks | Reverse the motor and follow the slider, spring and articulated links. |
| 5 | Trail scout | Move with A/D or the arrow keys and jump with Space. Press F or click Throw to repeat the same free-flight arc. |
| 6 | Shapes | Toggle collider outlines and drop new bodies on terrain and meshes. |
| 7 | Replay | Verify a delayed impulse by comparing full checkpoint bytes after 120 ticks in two worlds. |
| 8 | Sorting | Change the basket's PID target and watch the collision filters separate the toys. |
| 9 | Stress test | Select 250–4,000 awake beads, toss them with Space and compare the two rates with B. |

## Frame pacing and physics

The Mac player uses [Metal Display Link](https://unity.com/releases/editor/beta/6000.5.0b6) and [one VSync per refresh](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/QualitySettings-vSyncCount.html). The simulation, benchmark and live timing checks consume the same Unity frame delta. Wall time is used for reporting and test durations. The default player follows the monitor, with no fixed 60 FPS cap. For uncapped throughput tests, quit the player and run [PlayUncapped.command](Tools/PlayUncapped.command). Unity selects Metal Display Link at startup, so the launcher disables it before the player starts and requests VSync off. The FPS readout measures Unity frames. The compositor may present fewer.

Click **60 Hz** or **120 Hz**, or press **H**, to change Rapier's actual fixed timestep without clearing the scene. The default is 60 Hz. The step budget at 120 Hz is 8.33 ms. The smaller timestep can improve temporal resolution and costs more steps per second.

**Smooth on** blends the last two completed poses, including rigid-body angles via the shortest arc, soft particles, seams and stress beads. **I** toggles interpolation. Smoothing adds up to one tick of presentation latency. Pose histories reset when the world changes or a mesh splits. Pause, single-step and collider lines show the latest completed simulation state. The live clock queues up to eight catch-up steps. After a step takes the total CPU time for a batch past 16.67 ms, the demo yields to rendering and input, displays the latest pose and carries the backlog into the next frame. Above the queue limit it drops whole intervals of wall time, keeps the fractional display phase and retains consecutive physics tick IDs. The stress panel reports dropped milliseconds.

For networked play, agree on the tick duration and each rate change at the same tick on every peer. Keep presentation smoothing local. A replay at 120 Hz has a different trajectory and digest from one at 60 Hz. Each replay check compares worlds at the same rate.

### Checking motion

Use **5** for Trail scout and **F** to throw. Press **H** to switch rates or **I** to compare raw and interpolated poses. The button travels horizontally at 8 m/s in free flight. At 100 Hz its interpolated horizontal displacement should be about 0.08 m per refresh even when Rapier ticks at 60 Hz.

Run `python3 Tools/check-flight.py` and `python3 Tools/check-flight.py --fullscreen` after building the Mac player. The opt-in sampler records three throws per rate through regular gameplay Update, storing the poses in memory during flight. It writes CSV files to Builds/Flight after sampling. For each in-flight interval the checker divides the rendered horizontal displacement by 8 m/s and compares the resulting time with the Unity frame delta. It separately counts repeated poses and intervals longer than 1.5 refresh periods. These measurements cover the poses handed to rendering. They cannot detect dropped frames after submission to the compositor.

The [windowed](Documentation/Flight-window.csv) and [fullscreen](Documentation/Flight-fullscreen.csv) reference runs used a 99.9925 Hz display at 1440 × 810 and 3440 × 1440 respectively. Across 1,818 sampled intervals, the checker found zero repeated horizontal positions and zero long intervals. The 5th and 95th percentiles of horizontal travel corresponded to 10.0006 and 10.0009 ms.

## Stress test

[Stress.cs](Assets/Threadmill/Stress.cs) creates one ECS entity per bead with sleeping disabled. Three rotating kinematic paddles keep contacts active. Beads share one 3D mesh, two pose buffers and a single instanced draw. The live HUD reports awake bead count, completed ticks per second and CPU time per tick including the native step, event publication, Burst writeback and job completion. Rendering and pose sampling are outside this timer. **[** and **]** select loads and reset the stage with a fixed seed.

**Benchmark** or **B** runs five loads at both rates, with smoothing enabled and collider lines off. Each run starts with a toss, warms up for one second and samples for 2.5 seconds. The results panel highlights P95 times over budget. **Esc** cancels a run or closes the report. The test restores the selected rate and load with a fresh stage. The CLI capture saves `stress.csv` and `stress-results.png` under `Builds/Captures`. The [reference CSV](Documentation/Stress.csv) and [results screen](Documentation/Stress.png) in the source archive come from one Apple M1 Max run at 1440 × 810. The FPS reading reflects Unity frames submitted in the test window. Results vary with scene motion, machine load and display settings.

[Stage setup](Assets/Threadmill/Stages.cs), [fixed stepping and interaction](Assets/Threadmill/Threadmill.cs), [mesh deformation](Assets/Threadmill/Deformation.cs) and [the fabric shader](Assets/Threadmill/Resources/Fabric.shader) belong to the demo. For a separate game, follow the [package installation guide](Packages/com.dimaswift.rapier2d/README.md) or install `Builds/com.dimaswift.rapier2d-0.1.0.tgz` after packaging. The physics package has no dependency on the showcase.

## Simulation contract

Use one owner per world. Give each body a stable ID, submit sorted commands at a fixed tick, then read the updated components and events. A Burst job publishes the batched motion buffer into ECS. Native Rapier uses a single-threaded build of 0.36.1 with enhanced determinism. The simulation owns the XY position and Z rotation. Keep presentation interpolation and input sampling outside the solver.

[Rapier's determinism requirements](https://rapier.rs/docs/user_guides/rust/determinism/) also apply to level generation, initial floating-point values and the order of structural changes. Use trusted local checkpoints. Replicate validated input frames and compare full state digests. A game must define authority, connection handling, structural replication and rollback for its own state. The [coverage table](Packages/com.dimaswift.rapier2d/Documentation~/Coverage.md) distinguishes features bound in code from outstanding low-level controls and platform testing.

## Reproduce the build

Run from this directory. The supplied macOS plugin and OBJ assets are ready for use. Set UNITY_EDITOR to the path to another compatible Unity.app if needed. The Unity CLI can recompile an open project. The build and test scripts invoke Unity's batch-mode CLI on separate projects under Builds so the interactive editor can stay open.

```sh
unity recompile --timeout 45 .
./Tools/check-embedded.sh
python3 Tools/package.py
./Tools/check-package.sh
python3 Tools/check-peers.py
./Tools/build-demo.sh --capture
```

The package script includes the Rust source and lockfile, skips Cargo caches and checks each archived file against its source. The package check creates a fresh project with the tarball dependency and runs EditMode tests, including the three C# examples in the package README. Use `./Tools/check-package.sh --git` from the tagged checkout to validate the documented Git revision and compare it with the local package. This requires repository access and the matching Git tag. The peer check uses two separate editor processes on a loopback connection. Close the standalone player before rebuilding it. Use `./Tools/build-demo.sh` to skip capture or `./Tools/build-demo.sh --verify-only` to check the existing build, log and screenshots.

To regenerate the native binary, install rustup and use the pinned toolchain. Restart any Unity editor that has loaded the old library after rebuilding. Repack the tarball after changes.

```sh
cd Packages/com.dimaswift.rapier2d/Native~
cargo test --release --locked
cargo test --release --locked -- --ignored --nocapture
./build.sh
```

## SolidCraft props

[Button](Craft/Button.sc), [Wheel](Craft/Wheel.sc), [Cushion](Craft/Cushion.sc), [Rail](Craft/Rail.sc) and [Bobbin](Craft/Bobbin.sc) are editable SolidCraft source models. Run `python3 Craft/build.py` from the project root to regenerate them and the [Unity meshes](Assets/Threadmill/Resources/Craft). Set SOLIDCRAFT_CLI to override the default application path. The script checks each solid, bounding box, through holes and a change of 1 mm in thickness. The remaining set dressing, faces, stitching and simulated surfaces are generated in Unity.

## Validation on Apple M1 Max

The native run passed four tests. The embedded run passed 17 EditMode tests. The tarball run passed the same suite plus three README examples. The standalone run recorded before and after frames for all nine stages and ran the same scenarios at both physics rates. A free-fall probe advanced 15 and 30 ticks respectively in 0.25 seconds. The test compared a rendered midpoint against consecutive body states and checked that drawing left checkpoint bytes unchanged. The hanging fabric separated, the resting bridge survived 10 simulated seconds at each rate and the impact broke the bridge. Each replay matched all checkpoint bytes after a 12-tick input delay.

The [loopback test](Tools/Peers/PeerCheck.cs) exercises two independent Unity Editor processes. The authority loads the package from source and the predicting peer installs the tarball. The peers exchange 56-byte input frames and full 32-byte state digests over TCP. An intentional delay of 1–12 ticks forces 64 rewinds during 1,280 ticks of rigid contacts, a spring and a FEM body. Both processes compare the digest after every correction. This is a local verification tool with fixed test inputs. It does not provide production networking or establish cross-machine determinism.

In the warmed-up [checkpoint test](Packages/com.dimaswift.rapier2d/Tests/Editor/NetworkTests.cs), 256 captures and simulation steps with 64 moving bodies allocated zero managed bytes on the calling thread. This measurement excludes native memory, the initial allocation of the eight slots and buffer growth after topology changes.

| 1,000 awake balls and a fixed floor | Median | 95th percentile |
|---|---:|---:|
| Native step and motion extraction | 0.496 ms | 0.652 ms |
| Installed UPM package, Unity Editor, ECS writeback and job completion | 0.712 ms | 0.918 ms |

Each run used 120 warm-up ticks followed by 300 timed ticks. The measurements exclude rendering, network transport, gameplay and checkpoint serialization. They describe this machine and workload. Further profiling should include scene-specific constraints, deformables and rollback costs.
