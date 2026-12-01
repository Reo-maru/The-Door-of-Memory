Shader "Memory/Balloon Burner"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            Cull Off ZWrite Off ColorMask RGB
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                float t = _Time.y;
                float h = input.uv.y;
                float3 p = input.positionOS.xyz;
                p.x += h*h*(.035*sin(8*t-5*h)+.019*sin(13*t+6*h));
                p.z += h*h*.032*cos(6*t-7*h);
                output.positionCS = TransformObjectToHClip(p);
                output.uv=input.uv;
                return output;
            }
            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float h=input.uv.y;
                float angle=input.uv.x*6.283185;
                float flicker=sin(angle*3+7*h-9*_Time.y)*.07+sin(angle*5-8*h+6*_Time.y)*.04;
                float alpha=(1-smoothstep(.57+flicker,1.02+flicker,h))*.88;
                half3 color=lerp(half3(.14,.58,1.3), half3(1.8,1.25,.42), smoothstep(.10,.32,h+flicker*.2));
                color=lerp(color,half3(1.5,.32,.045),smoothstep(.37,.87,h+flicker));
                return half4(color,alpha);
            }
            ENDHLSL
        }
    }
}
