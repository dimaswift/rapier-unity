using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace Rapier2D
{
    /// <summary>One singleton per participating ECS world. Use CreateSession to add the command and event buffers.</summary>
    public struct RapierClock : IComponentData
    {
        public ulong Tick;
        public bool Paused;
        public static Entity CreateSession(EntityManager em) {
            var e=em.CreateEntity(typeof(RapierClock),typeof(PhysicsCommand),typeof(PhysicsEvent));
            return e;
        }
    }

    /// <summary>Immutable creation data. Remove this component or destroy the entity to retire the body.</summary>
    public struct RapierBody : IComponentData
    {
        public BodySpec Spec;
        public static Entity Create(EntityManager em,BodySpec spec,float z=0,float scale=1) {
            var e=em.CreateEntity(typeof(RapierBody),typeof(BodyState),typeof(LocalTransform));
            em.SetComponentData(e,new RapierBody {Spec=spec});
            em.SetComponentData(e,new BodyState {Id=spec.Id,Position=spec.Position,Angle=spec.Angle});
            em.SetComponentData(e,LocalTransform.FromPositionRotationScale(new float3(spec.Position,z),quaternion.RotateZ(spec.Angle),scale));
            return e;
        }
    }
    internal struct Binding : ICleanupComponentData { public uint Id; public int Slot; }

    /// <summary>Owns one Rapier context. Structural changes are ordered by network ID before each tick.
    /// Input producers run before this system and event readers after it in FixedStepSimulationSystemGroup.</summary>
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    public partial class RapierSimulationSystem : SystemBase
    {
        RapierWorld physics;
        NativeList<BodySpec> pending;
        NativeList<uint> removed;
        NativeList<BodyState> motions;
        NativeList<PhysicsEvent> events;
        EntityQuery retireQuery, spawnQuery, bindingQuery;

        public RapierWorld Physics => physics ??= new RapierWorld();
        public NativeArray<BodyState>.ReadOnly LastBodies => motions.AsArray().AsReadOnly();
        protected override void OnCreate() {
            RequireForUpdate<RapierClock>();
            pending=new NativeList<BodySpec>(Allocator.Persistent);
            removed=new NativeList<uint>(Allocator.Persistent);
            motions=new NativeList<BodyState>(Allocator.Persistent);
            events=new NativeList<PhysicsEvent>(Allocator.Persistent);
            retireQuery=SystemAPI.QueryBuilder().WithAll<Binding>().WithNone<RapierBody>().Build();
            spawnQuery=SystemAPI.QueryBuilder().WithAll<RapierBody,LocalTransform,BodyState>().WithNone<Binding>().Build();
            bindingQuery=SystemAPI.QueryBuilder().WithAll<Binding>().Build();
        }
        protected override void OnDestroy() {
            Dependency.Complete();
            physics?.Dispose();
            pending.Dispose(); removed.Dispose(); motions.Dispose(); events.Dispose();
        }

        public void SyncTopology() {
            Dependency.Complete();
            if(retireQuery.IsEmptyIgnoreFilter && spawnQuery.IsEmptyIgnoreFilter) return;
            pending.Clear(); removed.Clear();
            using var retire=new EntityCommandBuffer(Allocator.Temp);
            foreach(var (binding,entity) in SystemAPI.Query<RefRO<Binding>>().WithNone<RapierBody>().WithEntityAccess()) {
                removed.Add(binding.ValueRO.Id);
                retire.RemoveComponent<Binding>(entity);
            }
            // Commit retirements separately. A rejected spawn batch must not leave
            // cleanup components referring to IDs already removed from Rapier.
            if(removed.Length!=0) {
                removed.AsArray().Sort();
                for(int i=0;i<removed.Length;i++) Physics.Remove(removed[i]);
                retire.Playback(EntityManager);
            }
            using var changes=new EntityCommandBuffer(Allocator.Temp);
            foreach(var (body,entity) in SystemAPI.Query<RefRO<RapierBody>>().WithAll<LocalTransform,BodyState>().WithNone<Binding>().WithEntityAccess()) {
                var spec=body.ValueRO.Spec;
                pending.Add(spec);
                changes.AddComponent(entity,new Binding {Id=spec.Id,Slot=-1});
            }
            if(pending.Length==0) return;
            pending.AsArray().Sort();
            Physics.SpawnSorted(pending.AsArray());
            changes.Playback(EntityManager);
        }

        protected override void OnUpdate() {
            var e=SystemAPI.GetSingletonEntity<RapierClock>();
            if(!EntityManager.GetComponentData<RapierClock>(e).Paused) AdvanceCore(e,false);
        }

        /// <summary>Manual tick for paused simulation, tests or a custom network clock.</summary>
        public void Advance(Entity session) { AdvanceCore(session,true); }

        void AdvanceCore(Entity session,bool synchronous) {
            SyncTopology();
            var input=EntityManager.GetBuffer<PhysicsCommand>(session);
            var commands=input.AsNativeArray();
            if(commands.Length>1) {
                commands.Sort();
                for(int i=1;i<commands.Length;i++)
                    if(commands[i].CompareTo(commands[i-1])==0)
                        throw new InvalidOperationException("Duplicate (sequence, body ID) in a Rapier frame.");
            }
            Physics.Step(commands);
            if(commands.Length!=0) input.Clear();
            PublishCore(session,synchronous);
        }

        /// <summary>Refresh output after restoring the native state. Entity topology must match the checkpoint.</summary>
        public void Publish(Entity session) { PublishCore(session,true); }

        void PublishCore(Entity session,bool synchronous) {
            Dependency.Complete();
            Physics.Bodies(ref motions);
            Physics.Events(ref events);
            var eventBuffer=EntityManager.GetBuffer<PhysicsEvent>(session);
            if(events.Length!=0) eventBuffer.CopyFrom(events.AsArray());
            else if(eventBuffer.Length!=0) eventBuffer.Clear();
            var clock=EntityManager.GetComponentData<RapierClock>(session);
            clock.Tick=Physics.Tick;
            EntityManager.SetComponentData(session,clock);
            var job=new WriteTransforms {States=motions.AsArray()};
            if(motions.Length<=(synchronous?8192:2048)) job.Run();
            else {
                Dependency=job.ScheduleParallel(Dependency);
                if(synchronous) Dependency.Complete();
            }
        }

        /// <summary>Use after destroying all registered entities and before starting another scene.</summary>
        public void ResetWorld() {
            SyncTopology();
            if(!bindingQuery.IsEmptyIgnoreFilter)
                throw new InvalidOperationException("Remove RapierBody entities before resetting a world.");
            physics?.Dispose();
            physics=null;
        }

        [BurstCompile]
        partial struct WriteTransforms : IJobEntity
        {
            [ReadOnly] public NativeArray<BodyState> States;
            void Execute(ref Binding binding,ref BodyState state,ref LocalTransform transform) {
                int i=binding.Slot;
                // Most frames retain the same slot. Binary search only on structural changes.
                if((uint)i>=(uint)States.Length || States[i].Id!=binding.Id) {
                    int lo=0, hi=States.Length;
                    while(lo<hi) {
                        int mid=(lo+hi)>>1;
                        if(States[mid].Id<binding.Id) lo=mid+1; else hi=mid;
                    }
                    if(lo==States.Length || States[lo].Id!=binding.Id) return;
                    binding.Slot=i=lo;
                }
                state=States[i];
                transform.Position.xy=state.Position;
                transform.Rotation=quaternion.RotateZ(state.Angle);
            }
        }
    }
}
