using UnityEngine;
using System.Collections.Generic;

// Original toy theatre. Model dimensions are normalized from the actual imported CAD bounds.
public partial class Threadmill
{
    const string Cream="FFF1CF", Cocoa="492636", Honey="F6AC36", Moss="72A754", Mint="96E2C2",
        Teal="178A89", Red="DC5150", Plum="67395A", Wood="C88247", Brass="FFCD65", Pink="F79988";
    readonly Dictionary<string,Mesh> meshes=new();
    readonly Dictionary<string,Material> materials=new();
    readonly List<Mesh> owned=new();
    MaterialPropertyBlock props;
    Transform set;
    Camera cam;
    Light sun;

    static Color Dye(string hex) { ColorUtility.TryParseHtmlString("#"+hex,out var c); return c; }
    static Vector3 XYZ(float x,float y,float z=0) => new Vector3(x,y,z);
    Transform Node(string name,Transform parent,Vector3 position,float angle=0) {
        var t=new GameObject(name).transform;
        t.SetParent(parent,false); t.localPosition=position; t.localRotation=Quaternion.Euler(0,0,angle);
        return t;
    }
    Mesh Model(string name) {
        if(meshes.TryGetValue(name,out var mesh)) return mesh;
        if(name=="Ball" || name=="Block") {
            var obj=GameObject.CreatePrimitive(name=="Ball"?PrimitiveType.Sphere:PrimitiveType.Cube);
            obj.SetActive(false); mesh=obj.GetComponent<MeshFilter>().sharedMesh; Destroy(obj);
        } else if(name=="Flag") {
            mesh=new Mesh {name="Pennant", vertices=new[]{XYZ(-.5f,.5f),XYZ(.5f,.5f),XYZ(0,-.5f)},triangles=new[]{0,1,2}};
            mesh.RecalculateNormals(); owned.Add(mesh);
        } else mesh=Resources.Load<GameObject>("Craft/"+name).GetComponentInChildren<MeshFilter>().sharedMesh;
        meshes.Add(name,mesh);
        return mesh;
    }
    Material Finish(string color,int surface=0,float glow=0) {
        string key=color+surface+glow;
        if(materials.TryGetValue(key,out var mat)) return mat;
        mat=new Material(Resources.Load<Shader>("Fabric")) {name="Cotton "+color};
        mat.SetColor("_BaseColor",Dye(color)); mat.SetFloat("_Grain",surface); mat.SetFloat("_Glow",glow);
        materials.Add(key,mat);
        return mat;
    }
    Transform Prop(Transform parent,string model,Vector3 pos,Vector3 size,string color,float angle=0,int surface=0,float glow=0) {
        var mesh=Model(model);
        var bounds=mesh.bounds;
        var t=Node(model,parent,pos,angle);
        var s=bounds.size;
        var scale=XYZ(size.x/s.x,size.y/s.y,s.z>0?size.z/s.z:1);
        t.localScale=scale;
        t.localPosition-=t.localRotation*Vector3.Scale(scale,bounds.center);
        t.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
        var renderer=t.gameObject.AddComponent<MeshRenderer>();
        renderer.sharedMaterial=Finish(color,surface,glow);
        props??=new MaterialPropertyBlock();
        props.SetVector("_Scale",scale);
        renderer.SetPropertyBlock(props);
        return t;
    }
    Transform Puff(Transform root,float x,float y,float z,float w,float h,float depth,string color,float angle=0,int surface=0) =>
        Prop(root,"Ball",XYZ(x,y,z),XYZ(w,h,depth),color,angle,surface);
    Transform Thread(Transform parent,Vector3 start,Vector3 end,float thickness,string color) {
        var d=end-start;
        return Prop(parent,"Ball",(start+end)/2,XYZ(d.magnitude+thickness,thickness,thickness),color,Mathf.Atan2(d.y,d.x)*Mathf.Rad2Deg);
    }
    void Seam(Transform t,float w,float y,float z,string color) {
        int n=Mathf.Max(2,Mathf.RoundToInt(w/.23f));
        for(int i=0;i<n;i++) Puff(t,(i+.5f)*w/n-w/2,y,z,w/n*.59f,.034f,.038f,color);
    }
    void Button(Transform parent,float x,float y,float z,float size,string color) {
        Prop(parent,"Button",XYZ(x,y,z),XYZ(size,size,.27f*size),color,0,2);
        for(int i=-1;i<=1;i+=2)
            Thread(parent,XYZ(x-size*.126f,y-i*size*.126f,z-size*.14f),XYZ(x+size*.126f,y+i*size*.126f,z-size*.14f),size*.056f,Cream);
    }
    void Face(Transform parent,float y,float z,float s) {
        for(int side=-1;side<=1;side+=2) {
            Puff(parent,side*.24f*s,y,z,.135f*s,.182f*s,.105f*s,Cocoa,0,2);
            Puff(parent,(side*.24f-.025f)*s,y+.04f*s,z-.053f*s,.047f*s,.046f*s,.025f*s,Cream);
            Puff(parent,side*.39f*s,y-.12f*s,z+.015f*s,.16f*s,.087f*s,.065f*s,Pink);
        }
        Puff(parent,0,y-.06f*s,z-.022f*s,.107f*s,.074f*s,.077f*s,Cocoa,0,2);
        for(int i=-1;i<=1;i+=2) Thread(parent,XYZ(0,y-.09f*s,z-.035f*s),XYZ(i*.083f*s,y-.154f*s,z-.035f*s),.024f*s,Cocoa);
    }
    void Bunny(Transform t,float s) {
        var toy=Node("Pip",t,Vector3.zero); toy.localScale=Vector3.one*s;
        for(int side=-1;side<=1;side+=2) {
            Puff(toy,side*.38f,.76f,.05f,.43f,1.08f,.42f,Cream,-side*14);
            Puff(toy,side*.38f,.79f,-.076f,.255f,.81f,.24f,Pink,-side*14);
            Puff(toy,side*.32f,-.85f,-.1f,.42f,.27f,.52f,Cocoa);
            Puff(toy,side*.52f,-.48f,-.09f,.32f,.55f,.34f,Cream,side*33);
        }
        Prop(toy,"Cushion",XYZ(0,-.53f),XYZ(.98f,.8f,.77f),Teal);
        Prop(toy,"Cushion",XYZ(0,.1f,-.02f),XYZ(1.37f,1.13f,.91f),Cream);
        Face(toy,.095f,-.482f,1.19f);
        Puff(toy,0,-.43f,-.376f,1.23f,.23f,.36f,Red);
        Puff(toy,.36f,-.63f,-.39f,.21f,.54f,.18f,Red,35);
        Button(toy,.19f,-.46f,-.562f,.19f,Honey);
        Seam(toy,.75f,.505f,-.462f,"E7B486");
    }

