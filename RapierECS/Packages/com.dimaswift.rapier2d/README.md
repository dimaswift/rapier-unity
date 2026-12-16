# Rapier 2D for Unity Entities

`com.dimaswift.rapier2d` provides a C# API and an Entities simulation system backed by the native Rapier 2D library. The package includes a compiled macOS ARM64 plugin, its Rust source, the dependency lockfile, a SubScene baker and EditMode tests. It has no dependency on the demo, a render pipeline, an input framework or a network transport.

| Component | Tested configuration |
| --- | --- |
| Unity | 6000.7.0f1 with Entities and Collections 6.7.0, Burst 2.0.0 |
| Target | Apple silicon macOS Editor and Mono player |
| Physics | Rapier 2D 0.36.1, single precision, sequential solver, enhanced determinism, serialization and FEM |
| Package | 0.1.0 preview |

[API and units](Documentation~/API.md) · [Prediction and rollback](Documentation~/Networking.md) · [Coverage and limits](Documentation~/Coverage.md) · [Troubleshooting](Documentation~/Troubleshooting.md)

## Install

In Unity Package Manager, choose **Install package from Git URL** and paste the line below. The private repository requires read access and an SSH key available to the Git process Unity uses.

```text
ssh://git@github.com/dimaswift/rapier-unity.git?path=/RapierECS/Packages/com.dimaswift.rapier2d#v0.1.0
```

You can also add this entry inside the existing `dependencies` object in your project's `Packages/manifest.json`.

```json
"com.dimaswift.rapier2d": "ssh://git@github.com/dimaswift/rapier-unity.git?path=/RapierECS/Packages/com.dimaswift.rapier2d#v0.1.0"
```

For an offline copy, select **Install package from tarball** and choose `com.dimaswift.rapier2d-0.1.0.tgz`. For source development, open the repository's `RapierECS` project, which already embeds this package. Use a single installation per project.

**Migrating an earlier local preview.** Remove its old dependency or move its embedded folder out of `Packages` before installing the renamed package. Keep any local edits in a separate checkout. Unity will rebuild the lockfile. The namespace `Rapier2D`, assembly names, native library name and existing asset GUIDs are unchanged. Restart Unity if it had already loaded a different native binary.

If your code uses an assembly definition, add references to `Rapier2D`, `Unity.Entities`, `Unity.Mathematics`, `Unity.Transforms` and `Unity.Collections`. Reference `Rapier2D.Authoring` only if your code accesses the authoring types.

## Run a first ECS simulation

Put this class in your project and call `RapierExample.Simulate()` from a test or game initialization code. It creates a private ECS world, advances two seconds at 60 Hz and returns the ball's final state. The floor surface is at Y = 0. The centre of a settled ball should be close to Y = 0.5 m.

```csharp
using Rapier2D;
using Unity.Entities;
using Unity.Mathematics;

public static class RapierExample
{
    public static BodyState Simulate()
    {
        using var world = new World("Ball drop");
        var em = world.EntityManager;
        var sim = world.GetOrCreateSystemManaged<RapierSimulationSystem>();
        var session = RapierClock.CreateSession(em);

        RapierBody.Create(em, BodySpec.Create(1, new float2(0, -0.5f),
            ColliderSpec.Box(10, 0.5f), BodyType.Fixed));
        var ball = RapierBody.Create(em, BodySpec.Create(2, new float2(0, 3),
            ColliderSpec.Ball(0.5f)));

        em.GetBuffer<PhysicsCommand>(session).Add(
            PhysicsCommand.For(2, ActionKind.Impulse, new float2(1, 0)));
        for (int i = 0; i < 120; i++)
            sim.Advance(session);

        return em.GetComponentData<BodyState>(ball);
    }
}
```

## Use the default ECS world

Create one session for the world's lifetime and spawn bodies with `RapierBody.Create`. In a normal game world, `RapierSimulationSystem` runs in `FixedStepSimulationSystemGroup`. It owns the native context. Let the group drive it, or pause `RapierClock` before advancing manually. Driving it twice will make the scene run too fast.

1. Give each rigid or soft body a stable, positive 31-bit ID. The high bit is reserved for fragments. A Unity entity index can change between peers.
2. Produce commands before `RapierSimulationSystem` in the fixed group. Give each command a unique (sequence, body ID) key within a tick. The ECS system sorts these keys.
3. Consume `PhysicsEvent` from the session buffer after the system in the same fixed group. Save anything you need beyond the next tick.
4. Read `BodyState` or `LocalTransform` for the latest pose. For interpolation, keep two completed poses and blend a separate presentation transform. Never feed an interpolated pose back as simulation input.
5. Destroy the entity or remove `RapierBody` to retire a body. The next topology sync removes its native binding.

For SubScenes, place `RapierBodyAuthoring` on an unparented object. Set a unique network ID and dimensions in world units. Balls and capsules require a positive radius. Create the session during game initialization even when all bodies are baked.

### Change the fixed rate

Set both the ECS scheduler and Rapier timestep before the first tick. This example starts from the package defaults. The group timestep affects all systems in that group.

```csharp
var settings = SimulationSettings.Default;
settings.DeltaTime = 1f / 120f;
world.GetOrCreateSystemManaged<FixedStepSimulationSystemGroup>().Timestep =
    settings.DeltaTime;
world.GetOrCreateSystemManaged<RapierSimulationSystem>().Physics.Configure(settings);
```

An isolated manual world only needs `Physics.Configure` and a matching clock in the caller. For networked play, peers must agree on each rate change at the same tick. Tune break thresholds and controller gains again after changing the rate.

## Direct API

For headless simulation, isolated prediction and tests, own a `RapierWorld` on one thread. Use the same ID ordering and tick duration as the authoritative world. The following method body returns an independent snapshot after one step.

```csharp
using var physics = new RapierWorld();
physics.Spawn(BodySpec.Create(1, new float2(0, 2), ColliderSpec.Ball(0.5f)));
physics.Step(PhysicsCommand.For(1, ActionKind.Impulse, new float2(1, 0)));
return physics.Save();
```

The caller owns query buffers. Reuse allocated `NativeList<T>` instances across ticks. After a restore, reconcile ECS topology before calling `Publish(session)`. Only deserialize trusted local checkpoints. The [networking guide](Documentation~/Networking.md) explains the command wire format, local history and game-owned state.

## Native development

The plugin is ready to use on the tested target. For a rebuild, install rustup and the macOS command line tools. Work in a writable checkout. Run these commands from `Native~`, where the toolchain file pins Rust 1.97.1.

```sh
cargo test --release --locked
cargo test --release --locked -- --ignored --nocapture
./build.sh
```

Restart the editor after replacing a loaded plugin. The managed and native ABI versions must match. See [Third Party Notices](Third%20Party%20Notices.md) for native dependencies and [coverage](Documentation~/Coverage.md) for platform limitations.
