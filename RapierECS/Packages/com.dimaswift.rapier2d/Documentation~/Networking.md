# Fixed ticks, prediction and rollback

A simulation tick counts completed steps. Capture tick T immediately before applying input T. A successful step advances the counter to T + 1. Rapier is authoritative for physics. LocalTransform is presentation output. Keep interpolation, smoothing, cameras and animation out of the input loop.

## Agreement between peers

1. Require the same package, Rust lockfile, ABI, platform validation set, level data, tick duration, settings and input schema. Use the same initial byte patterns. Generate and distribute shared level vertices and initial poses once. Platform math in scripts or authoring can introduce differences before Rapier runs.
2. Assign positive stable 31-bit IDs. Reserve the high bit for automatic fragments. Avoid ID reuse while delayed packets or old checkpoints exist. Sort creations and removals, collider attachments, joint creation and topology edits the same way on every peer. ECS sorts rigid spawns and removals. Order every other operation explicitly.
3. Collect commands for each tick, sort ascending by (Sequence, Id), and reject duplicate keys. Resolve player order in the game protocol. Direct Step consumes exactly the supplied order. The ECS system sorts automatically.
4. Predict missing frames, e.g. neutral input. Retain the authoritative command history, structural changes, RNG state, clocks and game data. When corrected input arrives, restore the latest checkpoint no later than its tick. Replay the history to the prior present. Suppress duplicate audio, UI and score events during resimulation. Publish the final state once.
5. Periodically compare the 32-byte Digest at the same tick. This serializes the full native state, so schedule it outside performance-critical paths. Save and Digest include engine state, tick, stable ID maps, new fragment counter, joint thresholds and PID integrals. Scratch buffers, current events, ECS entities and game state are excluded.

The pinned crate enables enhanced-determinism and uses a sequential solver. Unity Burst only handles presentation writeback. The disk builder seeds vertices with nalgebra's deterministic trigonometry. Only same-machine Apple silicon replay has been tested. Validate every additional platform pair with bit-identical initial data and long-running contact, sleep, CCD, FEM and tear traces. See the [Rapier determinism requirements](https://rapier.rs/docs/user_guides/rust/determinism/).

## Wire format

InputFrame is a little-endian physics command envelope. Header bytes 0–3 are 52 50 32 01 in hex. Bytes 4–11 hold an unsigned tick. Bytes 12–15 hold the command count. Each 40-byte record contains uint32 Id, Kind, Index, Sequence and Other followed by five IEEE binary32 values for Vector.xy, Point.xy and Value. The decoder checks version, exact size, tick, count up to 1024, action range, nonzero ID, finite floats and key order before writing the destination. Zero unused fields. A frame can exceed transport MTUs. Handle transport framing separately.

```csharp
// Before stepping this tick, on the owning thread.
var history = new CheckpointRing(32);
ulong tick = world.Tick;
history.Capture(world);
InputFrame.Encode(tick, sortedCommands, ref packet);
world.Step(); // predict neutral while waiting
InputFrame.Decode(tick, packet.AsArray(), ref corrected);
if (history.TryRewind(world, tick))
    world.Step(corrected.AsArray());
```

The packet and corrected command list are preallocated NativeList<byte> and NativeList<PhysicsCommand>. A real session owns one ring across ticks. Slots are addressed by tick modulo capacity. A rewind invalidates later checkpoints. Choose capacity for the horizon in ticks. Each slot reuses its managed buffer once large enough. A rewind keeps that storage. Clear() invalidates all saved ticks and Clear(true) also releases the buffers. The allocation cost returns if a larger checkpoint exceeds a slot's capacity. Full serialization, hashing and copying still cost CPU time. Use periodic captures and an input journal for large simulations.

Save() returns an independent array. If maintaining your own storage, reuse a byte array and retain the length for each slot. A smaller checkpoint can leave old data after the valid prefix.

```csharp
byte[] buffer = null;
int length = world.Save(ref buffer);
world.Step();
world.Restore(buffer.AsSpan(0, length));
```


**Trust boundary.** Only restore byte arrays from trusted local Save calls with the same build. The ABI tag and BLAKE3 checksum detect accidental corruption. Never deserialize remote bincode snapshots. Authenticate peers and enforce action allowlists, ownership, magnitudes, rate limits and allowed tick windows in the game. A transport, authority model, structural replication, clock synchronization and reconciliation of game-owned state remain integration work. The sample models delay locally with two independent simulations.

## Rollback with Entities

Pause the normal fixed group via RapierClock.Paused, complete pending writes, and restore the corresponding entity topology and buffers alongside the physics checkpoint. Use the native API directly to replay a fixed topology and call Publish(session) once. A checkpoint that changes the set of ECS-bound IDs needs a matching game-side entity snapshot. The binding is a cleanup component, so avoid spawning duplicate IDs after a rewind. For structural rollback, maintain a separate native prediction world and reconcile into the ECS world at an agreed synchronization point.
