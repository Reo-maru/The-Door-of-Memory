Shader "Memory/Illustrated Sky"
{
    Properties
    {
        [NoScaleOffset] _MainTex ("Painted cloud panorama", 2D) = "white" {}
        [NoScaleOffset] _CloudDensity ("Cloud density, wisps and billows", 2D) = "gray" {}
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off ZWrite Off
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex SkyVert
            #pragma fragment SkyFrag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            TEXTURE2D(_CloudDensity);
            SAMPLER(sampler_CloudDensity);
            float _MemoryTimeOfDay, _MemoryCloudCover, _MemoryRainAmount, _MemoryLightningFlash, _MemorySummerSun;
            struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct SkyVaryings { float4 positionCS : SV_POSITION; float3 dir : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            SkyVaryings SkyVert(Attributes i)
            {
                SkyVaryings o;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(i.positionOS.xyz);
                o.dir = i.positionOS.xyz;
                return o;
            }
            half3 PaintedCloudBank(float3 dir, float seconds)
            {
                float longitude = atan2(dir.x, dir.z) / TWO_PI + .55 + seconds * .00048;
                float v = saturate(asin(clamp(dir.y, -1.0, 1.0)) / (PI * 0.40) + 0.02);
                float x = frac(longitude) * .94;
                // Preserve the mip level as the panorama's painted seam crosses the view.
                float dx = ddx(longitude), dy = ddy(longitude);
                float2 gx = float2((dx - round(dx)) * .94, ddx(v));
                float2 gy = float2((dy - round(dy)) * .94, ddy(v));
                half3 sky = SAMPLE_TEXTURE2D_GRAD(_MainTex, sampler_MainTex, float2(x, v), gx, gy).rgb;
                if (x < 0.06)
                {
                    half3 seam = SAMPLE_TEXTURE2D_GRAD(_MainTex, sampler_MainTex, float2(x + .94, v), gx, gy).rgb;
                    sky = lerp(seam, sky, smoothstep(0, 0.06, x));
                }
                return lerp(sky, half3(.017, .079, .34), smoothstep(.90, 1, v));
            }

            half4 SkyFrag(SkyVaryings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 dir = normalize(i.dir);
                float height = max(dir.y, 0);
                float horizon = exp2(-4.6 * height);
                float seconds = _Time.y;
                half3 sky = PaintedCloudBank(dir, seconds);
                half light = dot(sky, half3(.2126, .7152, .0722));
                half paintedCloud = smoothstep(-.30, .22, sky.r - .58 * sky.b);
                sky = max(0, lerp(light.xxx, sky, 1.12));
                sky *= 1 + .15 * smoothstep(.43, .93, light);

                // Independent wind at two heights. The curved projection also covers the zenith.
                float2 dome = dir.xz / (.31 + .79 * height);
                float2 highUv = dome * .245 + seconds * float2(.00085, -.00026);
                half wisp = SAMPLE_TEXTURE2D(_CloudDensity, sampler_CloudDensity, highUv).g;
                half cirrus = smoothstep(.56, .90, wisp) * smoothstep(.01, .37, height) * (1 - .76 * paintedCloud);
                sky = lerp(sky, half3(.64, .78, .93), .19 * cirrus);

                bool evening = _MemoryTimeOfDay > .5 && _MemoryTimeOfDay < 1.5;
                bool night = _MemoryTimeOfDay >= 1.5;
                // Separate blue gaps, the shaded body of a cloud and its sunlit crest within the painted panorama.
                half cloudBody = paintedCloud * smoothstep(.12, .67, light);
                half blueOpening = (1 - paintedCloud) * smoothstep(.015, .37, height);
                sky *= lerp(half3(1,1,1), half3(.71,.99,1.10), blueOpening * .82);
                // A blue-to-turquoise gradient underneath the cloud paint gives the horizon room to breathe.
                half blueAir = (1 - paintedCloud) * (1 - smoothstep(.28,.74,light));
                half3 clearBand = lerp(half3(.126,.52,.735), half3(.027,.183,.60), smoothstep(.015,.72,height));
                sky = lerp(sky, clearBand, blueAir * .42);
                sky = lerp(sky, sky * half3(.86,.91,1.12) + half3(.012,.015,.031),
                           cloudBody * (1 - smoothstep(.45,.82,light)));
                float3 sunDir = _MainLightPosition.xyz;
                if (dot(sunDir,sunDir) < .1)
                    sunDir = evening ? float3(-.913, .174, -.369) : float3(-.730, .616, -.295);
                float sunDot = saturate(dot(dir, normalize(sunDir)));
                float halo = pow(sunDot, 12.0);
                half rain = saturate(_MemoryRainAmount);
                half cover = saturate(max(_MemoryCloudCover, rain));
                if (night)
                    sky = sky * half3(.056, .081, .163) + half3(.006, .011, .026) * horizon;
                else if (evening)
                {
                    half3 dusk = sky * half3(.48, .35, .69);
                    half3 warm = half3(.85, .25, .087) * horizon * (.36 + .64 * light);
                    sky = dusk + warm + half3(.54, .174, .060) * halo * (.28 + .72 * paintedCloud);
                    sky += half3(.12,.031,.050) * cloudBody * smoothstep(.42,.91,light);
                }
                else
                {
                    half crest = cloudBody * smoothstep(.49,.87,light);
                    sky += half3(.108,.069,.032) * crest * (.30 + .70 * sunDot);
                    sky += half3(.18,.117,.046) * halo + half3(.040,.088,.116) * horizon;
                    sky += _MemorySummerSun * (half3(.12,.105,.07) * crest + half3(.24,.18,.10) * halo);
                }
                if (!night)
                {
                    // The sun stays with the directional light as cloud banks pass in front.
                    float disc = smoothstep(.99994, .99999, sunDot);
                    sky += half3(1.0, .82, .54) * disc * (1 - .97 * paintedCloud) * (1 - cover);
                }

                if (cover > .001)
                {
                    float2 lowUv = dome * .235 + seconds * float2(.0029, .00063) + float2(.37, .09);
                    half3 low = SAMPLE_TEXTURE2D(_CloudDensity, sampler_CloudDensity, lowUv).rgb;
                    half sunSide = SAMPLE_TEXTURE2D(_CloudDensity, sampler_CloudDensity, lowUv + sunDir.xz * .018).r;
                    half mass = saturate(.81 * low.r + .19 * low.b);
                    half edgeLight = saturate((mass - sunSide) * 2.8);
                    half illumination = saturate(.94 - .75 * mass + .23 * edgeLight + .13 * halo);
                    half3 underside = lerp(half3(.115, .160, .231), half3(.054, .079, .122), rain);
                    half3 mist = lerp(half3(.65, .73, .82), half3(.40, .51, .61), rain);
                    if (evening) mist *= half3(1.02, .72, .65);
                    half3 overcast = lerp(underside, mist, illumination * illumination);
                    overcast = lerp(overcast, mist * .81, horizon * .65);
                    if (night) overcast *= half3(.095, .13, .20);
                    half deck = smoothstep(.76 - cover * .97, 1.02 - cover * .97, mass);
                    sky = lerp(sky, overcast, saturate(cover * (.22 + .78 * deck)));
                }
                // A short illumination of the cloud canopy; the strike itself is drawn in the city.
                sky += half3(.20, .235, .30) * saturate(_MemoryLightningFlash) * (.45 + .55 * height);
                return half4(sky, 1);
            }
            ENDHLSL
        }
    }
}
