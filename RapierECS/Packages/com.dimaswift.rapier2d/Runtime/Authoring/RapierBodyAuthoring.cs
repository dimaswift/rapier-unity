using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace Rapier2D
{
    /// <summary>Bakes unparented XY bodies in a SubScene. Collider dimensions use world units.</summary>
    [DisallowMultipleComponent]
    public sealed class RapierBodyAuthoring : MonoBehaviour
    {
        public uint NetworkId=1;
        public BodyType Type;
        public BodyFlags Flags;
        public enum Primitive { None, Ball, Box, CapsuleY, CapsuleX, Segment, HalfSpace }
        public Primitive Shape=Primitive.Box;
        public Vector2 HalfSize=new Vector2(.5f,.5f);
        [Min(0)] public float Radius;
        [Min(0)] public float Density=1, Friction=.55f, Restitution;
        public ColliderFlags EventsAndBehavior;
        public float GravityScale=1;

        sealed class BodyBaker : Baker<RapierBodyAuthoring>
        {
            public override void Bake(RapierBodyAuthoring source) {
                var t=GetComponent<Transform>();
                if(t.parent || source.NetworkId==0 || source.NetworkId>=0x80000000u) {
                    Debug.LogError("Rapier authoring requires a root with a stable positive 31-bit ID.",source);
                    return;
                }
                var e=GetEntity(TransformUsageFlags.Dynamic);
                var shape=ColliderSpec.Create((Geometry)source.Shape,source.HalfSize,source.Radius);
                if((source.Shape==Primitive.Ball || source.Shape==Primitive.CapsuleX || source.Shape==Primitive.CapsuleY) && shape.Radius<=0) {
                    Debug.LogError("A ball or capsule needs a positive radius.",source);return;
                }
                shape.Density=source.Density;shape.Friction=source.Friction;
                shape.Restitution=source.Restitution;shape.Flags=source.EventsAndBehavior;
                var d=BodySpec.Create(source.NetworkId,new float2(t.position.x,t.position.y),shape,source.Type);
                d.GravityScale=source.GravityScale;
                d.Flags=source.Flags;
                d.Angle=math.radians(t.eulerAngles.z);
                AddComponent(e,new RapierBody {Spec=d});
                AddComponent(e,new BodyState {Id=d.Id,Position=d.Position,Angle=d.Angle});
            }
        }
    }
}
