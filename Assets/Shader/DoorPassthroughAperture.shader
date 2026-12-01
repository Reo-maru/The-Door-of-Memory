Shader "Memory/DoorPassthroughAperture"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "Door aperture alpha"
            ZWrite Off ZTest Always Cull Off Blend Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            float4x4 _DoorWorldToLocal;
            float4x4 _DoorFrameToLeaf;
            float4 _DoorSize; // half width, height, absolute angle, minimum reveal angle
            float _DoorReady, _DoorReturnOnly;

            bool HitRectangle(float3 eye, float3 ray)
            {
                if (abs(ray.z) < .00001) return false;
                float t = -eye.z / ray.z;
                float3 hit = eye + ray * t;
                return t > .0001 && abs(hit.x) <= _DoorSize.x && hit.y >= 0 && hit.y <= _DoorSize.y;
            }
            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                if (_DoorReady < .5) return 0;
                // XRの左右の実際のビュー行列を使う。単眼プレビューの拡大ではない。
                float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
                float3 world = ComputeWorldSpacePosition(uv, .5, UNITY_MATRIX_I_VP);
                float3 eye = mul(_DoorWorldToLocal, float4(GetCameraPositionWS(), 1)).xyz;
                float3 ray = mul((float3x3)_DoorWorldToLocal, world - GetCameraPositionWS());
                bool throughFrame = HitRectangle(eye, ray);
                if (_DoorReturnOnly > .5)
                {
                    // Inside on Quest tracking alone. Show the real door and handle only through
                    // the fixed return frame. An unknown leaf angle cannot hide the street.
                    if (eye.z > 0 && throughFrame) return 0;
                    discard;
                }
                bool city = eye.z >= 0 ? !throughFrame : (_DoorSize.z >= _DoorSize.w && throughFrame);
                bool leaf = HitRectangle(mul(_DoorFrameToLeaf, float4(eye, 1)).xyz, mul((float3x3)_DoorFrameToLeaf, ray));
                if (city && !leaf) discard;
                // 実物の壁、扉、帰り口はMetaの下層パススルーをそのまま見せる。
                return 0;
            }
            ENDHLSL
        }
        Pass
        {
            Name "Loading safety film"
            ZWrite Off ZTest Always Cull Off Blend Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment SafetyFrag
            #pragma target 3.5
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            TEXTURE2D(_SafetyFilm);
            SAMPLER(sampler_SafetyFilm);
            float _SafetyHalfIPD, _SafetyMonoEye;

            half4 SafetyFrag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 screenUV = GetNormalizedScreenSpaceUV(input.positionCS);
                float3 ray = ComputeViewSpacePosition(screenUV, .5, UNITY_MATRIX_I_P);
                float eye = _SafetyMonoEye;
                #if defined(USING_STEREO_MATRICES)
                    eye = unity_StereoEyeIndex * 2.0 - 1.0;
                #endif
                // A stationary 16:9 panel 1.5 m in front of the viewer, evaluated
                // entirely in eye space. The surrounding transparent pixels reveal the room.
                float2 hit = ray.xy * (1.5 / max(abs(ray.z), .0001));
                hit.x += eye * _SafetyHalfIPD;
                float2 uv = (hit + float2(0, .06)) / float2(1.40, .7875) + .5;
                if (any(uv < 0) || any(uv > 1)) return 0;
                return half4(SAMPLE_TEXTURE2D(_SafetyFilm, sampler_SafetyFilm, uv).rgb, 1);
            }
            ENDHLSL
        }
    }
}
