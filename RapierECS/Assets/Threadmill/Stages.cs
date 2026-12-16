using UnityEngine;
using Unity.Entities;
using Unity.Collections;
using Unity.Mathematics;
using Rapier2D;
using System.Collections.Generic;

public partial class Threadmill
{
    static readonly string[] Names={"Toy cart","Jelly lab","Snap bridge","Clockworks","Trail scout","Shapes","Replay","Sorting","Stress test"};
    static readonly string[] Tips={
        "Roll the cart  •  motors, hinges & soft contacts",
        "Split the cloth  •  FEM, pressure & plasticity",
        "Drop the weight  •  breakable joints & CCD",
        "Reverse the drive  •  springs, sliders & linkages",
        "Move with A / D   •   F to throw",
        "Drop a batch  •  hulls, voxels, terrain & meshes",
        "Rewind  •  correct a late network input",
        "Guide the basket  •  PID & collision layers",
        "Stress test"
    };
    static readonly string[] Actions={"Roll","Cut fabric","Drop","Reverse","Jump","Drop toys","Verify","Move","Toss"};
    static readonly string[] Colors={Red,Brass,Mint,Teal,Pink,Plum};
    sealed class BodyView {
        public Entity entity;
        public Transform view;
        public BodyState previous, current;
    }
    readonly Dictionary<uint,BodyView> bodies=new();
    readonly List<(uint a,uint b,Transform cord)> cords=new();
    readonly Dictionary<uint,string> dyes=new();
    World ecs;
    Entity session;
    EntityManager EM=>ecs.EntityManager;
    RapierSimulationSystem sim;
    RapierWorld Physics2=>sim.Physics;
    Transform stage,beam;
    int page, direction=1;
    uint order,next;
    bool released;
    float jump;
    uint broken;
    string notice="";
    float noticeEnd;

