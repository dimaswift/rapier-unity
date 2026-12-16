using NUnit.Framework;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using System.Diagnostics;

namespace Rapier2D.Tests
{
    public class EntityTests
    {
        [Test] public void StableOrderCleanupAndTransform() {
            using var world=new World("Test");
            var em=world.EntityManager;
            var system=world.GetOrCreateSystemManaged<RapierSimulationSystem>();
            var session=RapierClock.CreateSession(em);
            var ball=RapierBody.Create(em,BodySpec.Create(100,new float2(0,5),ColliderSpec.Ball(.5f)),4,2);
            RapierBody.Create(em,BodySpec.Create(1,new float2(0,0),ColliderSpec.Box(6,.5f),BodyType.Fixed));
            em.GetBuffer<PhysicsCommand>(session).Add(PhysicsCommand.For(100,ActionKind.Impulse,new float2(2,0)));
            system.Advance(session);
            var pose=em.GetComponentData<LocalTransform>(ball);
            Assert.Greater(pose.Position.x,0); Assert.AreEqual(4,pose.Position.z); Assert.AreEqual(2,pose.Scale);
            Assert.AreEqual(1,em.GetComponentData<RapierClock>(session).Tick);
            em.DestroyEntity(ball);
            system.Advance(session);
            Assert.IsFalse(em.Exists(ball));
            Assert.Throws<RapierException>(()=>system.Physics.GetBody(100));
        }
        [Test] public void FailedSpawnDoesNotStrandRetirements() {
            using var world=new World("Retry");
            var em=world.EntityManager;
            var system=world.GetOrCreateSystemManaged<RapierSimulationSystem>();
            var session=RapierClock.CreateSession(em);
            var spec=BodySpec.Create(1,default,ColliderSpec.Ball(.5f));
            var old=RapierBody.Create(em,spec);
            system.Update();
            em.DestroyEntity(old);
            spec.Id=2;
            RapierBody.Create(em,spec);
            var duplicate=RapierBody.Create(em,spec);
            Assert.Throws<RapierException>(()=>system.Advance(session));
            Assert.IsFalse(em.Exists(old));
            em.DestroyEntity(duplicate);
            system.Update();
            Assert.AreEqual(2,system.Physics.Tick);
        }

        [Test] public void ThousandBodies() {
            using var world=new World("Many");
            var em=world.EntityManager;
            var system=world.GetOrCreateSystemManaged<RapierSimulationSystem>();
            var session=RapierClock.CreateSession(em);
            RapierBody.Create(em,BodySpec.Create(1,new float2(0,0),ColliderSpec.Box(50,.1f),BodyType.Fixed));
            Entity last=default;
            for(uint i=0;i<1000;i++) {
                var d=BodySpec.Create(i+2,new float2((i%50)*.52f-13,(i/50)*.52f+.5f),ColliderSpec.Ball(.25f));
                d.Flags=BodyFlags.NeverSleep;
                last=RapierBody.Create(em,d);
            }
            var us=new double[300];
            for(int i=-120;i<300;i++) {
                long t=Stopwatch.GetTimestamp();
                system.Advance(session);
                em.CompleteAllTrackedJobs();
                if(i>=0) us[i]=(Stopwatch.GetTimestamp()-t)*1e6/Stopwatch.Frequency;
            }
            System.Array.Sort(us);
            UnityEngine.Debug.Log($"Rapier ECS 1000 bodies p50 {us[150]:F0} us p95 {us[285]:F0} us");
            Assert.IsTrue(math.all(math.isfinite(em.GetComponentData<BodyState>(last).Position)));
            Assert.AreEqual(420,system.Physics.Tick);
        }
    }
}
