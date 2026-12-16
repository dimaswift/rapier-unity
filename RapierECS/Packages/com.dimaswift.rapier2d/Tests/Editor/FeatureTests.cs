using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;

namespace Rapier2D.Tests
{
    public class FeatureTests
    {
        [Test] public void ShapesAreQueryableAndRemovable() {
            using var w=new RapierWorld();
            w.Spawn(BodySpec.Create(1,default,default,BodyType.Fixed));
            var hits=new NativeList<Hit>(Allocator.Temp);
            using var pts=new NativeArray<float2>(new[]{new float2(-1,0),new float2(0,1),new float2(1,0)},Allocator.Temp);
            foreach(Geometry kind in System.Enum.GetValues(typeof(Geometry))) {
                if(kind==Geometry.None)continue;
                var shape=ColliderSpec.Create(kind,new float2(1,1),.1f);
                w.AddCollider(1,shape,pts);
                w.DetectCollisions();
                w.Query(SceneQuery.Create(QueryKind.Bounds,default,new float2(4)),ref hits);
                Assert.IsTrue(hits.Length>0,kind.ToString());
                w.RemoveCollider(1,0);w.DetectCollisions();
                w.Query(SceneQuery.Create(QueryKind.Bounds,default,new float2(4)),ref hits);
                Assert.AreEqual(0,hits.Length);
            }
            hits.Dispose();
        }
        [Test] public void CharacterAndQueriesHonorFiltering() {
            using var w=new RapierWorld();
            var ball=ColliderSpec.Ball(.5f);ball.Layer=4;
            w.Spawn(BodySpec.Create(1,default,ball,BodyType.Fixed));
            w.DetectCollisions();
            var hits=new NativeList<Hit>(Allocator.Temp);
            foreach(var kind in new[]{QueryKind.Ray,QueryKind.AllRays,QueryKind.Project,QueryKind.Point,QueryKind.Bounds,QueryKind.Shape,QueryKind.Sweep,QueryKind.AngularSweep}) {
                bool cast=kind==QueryKind.Ray||kind==QueryKind.AllRays||kind==QueryKind.Sweep||kind==QueryKind.AngularSweep;
                var q=SceneQuery.Create(kind,cast?new float2(-2,0):default,kind==QueryKind.Bounds?new float2(2):new float2(1,0),4);
                q.Shape=ColliderSpec.Box(.1f,.1f);
                w.Query(q,ref hits);Assert.AreEqual(1,hits.Length,kind.ToString());
                q.Mask=1;w.Query(q,ref hits);Assert.AreEqual(0,hits.Length);
            }
            hits.Dispose();
        }
        [Test] public void JointKindsAndMultibody() {
            foreach(JointType type in System.Enum.GetValues(typeof(JointType))) {
                using var w=new RapierWorld();
                w.Spawn(BodySpec.Create(1,default,default,BodyType.Fixed));
                w.Spawn(BodySpec.Create(2,new float2(1,0),ColliderSpec.Ball(.2f)));
                var joint=JointSpec.Create(10,1,2,type);
                if(type==JointType.Generic)joint.Locked=JointAxes.X|JointAxes.Y;
                if(type==JointType.Revolute)joint.Flags=JointFlags.Multibody;
                w.AddJoint(joint);
                for(int i=0;i<30;i++)w.Step();
                Assert.IsTrue(math.all(math.isfinite(w.GetBody(2).Position)));
                w.RemoveJoint(10);
            }
        }
        [Test] public void MixedCompoundAndPidKeepIntegratorAcrossRollback() {
            using var w=new RapierWorld();
            w.Spawn(BodySpec.Create(1,default,default));
            var a=ColliderSpec.Ball(.2f); a.Offset=new float2(.6f,0);
            using var parts=new NativeArray<ColliderSpec>(new[]{a,ColliderSpec.Box(.4f,.3f)},Allocator.Temp);
            w.AddCompound(1,ColliderSpec.Create(Geometry.None),parts);
            w.ConfigurePid(1,12,.1f,.8f);
            var input=PhysicsCommand.For(1,ActionKind.PidTarget,new float2(2,1));
            for(int i=0;i<30;i++)w.Step(input);
            var bytes=w.Save();
            using var peer=new RapierWorld();
            peer.Restore(bytes);
            for(int i=0;i<30;i++){w.Step(input);peer.Step(input);}
            CollectionAssert.AreEqual(w.Save(),peer.Save());
            Assert.AreEqual(2,w.GetBody(1).Position.x,.1f);
            Assert.Greater(w.GetBody(1).Mass,0);
        }

        [Test] public void CustomSoftTopologyRejectsBadCells() {
            using var w=new RapierWorld();
            using var vertices=new NativeArray<float2>(new[]{new float2(-1,0),new float2(1,0),new float2(0,1)},Allocator.Temp);
            using var good=new NativeArray<int3>(new[]{new int3(0,1,2)},Allocator.Temp);
            using var bad=new NativeArray<int3>(new[]{new int3(-1,2,0)},Allocator.Temp);
            var s=SoftSpec.Create(1,SoftType.SolidMesh,default,default);
            Assert.Throws<RapierException>(()=>w.AddSoftMesh(s,vertices,bad));
            w.AddSoftMesh(s,vertices,good); w.Step();
            var cells=new NativeList<int3>(Allocator.Temp);
            w.Cells(1,ref cells);
            Assert.AreEqual(1,cells.Length);
            cells.Dispose();
        }

        [Test] public void PinClusterAndParticleImpulse() {
            using var w=new RapierWorld();
            var s=SoftSpec.Create(1,SoftType.Grid,default,new float2(1),5,5);
            w.AddSoftBody(s);
            using var group=new NativeArray<uint>(new uint[]{0,1,5,6},Allocator.Temp);
            uint cluster=w.AddCluster(1,group);
            w.SetCluster(1,cluster,ClusterAction.ShapeMatching,1);
            w.Step(new PhysicsCommand {Id=1,Kind=ActionKind.Pin,Index=0,Value=1});
            w.Step(new PhysicsCommand {Id=1,Kind=ActionKind.RadialImpulse,Point=new float2(0),Value=.5f,Vector=new float2(1,0)});
            w.RemoveCluster(1,cluster);
            Assert.Throws<RapierException>(()=>w.Step(new PhysicsCommand {Id=1,Kind=ActionKind.Pin,Index=25,Value=1}));
            Assert.AreEqual(2,w.Tick);
        }
    }
}
