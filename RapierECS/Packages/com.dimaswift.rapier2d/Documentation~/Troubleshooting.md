# Troubleshooting

## Installation

| Symptom | Check | Recovery |
| --- | --- | --- |
| Git reports repository or permission errors | Confirm the account can read `dimaswift/rapier-unity` and Git can use SSH without an interactive prompt. | Run the command below in a terminal, then restart Unity Hub and the Editor with access to the SSH agent. A local tarball also works. |
| Package Manager cannot find the package manifest | The repository root contains a Unity project. The UPM manifest lives in its package subdirectory. | Copy the complete Git URL from the [install guide](../README.md), including the case-sensitive path before the revision fragment. |
| Duplicate assemblies or GUIDs | Check for an earlier embedded folder together with a Git, file or tarball dependency. | Back up edits, remove the extra installation and let Unity resolve the dependency once. |
| `DllNotFoundException` | Check Editor architecture, target architecture and the importer on `Plugins/macOS/librapier_unity.dylib`. | Run the ARM64 Editor and the Apple silicon player. Other platforms require a separate native build and importer. |
| `EntryPointNotFoundException` or world creation fails | Verify plugin version, ABI, and simulation settings. | Restart after a binary change. Test `new RapierWorld()` with defaults. Keep the plugin and managed wrapper on one revision. |

```sh
git ls-remote ssh://git@github.com/dimaswift/rapier-unity.git refs/tags/v0.1.0
```

## Unexpected simulation results

- **Nothing moves.** Check that exactly one entity has `RapierClock`, the session is running and `RapierBody` entities also have `BodyState` and `LocalTransform`. Direct changes to the presentation transform do not move a dynamic body. Use the teleport or kinematic command.
- **Movement is too fast or too slow.** Compare tick counts over one simulated second. Check the fixed group's timestep, `SimulationSettings.DeltaTime` and any manual `Advance` calls. Use one clock.
- **A query misses a new collider.** Call `SyncTopology()` on the ECS system and `DetectCollisions()` on the physics world before querying newly spawned geometry outside a step. Check both collision masks. Start with `ColliderSpec.Create` or a factory so the masks are initialized.
- **A contact produces no event.** Enable `ColliderFlags.CollisionEvents` or `ColliderFlags.ForceEvents` on the collider and configure the force threshold. Read the buffer after each fixed step. A sensor reports overlap and produces no physical response.
- **A joint cannot find a body.** Flush ECS spawns with `SyncTopology()` before adding a joint. Body and joint IDs belong to separate namespaces. Motor commands target a joint ID.
- **A cut scrambles the rendered mesh.** Re-enumerate soft bodies and check topology versions, particle counts and indices. Discard history for changed meshes and refresh boundary and cell buffers before drawing.
- **A world reports native panic or non-finite state.** Stop advancing it. Preserve input and the last trusted checkpoint. Dispose the world, recreate it and replay to the tick before the fault. The [API guide](API.md) maps exception codes to causes.

## Isolating a replay mismatch

Compare the 32-byte digests at the same completed tick. Locate the first divergent tick. Compare the package revision, native binary, simulation settings, initial geometry bytes and order of structural operations. Then compare encoded inputs for that tick, including sequence keys, unused fields and float bit patterns. Restore and replay in a separate world with gameplay side effects suppressed. A physics snapshot omits the game's entity topology, random number generators and presentation state.

For a reproducible report include the Unity version, architecture, scripting backend, native build revision, timestep, minimal starting descriptors and shortest failing command sequence. Remove credentials, player data and machine-specific paths from shared diagnostics.
