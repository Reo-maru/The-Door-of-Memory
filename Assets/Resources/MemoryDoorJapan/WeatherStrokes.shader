Shader "Memory/Destination Weather Strokes"
{
    Properties
    {
        _RainDensity ("Rain density", Range(0, 1)) = 1
        _ShelterRadius ("Dry radius around viewer", Float) = 0.8
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZWrite Off ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha
            ColorMask RGB
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ _DISTANT_LIGHTNING _FALLING_SNOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
            float4 _RainOffset;
            float _RainDensity;
            float _ShelterRadius;
            CBUFFER_END
            float _MemoryLightningFlash;
            float _MemorySeasonSnowfall;
            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half opacity : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Varyings Vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.uv = v.uv;
                #if defined(_DISTANT_LIGHTNING)
                    o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                    o.opacity = v.color.a;
                #elif defined(_FALLING_SNOW)
                    const float3 span=float3(24,16,24);
                    float t=_RainOffset.w;
                    float phase=v.color.r*6.2832;
                    float3 drift=float3(.29,-lerp(.48,1.26,v.color.b),.12)*t;
                    drift.xz+=float2(sin(t*.72+phase),cos(t*.58+phase))*(.14+.32*v.color.r);
                    float3 centerOS=(frac(v.positionOS.xyz+(drift-_RainOffset.xyz)/span+.5)-.5)*span;
                    float3 centerWS=TransformObjectToWorld(centerOS);
                    float3 toEye=GetCameraPositionWS()-centerWS;
                    float distanceToEye=length(toEye);
                    float radius=lerp(.010,.035,v.color.b)+.00048*distanceToEye;
                    float2 uv=v.uv*2-1;
                    float3 right=UNITY_MATRIX_I_V._m00_m10_m20;
                    float3 up=UNITY_MATRIX_I_V._m01_m11_m21;
                    o.positionCS=TransformWorldToHClip(centerWS+(right*uv.x+up*uv.y)*radius);
                    float fade=(1-smoothstep(9.5,12,max(abs(centerOS.x),abs(centerOS.z))))*
                               (1-smoothstep(6,8,abs(centerOS.y)));
                    float shelter=smoothstep(_ShelterRadius,_ShelterRadius+.75,length(centerOS.xz));
                    o.opacity=fade*shelter*lerp(.50,.91,v.color.b)*
                              smoothstep(v.color.g,v.color.g+.04,_MemorySeasonSnowfall*1.04);
                #else
                    // World-locked moving points, wrapped in a volume around the visitor.
                    // Only the streak's narrow axis turns to face an eye.
                    const float3 span = float3(24, 16, 24);
                    float3 fall = float3(1.4, -12.4, 0.64) * lerp(.84, 1.21, v.color.r);
                    float3 centerOS = (frac(v.positionOS.xyz + (fall * _RainOffset.w - _RainOffset.xyz) / span + .5) - .5) * span;
                    float3 centerWS = TransformObjectToWorld(centerOS);
                    float3 direction = SafeNormalize(TransformObjectToWorldDir(fall));
                    float3 toEye = GetCameraPositionWS() - centerWS;
                    float3 side = SafeNormalize(cross(direction, toEye));
                    float distanceToEye = length(toEye);
                    float lengthM = lerp(.12, .31, v.color.b);
                    float widthM = lerp(.004, .009, v.color.r) + .00065 * distanceToEye;
                    float3 world = centerWS + direction * (v.uv.y - .5) * lengthM + side * (v.uv.x * 2 - 1) * widthM;
                    o.positionCS = TransformWorldToHClip(world);
                    float edge = max(abs(centerOS.x), abs(centerOS.z));
                    float fade = (1 - smoothstep(9.8, 12, edge)) * (1 - smoothstep(6.2, 8, abs(centerOS.y)));
                    float shelter = smoothstep(_ShelterRadius, _ShelterRadius + .75, length(centerOS.xz));
                    o.opacity = fade * shelter * lerp(.36, .73, v.color.b) *
                        smoothstep(v.color.g, v.color.g + .04, _RainDensity * 1.04);
                #endif
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                #if defined(_DISTANT_LIGHTNING)
                    half edge = saturate(1 - abs(2 * i.uv.y - 1));
                    half glow = .15 * edge + .85 * smoothstep(.6, .97, edge);
                    return half4(.83, .87, 1, glow * i.opacity * _MemoryLightningFlash * .88);
                #elif defined(_FALLING_SNOW)
                    half d=length(i.uv*2-1);
                    return half4(.88,.92,.99,(1-smoothstep(.24,.95,d))*i.opacity);
                #else
                    half across = saturate(1 - abs(2 * i.uv.x - 1));
                    half along = smoothstep(0, .24, i.uv.y) * (1 - smoothstep(.75, 1, i.uv.y));
                    return half4(lerp(half3(.42,.56,.67), half3(.76,.85,.93), i.uv.y),
                                 across * along * i.opacity);
                #endif
            }
            ENDHLSL
        }
    }
}
