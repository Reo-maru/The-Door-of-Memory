Shader "Memory Door/GSI Illustrated Buildings"
{
    Properties
    {
        [NoScaleOffset] _Concrete("Weathered concrete",2D)="gray" {}
        [NoScaleOffset] _Cladding("Ceramic wall tile",2D)="white" {}
        [NoScaleOffset] _FinishRelief("Plaster / brick / ceramic / metal detail",2D)="gray" {}
        [HideInInspector] _StationCut("Station entrance clearance",Vector)=(0,0,0,0)
        [HideInInspector] _PlateauOriginOS("PLATEAU tile origin and vertical span",Vector)=(0,0,0,16)
    }
    SubShader
    {
        Tags {"RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry"}
        Cull Off
        HLSLINCLUDE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "../../Shader/MemorySnow.hlsl"
            struct Attributes { float4 positionOS:POSITION; half3 normalOS:NORMAL; float2 uv:TEXCOORD0; half4 color:COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            CBUFFER_START(UnityPerMaterial)
                float4 _StationCut;
                float4 _PlateauOriginOS;
            CBUFFER_END
            TEXTURE2D(_Concrete); SAMPLER(sampler_Concrete);
            TEXTURE2D(_Cladding); SAMPLER(sampler_Cladding);
            TEXTURE2D(_FinishRelief); SAMPLER(sampler_FinishRelief);
            struct Varyings
            {
                float4 positionCS:SV_POSITION; float2 uv:TEXCOORD0; half3 normal:TEXCOORD1;
                half4 style:TEXCOORD2; half fog:TEXCOORD3; float3 localPos:TEXCOORD4;
                float3 positionWS:TEXCOORD5;
                #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                    float4 shadowCoord:TEXCOORD6;
                #endif
                UNITY_VERTEX_OUTPUT_STEREO
            };
            void ProjectPlateau(float3 surface,float3 normalWS,out float2 uv,out half4 style)
            {
                bool roof=abs(normalWS.y)>.61;
                float2 along=normalWS.zx*float2(1,-1);
                along*=rsqrt(max(dot(along,along),.0001));
                uv=roof?surface.xz:float2(dot(surface.xz,along),surface.y+_PlateauOriginOS.w*.5);
                float planeBand=floor(dot(surface,normalWS)*.13+.5);
                half palette=frac(planeBand*.61803+floor(normalWS.x*16+.5)*.1791+floor(normalWS.z*16+.5)*.37+.61);
                style=half4(palette,roof?1:0,0,1);
            }
            Varyings Vert(Attributes i)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs position=GetVertexPositionInputs(i.positionOS.xyz);
                o.positionCS=position.positionCS;
                o.positionWS=position.positionWS;
                #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                    o.shadowCoord=GetShadowCoord(position);
                #endif
                o.normal=TransformObjectToWorldNormal(i.normalOS);
                o.uv=i.uv; o.style=i.color; o.localPos=i.positionOS.xyz;
                #ifdef _PLATEAU_MAPPED_FACADE
                    // Tile-relative metre coordinates remain stable when Cesium shifts the world origin.
                    o.localPos=mul((float3x3)unity_ObjectToWorld,i.positionOS.xyz-_PlateauOriginOS.xyz);
                    if(dot(i.normalOS,i.normalOS)>.16)
                    {
                        ProjectPlateau(o.localPos,normalize(TransformObjectToWorldNormal(i.normalOS)),o.uv,o.style);
                    }
                    else
                    {
                        o.style.a=-1;
                        o.normal=0;
                    }
                #endif
                o.fog=ComputeFogFactor(o.positionCS.z); return o;
            }
            void ClipStationEntrance(float3 localPos)
            {
                // At JR Kobe's north entrance, the georeferenced station facade replaces
                // the generalized map extrusions and roadside shelter faces in its immediate frontage.
                if (_StationCut.w>.5)
                {
                    float3 offset=localPos-_StationCut.xyz;
                    float side=dot(offset.xz,float2(-.10452846,-.9945219));
                    float depth=dot(offset.xz,float2(.9945219,-.10452846));
                    if(abs(side)<26.4 && depth<6.4 && depth>-28 && offset.y<16 && offset.y>-12) discard;
                }
            }
            float3 FacadeNormal(Varyings i)
            {
                #ifdef _PLATEAU_MAPPED_FACADE
                    if(dot(i.normal,i.normal)>.16) return normalize(i.normal);
                    float3 result=cross(ddy(i.localPos),ddx(i.localPos));
                    result*=rsqrt(max(dot(result,result),1e-14));
                    return normalize(round(result*64)/64);
                #else
                    return normalize(i.normal);
                #endif
            }
        ENDHLSL
        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_local _ _PLATEAU_MAPPED_FACADE
            float _MemoryTimeOfDay, _MemoryCloudCover;
            half MaskBox(float2 sampleUV,float2 boxCenter,float2 boxRadius,float2 aa)
            {
                float2 coverage=1-smoothstep(boxRadius-aa,boxRadius+aa,abs(sampleUV-boxCenter));
                return coverage.x*coverage.y;
            }
            half Mortar(float course,float width,float footprint)
            {
                // Conserve the average width of the joint once it becomes subpixel.
                float radius=max(.001,footprint*.5);
                float d=abs(frac(course+.5)-.5);
                float coverage=saturate((width+radius-d)/(2*radius))*min(1,width/radius);
                return lerp(coverage,2*width,smoothstep(.18,.48,footprint));
            }
            half3 RoofPaint(float2 metres,half seed,float height,bool canopy,half3 tint,half lighting,half grain)
            {
                float2 rotated=frac(seed*3.21)>.5?metres.yx:metres.xy;
                bool ceramic=!canopy && height<12 && seed<.46;
                bool sheet=height<12 || seed>.72;
                float2 uv=rotated/(ceramic?float2(.31,.24):sheet?float2(.56,3.6):float2(1.35,4.2));
                float2 footprint=max(fwidth(uv),.001);
                if (ceramic) uv.x+=.5*fmod(floor(uv.y),2);
                half across=Mortar(uv.x,ceramic?.051:.022,footprint.x);
                half course=Mortar(uv.y,ceramic?.065:.011,footprint.y);
                half rim=Mortar(uv.x+.075,.04,footprint.x);
                half3 roof;
                if(ceramic) roof=lerp(half3(.32,.39,.46),half3(.59,.38,.30),smoothstep(.18,.33,seed));
                else if(sheet) roof=lerp(half3(.42,.55,.59),half3(.39,.46,.57),seed);
                else roof=lerp(half3(.54,.54,.55),tint*.80,seed*.76);
                // Large oxidised/faded areas read at balloon height; short ridges read at eye height.
                half weathering=sin(rotated.x*.19+sin(rotated.y*.24))*.022+sin(rotated.y*.35-seed*6)*.019;
                roof*=1+grain*.42h+weathering+.10*rim-.27*across-.16*course;
                return roof*lerp(half3(.65,.72,.86),half3(1.04,1.015,.965),lighting);
            }
            half3 Plaster(half seed)
            {
                if (seed<.17) return half3(.87,.89,.90); // cool limestone
                if (seed<.34) return half3(.85,.68,.61); // pale clay
                if (seed<.51) return half3(.70,.81,.77); // celadon
                if (seed<.68) return half3(.88,.81,.68); // sand
                if (seed<.85) return half3(.67,.76,.84); // slate blue
                return half3(.89,.86,.80);
            }
            half4 Frag(Varyings i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                ClipStationEntrance(i.localPos);
                #ifdef _PLATEAU_MAPPED_FACADE
                    // Only primitives without normals need per-pixel geometric projection.
                    // For standard PLATEAU walls the window coordinates interpolate from vertices.
                    if(i.style.a<0)
                    {
                        i.normal=FacadeNormal(i);
                        ProjectPlateau(i.localPos,i.normal,i.uv,i.style);
                    }
                #endif
                #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                    float4 shadowCoord=i.shadowCoord;
                #elif defined(MAIN_LIGHT_CALCULATE_SHADOWS)
                    float4 shadowCoord=TransformWorldToShadowCoord(i.positionWS);
                #else
                    float4 shadowCoord=0;
                #endif
                Light sun=GetMainLight(shadowCoord,i.positionWS,half4(1,1,1,1));
                half3 normal=normalize(i.normal);
                // Separate the large lighting planes; reserve the sharpest values for glass and architectural edges.
                half facing=dot(normal,sun.direction);
                half lightness=(.73h*smoothstep(-.14,.23,facing)+.27h*smoothstep(.30,.83,facing))*sun.shadowAttenuation;
                half seed=i.style.r;
                half3 tint=Plaster(seed);
                half3 shade=tint*half3(.48,.56,.71)+half3(.052,.044,.076);
                half3 lit=tint*half3(1.065,1.017,.952);
                half3 wall=lerp(shade,lit,lightness);
                half3 daylight=max(sun.color,half3(.10,.13,.22));
                // Both images come from the existing Shibuya model. Work in metres; use
                // their luminance as local variation while retaining the building's palette.
                half concrete=SAMPLE_TEXTURE2D_BIAS(_Concrete,sampler_Concrete,i.uv*.19+seed,1.35).r;
                half cladding=SAMPLE_TEXTURE2D_BIAS(_Cladding,sampler_Cladding,i.uv*.22+seed,.75).r;
                #ifdef UNITY_COLORSPACE_GAMMA
                    concrete=(concrete-.275h)*1.85h;
                    cladding=(cladding-.72h)*1.30h;
                #else
                    concrete=(concrete-.061h)*3.55h;
                    cladding=(cladding-.48h)*.92h;
                #endif
                half aggregate=clamp(concrete,-.26h,.18h);
                half tile=clamp(cladding,-.38h,.14h);
                half pigment=lerp(aggregate,tile,smoothstep(.38,.56,frac(seed*7.13)));
                wall*=.965h+.07h*smoothstep(-.09,.08,pigment)+pigment*.26h;
                float flags=round(i.style.b*255);
                float height=max(2.5, .25*(round(i.style.a*255)+256*fmod(flags,64)));
                #ifdef _PLATEAU_MAPPED_FACADE
                    height=max(2.5,_PlateauOriginOS.w);
                #endif
                if(flags>=192)
                {
                    // Mapped castle parts: stone blocks and slate roofs instead of the generic window grid.
                    half3 light=lerp(half3(.60,.68,.82),half3(1.03,1.00,.96),lightness);
                    if (i.style.g>.5)
                        wall=lerp(half3(.29,.39,.55),half3(.36,.48,.64),seed)*light*(1+aggregate*.22);
                    else
                    {
                        float2 block=i.uv/float2(1.26,.53);
                        block.x+=.5*fmod(floor(block.y),2);
                        float2 aa=max(fwidth(block),.001);
                        half mortar=max(Mortar(block.x,.032,aa.x),Mortar(block.y,.035,aa.y));
                        half3 stone=lerp(half3(.70,.68,.70),half3(.93,.86,.79),smoothstep(4,23,i.uv.y));
                        wall=stone*light*(1+aggregate*.25-.15*mortar);
                    }
                }
                else if(i.style.g>.5)
                {
                    wall=RoofPaint(i.uv,seed,height,flags>=128,tint,lightness,aggregate);
                }
                else if(flags<128)
                {
                    float floors=max(1,round(height/3.2));
                    // Illustrative facade families are selected by massing. Building footprints
                    // and silhouettes still come from the map.
                    bool smallHouse=height<10.5;
                    bool gallery=!smallHouse && height<31 && frac(seed*5.37)<.55;
                    bool office=!smallHouse && !gallery;
                    // Four independent, repeatable material plates in one linear texture.
                    // Tiling is in metres; hardware mips blend the relief away at altitude.
                    float finish=frac(seed*7.83+.11);
                    bool brick=finish>=.32 && finish<.49;
                    bool ceramic=finish>=.49 && finish<.80;
                    bool metal=finish>=.80 && office;
                    float2 finishSize=brick?float2(1.5,1.05):ceramic?float2(1.52,1.52):
                                      metal?float2(3.6,2.8):float2(3.2,3.2);
                    half4 relief=SAMPLE_TEXTURE2D(_FinishRelief,sampler_FinishRelief,i.uv/finishSize+seed);
                    half surface=brick?relief.g:ceramic?relief.b:metal?relief.a:relief.r;
                    half3 masonry=brick?lerp(half3(.68,.43,.35),half3(.79,.58,.46),seed):
                                  ceramic?lerp(half3(.69,.76,.74),tint,.62):
                                  metal?lerp(half3(.59,.65,.70),tint,.37):tint;
                    wall*=masonry/max(tint,.01h);
                    wall*=1+(surface-.5h)*(brick?.69h:ceramic?.44h:metal?.40h:.32h);
                    float2 pitch=float2(smallHouse?3.55:gallery?4.50:3.05,height/floors);
                    float2 uv=i.uv/pitch;
                    float2 q=frac(uv);
                    float2 aa=clamp(fwidth(uv),.001,.49);
                    half detail=saturate(1-max(aa.x,aa.y)*3.0);
                    bool streetLevel=!smallHouse && uv.y>=0 && uv.y<1;
                    float2 center=float2(.5,streetLevel?.458:gallery?.515:.56);
                    float2 size=streetLevel?float2(.411,.36):office?float2(.460,.260):
                                gallery?float2(.344,.325):float2(.270,.210);
                    if(office)
                    {
                        half spandrel=MaskBox(q,float2(.5,.16),float2(.5,.078),aa);
                        wall=lerp(wall,wall*half3(.66,.74,.82),spandrel*.73);
                    }
                    if(gallery)
                    {
                        half alcove=MaskBox(q,float2(.5,.52),float2(.459,.393),aa);
                        wall=lerp(wall,wall*half3(.59,.67,.76),alcove*.84);
                    }
                    half openings=detail*smoothstep(.45,.64,i.uv.y)*(1-smoothstep(height-.37,height-.18,i.uv.y));
                    if(flags>=64) openings=0; // Narrow passages have no repeating window bays.
                    half frame=MaskBox(q,center,size+float2(.017,.023),aa)*openings;
                    half glazing=MaskBox(q,center,size-float2(.009,.012),aa)*openings;
                    half sill=MaskBox(q,center-float2(0,size.y+.033),float2(size.x+.035,.014),aa)*openings;
                    half floorJoint=(1-smoothstep(.004,.015+aa.y,min(q.y,1-q.y)))*detail;
                    wall*=lerp(.90,1.025,saturate(i.uv.y/height))*(1-.095*floorJoint);
                    half3 frameTone=lerp(half3(.33,.40,.48),wall*.87,seed);
                    wall=lerp(wall,frameTone,frame);
                    float paneIndex=frac(dot(floor(uv),float2(.75488,.56984))+seed);
                    // Mix rooms and sky reflection using the eye direction. The top of
                    // the recess sits in shadow, with a narrow highlight on its sill.
                    half3 view=GetWorldSpaceNormalizeViewDir(i.positionWS);
                    half3 reflected=reflect(-view,normal);
                    half sky=smoothstep(-.30,.30,reflected.y+(q.y-.5)*.13);
                    half fresnel=1-saturate(abs(dot(view,normal)));
                    half3 reflection=lerp(half3(.25,.38,.51),half3(.50,.76,.89),sky);
                    // Quiet bands in the reflection read as an opposite elevation. They move
                    // with the reflected ray, while curtains and blinds stay in their own bay.
                    float azimuth=atan2(reflected.x,reflected.z);
                    float reflectionBay=azimuth*14.0+seed*5;
                    float steppedHorizon=.095*sin(floor(reflectionBay)*1.77+seed*4.2)-.06;
                    float horizonAA=max(.016,fwidth(reflected.y));
                    half belowRoof=1-smoothstep(steppedHorizon-horizonAA,steppedHorizon+horizonAA,reflected.y);
                    reflection=lerp(reflection,half3(.29,.39,.47),belowRoof*.64);
                    // A broad diagonal reflection runs across several panes of the same elevation.
                    // Anchor it to wall metres so it stays coherent between the two eyes and during flight.
                    float stripe=abs(frac(dot(i.uv,float2(.031,.069))+seed)-.5);
                    half ribbon=1-smoothstep(.035,.13,stripe);
                    reflection=lerp(reflection,half3(.77,.90,.95),ribbon*(.25+.25*sky)*(1-.60*_MemoryCloudCover));
                    half3 interior=lerp(half3(.16,.20,.29),half3(.35,.39,.44),paneIndex);
                    if(smallHouse || gallery)
                    {
                        half curtain=smoothstep(.49,.73,paneIndex)*
                            (1-smoothstep(.075,.115+aa.x,abs(q.x-(center.x-size.x*.62))));
                        interior=lerp(interior,half3(.73,.67,.57),curtain*.83);
                    }
                    half blinds=smoothstep(.60,.88,paneIndex)*smoothstep(.40+paneIndex*.16,.64+paneIndex*.16,q.y);
                    half slats=Mortar(uv.y*17,.12,aa.y*17);
                    interior=lerp(interior,half3(.66,.64,.60)*(1-.22*slats),blinds);
                    half3 glass=lerp(interior,reflection,.43+.31*fresnel+.13*sky);
                    half occupied=smoothstep(.71,.86,paneIndex)*saturate(_MemoryTimeOfDay*.68);
                    glass=lerp(glass,lerp(half3(.79,.58,.39),half3(1.0,.84,.55),paneIndex),occupied);
                    float topGap=center.y+size.y-q.y;
                    float jambGap=size.x-abs(q.x-center.x);
                    half recess=smoothstep(.005,.055+aa.y,topGap)*smoothstep(.004,.032+aa.x,jambGap);
                    glass*=lerp(.70,1,recess);
                    wall=lerp(wall,glass,glazing);
                    half mullion=Mortar((q.x-center.x)*(streetLevel?3:office?2:1),.014,aa.x*(streetLevel?3:office?2:1));
                    half transom=Mortar(q.y-center.y-(streetLevel?.19:.105),.012,aa.y);
                    if(smallHouse || gallery) transom=0;
                    wall=lerp(wall,frameTone,max(mullion,transom*.75)*glazing*detail);
                    wall=lerp(wall,lerp(wall,tint*1.04,.55),sill);
                    if(gallery && !streetLevel)
                    {
                        half screen=MaskBox(q,float2(.5,.237),float2(.453,.125),aa);
                        half coping=MaskBox(q,float2(.5,.369),float2(.46,.014),aa);
                        half bars=Mortar(uv.x*8,.075,aa.x*8);
                        half3 screenTone=lerp(wall*.78,tint*(.65+.27*lightness),frac(seed*12.63));
                        wall=lerp(wall,screenTone*(1-.27*bars),screen*.95);
                        wall=lerp(wall,tint*(.83+.17*lightness),coping);
                    }
                    if(streetLevel)
                    {
                        half lintel=MaskBox(q,float2(.5,.870),float2(.47,.049),aa);
                        half eaveShade=MaskBox(q,float2(.5,.799),float2(.47,.027),aa);
                        half3 fascia=lerp(half3(.35,.48,.48),half3(.58,.41,.34),frac(seed*5.17));
                        wall=lerp(wall,fascia*(.75+.25*lightness),lintel*detail);
                        wall*=1-.22*eaveShade*detail;
                    }
                    half plinth=1-smoothstep(.42,.56,i.uv.y);
                    half parapet=smoothstep(height-.28,height-.18,i.uv.y);
                    wall=lerp(wall,wall*half3(.72,.75,.80),plinth);
                    wall=lerp(wall,tint*(.77+.20*lightness),parapet);
                }
                if (_MemorySeasonSnowCover>0 && normal.y>.35)
                {
                    float cover=MemorySnowAmount(smoothstep(.35,.83,normal.y),i.localPos.xz);
                    wall=lerp(wall,half3(.84,.89,.96)*(.73+.27*lightness),cover);
                }
                half3 color=wall*(.43+.57*daylight);
                #ifndef UNITY_COLORSPACE_GAMMA
                    color=SRGBToLinear(color);
                #endif
                return half4(MixFog(color,i.fog),1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex CastVert
            #pragma fragment CastFrag
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            float3 _LightDirection;
            float3 _LightPosition;
            struct ShadowVaryings { float4 positionCS:SV_POSITION; float3 localPos:TEXCOORD0; };
            ShadowVaryings CastVert(Attributes i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                ShadowVaryings o;
                // Only the GSI material uses the station cut, in footprint-local metres.
                o.localPos=i.positionOS.xyz;
                float3 world=TransformObjectToWorld(o.localPos);
                float3 normal=dot(i.normalOS,i.normalOS)>.16?TransformObjectToWorldNormal(i.normalOS):float3(0,0,0);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirection=normalize(_LightPosition-world);
                #else
                    float3 lightDirection=_LightDirection;
                #endif
                o.positionCS=ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(world,normal,lightDirection)));
                return o;
            }
            half4 CastFrag(ShadowVaryings i):SV_Target
            {
                ClipStationEntrance(i.localPos);
                return 0;
            }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask R
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment DepthFrag
            #pragma multi_compile_instancing
            half DepthFrag(Varyings i):SV_Target
            {
                ClipStationEntrance(i.localPos);
                return i.positionCS.z;
            }
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormalsOnly"
            Tags { "LightMode"="DepthNormalsOnly" }
            ZWrite On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment NormalsFrag
            #pragma multi_compile_instancing
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile_local _ _PLATEAU_MAPPED_FACADE
            half4 NormalsFrag(Varyings i):SV_Target
            {
                ClipStationEntrance(i.localPos);
                float3 normal=FacadeNormal(i);
                #ifdef _GBUFFER_NORMALS_OCT
                    float2 oct=PackNormalOctQuadEncode(normal);
                    return half4(PackFloat2To888(saturate(oct*.5+.5)),0);
                #else
                    return half4(normal,0);
                #endif
            }
            ENDHLSL
        }
    }
}
