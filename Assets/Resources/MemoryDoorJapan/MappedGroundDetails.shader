Shader "Memory/Mapped Ground Details"
{
    Properties
    {
        _BaseMap("Survey photograph", 2D) = "white" {}
        _LeafAtlas("Leaf sprig", 2D) = "white" {}
        _BarkMap("Bark", 2D) = "gray" {}
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile_local _ _MAPPED_SURVEY_PHOTO
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #ifdef _MAPPED_SURVEY_PHOTO
            #include "../../Shader/MemoryTilePigments.hlsl"
            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            #else
            float _MemoryVegetationSeason;
            float _MemorySeasonBlossom, _MemorySeasonBlossomPink, _MemorySeasonSnowCover;
            TEXTURE2D(_LeafAtlas);
            SAMPLER(sampler_LeafAtlas);
            TEXTURE2D(_BarkMap);
            SAMPLER(sampler_BarkMap);
            #endif
            struct Attributes
            {
                float4 positionOS : POSITION;
                half3 normalOS : NORMAL;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                float2 vegetation : TEXCOORD1;
                float2 detailUV : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half3 color : COLOR;
                half fog : TEXCOORD0;
                #ifdef _MAPPED_SURVEY_PHOTO
                float2 uv : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
                #else
                float2 detailUV : TEXCOORD1;
                half surface : TEXCOORD2;
                half2 blossomSnow : TEXCOORD3;
                half3 blossomColor : TEXCOORD4;
                #endif
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Varyings Vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 p = v.positionOS.xyz;
                #ifdef _MAPPED_SURVEY_PHOTO
                float3 n = TransformObjectToWorldNormal(v.normalOS);
                o.positionWS = TransformObjectToWorld(p);
                o.uv = v.uv;
                #else
                p.xz += float2(.036,.018) * sin(dot(p.xz,float2(.47,.34)) + _Time.y*1.66) * v.uv.y;
                float3 n = v.uv.x > .5 ? TransformObjectToWorldNormal(v.normalOS) : float3(0,1,0);
                o.surface = v.uv.x;
                bool crown = v.uv.x>3.5 && v.uv.x<5.5;
                o.detailUV = crown ? float2(dot(p.xz,float2(.89,.43)),dot(p.xz,float2(-.71,.93))+.86*p.y) : v.detailUV;
                o.blossomSnow.x=v.vegetation.y;
                // Only the tips of grass and the upward-facing parts of rocks and crowns collect snow.
                o.blossomSnow.y=v.uv.x<.5 ? .63*v.uv.y : (abs(v.uv.x-1)<.5 || crown ? smoothstep(.22,.84,n.y) : 0);
                if (v.uv.x>1.5 && v.uv.x<2.5) n = normalize(float3(n.x*.54,.80+abs(n.y)*.2,n.z*.54));
                #endif
                Light sun = GetMainLight();
                half3 illumination = max(SampleSH(n),.075) + sun.color * (.18 + .74*saturate(dot(n,sun.direction)));
                #ifdef _MAPPED_SURVEY_PHOTO
                o.color = illumination;
                #else
                half3 pigment = v.color.rgb;
                o.blossomColor=0;
                if (v.vegetation.x > .5 && _MemoryVegetationSeason > .5)
                {
                    bool grass = v.vegetation.x < 1.5;
                    bool evergreen = abs(v.vegetation.x-3)<.5;
                    float brightness = dot(pigment,half3(.22,.65,.13));
                    half3 spring = pigment*half3(1.09,1.14,.96);
                    half3 summer = pigment*half3(.91,1.04,.92);
                    half3 autumn = grass ? brightness*half3(1.32,1.17,.77) :
                        brightness*lerp(half3(1.66,.69,.33),half3(1.65,1.18,.43),v.vegetation.y);
                    half3 winter = brightness*(grass ? half3(1.15,1.12,.96) : half3(.91,.96,.86));
                    half3 seasonal = _MemoryVegetationSeason < 1.5 ? spring :
                        (_MemoryVegetationSeason < 2.5 ? summer : (_MemoryVegetationSeason < 3.5 ? autumn : winter));
                    pigment = lerp(pigment,seasonal,evergreen ? .13 : .91);
                }
                if(v.uv.x>5.5)
                    pigment=lerp(half3(.99,.86,.90),half3(.94,.31,.54),_MemorySeasonBlossomPink);
                if(v.uv.x>4.5 && v.uv.x<5.5)
                {
                    half brightness=dot(pigment,half3(.24,.62,.14));
                    half3 petals=lerp(half3(.99,.80,.86),half3(.86,.41,.59),_MemorySeasonBlossomPink);
                    petals*=.66+.55*brightness;
                    #ifndef UNITY_COLORSPACE_GAMMA
                    petals=SRGBToLinear(petals);
                    #endif
                    o.blossomColor=petals*illumination;
                }
                pigment=lerp(pigment,half3(.87,.91,.95),_MemorySeasonSnowCover*o.blossomSnow.y*.9);
                #ifndef UNITY_COLORSPACE_GAMMA
                pigment = SRGBToLinear(pigment);
                #endif
                o.color = pigment * illumination;
                #endif
                o.positionCS = TransformObjectToHClip(p);
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                #ifdef _MAPPED_SURVEY_PHOTO
                float3 painted;
                MemoryGroundPigments_float(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb,
                    i.positionWS, 1, painted);
                return half4(MixFog(i.color * painted,i.fog),1);
                #else
                half3 surfaceColor=i.color;
                if (i.surface>5.5)
                {
                    clip(_MemorySeasonBlossom-i.blossomSnow.x);
                    float2 uv=i.detailUV;
                    float2 row=uv*3.2;
                    row.x+=.5*fmod(floor(row.y),2);
                    float2 q=frac(row)-.5;
                    float angle=atan2(q.y,q.x)+.73*floor(row.x)+.45*floor(row.y);
                    float radius=length(q);
                    float limit=.329+.083*cos(5*angle)-.022*cos(10*angle);
                    clip(min(limit-radius,.50-length(uv-.5)));
                    float eye=1-smoothstep(.025,.11,radius);
                    surfaceColor*=lerp(half3(1,1,1),half3(.97,.56,.50),eye);
                }
                else if (i.surface>3.5)
                {
                    half4 sprig=SAMPLE_TEXTURE2D(_LeafAtlas,sampler_LeafAtlas,i.detailUV);
                    half4 canopy=SAMPLE_TEXTURE2D(_LeafAtlas,sampler_LeafAtlas,i.detailUV*.39+.24);
                    if(i.surface>4.5 && _MemorySeasonBlossom>0)
                    {
                        float patch=.44+.16*sin(i.detailUV.x*2.1+i.detailUV.y*1.3)
                            +.14*sin(i.detailUV.y*3.4-i.detailUV.x*.4)+.48*sprig.a+.28*canopy.a;
                        float bloom=saturate(_MemorySeasonBlossom*1.13+patch-.72);
                        surfaceColor=lerp(surfaceColor,i.blossomColor,smoothstep(.15,.99,bloom));
                    }
                    surfaceColor *= .87 + .52*sprig.a + .31*canopy.a;
                }
                else if (i.surface>2.5)
                {
                    half3 bark=SAMPLE_TEXTURE2D(_BarkMap,sampler_BarkMap,i.detailUV).rgb;
                    surfaceColor *= .67 + 1.63*dot(bark,half3(.24,.61,.15));
                }
                else if (i.surface>1.5)
                {
                    half4 sprig=SAMPLE_TEXTURE2D(_LeafAtlas,sampler_LeafAtlas,i.detailUV);
                    clip(sprig.a-.36);
                    surfaceColor *= .81 + 1.29*dot(sprig.rgb,half3(.24,.61,.15));
                }
                return half4(MixFog(surfaceColor,i.fog),1);
                #endif
            }
            ENDHLSL
        }
    }
}
