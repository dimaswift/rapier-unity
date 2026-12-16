using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using System;
namespace Rapier2D.Tests
{
    public class NetworkTests
    {
        [Test] public void ReuseCheckpointCapacityAcrossTopologyChanges() {
            using var world=new RapierWorld();
            byte[] buffer=null;
            int empty=world.Save(ref buffer);
            for(uint id=1;id<=32;id++)
                world.Spawn(BodySpec.Create(id,new float2(id,3),ColliderSpec.Ball(.25f)));
            world.Step();
            int full=world.Save(ref buffer);
            Assert.Greater(full,empty);
            var retained=buffer;
            using var next=new RapierWorld();
            int length=next.Save(ref buffer);
            Assert.AreSame(retained,buffer);
            Assert.AreEqual(empty,length);
            Assert.Throws<RapierException>(()=>world.Restore(buffer));
            Assert.AreEqual(1,world.Tick);
            world.Restore(buffer.AsSpan(0,length));
            CollectionAssert.AreEqual(next.Save(),world.Save());
        }

        [Test] public void WarmCheckpointRingReusesStorage() {
            using var world=new RapierWorld();
            for(uint id=1;id<=64;id++) {
                var body=BodySpec.Create(id,new float2(id,3),ColliderSpec.Ball(.25f));
                body.GravityScale=0; body.Flags=BodyFlags.NeverSleep;
                body.Velocity=new float2(.1f,0);
                world.Spawn(body);
            }
            var history=new CheckpointRing(8);
            for(int i=0;i<32;i++) { history.Capture(world); world.Step(); }
            long start=GC.GetAllocatedBytesForCurrentThread();
            for(int i=0;i<256;i++) { history.Capture(world); world.Step(); }
            long allocated=GC.GetAllocatedBytesForCurrentThread()-start;
            UnityEngine.Debug.Log($"256 warm captures and steps with 64 bodies allocated {allocated} managed bytes");
            Assert.AreEqual(0,allocated);
            Assert.IsTrue(history.TryRewind(world,286));
            Assert.IsFalse(history.TryRewind(world,287));
            history.Clear();
            Assert.IsFalse(history.TryRewind(world,286));
            history.Capture(world);
            Assert.IsTrue(history.TryRewind(world,286));
            history.Clear(true);
            Assert.IsFalse(history.TryRewind(world,286));
        }

        [Test] public void CorrectLateInputAndRejectStaleFrames() {
            using var a=new RapierWorld();
            using var b=new RapierWorld();
            var spec=BodySpec.Create(5,new float2(0,0),ColliderSpec.Ball(.3f));
            a.Spawn(spec); b.Spawn(spec);
            var history=new CheckpointRing(4);
            var bytes=new NativeList<byte>(Allocator.Temp);
            var decoded=new NativeList<PhysicsCommand>(Allocator.Temp);
            using var input=new NativeArray<PhysicsCommand>(new[]{PhysicsCommand.For(5,ActionKind.Impulse,new float2(1,2))},Allocator.Temp);
            InputFrame.Encode(2,input,ref bytes);
            for(int i=0;i<6;i++) {
                history.Capture(b);
                if(i==2) a.Step(input); else a.Step();
                b.Step();
            }
            Assert.IsFalse(history.TryRewind(b,1));
            Assert.IsTrue(history.TryRewind(b,2));
            Assert.IsFalse(history.TryRewind(b,4));
            Assert.Throws<ArgumentException>(()=>InputFrame.Decode(3,bytes.AsArray(),ref decoded));
            InputFrame.Decode(2,bytes.AsArray(),ref decoded);
            b.Step(decoded.AsArray());
            for(int i=3;i<6;i++) b.Step();
            CollectionAssert.AreEqual(a.Save(),b.Save());
            bytes[0]=0;
            Assert.Throws<ArgumentException>(()=>InputFrame.Decode(2,bytes.AsArray(),ref decoded));
            decoded.Dispose(); bytes.Dispose();
        }
    }
}
