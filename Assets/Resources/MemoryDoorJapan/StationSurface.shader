Shader "Memory Door/Illustrated Station Surfaces"
{
    Properties
    {
        [MainTexture] _BaseMap("Station artwork", 2D) = "white" {}
        [MainColor] _BaseColor("Tint", Color) = (1,1,1,1)
        [NoScaleOffset] _MaterialRegions("Brick, glazing, metal, lettering", 2D) = "black" {}
        [NoScaleOffset] _EmissionMap("Existing station lights", 2D) = "black" {}
        [HDR] _EmissionColor("Lights", Color) = (0,0,0,0)
        _Smoothness("Smoothness", Range(0,1)) = .2
        _Metallic("Metallic", Range(0,1)) = 0
        [Toggle(_ALPHATEST_ON)] _AlphaClip("Alpha clipping", Float) = 0
        _Cutoff("Cutoff", Range(0,1)) = .5
        [HideInInspector] _Cull("Cull", Float) = 2
        [HideInInspector] _Surface("Surface", Float) = 0
        [HideInInspector] _AlphaToMask("Alpha to mask", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "Painted station"
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull [_Cull] ZWrite On
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex LitPassVertex
            #pragma fragment PaintStation
            #pragma multi_compile_instancing
            // Materials and their alpha-tested lettering are instantiated when the destination loads.
            #pragma multi_compile_local_fragment _ _ALPHATEST_ON
            #pragma multi_compile_local_fragment _ _EMISSION
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl"

            TEXTURE2D(_MaterialRegions); SAMPLER(sampler_MaterialRegions);
            float _MemoryTimeOfDay, _MemoryCloudCover;

            half4 PaintStation(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                SurfaceData surface;
                InitializeStandardLitSurfaceData(i.uv,surface);
                InputData light;
                InitializeInputData(i,surface.normalTS,light);
                InitializeBakedGIData(i,light);

                // Keep the original sampling and alpha for clock hands, decals and roof lettering.
                half4 region = SAMPLE_TEXTURE2D(_MaterialRegions,sampler_MaterialRegions,i.uv);
                half brick = region.r, glass = region.g, metal = region.b;
                half3 original = surface.albedo;
                half3 masonry = SAMPLE_TEXTURE2D_BIAS(_BaseMap,sampler_BaseMap,i.uv,1.3).rgb * _BaseColor.rgb;
                surface.albedo = lerp(original,masonry,brick*.58);
                surface.albedo *= lerp(half3(1,1,1),half3(1.10,1.02,.94),brick);

                half3 reflected = reflect(-light.viewDirectionWS,light.normalWS);
                half sky = smoothstep(-.30,.28,reflected.y);
                half evening = saturate(_MemoryTimeOfDay), night = saturate(_MemoryTimeOfDay-1);
                half3 horizon = lerp(half3(.20,.42,.59),half3(.78,.46,.38),evening);
                half3 zenith = lerp(half3(.49,.77,.89),half3(.40,.40,.68),evening);
                half3 reflectedSky = lerp(horizon,zenith,sky);
                float cloud = abs(frac(i.uv.x*2.9 + i.uv.y*1.65 + reflected.y*.19) - .5);
                half stroke = (1-smoothstep(.024,.12,cloud))*(1-.72*_MemoryCloudCover);
                reflectedSky = lerp(reflectedSky,evening>.5 ? half3(.99,.78,.64) : half3(.83,.93,.99),stroke*.52);
                #ifndef UNITY_COLORSPACE_GAMMA
                    reflectedSky = SRGBToLinear(reflectedSky);
                #endif
                half grazing = 1-saturate(abs(dot(light.viewDirectionWS,light.normalWS)));
                half paintedValue = dot(original, half3(.2126,.7152,.0722));
                #ifndef UNITY_COLORSPACE_GAMMA
                    paintedValue = LinearToSRGB(paintedValue);
                #endif
                // The painted values distinguish exposed upper panes from the doors recessed under the canopy.
                half skyAccess = glass*lerp(.28,1.0,smoothstep(.15,.55,paintedValue));
                surface.albedo = lerp(surface.albedo, reflectedSky, skyAccess*(.40+.21*grazing)*(1-.90*night));
                // A skylight reflection remains visible on the shaded, north-facing glass.
                surface.emission += reflectedSky*(.19+.12*sky)*skyAccess*(1-.95*night);
                surface.emission += original*(region.a*.11 + brick*.035)*(1-night);
                surface.metallic = saturate(surface.metallic+.48*metal+.10*glass);
                surface.smoothness = lerp(surface.smoothness,.57,metal);
                surface.smoothness = lerp(surface.smoothness,.47+.19*skyAccess,glass);
                half4 color = UniversalFragmentPBR(light,surface);
                return half4(MixFog(color.rgb,light.fogCoord),OutputAlpha(surface.alpha,IsSurfaceTypeTransparent(_Surface)));
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
        UsePass "Universal Render Pipeline/Lit/MotionVectors"
        UsePass "Universal Render Pipeline/Lit/XRMotionVectors"
    }
}
