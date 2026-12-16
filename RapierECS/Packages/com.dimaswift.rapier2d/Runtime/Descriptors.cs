using System;
using System.Runtime.InteropServices;
using Unity.Entities;
using Unity.Mathematics;

namespace Rapier2D
{
    [Flags] public enum SolverFlags : uint { ContactClustering=1, RecycleContacts=2, WarmstartJoints=4, BiasFriction=8 }
    [StructLayout(LayoutKind.Sequential)]
    public struct SimulationSettings
    {
        public float2 Gravity;
        public float DeltaTime, LengthUnit;
        public uint Iterations, InternalIterations, CcdSubsteps, ExtraSoftSubsteps;
        public float Warmstart, ContactFrequency, ContactDamping;
        public SolverFlags Flags;
        public static SimulationSettings Default => new SimulationSettings {
            Gravity=new float2(0,-9.81f), DeltaTime=1f/60, LengthUnit=1, Iterations=6, InternalIterations=1,
            CcdSubsteps=2, ExtraSoftSubsteps=1, Warmstart=1, ContactFrequency=30, ContactDamping=5
        };
    }

    public enum BodyType : uint { Dynamic, Fixed, PositionKinematic, VelocityKinematic }
    [Flags] public enum BodyFlags : uint
    {
        Ccd=1, NeverSleep=2, Sleeping=4, LockX=8, LockY=16, LockRotation=32, Disabled=64, FastRotation=128
    }
    public enum Geometry : uint
    {
        None, Ball, Box, CapsuleY, CapsuleX, Segment, HalfSpace, Triangle, ConvexHull,
        Polyline, HeightField, TriangleMesh, Voxels, Decomposition, BallCompound
    }
    [Flags] public enum ColliderFlags : uint
    {
        Sensor=1, CollisionEvents=2, ForceEvents=4, AllBodyPairs=8, OneWayUp=16, UseMass=32
    }
    public enum CombineRule : uint { Average, Min, Multiply, Max }

    /// <summary>Local shape and material. Box sizes are half extents. Radii are additive.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct ColliderSpec
    {
        public Geometry Kind;
        public ColliderFlags Flags;
        public float2 Size;
        public float Radius;
        public float2 Offset;
        public float Angle, Density, Friction, Restitution, Skin, ForceThreshold;
        public uint Layer, Mask, SolverLayer, SolverMask;
        private uint combine;
        public CombineRule FrictionRule { get => (CombineRule)(combine&3); set => combine=(combine&12)|(uint)value; }
        public CombineRule RestitutionRule { get => (CombineRule)(combine>>2); set => combine=(combine&3)|((uint)value<<2); }
        public static ColliderSpec Create(Geometry kind, float2 size=default, float radius=0) => new ColliderSpec {
            Kind=kind, Size=size, Radius=radius, Density=1, Friction=.55f,
            Layer=1, Mask=uint.MaxValue, SolverLayer=1, SolverMask=uint.MaxValue
        };
        public static ColliderSpec Ball(float radius) => Create(Geometry.Ball,default,radius);
        public static ColliderSpec Box(float x,float y,float rounding=0) => Create(Geometry.Box,new float2(x,y),rounding);
        public static ColliderSpec Capsule(float halfSegment,float radius,bool horizontal=false) =>
            Create(horizontal?Geometry.CapsuleX:Geometry.CapsuleY,new float2(halfSegment,0),radius);
    }

