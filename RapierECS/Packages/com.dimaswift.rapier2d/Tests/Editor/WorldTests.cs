using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using System;

namespace Rapier2D.Tests
{
    public class WorldTests
    {
        static BodySpec Ball(uint id,float x=0,float y=2) => BodySpec.Create(id,new float2(x,y),ColliderSpec.Ball(.5f));
        static BodySpec Floor() => BodySpec.Create(1,new float2(0,-.1f),ColliderSpec.Box(10,.1f),BodyType.Fixed);

        [Test] public void DetectBeforeStepKeepsBodiesInSolver() {
            using var w=new RapierWorld();
            w.Spawn(Floor()); w.Spawn(Ball(2)); w.Spawn(Ball(3,1));
            var hinge=JointSpec.Create(4,2,3,JointType.Revolute);
            hinge.AnchorA=new float2(1,0); w.AddJoint(hinge);
            w.DetectCollisions();
            Assert.AreEqual(0,w.Tick);
            for(int i=0;i<20;i++) w.Step();
            Assert.Less(w.GetBody(2).Position.y,1.7f);
            Assert.AreEqual(1,math.distance(w.GetBody(2).Position,w.GetBody(3).Position),.01f);
        }

        [Test] public void BatchAndLifetime() {
            using var w=new RapierWorld();
            using var batch=new NativeArray<BodySpec>(new[]{Floor(),Ball(2)},Allocator.Temp);
            w.SpawnSorted(batch);
            Assert.Throws<RapierException>(()=>w.Spawn(Ball(2)));
            Assert.Throws<RapierException>(()=>w.Spawn(Ball(3,float.NaN)));
            Assert.Throws<RapierException>(()=>w.Step(PhysicsCommand.For(42,ActionKind.Impulse)));
            Assert.AreEqual(0,w.Tick);
            for(int i=0;i<120;i++) w.Step();
            Assert.AreEqual(120,w.Tick);
            Assert.AreEqual(.5f,w.GetBody(2).Position.y,.02f);
            w.Remove(2);
            Assert.Throws<RapierException>(()=>w.GetBody(2));
            w.Dispose();
            Assert.Throws<ObjectDisposedException>(()=>w.Step());
        }

        [Test] public void CheckpointReplaysAcrossWorlds() {
            using var a=new RapierWorld();
            using var b=new RapierWorld();
            a.Spawn(Floor()); a.Spawn(Ball(2));
            a.AddSoftBody(SoftSpec.Create(3,SoftType.Grid,new float2(1,2),new float2(.6f)));
            for(int i=0;i<90;i++) a.Step();
            var bytes=a.Save();
            b.Restore(bytes);
            bytes[10]^=3;
            Assert.Throws<RapierException>(()=>b.Restore(bytes));
            for(int i=0;i<120;i++) {
                var cmd=PhysicsCommand.For(2,ActionKind.Impulse,new float2(.01f,0));
                a.Step(cmd); b.Step(cmd);
            }
            CollectionAssert.AreEqual(a.Save(),b.Save());
        }

        [Test] public void SoftCutAndTopology() {
            using var w=new RapierWorld();
            w.AddSoftBody(SoftSpec.Create(1,SoftType.Grid,new float2(0),new float2(1),6,5));
            w.Cut(1,new float2(0,-2),new float2(0,2));
            var pieces=new NativeList<SoftState>(Allocator.Temp);
            var vertices=new NativeList<Particle>(Allocator.Temp);
            var cells=new NativeList<int3>(Allocator.Temp);
            var edges=new NativeList<int2>(Allocator.Temp);
            w.SoftBodies(ref pieces);
            Assert.AreEqual(2,pieces.Length);
            foreach(var p in pieces) {
                w.Particles(p.Id,ref vertices); w.Cells(p.Id,ref cells); w.Boundary(p.Id,ref edges);
                Assert.AreEqual(p.Particles,vertices.Length);
                Assert.AreEqual(p.Cells,cells.Length);
                Assert.IsTrue(edges.Length>0);
            }
            pieces.Dispose(); vertices.Dispose(); cells.Dispose(); edges.Dispose();
        }

        [Test] public void EventsJointsAndQueries() {
            using var w=new RapierWorld();
            var b=Ball(2);
            b.Collider.Flags=ColliderFlags.CollisionEvents|ColliderFlags.ForceEvents;
            w.Spawn(Floor()); w.Spawn(b);
            var sensor=ColliderSpec.Box(3,.1f);
            sensor.Offset=new float2(0,1.3f);
            sensor.Flags=ColliderFlags.Sensor | ColliderFlags.CollisionEvents;
            w.AddCollider(1,sensor);
            var j=JointSpec.Create(12,1,2,JointType.Fixed);
            j.AnchorA=new float2(0,2.1f); j.BreakImpulse=.001f; w.AddJoint(j);
            var events=new NativeList<PhysicsEvent>(Allocator.Temp);
            int seen=0;
            for(int i=0;i<100;i++) {
                w.Step(); w.Events(ref events);
                foreach(var e in events) seen |= 1<<(int)e.Kind;
            }
            foreach(var kind in new[]{EventKind.JointBroken,EventKind.SensorEnter,EventKind.CollisionStart,EventKind.ContactForce})
                Assert.AreNotEqual(0,seen&(1<<(int)kind),kind.ToString());
            var hits=new NativeList<Hit>(Allocator.Temp);
            var lines=new NativeList<DebugLine>(Allocator.Temp);
            var q=SceneQuery.Create(QueryKind.Ray,new float2(0,5),new float2(0,-1),10);
            q.Flags=QueryFlags.NoSensors;
            w.Query(q,ref hits); Assert.AreEqual(2,hits[0].Id);
            q.Kind=QueryKind.Character; q.Shape=ColliderSpec.Capsule(.2f,.2f); q.Direction=new float2(0,-10);
            w.Query(q,ref hits); Assert.IsTrue(hits[0].Point.y > -5);
            w.DebugLines(ref lines); Assert.IsTrue(lines.Length>0);
            hits.Dispose(); events.Dispose(); lines.Dispose();
        }
    }
}
