Shader "Threadmill/Beads"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            StructuredBuffer<float4> _Previous;
            StructuredBuffer<float4> _Current;
            float _Blend, _Radius;
            struct V { float3 pos:POSITION; uint id:SV_InstanceID; };
            struct F { float4 clip:SV_POSITION; float3 normal:TEXCOORD0; half3 color:TEXCOORD1; float2 stitch:TEXCOORD2; };
            F vert(V v) {
                F o;
                float4 a=_Previous[v.id], b=_Current[v.id];
                float2 center=lerp(a.xy,b.xy,_Blend);
                float diff=b.z-a.z;
                diff-=round(diff/6.2831853)*6.2831853;
                float sn,cs;
                sincos(a.z+diff*_Blend,sn,cs);
                float2 p=float2(cs*v.pos.x-sn*v.pos.y,sn*v.pos.x+cs*v.pos.y);
                o.clip=TransformWorldToHClip(float3(center+p*_Radius,v.pos.z*_Radius*.85));
                o.normal=float3(p,v.pos.z);
                o.stitch=v.pos.xy;
                uint k=(v.id*13+(v.id/7)*5)%6;
                o.color=k==0?half3(.90,.067,.088):k==1?half3(.011,.36,.33):k==2?half3(1,.48,.032):
                    k==3?half3(1,.29,.19):k==4?half3(.40,.087,.26):half3(.33,.79,.60);
                return o;
            }
            half4 frag(F i):SV_Target {
                float3 n=normalize(i.normal);
                float key=saturate(dot(n,normalize(float3(-.44,.68,-.79))));
                float shine=pow(saturate(dot(n,normalize(float3(-.26,.40,-.92)))),28);
                float seam=1-smoothstep(.047,.105,abs(i.stitch.y));
                float thread=seam*smoothstep(.15,.55,cos(14*i.stitch.x));
                float3 dye=lerp(i.color,half3(1,.81,.48),thread*.70);
                return half4(dye*(.30+key*.94)+shine*.28,1);
            }
            ENDHLSL
        }
    }
}
