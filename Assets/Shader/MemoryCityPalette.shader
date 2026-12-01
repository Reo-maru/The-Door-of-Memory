Shader "Hidden/Memory/City Palette"
{
    Properties
    {
        _PaintStrength ("Illustrated surface colour", Range(0,1)) = .82
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "Illustrated city surfaces"
            ZTest Always ZWrite Off Cull Off Blend DstColor Zero ColorMask RGB
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Paint
            #pragma target 3.5
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            float _MemoryTimeOfDay, _MemoryCloudCover, _MemoryRainAmount, _MemoryLightningFlash;
            CBUFFER_START(UnityPerMaterial)
                float _PaintStrength;
            CBUFFER_END
            static const half3 Luma = half3(.2126, .7152, .0722);

            // Average nearby patches of similar paint without smearing lettering or window mullions.
            void CollectColour(float2 uv, half3 centre, inout half3 sum, inout half weights)
            {
                half3 neighbour = SampleSceneColor(uv);
                half3 difference = abs(neighbour - centre);
                half limit = .025 + .12 * saturate(dot(centre, Luma));
                half weight = saturate(1 - max(difference.r, max(difference.g, difference.b)) / limit);
                sum += neighbour * weight;
                weights += weight;
            }

            half4 Paint(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 depthUV = GetNormalizedScreenSpaceUV(i.positionCS);
                float deviceDepth = SampleSceneDepth(depthUV);
                float raw = deviceDepth;
                #if UNITY_REVERSED_Z
                    if (raw <= 0) discard;
                #else
                    if (raw >= 1) discard;
                    raw = lerp(UNITY_NEAR_CLIP_VALUE, 1, raw);
                #endif

                float2 uv = depthUV;
                half3 original = SampleSceneColor(uv);
                float2 pixel = rcp(_ScaledScreenParams.xy);
                float2 paintPixel = _CameraOpaqueTexture_TexelSize.xy;
                half3 sum = original;
                half weights = 1;
                CollectColour(uv + float2(paintPixel.x, 0), original, sum, weights);
                CollectColour(uv - float2(paintPixel.x, 0), original, sum, weights);
                CollectColour(uv + float2(0, paintPixel.y), original, sum, weights);
                CollectColour(uv - float2(0, paintPixel.y), original, sum, weights);
                half3 paint = lerp(original, sum / weights, .68);
                half lum = max(0, dot(paint, Luma));
                // Group values in perceptual space. Soft transitions retain motion stability and highlight detail.
                float value = sqrt(saturate(lum)) * 9;
                float brushValue = (floor(value) + smoothstep(.16, .84, frac(value))) / 9;
                paint *= lerp(1, clamp(brushValue * brushValue / max(lum, .001), .85, 1.14),
                              .54 * smoothstep(.003, .035, lum) * (1 - smoothstep(.85, 1, lum)));
                paint = max(0, lerp(dot(paint, Luma).xxx, paint, 1.16));

                float depth = LinearEyeDepth(deviceDepth, _ZBufferParams);
                float3 position = ComputeWorldSpacePosition(depthUV, raw, UNITY_MATRIX_I_VP);
                float3 normal = SafeNormalize(cross(ddy(position), ddx(position)));
                if (dot(normal, GetCameraPositionWS() - position) < 0) normal = -normal;
                half face = dot(normal, _MainLightPosition.xyz);
                half sunlit = smoothstep(-.20, .71, face);
                half cover = saturate(_MemoryCloudCover), rain = saturate(_MemoryRainAmount);
                bool evening = _MemoryTimeOfDay > .5 && _MemoryTimeOfDay < 1.5;
                bool night = _MemoryTimeOfDay >= 1.5;
                half3 shaded = lerp(half3(.69,.81,1.12), half3(.84,.94,1.16), saturate(normal.y * .5 + .5));
                half3 lit = evening ? half3(1.20,1.035,.94) : half3(1.16,1.075,.944);
                half3 illumination = night ? half3(.91,.99,1.10) : lerp(shaded, lit, sunlit);
                illumination = lerp(illumination, half3(.82,.90,1.02), cover * .78);
                paint *= illumination * (1 - .15 * rain * smoothstep(.45, .95, normal.y));
                if (!night)
                {
                    // Ground in an actual cast shadow has the same normal as adjacent sunlit pavement.
                    // Let the measured light level bring sky fill into those shadow shapes as well.
                    half skylight = (1 - smoothstep(.045,.37,lum)) * (.46 + .54 * (1 - sunlit));
                    paint *= lerp(half3(1,1,1), half3(.87,.96,1.07), skylight);
                    paint += (evening ? half3(.019,.012,.042) : half3(.006,.020,.052)) * skylight * (1 - .42 * cover);
                    half glint = sunlit * smoothstep(.39,.85,lum) * (1 - cover);
                    paint += half3(.077,.045,.015) * glint;
                }

                float right = LinearEyeDepth(SampleSceneDepth(depthUV + float2(pixel.x, 0)), _ZBufferParams);
                float above = LinearEyeDepth(SampleSceneDepth(depthUV + float2(0, pixel.y)), _ZBufferParams);
                half edge = smoothstep(.06, .22, (max(right, above) - depth) / max(depth, 1));
                edge *= 1 - smoothstep(95, 550, depth);
                // Sunlit architectural edges catch light; on the shaded side their outline stays soft.
                paint *= 1 - edge * (.18 - .11 * sunlit);
                if (!night) paint += edge * sunlit * (1 - cover) * half3(.056,.037,.018);
                // Use the opaque copy only to estimate a colour correction. Apply that
                // correction to the full-resolution target; keep door alpha and small letters intact.
                half3 correction = (paint + .007) / (original + .007);
                return half4(lerp(1, clamp(correction,.54,1.63), _PaintStrength), 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "Illustrated aerial perspective"
            ZTest Always ZWrite Off Cull Off Blend SrcAlpha OneMinusSrcAlpha ColorMask RGB
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Haze
            #pragma target 3.5
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            float _MemoryTimeOfDay, _MemoryCloudCover, _MemoryRainAmount, _MemoryLightningFlash;
            CBUFFER_START(UnityPerMaterial)
                float _PaintStrength;
            CBUFFER_END
            half4 Haze(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float raw = SampleSceneDepth(GetNormalizedScreenSpaceUV(i.positionCS));
                #if UNITY_REVERSED_Z
                    if (raw <= 0) discard;
                #else
                    if (raw >= 1) discard;
                #endif
                float depth = LinearEyeDepth(raw, _ZBufferParams);
                half cover = saturate(_MemoryCloudCover), rain = saturate(_MemoryRainAmount);
                bool evening = _MemoryTimeOfDay > .5 && _MemoryTimeOfDay < 1.5;
                bool night = _MemoryTimeOfDay >= 1.5;

                float air = max(depth - 45, 0);
                half clearHaze = (1 - exp2(-air * .0016)) * (night ? .16 : .35) * _PaintStrength;
                half weatherHaze = (1 - exp2(-max(depth - 10, 0) * (.0008 * cover + .004 * rain))) * .74;
                half3 clearAir = night ? half3(.030,.045,.087) :
                                 evening ? half3(.54,.32,.40) : half3(.35,.55,.72);
                half3 mist = night ? half3(.037,.054,.093) :
                             evening ? half3(.39,.30,.36) : half3(.36,.44,.54);
                half clearPart = clearHaze * (1 - cover) * (1 - weatherHaze);
                half alpha = clearPart + weatherHaze;
                half3 colour = (clearAir * clearPart + (mist + _MemoryLightningFlash * .055) * weatherHaze) / max(alpha,.0001);
                return half4(colour, alpha);
            }
            ENDHLSL
        }
    }
}
