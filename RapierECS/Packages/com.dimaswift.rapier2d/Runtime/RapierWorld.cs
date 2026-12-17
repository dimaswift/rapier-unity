using System;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace Rapier2D
{
    public sealed class RapierException : Exception
    {
        public readonly int Code;
        internal RapierException(string operation,int code) : base(operation+" failed ("+code+") "+ Reason(code)) { Code=code; }
        static string Reason(int code) => code switch {
            -1=>"Invalid descriptor, layout, ID order or range",
            -2=>"Duplicate ID", -3=>"Unknown ID or stale index", -4=>"Invalid checkpoint",
            -5=>"Native panic, dispose this world", -6=>"Non-finite simulation state, dispose this world",
            _=>"ABI mismatch or invalid settings"
        };
    }

    /// <summary>One native simulation, owned by its creating thread. Dispose after use.
    /// All input and output buffers remain owned by the caller.</summary>
    public sealed unsafe class RapierWorld : IDisposable
    {
        enum Op : uint {
            Configure=1, Spawn, Remove, Attach, Detach, Joint, RemoveJoint, Soft, Cut, Step,
            Detect, Events, Bodies, Motion, Tick, Query, Lines, SoftBodies, Particles, Cells, Boundary, Edges,
            Save, Copy, Restore, Digest, AddCluster, RemoveCluster, SetCluster, Pid, SoftMesh, Compound
        }
        [StructLayout(LayoutKind.Sequential)]
        readonly struct Buffer
        {
            readonly void* address;
            readonly int count, stride;
            public Buffer(void* ptr,int n,int bytes) { address=ptr; count=n; stride=bytes; }
            public static Buffer One<T>(T* value) where T:unmanaged => new Buffer(value,1,sizeof(T));
            public static Buffer Input<T>(NativeArray<T> array) where T:unmanaged =>
                new Buffer(array.IsCreated?array.GetUnsafeReadOnlyPtr():null,array.Length,sizeof(T));
        }

        const string Library="rapier_unity";
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern IntPtr ru_create(uint abi,Buffer settings);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern void ru_destroy(IntPtr handle);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] static extern int ru_call(IntPtr handle,Op op,uint id,Buffer input,Buffer aux,Buffer output);

        IntPtr handle;
        ulong tick;
        readonly int owner=Environment.CurrentManagedThreadId;
        public RapierWorld() : this(SimulationSettings.Default) {}
        public RapierWorld(SimulationSettings settings) {
            handle=ru_create(0x03610003,Buffer.One(&settings));
            if(handle==IntPtr.Zero) throw new RapierException("Create",0);
        }
        ~RapierWorld() { Release(); }
        void Release() { if(handle!=IntPtr.Zero) { ru_destroy(handle); handle=IntPtr.Zero; } }
        void CheckOwner() {
            if(Environment.CurrentManagedThreadId!=owner) throw new InvalidOperationException("RapierWorld is thread-affine.");
        }
        public void Dispose() { CheckOwner(); Release(); GC.SuppressFinalize(this); }
        int Call(Op op,uint id=0,Buffer input=default,Buffer aux=default,Buffer output=default) {
            CheckOwner();
            if(handle==IntPtr.Zero) throw new ObjectDisposedException(nameof(RapierWorld));
            int result=ru_call(handle,op,id,input,aux,output);
            GC.KeepAlive(this);
            if(result<0) throw new RapierException(op.ToString(),result);
            return result;
        }
        void Read<T>(Op op,ref NativeList<T> list,uint id=0,Buffer input=default) where T:unmanaged {
            if(!list.IsCreated) throw new ArgumentException("Create the destination NativeList first.");
            int n=Call(op,id,input,output:new Buffer(list.GetUnsafePtr(),list.Capacity,sizeof(T)));
            if(n>list.Capacity) {
                list.Capacity=math.max(n,math.max(8,list.Capacity*2));
                n=Call(op,id,input,output:new Buffer(list.GetUnsafePtr(),list.Capacity,sizeof(T)));
            }
            list.ResizeUninitialized(n);
        }
        public ulong Tick {
            get {
                CheckOwner();
                if(handle==IntPtr.Zero) throw new ObjectDisposedException(nameof(RapierWorld));
                return tick;
            }
        }
        public void Configure(SimulationSettings settings) => Call(Op.Configure,input:Buffer.One(&settings));
        public void Spawn(BodySpec body) => Call(Op.Spawn,input:Buffer.One(&body));
        /// <summary>Ascending, unique IDs. One validated transaction.</summary>
        public void SpawnSorted(NativeArray<BodySpec> bodies) => Call(Op.Spawn,input:Buffer.Input(bodies));
        public void Remove(uint id) => Call(Op.Remove,id);
        public void AddCollider(uint id,ColliderSpec shape,NativeArray<float2> points=default) =>
            Call(Op.Attach,id,Buffer.One(&shape),Buffer.Input(points));
        public void AddCompound(uint id,ColliderSpec material,NativeArray<ColliderSpec> parts) =>
            Call(Op.Compound,id,Buffer.One(&material),Buffer.Input(parts));
        public void AddSoftMesh(SoftSpec body,NativeArray<float2> vertices,NativeArray<int3> triangles) =>
            Call(Op.SoftMesh,0,Buffer.One(&body),Buffer.Input(vertices),Buffer.Input(triangles));
        /// <summary>Reset gains and integral history. An empty axis mask unbinds the controller.</summary>
        public void ConfigurePid(uint id,float kp,float ki,float kd,JointAxes axes=JointAxes.X|JointAxes.Y|JointAxes.Angle) {
            var c=new PhysicsCommand {Index=(uint)axes,Vector=new float2(kp,ki),Value=kd};
            Call(Op.Pid,id,Buffer.One(&c));
        }
        public void RemoveCollider(uint id,uint index) => Call(Op.Detach,id,Buffer.One(&index));
        public void AddJoint(JointSpec joint) => Call(Op.Joint,input:Buffer.One(&joint));
        public void RemoveJoint(uint id) => Call(Op.RemoveJoint,id);
        public void AddSoftBody(SoftSpec body,NativeArray<float2> points=default) => Call(Op.Soft,0,Buffer.One(&body),Buffer.Input(points));
        public void Cut(uint id,float2 a,float2 b) {
            var c=new PhysicsCommand {Id=id,Vector=a,Point=b};
            Call(Op.Cut,input:Buffer.One(&c));
        }
        public void Tear(uint id,uint index,bool cell=false) {
            var c=new PhysicsCommand {Id=id,Kind=(ActionKind)(cell?2:1),Index=index};
            Call(Op.Cut,input:Buffer.One(&c));
        }
        public uint AddCluster(uint id,NativeArray<uint> sortedParticles) => (uint)Call(Op.AddCluster,id,Buffer.Input(sortedParticles));
        public void RemoveCluster(uint id,uint index) => Call(Op.RemoveCluster,id,Buffer.One(&index));
        public void SetCluster(uint id,uint index,ClusterAction action,float value,float2 position=default) {
            var c=new PhysicsCommand {Index=index,Kind=(ActionKind)action,Value=value,Vector=position};
            Call(Op.SetCluster,id,Buffer.One(&c));
        }
        /// <summary>Advance exactly one fixed tick. Direct callers supply commands in canonical order.</summary>
        public void Step(NativeArray<PhysicsCommand> commands=default) { Call(Op.Step,input:Buffer.Input(commands)); tick++; }
        public void Step(PhysicsCommand command) { Call(Op.Step,input:Buffer.One(&command)); tick++; }
        public void DetectCollisions() => Call(Op.Detect);
        public BodyState GetBody(uint id) { BodyState body=default; Call(Op.Motion,id,output:Buffer.One(&body)); return body; }
        public void Bodies(ref NativeList<BodyState> output) => Read(Op.Bodies,ref output);
        public void Events(ref NativeList<PhysicsEvent> output) => Read(Op.Events,ref output);
        public void Query(SceneQuery query,ref NativeList<Hit> output) => Read(Op.Query,ref output,input:Buffer.One(&query));
        public void DebugLines(ref NativeList<DebugLine> output) => Read(Op.Lines,ref output);
        public void SoftBodies(ref NativeList<SoftState> output) => Read(Op.SoftBodies,ref output);
        public void Particles(uint id,ref NativeList<Particle> output) => Read(Op.Particles,ref output,id);
        public void Cells(uint id,ref NativeList<int3> output) => Read(Op.Cells,ref output,id);
        public void Boundary(uint id,ref NativeList<int2> output) => Read(Op.Boundary,ref output,id);
        public void Edges(uint id,ref NativeList<int2> output) => Read(Op.Edges,ref output,id);
        /// <summary>Allocate an exact-size, independent local checkpoint.</summary>
        public byte[] Save() {
            byte[] bytes=null;
            Save(ref bytes);
            return bytes;
        }
        /// <summary>Reuse the caller's buffer and return the valid length. A larger
        /// checkpoint may replace the array. Only the returned prefix belongs to this tick.</summary>
        public int Save(ref byte[] buffer) {
            int length=Call(Op.Save);
            if(buffer==null) buffer=new byte[length];
            else if(buffer.Length<length)
                buffer=new byte[math.max(length,buffer.Length+buffer.Length/8)];
            fixed(byte* ptr=buffer) Call(Op.Copy,output:new Buffer(ptr,length,1));
            return length;
        }
        /// <summary>Restore a trusted, same-build local checkpoint. Never pass network payloads here.</summary>
        public void Restore(byte[] bytes) {
            if(bytes==null) throw new ArgumentNullException(nameof(bytes));
            Restore(bytes.AsSpan());
        }
        /// <summary>Use buffer.AsSpan(0, length) after Save(ref buffer).</summary>
        public void Restore(ReadOnlySpan<byte> bytes) {
            fixed(byte* ptr=bytes) Call(Op.Restore,input:new Buffer(ptr,bytes.Length,1));
            ulong restored=0;
            Call(Op.Tick,output:Buffer.One(&restored));
            tick=restored;
        }
        public void Digest(ref NativeList<byte> bytes) => Read(Op.Digest,ref bytes);
    }
}
