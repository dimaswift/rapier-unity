using UnityEngine;
using Unity.Collections;
using Unity.Mathematics;
using Rapier2D;
using System.Collections.Generic;

public partial class Threadmill
{
    class SoftView {
        public Transform root,face;
        public Mesh mesh;
        public uint version;
        public Vector3[] vertices;
        public int2[] edges;
        public Transform[] trim;
        public bool disk,initialized;
        public float2[] previous,current,shown;
        public float2 previousCenter,center;
    }
    float2 beamOffset;
    readonly List<Mesh> dynamicMeshes=new();
    readonly Dictionary<uint,SoftView> softViews=new();
    NativeList<SoftState> soft;
    NativeList<Particle> particles;
    NativeList<int3> triangles;
    NativeList<int2> border;
    NativeList<Hit> hits;
    NativeList<DebugLine> lines;
    Mesh wire;
    Transform debugView;
    bool debug;
    readonly List<Vector3> wirePoints=new();
    readonly List<int> wireIndices=new();
    void Allocate() {
        soft=new NativeList<SoftState>(Allocator.Persistent);
        particles=new NativeList<Particle>(Allocator.Persistent);
        triangles=new NativeList<int3>(Allocator.Persistent);
        border=new NativeList<int2>(Allocator.Persistent);
        hits=new NativeList<Hit>(Allocator.Persistent);
        lines=new NativeList<DebugLine>(Allocator.Persistent);
        wire=new Mesh {name="Rapier collision geometry",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
        owned.Add(wire);
        debugView=Node("Rapier outlines",transform,Vector3.zero);
        debugView.gameObject.AddComponent<MeshFilter>().sharedMesh=wire;
        debugView.gameObject.AddComponent<MeshRenderer>().sharedMaterial=Finish("23FFB0",2,1.3f);
    }
    void Free() {
        if(!soft.IsCreated)return;
        soft.Dispose();particles.Dispose();triangles.Dispose();border.Dispose();hits.Dispose();lines.Dispose();
        foreach(var m in dynamicMeshes) Destroy(m);
        foreach(var m in owned) Destroy(m);
        foreach(var m in materials.Values) Destroy(m);
    }
    SoftView BuildSoft(SoftState s) {
        var t=Node("Quilt "+s.Id,stage,Vector3.zero);
        bool disk=s.Cells==0 && s.Boundary==s.Particles && s.Particles>=3;
        var view=new SoftView {root=t,version=s.TopologyVersion,disk=disk,
            previous=new float2[s.Particles],current=new float2[s.Particles],shown=new float2[s.Particles]};
        var dye=dyes.TryGetValue(s.Id,out var color)?color:Red;
        Physics2.Boundary(s.Id,ref border);
        if(border.Length==0) Physics2.Edges(s.Id,ref border);
        view.edges=border.AsArray().ToArray();
        view.trim=new Transform[view.edges.Length];
        for(int i=0;i<view.edges.Length;i++) view.trim[i]=Puff(t,0,0,0,1,1,1,s.Cells>0||disk?Cream:dye);
        if(!disk && s.Cells==0)return view;
        var mesh=view.mesh=new Mesh {name="Quilt surface"};
        mesh.MarkDynamic();dynamicMeshes.Add(mesh);
        var mf=t.gameObject.AddComponent<MeshFilter>();mf.sharedMesh=mesh;
        var mr=t.gameObject.AddComponent<MeshRenderer>();mr.sharedMaterial=Finish(dye);
        var block=new MaterialPropertyBlock();block.SetVector("_Scale",Vector3.one);mr.SetPropertyBlock(block);
        Physics2.Cells(s.Id,ref triangles);
        int n=(int)s.Particles;
        view.vertices=new Vector3[2*n+(disk?2:0)];
        var indices=new List<int>();
        // Front face looks down -Z. Boundary quads give the moving fabric thickness.
        foreach(var tri in triangles) {
            indices.Add(tri.x);indices.Add(tri.z);indices.Add(tri.y);
            indices.Add(tri.x+n);indices.Add(tri.y+n);indices.Add(tri.z+n);
        }
        foreach(var edge in view.edges) {
            int a=edge.x,b=edge.y;
            if(disk) {
                indices.Add(2*n);indices.Add(b);indices.Add(a);
                indices.Add(2*n+1);indices.Add(a+n);indices.Add(b+n);
            }
            indices.Add(a);indices.Add(b);indices.Add(a+n);
            indices.Add(b);indices.Add(b+n);indices.Add(a+n);
        }
        mesh.vertices=view.vertices;
        mesh.triangles=indices.ToArray();
        if(disk||s.Id==32) {
            view.face=Node("Expression",t,Vector3.zero);
            Face(view.face,0,0,1.4f);
        }
        return view;
    }
    // Two completed simulation states. Presentation never writes back into physics.
    void SamplePresentation() {
        foreach(var b in bodies.Values) {
            b.previous=b.current;
            b.current=EM.GetComponentData<BodyState>(b.entity);
        }
        if(restartingThrow) {
            var ball=bodies[BallId];
            ball.previous=ball.current;
            ball.previous.Position=Launch;
            ball.previous.Angle=0;
            restartingThrow=false;
        }
        if(page==Stress) SampleStress();
        Physics2.SoftBodies(ref soft);
        foreach(var s in soft) {
            Physics2.Particles(s.Id,ref particles);
            if(!softViews.TryGetValue(s.Id,out var v) || v.version!=s.TopologyVersion ||
               v.current.Length!=particles.Length) {
                // A cut changes particle indices and invalidates the last interpolation pair.
                if(v!=null) {
                    v.root.gameObject.SetActive(false);
                    Destroy(v.root.gameObject);
                    if(v.mesh) {dynamicMeshes.Remove(v.mesh);Destroy(v.mesh);}
                }
                softViews[s.Id]=v=BuildSoft(s);
            }
            (v.previous,v.current)=(v.current,v.previous);
            v.previousCenter=v.center;
            v.center=s.Center;
            for(int i=0;i<particles.Length;i++) v.current[i]=particles[i].Position;
            if(!v.initialized) {
                v.initialized=true;
                SnapSoft(v);
            }
        }
    }
    static void SnapSoft(SoftView v) {
        System.Array.Copy(v.current,v.previous,v.current.Length);
        v.previousCenter=v.center;
    }
    void SnapPresentation() {
        foreach(var b in bodies.Values) b.previous=b.current;
        foreach(var v in softViews.Values) SnapSoft(v);
        if(page==Stress) SnapStress();
    }
    void DrawSoft(SoftView v,float alpha) {
        var center=math.lerp(v.previousCenter,v.center,alpha);
        for(int i=0;i<v.current.Length;i++) v.shown[i]=math.lerp(v.previous[i],v.current[i],alpha);
        if(v.mesh) {
            int n=v.shown.Length;
            for(int i=0;i<n;i++) {
                float2 p=v.shown[i];
                v.vertices[i]=XYZ(p.x,p.y,-.32f); v.vertices[i+n]=XYZ(p.x,p.y,.32f);
            }
            if(v.disk) {
                v.vertices[2*n]=XYZ(center.x,center.y,-.44f);
                v.vertices[2*n+1]=XYZ(center.x,center.y,.44f);
            }
            if(v.face)v.face.localPosition=XYZ(center.x,center.y,-.49f);
            v.mesh.vertices=v.vertices;
            v.mesh.RecalculateNormals();
            v.mesh.RecalculateBounds();
        }
        for(int i=0;i<v.edges.Length;i++) {
            var a=v.shown[v.edges[i].x];
            var b=v.shown[v.edges[i].y];
            if(v.mesh) {a=math.lerp(a,center,.071f);b=math.lerp(b,center,.071f);}
            Stretch(v.trim[i],a,b,v.mesh?-.367f:0,v.mesh?.044f:.15f,v.mesh?.67f:1.26f);
        }
    }
    static void Stretch(Transform t,float2 a,float2 b,float z,float width,float ratio=1) {
        var d=b-a; t.localPosition=XYZ((a.x+b.x)*.5f,(a.y+b.y)*.5f,z);
        t.localScale=XYZ(math.max(.001f,math.length(d)*ratio),width,width);
        t.localRotation=Quaternion.Euler(0,0,math.degrees(math.atan2(d.y,d.x)));
    }
    float2 Shown(uint id) {
        Vector3 p=bodies[id].view.localPosition;
        return V(p.x,p.y);
    }
    void DrawStage(float alpha=1) {
        foreach(var v in bodies.Values) {
            var p=math.lerp(v.previous.Position,v.current.Position,alpha);
            var angle=Mathf.LerpAngle(v.previous.Angle*Mathf.Rad2Deg,v.current.Angle*Mathf.Rad2Deg,alpha);
            v.view.SetLocalPositionAndRotation(XYZ(p.x,p.y),Quaternion.Euler(0,0,angle));
        }
        foreach(var c in cords) Stretch(c.cord,Shown(c.a),Shown(c.b),.37f,.103f);
        if(beam) Stretch(beam,Shown(10),Shown(10)+beamOffset,.51f,.041f);
        foreach(var b in soft) DrawSoft(softViews[b.Id],alpha);
        if(page==Stress) stressAlpha=alpha;
        debugView.gameObject.SetActive(debug);
        if(!debug)return;
        Physics2.DebugLines(ref lines);
        wirePoints.Clear();wireIndices.Clear();
        foreach(var line in lines){
            wirePoints.Add(XYZ(line.A.x,line.A.y,-1.46f)); wirePoints.Add(XYZ(line.B.x,line.B.y,-1.46f));
            wireIndices.Add(wireIndices.Count);wireIndices.Add(wireIndices.Count);
        }
        wire.Clear();wire.SetVertices(wirePoints);wire.SetIndices(wireIndices,MeshTopology.Lines,0);
    }
}
