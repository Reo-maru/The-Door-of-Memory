Shader "Memory/Bird Plumage"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            struct Attributes { float4 vertex : POSITION; half3 normal : NORMAL; half4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 pos : SV_POSITION; half3 normal : TEXCOORD0; half3 color : COLOR; UNITY_VERTEX_OUTPUT_STEREO };
            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.pos=TransformObjectToHClip(input.vertex.xyz);
                output.normal=TransformObjectToWorldNormal(input.normal);
                output.color=input.color.rgb;
                return output;
            }
            half4 Frag(Varyings input, FRONT_FACE_TYPE facing : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half3 n=normalize(input.normal)*IS_FRONT_VFACE(facing,1,-1);
                Light sun=GetMainLight();
                half diffuse=saturate(dot(n,sun.direction));
                return half4(input.color*(max(SampleSH(n),half3(.21,.24,.28))+.55*sun.color*(.32+.68*diffuse)),1);
            }
            ENDHLSL
        }
    }
}
