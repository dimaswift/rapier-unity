using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using Rapier2D;
using Stopwatch=System.Diagnostics.Stopwatch;

public partial class Threadmill
{
    const int Stress=8;
    const uint FirstBead=1000;
    static readonly int[] Loads={250,500,1000,2000,4000};
    static readonly string[] LoadLabels={"250","500","1,000","2,000","4,000"};
    int loadIndex=2;
    int Count => Loads[loadIndex];
    int awakeBeads;
    float beadRadius,stressAlpha;
    NativeList<BodyState> stressBodies;
    NativeArray<float4> lastBeads,currentBeads;
    GraphicsBuffer fromBuffer,toBuffer;
    Material beadMaterial;
    Mesh beadMesh;
    bool upload;

    void SelectLoad(int index) {
        if(index<0 || index>=Loads.Length || index==loadIndex)return;
        loadIndex=index;
        LoadStage(Stress);
    }
    void BuildStress() {
        // Equal initial fill fraction at every load. Rigid contacts stay active even in a settled pile.
        for(int i=0;i<3;i++) {
            uint id=(uint)(10+i);
            Rail(id,(i-1)*5.35f,-1.76f,2.25f,.31f,0,BodyType.VelocityKinematic,i==1?Red:Teal);
            Button(bodies[id].view,0,0,-.45f,.48f,Brass);
            Queue(PhysicsCommand.For(id,ActionKind.Velocity,default,i==1?-3.2f:3.2f));
        }
        int columns=(int)math.ceil(math.sqrt(Count*16f/4.7f));
        int rows=(Count+columns-1)/columns;
        float spacing=math.min(16f/columns,4.7f/rows);
        beadRadius=.46f*spacing;
        var shape=ColliderSpec.Ball(beadRadius);
        shape.Friction=.36f;
        shape.Restitution=.38f;
        var rng=new Unity.Mathematics.Random(0x54C101u);
        for(int i=0;i<Count;i++) {
            var xy=V((i%columns-(columns-1)*.5f)*spacing,-.8f+(i/columns+.5f)*spacing);
            var ball=BodySpec.Create(FirstBead+(uint)i,xy,shape);
            ball.Flags=BodyFlags.NeverSleep;
            ball.Angle=rng.NextFloat(-3,3);
            ball.Velocity=rng.NextFloat2(new float2(-.24f),new float2(.24f));
            RapierBody.Create(EM,ball);
        }
        stressBodies=new NativeList<BodyState>(Count+8,Allocator.Persistent);
        lastBeads=new NativeArray<float4>(Count,Allocator.Persistent);
        currentBeads=new NativeArray<float4>(Count,Allocator.Persistent);
        fromBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Count,16);
        toBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Count,16);
        if(!beadMaterial) {
            beadMaterial=new Material(Resources.Load<Shader>("Beads")) {name="Polished beads",enableInstancing=true};
            materials.Add("Stress beads",beadMaterial);
            beadMesh=CreateBead();
            owned.Add(beadMesh);
        }
        beadMaterial.SetBuffer("_Previous",fromBuffer);
        beadMaterial.SetBuffer("_Current",toBuffer);
        beadMaterial.SetFloat("_Radius",beadRadius);
    }
    static Mesh CreateBead() {
        // A shared 3D ellipsoid with a stitched equator. No per-bead GameObjects.
        const int slices=12, rings=7;
        var vertices=new Vector3[(rings+1)*slices];
        var indices=new int[rings*slices*6];
        int t=0;
        for(int row=0;row<=rings;row++) {
            float a=math.PI*row/rings;
            for(int col=0;col<slices;col++) {
                float b=2*math.PI*col/slices;
                int v=row*slices+col, next=row*slices+(col+1)%slices;
                vertices[v]=XYZ(math.sin(a)*math.cos(b),math.sin(a)*math.sin(b),-math.cos(a));
                if(row==rings)continue;
                indices[t++]=v; indices[t++]=next; indices[t++]=v+slices;
                indices[t++]=v+slices; indices[t++]=next; indices[t++]=next+slices;
            }
        }
        return new Mesh {name="Stitched bead",vertices=vertices,normals=vertices,triangles=indices};
    }
    void ReleaseStress() {
        if(awakeBeadsRef.IsCreated) awakeBeadsRef.Dispose();
        if(!stressBodies.IsCreated)return;
        stressBodies.Dispose();
        lastBeads.Dispose(); currentBeads.Dispose();
        fromBuffer.Dispose(); toBuffer.Dispose();
        fromBuffer=toBuffer=null;
    }
    void Toss() {
        var input=EM.GetBuffer<PhysicsCommand>(session);
        input.EnsureCapacity(input.Length+Count);
        var rng=new Unity.Mathematics.Random(0xA1BC083u);
        for(int i=0;i<Count;i++) {
            var v=V(rng.NextFloat(-3,3)-.32f*currentBeads[i].x,rng.NextFloat(4,9));
            input.Add(PhysicsCommand.For(FirstBead+(uint)i,ActionKind.Velocity,v,rng.NextFloat(-9,9),order++));
        }
    }
    [BurstCompile]
    struct ExtractBeadsJob : IJob
    {
        [ReadOnly] public NativeArray<BodyState>.ReadOnly Bodies;
        public NativeArray<float4> Output;
        public NativeReference<int> AwakeCount;
        public void Execute() {
            int awake=0;
            for(int k=0;k<Bodies.Length;k++) {
                var b=Bodies[k];
                if(b.Id<FirstBead) continue;
                int i=(int)(b.Id-FirstBead);
                Output[i]=new float4(b.Position,b.Angle,0);
                if(!b.Sleeping) awake++;
            }
            AwakeCount.Value=awake;
        }
    }
    NativeReference<int> awakeBeadsRef;
    void SampleStress() {
        (lastBeads,currentBeads)=(currentBeads,lastBeads);
        var source=sim.LastBodies;
        if(source.Length==0) {
            Physics2.Bodies(ref stressBodies);
            source=stressBodies.AsArray().AsReadOnly();
        }
        if(!awakeBeadsRef.IsCreated) awakeBeadsRef=new NativeReference<int>(Allocator.Persistent);
        new ExtractBeadsJob {Bodies=source,Output=currentBeads,AwakeCount=awakeBeadsRef}.Run();
        awakeBeads=awakeBeadsRef.Value;
        upload=true;
    }
    void SnapStress() {
        lastBeads.CopyFrom(currentBeads);
        upload=true;
    }
    void LateUpdate() {
        if(page!=Stress || fromBuffer==null)return;
        if(upload) {
            fromBuffer.SetData(lastBeads);
            toBuffer.SetData(currentBeads);
            upload=false;
        }
        beadMaterial.SetFloat("_Blend",stressAlpha);
        var rp=new RenderParams(beadMaterial) {
            camera=cam,worldBounds=new Bounds(Vector3.zero,new Vector3(22,16,5)),
            shadowCastingMode=ShadowCastingMode.Off,receiveShadows=false
        };
        Graphics.RenderMeshPrimitives(rp,beadMesh,0,Count);
    }

    // CPU time of the full ECS tick including native stepping and completed Burst writeback.
    readonly double[] timing=new double[1024];
    int stepSamples,frameSamples;
    double sampleStart,elapsedStep,lostSeconds;
    string fpsLabel="— FPS",stressLabel="Measuring…";
    void ClearMetrics() {
        ClearWindow();
        stressLabel="Measuring…";
    }
    void RecordStep(long count) {
        double ms=count*(1000d/Stopwatch.Frequency);
        if(stepSamples<timing.Length) timing[stepSamples++]=ms;
        elapsedStep+=ms;
        if(measuring) AccumulateTrial(ms);
    }
    void RecordFrame() {
        frameSamples++;
        double span=Time.realtimeSinceStartupAsDouble-sampleStart;
        if(span<.65)return;
        fpsLabel=$"{frameSamples/span:F0} FPS";
        if(stepSamples>0) {
            Array.Sort(timing,0,stepSamples);
            double p95=timing[(int)Math.Ceiling(.95*stepSamples)-1];
            stressLabel=$"{awakeBeads:N0} awake    •    {stepSamples/span:F0} ticks/s    •    {elapsedStep/stepSamples:F2} ms avg    •    {p95:F2} ms p95";
            if(lostSeconds>.001) stressLabel+=$"    •    {lostSeconds*1000:F0} ms dropped";
        }
        ClearWindow();
    }
    void ClearWindow() {
        sampleStart=Time.realtimeSinceStartupAsDouble;
        stepSamples=frameSamples=0;
        elapsedStep=lostSeconds=0;
    }
}
