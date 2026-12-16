# Working with the API

## Ownership and ordering

Use one RapierClock session per ECS World. The default ECS group runs at 60 Hz. Keep its Timestep equal to SimulationSettings.DeltaTime. Configure the native world through World.GetOrCreateSystemManaged<RapierSimulationSystem>().Physics.Configure(settings). Configuration controls gravity, timestep, length unit, solver and internal iteration counts, CCD and soft substeps, warm start, contact response, and flags for clustering, recycling, joint warm start and bias friction.

RapierBody.Create adds the descriptor, LocalTransform and BodyState. For baking, add RapierBodyAuthoring to a root object in a SubScene, assign a unique ID and provide world-space dimensions. Create the clock from game initialization. Restrict transforms to XY translation and Z rotation. Presentation keeps the previous Z and uniform scale. A scaled renderer does not resize its collider. The baker uses the authored Z angle and XY position at bake time.

- Treat the descriptor as immutable after registration. Queue PhysicsCommand entries on the session for changes. Remove RapierBody or destroy its entity to retire it. Disable physics via ActionKind.Enabled. Disabling an entity alone can hide it from system queries while its body is still simulated.
- Run input systems before RapierSimulationSystem in the fixed group. Consume events after it in that same group. Multiple fixed ticks can occur in one render frame. Events are overwritten each tick.
- Call SyncTopology before adding joints or extra shapes that need newly created IDs. Retirements commit first, then the sorted creation batch. Duplicate IDs reject the entire creation batch. Keep objects referenced by an ECS binding under ECS ownership.
- For manual ticking, use a separate World or pause the RapierClock and call Advance(session) once per tick. This completes writeback synchronously. Publish(session) resynchronizes matching entities after a restore. The normal system schedules parallel Burst writeback for 256 or more bodies. Each binding caches its sorted slot and searches again when that slot changes.
- A directly constructed RapierWorld belongs to the creating thread. Use a using declaration. NativeArray inputs and NativeList outputs are caller-owned, already allocated and valid for the duration of a call. Output methods overwrite the list and grow capacity on demand. Reuse them. An ID is a uint from 1 through 0x7fffffff. Rigid and soft bodies share a namespace. Joints use a separate nonzero namespace. The high bit denotes automatically allocated soft fragments.
- Use SpawnSorted for ascending, unique primitive bodies. One body may have zero or many colliders. AddCollider attaches another collider. RemoveCollider uses the current zero-based slot, which can change after removal. Mass and collider transforms can be refreshed by a tick or DetectCollisions. The latter runs collision detection only and re-registers the modified bodies for the next step on Rapier 0.36.1.
- Direct Step accepts a single command or a whole frame and executes the supplied order. Invalid IDs and invalid indices reject the input before application. The physics step is separate from structural edits. Events from explicit Cut or Tear are available immediately, before the next DetectCollisions or Step.

## Geometry

Use metres, seconds, kilograms, radians and positive counterclockwise angles. SimulationSettings.LengthUnit rescales solver tolerances. Supply all physical quantities consistently. ColliderSpec.Create sets density to 1, friction to 0.55 and both masks to all bits. A default zero-initialized descriptor has zero masks. The two sides of a collision must each include the other layer. Solver layers control physical response independently of contact detection.

| Geometry | Size and radius | Points in AddCollider |
| --- | --- | --- |
| None | Body without a collider | Omit |
| Ball | Positive radius | Omit |
| Box | Half extents with optional extra rounding | Omit |
| CapsuleX, CapsuleY | Size.x is half the straight section, positive radius | Omit |
| Segment | Endpoints at -Size and +Size | Omit |
| HalfSpace | Nonzero outward normal, use on fixed bodies | Omit |
| Triangle | Optional rounding | Three vertices |
| ConvexHull | Optional rounding | At least three non-collinear points |
| Polyline | Local coordinates | Ordered open chain |
| HeightField | Width and height scale | Y of each evenly spaced sample |
| TriangleMesh | Local coordinates | Flat triangle triples |
| Voxels | Positive cell dimensions | Sample points inside cells |
| Decomposition | Optional rounding | Simple closed polygon without repeated first point |
| BallCompound | Radius for all children | Local centres |

Use AddCompound with a material descriptor and child Ball, Box, Capsule or Segment descriptors for a mixed compound. Each child supplies an offset and angle. For independent materials, add separate colliders. Dense meshes, decomposition and hull generation belong in content preparation or scene setup. Validate source topology before submitting geometry.

ColliderFlags includes Sensor, CollisionEvents, ForceEvents, AllBodyPairs, OneWayUp and UseMass. Set ForceThreshold for force reports. With UseMass the Density field supplies mass. FrictionRule and RestitutionRule each support average, minimum, multiply and maximum. OneWayUp accepts rigid manifold normals whose local Y component is at least 0.6. This is a fixed hook, with no managed callback during solving.

## Commands

PhysicsCommand.For takes ID, action, vector, scalar value and sequence. Its remaining fields are Point, Index and Other. Unique sequence numbers order multiple commands for one ID. A positive Value enables a switch. Force and torque persist until cleared. Impulses are instantaneous.

