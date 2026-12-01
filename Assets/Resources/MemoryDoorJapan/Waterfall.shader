Shader "Memory/Japan Waterfall"
{
    Properties
    {
        [HideInInspector] _Rock("Bedrock", Float) = 0
        [HideInInspector] _DepthWrite("Depth write", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Cull Off ZWrite [_DepthWrite]
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Rock, _DepthWrite;
            CBUFFER_END
            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                float2 kind : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 local : TEXCOORD1;
                float2 kind : TEXCOORD2;
                half3 normalWS : TEXCOORD3;
                half fog : TEXCOORD4;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Varyings Vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 p = v.positionOS.xyz;
                if (_Rock < .5 && v.kind.x > 1.5 && v.kind.x < 2.5)
                {
                    p.x += v.uv.y * .17 * sin(v.kind.y + _Time.y * 1.1);
                    p.z += v.uv.y * (.33 + .16 * cos(v.kind.y * 3 + _Time.y * .75));
                }
                o.positionCS = TransformObjectToHClip(p);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.fog = ComputeFogFactor(o.positionCS.z);
                o.uv = v.uv; o.kind = v.kind; o.local = p;
                return o;
            }
            float Hash(float2 p)
            {
                float3 h = frac(p.xyx * float3(.1031, .1030, .0973));
                h += dot(h, h.yzx + 33.33);
                return frac((h.x + h.y) * h.z);
            }
            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p); f *= f * (3 - 2 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1,0)), f.x),
                            lerp(Hash(i + float2(0,1)), Hash(i + 1), f.x), f.y);
            }
            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float t = _Time.y;
                float2 uv = i.uv;
                half3 col;
                float alpha = 1;
                Light sun = GetMainLight();
                half faceLight = dot(normalize(i.normalWS), sun.direction);
                if (_Rock > .5)
                {
                    float2 face = float2(i.local.x, i.local.y + i.local.z * .27);
                    if (i.kind.x > 2.5 && i.kind.x < 3.5)
                    {
                        float2 branch = i.local.xz * 1.47 + i.local.y * float2(.61,.44);
                        float leaves = Noise(branch + i.kind.y * .37);
                        float dapples = Noise(branch * 2.68 + leaves);
                        float shade = saturate(.15 + .26 * uv.y + .43 * leaves + .17 * dapples + .21 * faceLight);
                        float warm = .5 + .5 * sin(i.kind.y * 1.5);
                        half3 canopy = lerp(half3(.025,.108,.111), half3(.076,.28,.153), smoothstep(.18,.55,shade));
                        half3 sunleaf = lerp(half3(.18,.45,.135),half3(.34,.50,.115),warm);
                        col = lerp(canopy, sunleaf, smoothstep(.56,.74,shade + (dapples-.5)*.10));
                        // Short clusters of lit leaves stay attached to the canopy as the eye moves.
                        float2 leafUV = float2(branch.x + branch.y*.48, branch.y - branch.x*.34) * float2(4.1,7.0);
                        float flecks = Noise(leafUV + leaves * 1.9);
                        float leafTips = smoothstep(.68,.84,flecks) * smoothstep(.46,.69,shade)
                                       * (1 - smoothstep(.22,.72,max(fwidth(leafUV.x),fwidth(leafUV.y))));
                        col += half3(.105,.108,.026) * leafTips;
                        // Tiny breaks within the outer leaf clusters soften each crown's silhouette.
                        clip(dapples + leaves*.55 - .21);
                    }
                    else if (i.kind.x > 3.5 && i.kind.x < 4.5)
                        col = lerp(half3(.074,.063,.047),half3(.24,.20,.13),
                            Noise(float2(uv.x*12+i.kind.y,uv.y*3)));
                    else
                    {
                        float coarse = Noise(face * .51);
                        float fracture = Noise(float2(face.x * 1.54 + face.y * .21, face.y * .42));
                        float strata = Noise(float2(face.x * .52, face.y * 3.2 + 1.4 * coarse));
                        float ledge = smoothstep(.25,.78,coarse*.43 + fracture*.43 + strata*.14 + faceLight*.09);
                        col = lerp(half3(.062,.088,.135), half3(.205,.237,.246), smoothstep(.06,.61,ledge));
                        col = lerp(col, half3(.40,.366,.285), smoothstep(.58,.92,ledge) * .88);
                        float fissure = 1-smoothstep(.025,.11,abs(fracture-.49) + .06*strata);
                        col *= 1-.22*fissure;
                        float moss = smoothstep(.45, .77, Noise(face * .21 + 7.6) + .14 * normalize(i.normalWS).y);
                        col = lerp(col, lerp(half3(.064,.15,.104),half3(.205,.315,.115),ledge), moss * .64);
                        if (i.kind.x > 5.5)
                        {
                            // Gravel beds and rounded boulders have a horizontal upper face.
                            float2 stoneUV = i.local.xz * 3.4 + i.local.y * float2(.58,.29);
                            float pebble = Noise(stoneUV + fracture * 1.7);
                            float mineral = Noise(stoneUV * 4.3 + pebble);
                            float marks = (smoothstep(.25,.72,pebble) - .5) * .31
                                        + smoothstep(.65,.88,mineral) * .13;
                            col += half3(.14,.16,.165) * marks;
                        }
                    }
                }
                else if (i.kind.x < .5)
                {
                    // Vertical, time-advected noise keeps strands continuous from the lip to the pool.
                    float2 stream = float2(i.local.x, i.local.y - i.local.z * .68);
                    float braid = Noise(float2(stream.x * .62 + uv.y * .48, stream.y * .11 + t * 1.85));
                    float fine = Noise(float2(stream.x * 3.1 + braid * 1.05, stream.y * .24 + t * 3.9));
                    float streak = smoothstep(.23, .81, .46 * braid + .54 * fine);
                    float foam = saturate(streak + .24 * (1 - uv.y) + .23 * smoothstep(.74, .93, fine));
                    col = lerp(half3(.083,.33,.44), half3(.47,.77,.82), smoothstep(.12,.61,foam));
                    col = lerp(col, half3(.94,.98,.97), smoothstep(.58,.88,foam));
                    float filaments = Noise(float2(stream.x*9 + braid*1.65, stream.y*.64 + t*6));
                    col = lerp(col, half3(.89,.96,.96), smoothstep(.62,.92,filaments)*.48);
                    float edge = min(uv.x, 1 - uv.x);
                    alpha = smoothstep(.002,.075, edge + (braid - .52) * .055) * (.53 + foam * .45);
                }
                else if (i.kind.x < 1.5)
                {
                    float2 p = float2((uv.x - .5) * 2, (uv.y - .40) * 1.70);
                    float current = Noise(float2(i.local.x * .76, i.local.z * 1.41 - t * .8));
                    float edge = 1 - smoothstep(.74, 1, length(p) + .105 * current);
                    float2 impact = float2((uv.x - .5) * 1.7, (uv.y - .13) * 1.24);
                    float dist = length(impact) + (current - .5) * .063;
                    float ring = .5 + .5 * sin(dist * 56 - t * 4.3 + current * 1.7);
                    float froth = (1 - smoothstep(.11,.61,dist)) * (.4 + .58 * current) + ring * .17;
                    col = lerp(half3(.043,.223,.272), half3(.76,.95,.91), smoothstep(.10,.89,froth));
                    alpha = edge * (.50 + froth * .42);
                }
                else if (i.kind.x < 2.5)
                {
                    float wav = Noise(float2(uv.x * 3.8 + i.kind.y, uv.y * 4.1 - t * 1.45));
                    float2 puff = float2((uv.x - .5) * 2, (uv.y - .22) * 1.43);
                    alpha = (1 - smoothstep(.31, .98, length(puff) + (wav - .5) * .44))
                          * smoothstep(0, .12, uv.y) * (.22 + .30 * wav);
                    col = lerp(half3(.66,.83,.84), half3(.97,.99,.99), wav);
                }
                else
                {
                    float2 p = i.local.xz;
                    float current = Noise(float2(p.x * 1.1, p.y * .86 - t * .62));
                    float ripple = .5 + .5*sin(p.x*1.22 + p.y*4.2 + current*6.7 - t*2.5);
                    col = lerp(half3(.027,.173,.224),half3(.19,.47,.46), smoothstep(.20,.78,current*.75 + ripple*.25));
                    col += smoothstep(.83,1,ripple)*smoothstep(.49,.8,current)*half3(.23,.27,.25);
                    alpha = smoothstep(.015,.13,min(uv.x,1-uv.x)) * (.62 + current*.23);
                    if (i.kind.x > 7.5) alpha *= 1-smoothstep(.84,1,uv.y);
                }
                half diffuse = smoothstep(-.12,.83,faceLight);
                // Local color stays visible under overcast skies; sunrise and night use the scene light.
                half3 ambient = max(half3(.13,.15,.17), SampleSH(half3(0,1,0)));
                half3 lighting = min(half3(1.35,1.35,1.35), ambient * .70 + sun.color * (.48 + diffuse * .34));
                return half4(MixFog(col * lighting, i.fog), saturate(alpha));
            }
            ENDHLSL
        }
    }
}
