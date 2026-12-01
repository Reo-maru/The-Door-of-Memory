Shader "Memory Door/Kobe Station Paving"
{
    Properties
    {
        [NoScaleOffset] _BaseMap ("Stone Albedo", 2D) = "white" {}
        [Normal] [NoScaleOffset] _NormalMap ("Stone Normal", 2D) = "bump" {}
        [NoScaleOffset] _OcclusionRoughness ("AO / Roughness / Metalness", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry+2" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_NormalMap); SAMPLER(sampler_NormalMap);
            TEXTURE2D(_OcclusionRoughness); SAMPLER(sampler_OcclusionRoughness);
            float _MemoryRainAmount;

            struct Attributes
            {
                float4 positionOS : POSITION;
                half3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
                half fog : TEXCOORD3;
                half4 tangentWS : TEXCOORD4;
                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    float4 shadowCoord : TEXCOORD5;
                #endif
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs pos = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = pos.positionCS;
                o.positionWS = pos.positionWS;
                VertexNormalInputs basis = GetVertexNormalInputs(v.normalOS, v.tangentOS);
                o.normalWS = basis.normalWS;
                o.tangentWS = half4(basis.tangentWS, v.tangentOS.w * GetOddNegativeScale());
                // Mesh UVs are metres; the scanned patch covers two metres.
                o.uv = v.uv * .5;
                o.fog = ComputeFogFactor(pos.positionCS.z);
                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    o.shadowCoord = GetShadowCoord(pos);
                #endif
                return o;
            }
            half4 Frag(Varyings i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                // Filter the granular scan at a coarser mip. The joint mask and the original slab UVs stay sharp.
                half3 scan = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, i.uv, 1.5).rgb;
                #ifndef UNITY_COLORSPACE_GAMMA
                    scan = LinearToSRGB(scan);
                #endif
                half value = dot(scan, half3(.2126, .7152, .0722));
                half3 albedo = lerp(half3(.29,.32,.37), half3(.50,.48,.45), smoothstep(.23,.42,value));
                albedo = lerp(albedo, half3(.67,.65,.60), smoothstep(.40,.62,value)) + (scan-value)*.58;
                // The source scan repeats five slabs along each axis, with its first vertical joint at u=.095.
                float2 grid = i.uv * 5 - float2(.475, 0);
                float2 footprint = max(fwidth(grid), .002);
                float2 dist = abs(frac(grid+.5)-.5);
                float2 seamMask = (1-smoothstep(.006,.012+footprint*.5,dist)) * saturate(.029/footprint);
                half joint = max(seamMask.x, seamMask.y);
                float2 tile = floor(grid);
                float3 hash = frac(tile.xyx*float3(.1031,.1030,.0973));
                hash += dot(hash, hash.yzx+33.33);
                half variation = frac((hash.x+hash.y)*hash.z);
                half closeDetail = 1-smoothstep(.16,.65,max(footprint.x,footprint.y));
                albedo *= lerp(half3(.84,.91,.99), half3(1.11,1.055,.98), lerp(.5,variation,closeDetail));
                albedo *= 1-.31*joint;
                half3 detail = UnpackNormal(SAMPLE_TEXTURE2D_BIAS(_NormalMap, sampler_NormalMap, i.uv, 1));
                detail.xy *= .68;
                half2 aoRoughness = SAMPLE_TEXTURE2D(_OcclusionRoughness, sampler_OcclusionRoughness, i.uv).rg;
                half3 n = normalize(i.normalWS);
                half3 t = normalize(i.tangentWS.xyz);
                half3 b = cross(n, t) * i.tangentWS.w;
                InputData input = (InputData)0;
                input.positionWS = i.positionWS;
                input.normalWS = normalize(t * detail.x + b * detail.y + n * detail.z);
                input.viewDirectionWS = GetWorldSpaceNormalizeViewDir(i.positionWS);
                input.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                input.shadowCoord = i.shadowCoord;
                #else
                input.shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                #endif
                input.shadowMask = 1;
                input.bakedGI = SampleSH(input.normalWS);
                SurfaceData stone = (SurfaceData)0;
                albedo *= lerp(.78h,1.0h,smoothstep(.42,.94,aoRoughness.r));
                #ifndef UNITY_COLORSPACE_GAMMA
                    albedo = SRGBToLinear(albedo);
                #endif
                half wet = _MemoryRainAmount * (1-joint) * lerp(.39,1,variation);
                stone.albedo = albedo * (1-.25*wet);
                stone.occlusion = lerp(.70h,1.0h,aoRoughness.r);
                stone.smoothness = lerp(.12+.15*(1-aoRoughness.g), .74, wet);
                stone.normalTS = detail;
                stone.alpha = 1;
                half4 color = UniversalFragmentPBR(input, stone);
                // A recessed, porous joint breaks the sky reflection even at grazing viewing angles.
                color.rgb *= 1-joint*(.15+.29*_MemoryRainAmount);
                return half4(MixFog(color.rgb, i.fog), 1);
            }
            ENDHLSL
        }
    }
}