| Action | Inputs |
| --- | --- |
| Impulse, Force | Vector |
| ImpulseAt, ForceAt | Vector, world Point |
| TorqueImpulse, Torque | Value |
| ClearForces | Clears both force and torque |
| Teleport, KinematicTarget | Vector position and Value angle. KinematicTarget requires PositionKinematic |
| Velocity | Vector linear velocity and Value angular velocity |
| Awake, Enabled, GravityScale, AdditionalMass, Dominance | Value, with dominance from -127 through 127 |
| BodyType, LockAxes | Index as BodyType or JointAxes mask |
| Ccd | Value enables CCD, Vector.x is the soft prediction distance |
| Damping | Vector contains linear and angular damping |
| Sensor, ColliderEnabled, Density, ContactSkin | Index selects a collider and Value sets its property |
| ColliderPose | Index, Vector local position and Value angle |
| Material | Index, Vector friction and restitution |
| Motor | Joint ID, Index as JointAxis, Vector position and velocity, Point stiffness and damping, Value maximum force |
| PidTarget | Body ID, Vector target position, Value angle, Point linear velocity. Call ConfigurePid first |
| SoftImpulse, SoftForce | Whole soft body, Vector |
| SoftImpulseAt | Vector impulse, Point centre, Value positive falloff radius |
| RadialImpulse | Point centre, Value magnitude, Vector.x positive falloff radius |
| ParticleImpulse, ParticleForce, ParticlePosition, ParticleVelocity, ParticleTarget | Particle Index and Vector |
| Pin, Attach, Detach | Particle Index. Pin uses Value. Attach uses Other as the rigid body ID |
| VolumeFactor, SoftEnabled, FemSolver, PreserveVolume | Value, with VolumeFactor positive |
| ResetPlasticity, ClearSoftForces | Soft body ID |

## Constraints and deformables

JointSpec.Create supplies local anchors and sets the default motor axis to angle for revolute joints and X otherwise. Set Direction for prismatic motion. Rope uses maximum Length. Spring uses rest Length, Stiffness and Damping. Generic uses Locked. JointFlags enables contacts, limits, motors, force-based motor response or reduced-coordinate multibody insertion. A positive BreakImpulse on an impulse joint releases it after a step if the norm of the constraint impulse vector exceeds the threshold. This gameplay measure mixes linear and angular components. It is not a material fracture model. Calibrate per timestep and scene scale. A multibody cannot use this threshold. Runtime Motor updates target impulse joints.

SoftSpec.Create initializes mass, radius, elasticity, damping, gravity and collision groups. Grid takes centre, half extents and Nx × Ny particles. Its particle index is x × Ny + y. Disk takes radius in Size.x and Nx ring particles. Rope takes start in Center, end in Size and Nx particles. Polygon and Polyline take explicit world positions. AddSoftMesh takes SolidMesh or SurfaceMesh, world vertices and zero-based, nondegenerate counterclockwise triangle indices. Use valid manifold meshes.

Set SoftFlags for FEM, self contacts, shape matching, tension-only edges, sleep, volume preservation or endpoint pins. Configure TearForce, TearStrain, PlasticYield, Creep and PlasticMax as needed. AddCluster takes sorted unique particle indices. SetCluster controls matching, pinning, stiffness scale, tear resistance and target pose. Cut takes a world segment. Tear takes an edge or cell index. A split can invalidate particle indices. Enumerate SoftBodies and refresh Cells, Boundary and Edges when the topology version changes. Particles returns position and velocity. Regenerate per-particle game attachments after topology changes. The wrapper reports new piece IDs without the complete old-to-new vertex map.

## Queries and events

Initialize SceneQuery.Create and reuse a NativeList of Hit. Results are ordered by distance and then IDs, except character movement. Flags exclude body classes and sensors or request hollow casts. Exclude skips a rigid body. Layer and Mask filter results. A query sees the last collision update.

| Kind | Inputs and output |
| --- | --- |
| Ray, AllRays | Nonzero Direction normalized by the bridge. Distance is a length. Returns point, normal and distance |
| Point, Project | Origin is the point. Projection also uses maximum Distance and reports inside in bit 0 |
| Bounds | Direction contains half extents. Conservative candidates only |
| Shape | Primitive Shape at Origin and Angle |
| Sweep, AngularSweep | Primitive Shape, Direction as velocity, Distance as maximum time and Spin for angular motion |
| Character | Direction is the requested displacement. Element zero holds allowed displacement in Point and grounded/sliding flags in bits 0/1. Later results report collisions. Use StepHeight, SnapDistance and MaxSlope. Submit the result as KinematicTarget |
| Contacts, Intersections | Active pairs in Id and Other. Contacts report impulse magnitude in Distance and a representative contact when available |

Events returns collision start/stop, sensor entry/exit, contact force, joint break, tear and fragment creation. A and B normally identify bodies. An already removed collider can report 0. JointBroken uses A for the joint ID and Value for impulse. PieceCreated reports the source and child IDs. DebugLines returns world-space line endpoints and Rapier debug colours.

RapierException.Code reports invalid input (-1), duplicate (-2), unknown ID (-3), invalid checkpoint (-4), native panic (-5), or quarantined non-finite state (-6). A creation failure can also indicate an incompatible library. Dispose a poisoned world and restore a trusted checkpoint in a fresh instance.