    /// <summary>Spawn descriptor. IDs from 1 to 0x7fffffff are assigned by the application.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct BodySpec : IComparable<BodySpec>
    {
        public uint Id;
        public BodyType Type;
        public BodyFlags Flags;
        public float2 Position;
        public float Angle;
        public float2 Velocity;
        public float AngularVelocity, GravityScale, LinearDamping, AngularDamping, SoftCcdPrediction, AdditionalMass;
        public int Dominance;
        public uint ExtraIterations;
        public ColliderSpec Collider;
        public int CompareTo(BodySpec other) => Id.CompareTo(other.Id);
        public static BodySpec Create(uint id,float2 position,ColliderSpec collider,BodyType type=BodyType.Dynamic) =>
            new BodySpec {Id=id,Type=type,Position=position,GravityScale=1,Collider=collider};
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BodyState : IComponentData
    {
        public uint Id, Flags;
        public float2 Position;
        public float Angle;
        public float2 Velocity;
        public float AngularVelocity, Mass;
        public bool Sleeping => (Flags&1)!=0;
        public bool Enabled => (Flags&2)!=0;
        public bool CcdActive => (Flags&4)!=0;
    }

    public enum JointType : uint { Fixed, Revolute, Prismatic, Rope, Spring, Generic }
    public enum JointAxis : uint { X, Y, Angle }
    [Flags] public enum JointAxes : uint { X=1, Y=2, Angle=4 }
    [Flags] public enum JointFlags : uint { Contacts=1, Limits=2, Motor=4, Multibody=8, ForceMotor=16 }
    [StructLayout(LayoutKind.Sequential)]
    public struct JointSpec
    {
        public uint Id,A,B;
        public JointType Type;
        public JointFlags Flags;
        public JointAxes Locked;
        public JointAxis Axis;
        public float2 AnchorA, AnchorB, Direction, Limits;
        public float Length, Stiffness, Damping, TargetPosition, TargetVelocity, MaxForce, BreakImpulse;
        public static JointSpec Create(uint id,uint a,uint b,JointType type) => new JointSpec {
            Id=id,A=a,B=b,Type=type,Axis=type==JointType.Revolute?JointAxis.Angle:JointAxis.X,
            Direction=new float2(1,0),Length=1,Stiffness=50,Damping=5,MaxForce=100
        };
    }

    public enum SoftType : uint { Grid, Disk, Rope, Polygon, Polyline, SolidMesh, SurfaceMesh }
    [Flags] public enum SoftFlags : uint
    {
        Fem=1, SelfContacts=2, ShapeMatching=4, NeverSleep=8, PreserveVolume=16,
        TensionOnly=32, PinFirst=64, PinLast=128
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct SoftSpec
    {
        public uint Id;
        public SoftType Type;
        public SoftFlags Flags;
        public uint Nx, Ny;
        public float2 Center, Size;
        public float Mass, ParticleRadius, Frequency, DampingRatio, GravityScale, Drag;
        public float TearStrain, TearForce, PlasticYield, Creep, PlasticMax, VolumeFactor, YoungModulus, PoissonRatio;
        public uint Layer, Mask;
        public static SoftSpec Create(uint id,SoftType type,float2 center,float2 size,uint nx=8,uint ny=6) => new SoftSpec {
            Id=id, Type=type, Center=center, Size=size, Nx=nx, Ny=ny, Mass=1, ParticleRadius=.05f, Frequency=18,
            DampingRatio=.8f, GravityScale=1, Drag=.2f, VolumeFactor=1, YoungModulus=1000, PoissonRatio=.3f, Layer=1, Mask=uint.MaxValue
        };
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct SoftState
    {
        public uint Id, TopologyVersion, Particles, Edges, Cells, Boundary;
        public float2 Center;
        public float Mass, Volume;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct Particle { public float2 Position, Velocity; }
    public enum ClusterAction : uint { ShapeMatching, Pin, StiffnessScale, TearResistance, Target }

    public enum ActionKind : uint
    {
        Impulse, ImpulseAt, TorqueImpulse, Force, ForceAt, Torque, ClearForces, Teleport, KinematicTarget,
        Velocity, Awake, Enabled, GravityScale, Damping, BodyType, Sensor, Material, ColliderEnabled, Motor,
        SoftImpulse, SoftForce, ParticleImpulse, ParticleForce, Pin, ParticlePosition, ParticleVelocity, VolumeFactor,
        ResetPlasticity, ClearSoftForces, ParticleTarget, Attach, Detach,
        Ccd, LockAxes, AdditionalMass, Dominance, ColliderPose, Density, ContactSkin,
        SoftImpulseAt, RadialImpulse, SoftEnabled, FemSolver, PreserveVolume, PidTarget
    }

    /// <summary>Input for one tick. Order by (Sequence, Id), unique per frame.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PhysicsCommand : IBufferElementData, IComparable<PhysicsCommand>
    {
        public uint Id;
        public ActionKind Kind;
        public uint Index, Sequence, Other;
        public float2 Vector, Point;
        public float Value;
        public int CompareTo(PhysicsCommand other) {
            int order=Sequence.CompareTo(other.Sequence);
            return order!=0?order:Id.CompareTo(other.Id);
        }
        public static PhysicsCommand For(uint id,ActionKind kind,float2 vector=default,float value=0,uint sequence=0) =>
            new PhysicsCommand {Id=id,Kind=kind,Vector=vector,Value=value,Sequence=sequence};
    }

    public enum EventKind : uint { None, CollisionStart, CollisionStop, SensorEnter, SensorExit, ContactForce, JointBroken, Tear, PieceCreated }
    [StructLayout(LayoutKind.Sequential)]
    public struct PhysicsEvent : IBufferElementData { public EventKind Kind; public uint A,B; public float Value; }
    public enum QueryKind : uint { Ray, AllRays, Project, Point, Bounds, Shape, Sweep, AngularSweep, Character, Contacts, Intersections }
    [Flags] public enum QueryFlags : uint { NoFixed=1, NoKinematic=2, NoDynamic=4, NoSensors=8, NoSolids=16, Hollow=32, NoSlide=64 }
    [StructLayout(LayoutKind.Sequential)]
    public struct SceneQuery
    {
        public QueryKind Kind;
        public QueryFlags Flags;
        public uint Exclude, Layer, Mask;
        public float2 Origin, Direction;
        public float Distance, Angle, Spin;
        public ColliderSpec Shape;
        public float StepHeight, SnapDistance, MaxSlope;
        public static SceneQuery Create(QueryKind kind,float2 origin=default,float2 direction=default,float distance=1000) =>
            new SceneQuery {Kind=kind,Origin=origin,Direction=direction,Distance=distance,Layer=uint.MaxValue,Mask=uint.MaxValue};
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct Hit { public uint Id,Other; public float2 Point,Normal; public float Distance; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)]
    public struct DebugLine { public float2 A,B; public float4 Color; }
}
