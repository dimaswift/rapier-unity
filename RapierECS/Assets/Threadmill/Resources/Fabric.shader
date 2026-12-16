Shader "Threadmill/Fabric"
{
    Properties
    {
        _BaseColor("Color", Color)=(1,1,1,1)
        _Grain("Weave or wood", Float)=0
        _Scale("Model scale", Vector)=(1,1,1,1)
        _Glow("Glow", Float)=0
        _BaseMap("Base",2D)="white"{}
        _Cutoff("Cutoff",Float)=0
        _Cull("Cull",Float)=2
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float4 _Scale;
                float _Grain, _Glow;
            CBUFFER_END
            struct V { float4 vertex:POSITION; float3 normal:NORMAL; };
            struct F { float4 pos:SV_POSITION; float3 world:TEXCOORD0; float3 normal:TEXCOORD1; float3 local:TEXCOORD2; };
            F vert(V v) {
                F o;
                o.world=TransformObjectToWorld(v.vertex.xyz);
                o.pos=TransformWorldToHClip(o.world);
                o.normal=TransformObjectToWorldNormal(v.normal);
                o.local=v.vertex.xyz*_Scale.xyz;
                return o;
            }
            float hash(float2 p) {
                float3 p3=frac(p.xyx*float3(.1031,.11369,.13787));
                p3+=dot(p3,p3.yzx+19.19);
                return frac((p3.x+p3.y)*p3.z);
            }
            float noise(float2 p) {
                float2 f=frac(p), i=floor(p); f=f*f*(3-2*f);
                return lerp(lerp(hash(i),hash(i+float2(1,0)),f.x),lerp(hash(i+float2(0,1)),hash(i+1),f.x),f.y);
            }
            half4 frag(F i):SV_Target {
                float3 n=normalize(i.normal);
                float3 view=GetWorldSpaceNormalizeViewDir(i.world);
                float2 p=i.local.xy+i.local.z*float2(.35,.47);
                float fleck=noise(p*72);
                float2 st=p*82;
                float weave=sin(st.x+sin(st.y*.5))*cos(st.y+sin(st.x*.5));
                float thread=1+.095*weave+.26*(fleck-.5)+.1*(noise(p*6)-.5);
                float grain=p.y*48+noise(p*float2(1,3))*6+sin(p.x*3);
                float wood=1+.085*sin(grain)+.12*(noise(p*float2(3,60))-.5)+.1*sin(grain*.32);
                float tex=(_Grain<.5)?thread:(_Grain<1.5?wood:1+.08*(fleck-.5));
                Light sun=GetMainLight(TransformWorldToShadowCoord(i.world));
                float ao=lerp(.42,1,sun.shadowAttenuation);
                float diff=saturate(dot(n,sun.direction)*.85+.17);
                float rim=pow(1-saturate(dot(view,n)),3);
                float spec=pow(saturate(dot(n,normalize(sun.direction+view))),26);
                float3 light=float3(.35,.36,.435)+.09*n.y+sun.color*diff*ao*.74;
                float3 color=_BaseColor.rgb*tex*(light*lerp(.7,1,ao)+_Glow);
                color+=float3(1,.79,.52)*ao*(rim*(_Grain<.5?.15:.07)+spec*(_Grain>1.5?.23:.024));
                return half4(color,1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