    static float2 V(float x,float y)=>new float2(x,y);
    void Note(string message) { notice=message;noticeEnd=Time.unscaledTime+3; }
    Transform Body(BodySpec spec) {
        spec.Collider.Flags|=ColliderFlags.CollisionEvents;
        var entity=RapierBody.Create(EM,spec);
        var t=Node("Body "+spec.Id,stage,XYZ(spec.Position.x,spec.Position.y),spec.Angle*Mathf.Rad2Deg);
        var initial=EM.GetComponentData<BodyState>(entity);
        bodies.Add(spec.Id,new BodyView {entity=entity,view=t,previous=initial,current=initial});
        return t;
    }
    void Static(uint id,float x,float y,ColliderSpec shape) => Body(BodySpec.Create(id,V(x,y),shape,BodyType.Fixed));
    Transform Rail(uint id,float x,float y,float w,float h,float angle=0,BodyType type=BodyType.Fixed,string color=Wood) {
        var spec=BodySpec.Create(id,V(x,y),ColliderSpec.Box(w*.5f-.05f,h*.5f-.05f,.05f),type);
        spec.Angle=angle*Mathf.Deg2Rad;
        var t=Body(spec);
        Prop(t,"Rail",Vector3.zero,XYZ(w,h,.77f),color,0,1);
        for(int i=-1;i<=1;i+=2) Button(t,(w*.5f-.22f)*i,0,-.409f,.22f,Brass);
        return t;
    }
    Transform Wheel(uint id,float x,float y,float r,string color,bool gear=false,BodyType type=BodyType.Dynamic) {
        var s=BodySpec.Create(id,V(x,y),ColliderSpec.Ball(r),type);
        s.Flags|=BodyFlags.Ccd;
        s.Collider.Friction=1.3f;
        s.Collider.Restitution=.35f;
        var t=Body(s);
        if(gear) {
            Prop(t,"Wheel",Vector3.zero,XYZ(2*r,2*r,.52f),color,0,1);
            Button(t,0,0,-.31f,r*.69f,Brass);
        } else Button(t,0,0,0,2*r,color);
        return t;
    }
    void Soft(SoftSpec spec,string color,params float2[] points) {
        using var v=new NativeArray<float2>(points,Allocator.Temp);
        Physics2.AddSoftBody(spec,v); dyes.Add(spec.Id,color);
    }
    void Joint(JointSpec joint,bool visible=false) {
        Physics2.AddJoint(joint);
        if(visible) cords.Add((joint.A,joint.B,Prop(stage,"Ball",Vector3.zero,Vector3.one,Cocoa)));
    }
    JointSpec Hinge(uint joint,uint a,uint b,float x=0,float y=0,float speed=0) {
        var j=JointSpec.Create(joint,a,b,JointType.Revolute);
        j.AnchorA=V(x,y);
        if(speed!=0) {j.Flags=JointFlags.Motor; j.TargetVelocity=speed; j.Stiffness=0; j.Damping=12; j.MaxForce=22;}
        return j;
    }
    void Cart(float x) {
        var cart=Rail(10,x,-1.68f,3.8f,.48f,0,BodyType.Dynamic,Red);
        var pip=Node("Rider",cart,XYZ(-.31f,1.32f,-.1f));
        Bunny(pip,1.15f);
        Prop(cart,"Bobbin",XYZ(1.13f,.74f,0),XYZ(.77f,.77f,.81f),Honey,15,1).Rotate(90,0,0,Space.Self);
        Wheel(11,x-1.19f,-2.36f,.61f,Teal,true);
        Wheel(12,x+1.19f,-2.36f,.61f,Teal,true);
        sim.SyncTopology();
        var rider=ColliderSpec.Box(.68f,.96f,.075f);
        rider.Offset=V(-.31f,1.31f); rider.Density=.25f;
        Physics2.AddCollider(10,rider);
        Joint(Hinge(11,10,11,-1.19f,-.68f));
        Joint(Hinge(12,10,12,1.19f,-.68f));
    }
    void LoadStage(int index) {
        ReleaseStress();
        if(ecs!=null) ecs.Dispose();
        if(stage) {stage.gameObject.SetActive(false);Destroy(stage.gameObject);}
        foreach(var mesh in dynamicMeshes) Destroy(mesh);
        dynamicMeshes.Clear(); bodies.Clear(); softViews.Clear(); cords.Clear(); dyes.Clear();
        page=index; next=100; order=0; broken=0; direction=1; jump=0; released=false; notice="";
        paused=false; accumulator=0; simulatedSeconds=0; beam=null; drag=0;
        restartingThrow=false;
        ClearMetrics();
        ecs=new World("Threadmill simulation");
        session=RapierClock.CreateSession(EM);
        sim=ecs.GetOrCreateSystemManaged<RapierSimulationSystem>();
        ApplyRate();
        stage=Node(Names[page],transform,Vector3.zero);
        Static(1,0,-3.5f,ColliderSpec.Box(14,.5f));
        Static(2,-8.56f,0,ColliderSpec.Box(.24f,7));
        Static(3,8.56f,0,ColliderSpec.Box(.24f,7));
        Static(4,0,5.6f,ColliderSpec.Box(12,.3f));
        switch(page) {
            case 0:
                Cart(-4.77f);
                Rail(13,3.95f,-.6f,4.35f,.48f,-8);
                var bean=SoftSpec.Create(30,SoftType.Disk,V(.39f,-1.82f),V(.96f,0),24);
                bean.Flags=SoftFlags.PreserveVolume|SoftFlags.ShapeMatching;
                bean.Mass=2; Soft(bean,Red);
                Wheel(14,3.7f,.5f,.66f,Honey);
                Wheel(15,4.94f,1.38f,.56f,Teal);
                Wheel(16,6.45f,-2.23f,.69f,Pink,true);
                var block=Body(BodySpec.Create(17,V(3.43f,-2.32f),ColliderSpec.Box(.55f,.52f,.1f)));
                Prop(block,"Cushion",Vector3.zero,XYZ(1.3f,1.24f,.84f),Brass);
                Face(block,.05f,-.433f,1);
                Wheel(18,-.9f,2.77f,.29f,Red,false,BodyType.Fixed);
                Wheel(19,-1.69f,1.45f,.69f,Teal,true);
                sim.SyncTopology();
                var rope=JointSpec.Create(30,18,19,JointType.Rope);rope.Length=1.63f;Joint(rope,true);
                break;
            case 1:
                var quilt=SoftSpec.Create(30,SoftType.Grid,V(0,1.43f),V(3.25f,1.02f),17,6);
                quilt.Flags=SoftFlags.Fem|SoftFlags.NeverSleep|SoftFlags.SelfContacts;
                quilt.YoungModulus=600; quilt.Mass=1.5f;quilt.ParticleRadius=.087f;
                Soft(quilt,Red);
                for(int side=-1;side<=1;side+=2) Button(stage,3.25f*side,2.45f,-.57f,.44f,Teal);
                var disk=SoftSpec.Create(31,SoftType.Disk,V(-5.66f,1),V(1.2f,0),30);
                disk.Flags=SoftFlags.PreserveVolume|SoftFlags.ShapeMatching;
                disk.VolumeFactor=1.1f; Soft(disk,Teal);
                var foam=SoftSpec.Create(32,SoftType.Grid,V(4.5f,-.75f),V(1.12f,1.08f));
                foam.PlasticYield=.05f;foam.Creep=3;foam.PlasticMax=.42f; Soft(foam,Honey);
                var stringBody=SoftSpec.Create(33,SoftType.Rope,V(6.7f,2.6f),V(6.8f,-.65f),15);
                stringBody.Flags=SoftFlags.PinFirst|SoftFlags.TensionOnly; Soft(stringBody,Plum);
                Button(stage,6.7f,2.6f,-.33f,.49f,Red);
                Wheel(10,.2f,-1.4f,.92f,Mint,true);
                Queue(new PhysicsCommand {Id=30,Kind=ActionKind.Pin,Index=5,Value=1});
                Queue(new PhysicsCommand {Id=30,Kind=ActionKind.Pin,Index=101,Value=1});
                break;
            case 2:
                for(uint i=0;i<9;i++) {
                    var rail=Rail(10+i,((int)i-4)*1.45f,-.47f,1.43f,.48f,0,i==0||i==8?BodyType.Fixed:BodyType.Dynamic,i%2==0?Wood:"DD9956");
                    if(i==0||i==8) Prop(rail,"Rail",XYZ(0,-1.38f,.24f),XYZ(2.6f,.63f,.61f),Wood,90,1);
                }
                Wheel(20,-.35f,2.03f,1.05f,Red,true,BodyType.Fixed);
                sim.SyncTopology();
                for(uint i=0;i<8;i++){
                    var weld=JointSpec.Create(30+i,10+i,11+i,JointType.Fixed);
                    weld.AnchorA=V(.725f,0);weld.AnchorB=V(-.725f,0); weld.BreakImpulse=i==0||i==7?4.8f:1.04f;
                    Joint(weld);
                }
                break;
            case 3:
                Wheel(10,-5.4f,.55f,.3f,Red,false,BodyType.Fixed);
                Wheel(11,-5.4f,.55f,1.47f,Honey,true);
                Wheel(12,-5.4f,-1.97f,.61f,Red);
                Static(13,-1.7f,1.97f,default);
                Button(stage,-1.7f,1.97f,0,.52f,Teal);
                Wheel(14,-1.7f,.5f,.75f,Plum,true);
                Rail(15,1.65f,-2.41f,3,.32f);
                Rail(16,1.65f,-1.7f,2.6f,.46f,0,BodyType.Dynamic,Red);
                var slider=Body(BodySpec.Create(17,V(1.65f,-.88f),ColliderSpec.Box(.5f,.5f,.04f)));
                Prop(slider,"Cushion",Vector3.zero,XYZ(1.08f,1.08f,.84f),Mint);
                Face(slider,.03f,-.43f,.96f);
                Wheel(18,5.12f,2.25f,.31f,Teal,false,BodyType.Fixed);
                Wheel(19,5.9f,.95f,.56f,Teal,true);
                Wheel(20,6.67f,-.35f,.62f,Honey,true);
                sim.SyncTopology();
                Joint(Hinge(1,10,11,0,0,-2.4f));
                var rod=Hinge(2,11,12,0,-1.14f);rod.AnchorB=V(0,1.38f);Joint(rod,true);
                var spring=JointSpec.Create(3,13,14,JointType.Spring);spring.Stiffness=48;spring.Length=2.2f;spring.Damping=1;Joint(spring,true);
                var slide=JointSpec.Create(4,15,16,JointType.Prismatic);
                slide.Direction=V(0,1);slide.Limits=V(.44f,3.6f);slide.Flags=JointFlags.Motor|JointFlags.Limits;
                slide.TargetPosition=3.1f;slide.MaxForce=280;slide.Stiffness=58;slide.Damping=6;Joint(slide,true);
                var chain=Hinge(5,18,19,.78f,-1.3f);chain.Flags=JointFlags.Multibody;Joint(chain,true);
                var generic=JointSpec.Create(6,19,20,JointType.Generic);
                generic.Locked=JointAxes.X|JointAxes.Y;generic.AnchorA=V(.77f,-1.3f);generic.Axis=JointAxis.Angle;
                generic.Flags=JointFlags.Limits;generic.Limits=V(-1,1);Joint(generic,true);
                break;
            case 4:
                var pipSpec=BodySpec.Create(10,V(-6,-1.9f),ColliderSpec.Capsule(.44f,.56f),BodyType.PositionKinematic);
                Bunny(Body(pipSpec),1);
                Rail(11,-2.75f,-2.78f,2,.44f);
                Rail(12,-.36f,-2.48f,2.65f,.4f,11);
                Rail(13,2.2f,-2.08f,2.5f,.42f,0,BodyType.PositionKinematic,Teal);
                var sensor=ColliderSpec.Box(.5f,1.45f);sensor.Flags=ColliderFlags.Sensor|ColliderFlags.AllBodyPairs;
                Static(14,6,-1.58f,sensor);
                Prop(stage,"Rail",XYZ(6,-1.2f,.34f),XYZ(3.55f,.15f,.23f),Wood,90,1);
                Button(stage,6,.47f,0,1.22f,Red);
                beam=Prop(stage,"Ball",Vector3.zero,Vector3.one,Brass,0,2,.85f);
                break;
            case 5: GeometryGarden();break;
            case 6:
                Cart(-4.6f);
                Wheel(15,-.2f,-2.31f,.68f,Honey);
                for(uint i=0;i<6;i++) Wheel(20+i,3.4f+(i%2)*1.22f,-2.43f+(i/2)*1.16f,.56f,Colors[i],true);
                break;
            case 7: Sorter(); break;
            case Stress: BuildStress(); break;
        }
        sim.SyncTopology();
        Physics2.DetectCollisions();
        StepOnce(); SnapPresentation(); DrawStage();
    }

