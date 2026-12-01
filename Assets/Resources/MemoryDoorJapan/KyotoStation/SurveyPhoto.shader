Shader "Memory Door/Kyoto Survey Photo"
{
    Properties
    {
        _BaseMap("Survey photograph", 2D) = "white" {}
        _BaseColor("Base color", Color) = (1,1,1,1)
        _ShadowLift("Lift baked shadows", Range(0,1)) = .64
    }
    SubShader
    {
        Tags {"RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry"}
        Pass
        {
            Name "Survey Photo"
            Tags {"LightMode"="UniversalForwardOnly"}
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "../../../Shader/MemorySnow.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float _ShadowLift;
            CBUFFER_END
            float _MemoryTimeOfDay, _MemoryCloudCover;
            struct AppData {
                float4 position : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings {
                float4 position : SV_POSITION; float2 uv : TEXCOORD0; half light : TEXCOORD1; float fog : TEXCOORD2;
                float3 snowSurface : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Varyings Vert(AppData v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.position = TransformObjectToHClip(v.position.xyz);
                o.uv = v.uv;
                o.snowSurface = float3(v.position.xz, TransformObjectToWorldNormal(v.normal).y);
                o.light = saturate(dot(TransformObjectToWorldNormal(v.normal), GetMainLight().direction));
                o.fog = ComputeFogFactor(o.position.z);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half3 survey = SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,i.uv).rgb * _BaseColor.rgb;
                // The oblique aerial photograph already includes deep shadows on the north-facing glass.
                // Lift its shadow detail before grading instead of lighting those baked shadows twice.
                half3 color = lerp(survey, sqrt(max(.0002h, survey)), _ShadowLift) * (.84h + .16h * i.light);
                color = MemorySnowPigment(color,MemorySnowAmount(smoothstep(.35,.83,i.snowSurface.z),i.snowSurface.xy));
                half sunset = saturate(_MemoryTimeOfDay);
                half night = saturate(_MemoryTimeOfDay - 1);
                color *= lerp(half3(1,1,1), half3(.92,.76,.67), sunset);
                color *= lerp(half3(1,1,1), half3(.27,.39,.58), night);
                color *= lerp(1,.83,saturate(_MemoryCloudCover));
                return half4(MixFog(color,i.fog),1);
            }
            ENDHLSL
        }
    }
}