    void Scenery() {
        cam=Node("Stage camera",transform,XYZ(0,.8f,-26)).gameObject.AddComponent<Camera>();
        cam.transform.rotation=Quaternion.Euler(2,0,0);
        cam.orthographic=true; cam.nearClipPlane=.1f; cam.farClipPlane=65;
        cam.clearFlags=CameraClearFlags.SolidColor; cam.backgroundColor=Dye("85D4D4"); cam.tag="MainCamera";
        cam.allowMSAA=true;
        sun=Node("Window light",transform,XYZ(-7,9,-9)).gameObject.AddComponent<Light>();
        sun.type=LightType.Directional; sun.shadows=LightShadows.Soft; sun.shadowStrength=.7f;
        sun.transform.rotation=Quaternion.LookRotation(XYZ(.42f,-.78f,1));
        sun.color=Dye("FFE6BD"); sun.intensity=1.27f;
        RenderSettings.sun=sun;
        set=Node("Stitched morning",transform,Vector3.zero);
        Prop(set,"Block",XYZ(0,0,5.4f),XYZ(46,27,.3f),"7EC7D1",0,0,.17f);
        // Hills are layered elliptical fabric cutouts with a lighter rim.
        for(int i=0;i<8;i++){
            float x=i*4.9f-17, top=Mathf.Cos(i*4.5f)*.7f-.35f;
            Puff(set,x,top-3.1f,4.35f,10,6.6f,.63f,"B9E0B0");
            Puff(set,x,top-3.1f,4.09f,10,6.35f,.48f,i%2==0?"75BC9C":"89C49C");
        }
        for(int i=0;i<8;i++) Puff(set,i*4.7f-15,-4.05f+Mathf.Sin(i*2.7f)*.72f,3.38f,8,6,.74f,i%2==0?"409989":"4EA494");
        for(int i=0;i<4;i++) {
            var c=Node("Cloud",set,XYZ(new[]{-8,-2,3,9}[i],new[]{2.1f,2.7f,1.7f,3.4f}[i],4));
            for(int j=-1;j<=1;j++) Puff(c,j*.66f,j==0?.23f:0,0,1.43f,j==0?1.26f:.85f,.37f,"FFF6DF");
            Puff(c,0,-.14f,-.03f,2.4f,.64f,.34f,"FFF6DF");
        }
        var disk=Node("Sun",set,XYZ(6.7f,2.43f,3.4f));
        for(int j=0;j<14;j++){
            float a=j*Mathf.PI/7;
            Puff(disk,Mathf.Cos(a)*1.12f,Mathf.Sin(a)*1.12f,0,.4f,.112f,.12f,Brass,a*Mathf.Rad2Deg);
        }
        Puff(disk,0,0,0,1.87f,1.87f,.49f,Brass);
        for(int j=0;j<25;j++) {
            float a=j*2*Mathf.PI/25;
            Puff(disk,Mathf.Cos(a)*.78f,Mathf.Sin(a)*.78f,-.14f,.125f,.041f,.045f,Cream,90+a*Mathf.Rad2Deg);
        }
        var colors=new[]{Red,Brass,Teal,Pink,Cream};
        Vector3 last=default;
        for(int i=0;i<=22;i++){
            float x=i-11, y=3.63f+.018f*x*x;
            var knot=XYZ(x,y,2.45f);
            if(i!=0){
                Thread(set,last,knot,.05f,Cocoa);
                Prop(set,"Flag",(last+knot)*.5f+XYZ(0,-.315f,0),XYZ(.73f,.68f,.1f),colors[i%5],x*2);
            }
            last=knot;
        }
        for(int j=0;j<23;j++){
            float x=j*1.16f-12.5f, h=.67f+.48f*Mathf.Cos(j*2.74f);
            for(int k=-1;k<=1;k++) Puff(set,x+k*.24f,-3.15f+h*.42f,1.67f,.42f,h+.46f,.43f,k==0?"B5CE60":"6AAB56",-k*43);
            if(j%3==0) Button(set,x,-3+h,1.33f,.39f,j%2==0?Red:Honey);
        }
        Prop(set,"Block",XYZ(0,-6,0),XYZ(42,5.4f,1.75f),"935338",0,1);
        for(int i=-5;i<=5;i++){
            var patch=Node("Grass patch",set,XYZ(i*3.48f,-3.32f));
            Prop(patch,"Rail",Vector3.zero,XYZ(3.52f,.68f,2),i%2==0?"6D9A44":"7EA545");
            Seam(patch,3.15f,.08f,-1.01f,"C6DF73");
            for(int j=0;j<3;j++) Puff(patch,(j-1)*1.07f,-.71f,-.91f,.93f,.065f,.05f,"BD774C");
        }
    }
}