    void Sorter() {
        // Material and collision filters live on a single mixed compound.
        var basket=Body(BodySpec.Create(10,V(-4,1.14f),default));
        Prop(basket,"Rail",Vector3.zero,XYZ(2.94f,.32f,.85f),Wood,0,1);
        var parts=new NativeArray<ColliderSpec>(3,Allocator.Temp);
        parts[0]=ColliderSpec.Box(1.47f,.16f);
        for(int i=1;i<=2;i++) {
            float x=i==1?-1.31f:1.31f;
            var end=ColliderSpec.Capsule(.36f,.16f); end.Offset=V(x,.32f); parts[i]=end;
            Prop(basket,"Cushion",XYZ(x,.32f),XYZ(.32f,1.04f,.6f),Red);
            Button(basket,x,.1f,-.5f,.3f,Brass);
        }
        for(int i=0;i<2;i++) {
            var shape=ColliderSpec.Box(4.48f,.13f,.04f);
            shape.Layer=(uint)(2<<i); shape.Mask=shape.Layer;
            var t=Body(BodySpec.Create((uint)(11+i),V(0,-.44f-1.23f*i),shape,BodyType.Fixed));
            Prop(t,"Rail",Vector3.zero,XYZ(9.04f,.34f,.78f),i==0?Teal:Red);
            Seam(t,8.48f,.035f,-.406f,Cream);
        }
        sim.SyncTopology();
        Physics2.AddCompound(10,ColliderSpec.Create(Geometry.None),parts);parts.Dispose();
        Physics2.ConfigurePid(10,8,.35f,.86f);
        for(int i=0;i<10;i++) {
            var shape=ColliderSpec.Ball(.39f);
            bool even=i%2==0;
            shape.Layer=even?2u:4u;
            shape.Restitution=.35f;
            var b=Body(BodySpec.Create((uint)(20+i),V(-3.85f+.86f*i,i<2?2.16f:1.7f+.36f*(i%3)),shape));
            Button(b,0,0,0,.78f,even?Teal:Red);
        }
        var slow=BodySpec.Create(35,V(5.85f,.36f),ColliderSpec.Capsule(.64f,.14f,true),BodyType.VelocityKinematic);
        slow.AngularVelocity=1.9f;
        var rotor=Body(slow);
        Prop(rotor,"Rail",Vector3.zero,XYZ(1.56f,.28f,.42f),Wood,0,1);
        Button(rotor,0,0,-.31f,.42f,Brass);
    }

    void GeometryGarden() {
        var outline=new[]{V(-1,0),V(-.4f,.4f),V(.5f,.32f),V(1,0)};
        for(int i=0;i<7;i++){
            uint id=(uint)i+10;
            float x=(i-3)*2.29f;
            Static(id,x,-1.41f,default);
            var type=new[]{Geometry.Triangle,Geometry.ConvexHull,Geometry.Polyline,Geometry.HeightField,Geometry.TriangleMesh,Geometry.Voxels,Geometry.BallCompound}[i];
            var pts=outline;
            var spec=ColliderSpec.Create(type);
            if(i==0) {pts=new[]{V(-1,0),V(0,.66f),V(1,0)};spec.Radius=.06f;}
            if(i==1) spec.Radius=.1f;
            if(i==3) spec.Size=V(2,1);
            if(i==4) pts=new[]{V(-1,0),V(-.3f,.6f),V(0,.1f),V(0,.1f),V(.3f,.6f),V(1,0)};
            if(i==5) spec.Size=V(.45f,.38f);
            if(i==6) spec.Radius=.31f;
            sim.SyncTopology();
            using var vertices=new NativeArray<float2>(pts,Allocator.Temp);
            Physics2.AddCollider(id,spec,vertices);
            for(int j=0;j<pts.Length;j++){
                var a=pts[j];
                if(i==3) a.x=-1+2f*j/(pts.Length-1);
                Puff(stage,x+a.x,-1.41f+a.y,.1f,i==6?.62f:.23f,i==6?.62f:.23f,.45f,Colors[i%6]);
                if(j>0 && i<5) {
                    var b=pts[j-1]; if(i==3) b.x=-1+2f*(j-1)/(pts.Length-1);
                    Thread(stage,XYZ(x+a.x,-1.41f+a.y,.2f),XYZ(x+b.x,-1.41f+b.y,.2f),.16f,Colors[i%6]);
                }
            }
        }
        DropToys();
    }
    void DropToys() {
        if(next>226)return;
        for(int i=0;i<7;i++){
            var d=BodySpec.Create(next++,V((i-3)*2.27f,1.9f+.31f*(i%3)),i%2==0?ColliderSpec.Ball(.43f):ColliderSpec.Capsule(.33f,.27f,true));
            d.Flags=BodyFlags.Ccd; d.Angle=i*.43f;d.Velocity=V(.1f,-8f);d.Collider.Restitution=.72f;
            var t=Body(d);
            if(i%2==0) Button(t,0,0,0,.86f,Colors[i%6]);else Prop(t,"Cushion",Vector3.zero,XYZ(1.2f,.54f,.56f),Colors[i%6]);
        }
        sim.SyncTopology();
    }
}
