#ifndef MEMORY_DOOR_TILE_PIGMENTS
#define MEMORY_DOOR_TILE_PIGMENTS
#include "MemorySnow.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Texture.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/GlobalSamplers.hlsl"

// Called after Cesium composites the glTF base colour and its raster overlays.
// Only diffuse RGB is painted. Clipping, cutout alpha, emission and PBR stay on Cesium's paths.
void MemoryTilePigments_float(float3 Source, out float3 Painted)
{
    // Work in perceptual values so the dark print on a sign and dark detail in a
    // forest still have distinct values after the opaque pass receives lighting.
    #ifdef UNITY_COLORSPACE_GAMMA
        float3 color = saturate(Source);
    #else
        float3 color = sqrt(saturate(Source));
    #endif
    const float3 weights = float3(.24, .63, .13);
    float value = dot(color, weights);
    float3 chroma = color - value;
    float scale = max(.14, max(color.r, max(color.g, color.b)));

    // Actual image chroma guides each pigment mix; nothing is classified by location.
    // This keeps grey pavement, roofs, white lettering and water lines distinct.
    float green = smoothstep(.008, .16, (color.g - color.r) / scale) *
                  smoothstep(.035, .23, (color.g - color.b) / scale);
    float blue = smoothstep(.05, .27, (min(color.g, color.b) - color.r) / scale);
    float ochre = smoothstep(.055, .29, (color.r - color.b) / scale) *
                  smoothstep(.011, .17, (color.r - color.g) / scale);
    float3 pigment = chroma * 1.20;
    // Colour separation in aerial foliage ranges from blue spruce shadows to
    // sunlit yellow-green, retaining the original differences between neighbouring stands.
    pigment += green * lerp(float3(-.047,.016,.042), float3(.009,.035,-.045), smoothstep(.2,.63,value));
    pigment += blue * float3(-.031,.019,.032);
    pigment += ochre * float3(.023,.006,-.020);
    pigment -= dot(pigment, weights);

    // Rounded steps group broad painted values without hard bands or sampling nearby lettering.
    float stepValue = value * 9.0;
    float grouped = (floor(stepValue) + smoothstep(.12,.88,frac(stepValue))) / 9.0;
    float paintedValue = lerp(value, grouped, .62);
    float3 result = saturate(paintedValue + pigment);
    #ifdef UNITY_COLORSPACE_GAMMA
        Painted = result;
    #else
        Painted = result * result;
    #endif
    Painted += max(0.0, Source - 1.0);
}

void MemoryTilePigments_half(half3 Source, out half3 Painted)
{
    float3 color;
    MemoryTilePigments_float(Source, color);
    Painted = (half3)color;
}

// The artist's colour grading above is shared with buildings. Only the terrain material
// opts into the mapped ground layer, even when the same shader renders station roofs.
TEXTURE2D(_MemoryGroundMask);
float4x4 _MemoryWorldToGroundUV;
float _MemoryGroundMaskEnabled;
TEXTURE2D(_MemoryRoadMap);
TEXTURE2D(_MemoryWaterMap);
float _MemoryWaterMapScale;
TEXTURE2D(_MemoryRoadFinish);
SAMPLER(sampler_MemoryRoadFinish);
float _MemoryRoadMapScale;
float _MemoryRoadArtAvailable;
float _MemoryVegetationSeason;
float _MemorySummerSun;
float4 _MemorySummerSunDirection;
TEXTURE2D(_MemoryNearPhoto);
SAMPLER(sampler_MemoryNearPhoto);
float4x4 _MemoryWorldToPhotoUV;
float _MemoryPhotoEnabled;
TEXTURE2D(_MemoryDetailPhoto);
float4x4 _MemoryWorldToDetailPhotoUV;
float _MemoryDetailPhotoEnabled;

// Stable in the mapped east/north frame, including after Cesium moves its Unity origin.
float MemoryGroundHash(float2 p)
{
    float3 n=frac(float3(p.xyx)*float3(.1031,.1030,.0973));
    n+=dot(n,n.yzx+33.33);
    return frac((n.x+n.y)*n.z);
}
float MemoryGroundNoise(float2 p)
{
    float2 cell=floor(p), w=frac(p);
    w=w*w*(3-2*w);
    float nearRow=lerp(MemoryGroundHash(cell),MemoryGroundHash(cell+float2(1,0)),w.x);
    float farRow=lerp(MemoryGroundHash(cell+float2(0,1)),MemoryGroundHash(cell+1),w.x);
    return lerp(nearRow,farRow,w.y)-.5;
}

#include "MemoryPhotographicFacade.hlsl"

// Render directly on surveyed terrain so the surface follows altitude, the Cesium origin and both eyes.
float3 MemoryWaterPigment(float3 source, float4 facts, float2 metres, float seconds)
{
    float coverage = facts.r;
    float3 data = facts.gba / max(coverage, .001);
    float ocean = smoothstep(.63,.86,data.x);
    float river = 1-smoothstep(.13,.37,data.x);
    float2 channel = data.yz*2-1;
    float directed = smoothstep(.07,.45,length(channel))*river;
    float2 forward = lerp(float2(.83,.56), channel, directed);
    forward *= rsqrt(max(.001,dot(forward,forward)));
    float2 axis=float2(dot(metres,forward),dot(metres,float2(-forward.y,forward.x)));
    float bend=sin(axis.y*.29+axis.x*.12)*.66+sin(axis.y*.84+seconds*.31)*.26;
    float phase=axis.x*lerp(1.35,2.6,river)+bend-seconds*lerp(.85,1.85,directed);
    float swell=dot(metres,float2(.42,.23))-seconds*1.14+sin(dot(metres,float2(-.22,.13)))*.85;
    float crossWave=dot(metres,float2(-.42,.72))-seconds*.76+sin(swell)*.39;
    float coarse=lerp(sin(phase), .68*sin(swell)+.32*sin(crossWave),ocean);
    float fine=lerp(phase*1.74+sin(axis.y*.43),crossWave*2.8+.5*sin(swell),ocean);
    // Suppress subpixel lines in the distant balloon view.
    float detail=1-smoothstep(.65,2.6,fwidth(fine));
    float swellDetail=1-smoothstep(.8,3.1,lerp(fwidth(phase),fwidth(swell),ocean));
    float gleam=smoothstep(.73,.98,coarse)*swellDetail + .34*smoothstep(.86,1,sin(fine))*detail;
    #ifdef UNITY_COLORSPACE_GAMMA
        source*=source;
    #endif
    float luma=saturate(dot(source,float3(.22,.68,.10)));
    float3 body=lerp(source, float3(.018,.105,.135) + luma*float3(.32,.62,.70),.62);
    body*=1+coarse*.12*swellDetail;
    body+=gleam*lerp(float3(.045,.105,.110),float3(.095,.165,.175),ocean);
    #ifdef UNITY_COLORSPACE_GAMMA
        body=sqrt(max(0,body)); source=sqrt(max(0,source));
    #endif
    return lerp(source,body,smoothstep(.18,.86,coverage));
}

float3 MemoryRoadPigment(float3 source, float3 photograph, float2 localUV, float2 metres)
{
    float coverage, shoulder = 0, motor = 0, paving;
    if (_MemoryRoadMapScale > 0)
    {
        float2 uv = metres * _MemoryRoadMapScale + .5;
        if (any(uv <= 0) || any(uv >= 1)) return source;
        // Map channels are premultiplied for mip filtering across roads, verges and intersections.
        // Both generated masks are trilinear/clamp. Sharing this sampler also fits the lit XR pass on D3D.
        float4 facts = SAMPLE_TEXTURE2D(_MemoryRoadMap, sampler_TrilinearClamp, uv);
        if (facts.r < .006) return source;
        float2 edges = min(uv,1-uv);
        coverage = facts.r * smoothstep(0,.016,min(edges.x,edges.y));
        motor = saturate(facts.g / facts.r);
        shoulder = saturate(facts.b / max(facts.g,.002));
        paving = saturate(facts.a / facts.r);
    }
    else
    {
        if (_MemoryGroundMaskEnabled < .5 || any(localUV <= 0) || any(localUV >= 1)) return source;
        float localSurface = SAMPLE_TEXTURE2D(_MemoryGroundMask, sampler_TrilinearClamp, localUV).a;
        // 96 is an open snow parcel; 180 and 255 describe surveyed streets and paths.
        coverage = smoothstep(.42,.69,localSurface);
        if (coverage < .006) return source;
        paving = smoothstep(.75,.96,localSurface);
    }

    // A single repeating, hand-coloured illustration supplies the whole pavement colour.
    // Gently bend its brushwork over city blocks so the same stroke never forms a straight grid.
    float2 drift = float2(MemoryGroundNoise(metres*.031),MemoryGroundNoise(metres*.024+19.3));
    float2 brushUV = float2(dot(metres,float2(.96,.28)),dot(metres,float2(-.28,.96))) / 14.0 + drift*.32;
    float3 paint = SAMPLE_TEXTURE2D(_MemoryRoadFinish,sampler_MemoryRoadFinish,brushUV).rgb;
    float3 photo = saturate(photograph);
    #if !defined(UNITY_COLORSPACE_GAMMA)
        photo = LinearToSRGB(photo);
        paint = LinearToSRGB(paint);
    #endif
    float light = dot(photo,float3(.24,.63,.13));
    float chroma = max(photo.r,max(photo.g,photo.b))-min(photo.r,min(photo.g,photo.b));
    // The survey locates the shadow and the markings. Group shadow, midtone and sunlight
    // into broad cel values while keeping bright crossing bars and coloured lanes legible.
    float penumbra = smoothstep(.18,.30,light);
    float sunshine = smoothstep(.42,.54,light);
    float3 celLight = lerp(float3(.64,.665,.76),float3(.94,.92,.94),penumbra);
    celLight = lerp(celLight,float3(1.24,1.13,1.00),sunshine);
    paint *= celLight * (1-.085*motor*shoulder);
    float blueShadow = (1-smoothstep(.37,.56,light))*smoothstep(.02,.13,photo.b-photo.r)*
                       (1-smoothstep(.20,.34,chroma));
    float whitePaint = smoothstep(.56,.76,light)*(1-smoothstep(.10,.27,chroma));
    float laneColour = smoothstep(.13,.31,chroma)*(1-blueShadow);
    float amount = coverage * lerp(.78,.97,max(motor,paving)) *
                   (1-max(whitePaint,laneColour)) * smoothstep(.025,.10,light);
    #if !defined(UNITY_COLORSPACE_GAMMA)
        paint = SRGBToLinear(saturate(paint));
    #endif
    return lerp(source,paint,amount);
}

void MemoryGroundPigments_float(float3 Source, float3 PositionWS, float Terrain, out float3 Painted)
{
    if (Terrain>.5 && _MemoryPhotoEnabled>.5)
    {
        float2 photoUV=mul(_MemoryWorldToPhotoUV,float4(PositionWS,1)).xz;
        if (all(photoUV>0) && all(photoUV<1))
        {
            float4 photo=SAMPLE_TEXTURE2D(_MemoryNearPhoto,sampler_MemoryNearPhoto,photoUV);
            // Recover small differences in the orthophoto without outlining the edges of missing tiles.
            float4 broad=SAMPLE_TEXTURE2D_BIAS(_MemoryNearPhoto,sampler_MemoryNearPhoto,photoUV,1.25);
            photo.rgb=saturate(photo.rgb+.56*(photo.rgb-broad.rgb)*smoothstep(.95,1,broad.a));
            float2 edge=min(photoUV,1-photoUV);
            float blend=smoothstep(.005,.06,min(edge.x,edge.y))*smoothstep(.65,.99,photo.a);
            Source=lerp(Source,photo.rgb,blend);
        }
    }
    if (Terrain>.5 && _MemoryDetailPhotoEnabled>.5)
    {
        float2 detailUV=mul(_MemoryWorldToDetailPhotoUV,float4(PositionWS,1)).xz;
        if (all(detailUV>0) && all(detailUV<1))
        {
            // Ortho PNGs may be partly transparent at the edge of a municipality.
            // Keep roads and coastlines from the base imagery wherever the survey has no coverage.
            float4 detailPhoto=SAMPLE_TEXTURE2D(_MemoryDetailPhoto,sampler_MemoryNearPhoto,detailUV);
            float2 edge=min(detailUV,1-detailUV);
            float weight=smoothstep(.003,.027,min(edge.x,edge.y))*smoothstep(.65,.99,detailPhoto.a);
            Source=lerp(Source,detailPhoto.rgb,weight);
        }
    }
    MemoryTilePigments_float(Source, Painted);
    float2 uv = mul(_MemoryWorldToGroundUV, float4(PositionWS, 1)).xz;
    float2 metres = (uv - .5) * 512;
    if (Terrain > .5 && _MemoryRoadArtAvailable > .5)
        Painted = MemoryRoadPigment(Painted, Source, uv, metres);
    if (_MemorySummerSun > .001)
    {
        // Survey photos have baked lighting. Preserve their local contrast and give surfaces
        // facing the summer sun the same warm highlights as the nearby generated geometry.
        float3 face = cross(ddy(PositionWS), ddx(PositionWS));
        if (dot(face, GetWorldSpaceViewDir(PositionWS)) < 0) face = -face;
        float exposure = saturate(dot(face, _MemorySummerSunDirection.xyz) * rsqrt(max(dot(face, face), 1e-16)));
        float3 tone = lerp(float3(.96, .99, 1.04), float3(1.26, 1.16, 1.035), exposure);
        Painted *= lerp(1.0, tone, _MemorySummerSun);
    }
    if (Terrain < .5)
    {
        // Cesium's lit building shader also passes through here. Use the visible face
        // so ceilings viewed from underneath and vertical glass stay uncovered.
        if (_MemorySeasonSnowCover > 0)
        {
            float3 face = cross(ddy(PositionWS),ddx(PositionWS));
            if (dot(face,GetWorldSpaceViewDir(PositionWS))<0) face=-face;
            float up = face.y * rsqrt(max(dot(face,face),1e-16));
            float2 site = uv * 512;
            Painted = MemorySnowPigment(Painted,MemorySnowAmount(smoothstep(.35,.83,up),site));
        }
        return;
    }
    if (_MemoryWaterMapScale > 0)
    {
        float2 waterUV=metres*_MemoryWaterMapScale+.5;
        if (all(waterUV>0) && all(waterUV<1))
        {
            float4 water=SAMPLE_TEXTURE2D(_MemoryWaterMap,sampler_TrilinearClamp,waterUV);
            if (water.r>.18)
            {
                Painted=MemoryWaterPigment(Painted,water,metres,_Time.y);
                return;
            }
        }
    }
    if (_MemoryGroundMaskEnabled < .5) return;
    if (any(uv < 0) || any(uv > 1)) return;
    float4 cover = SAMPLE_TEXTURE2D(_MemoryGroundMask, sampler_TrilinearClamp, uv);
    // Preserve lighting and detail from the aerial image. Chroma and broken strokes
    // distinguish turf from stratified stone at the balloon's viewing distance.
    if (max(max(cover.r,cover.g),max(cover.b,cover.a))<.004) return;
    #ifdef UNITY_COLORSPACE_GAMMA
        float value = saturate(dot(Painted*Painted, float3(.23,.66,.11)));
    #else
        float value = saturate(dot(Painted, float3(.23,.66,.11)));
    #endif
    float2 foot=fwidth(metres);
    float pixelSize=max(foot.x,foot.y);
    float mottle=MemoryGroundNoise(metres*.24);
    float midDetail=1-smoothstep(.18,.95,pixelSize);
    float fineDetail=1-smoothstep(.025,.16,pixelSize);
    // Known pavement carries less snow than untreated ground.
    float paved = smoothstep(.75,.96,cover.a);
    float land = max(max(cover.r,cover.g), max(cover.b*.62,saturate(cover.a*2.66)));
    float snow=0;
    if (_MemorySeasonSnowCover>0)
    {
        float3 face=cross(ddy(PositionWS),ddx(PositionWS));
        float slope=abs(face.y)*rsqrt(max(dot(face,face),1e-16));
        snow=MemorySnowAmount(land*(1-.35*paved)*smoothstep(.25,.82,slope),metres);
    }
    if (max(max(cover.r,cover.g),cover.b)<.004)
    {
        Painted=MemorySnowPigment(Painted,snow);
        return;
    }
    float along=dot(metres,float2(.91,.414));
    float across=dot(metres,float2(-.414,.91));
    float bladeGroups=MemoryGroundNoise(float2(along*4.5,across*1.7)+mottle*1.8);
    float bladeTips=MemoryGroundNoise(float2(along*19,across*6.5));
    float3 turf=lerp(float3(.043,.094,.034),float3(.32,.48,.128),sqrt(value));
    turf*=1+.29*mottle+.30*bladeGroups*midDetail+.25*bladeTips*fineDetail;
    turf+=float3(.025,.012,-.009)*mottle;
    float spring=1-saturate(abs(_MemoryVegetationSeason-1));
    float autumn=1-saturate(abs(_MemoryVegetationSeason-3));
    float winter=1-saturate(abs(_MemoryVegetationSeason-4));
    turf*=float3(1+.08*spring+.32*autumn+.16*winter,1+.06*spring-.08*autumn-.14*winter,1+.14*winter);
    // Keep crown and clearing shapes in the aerial layer. Just tint the mapped forest floor.
    float3 woods=lerp(float3(.036,.074,.046),float3(.275,.337,.151),sqrt(value));
    woods*=1+.31*mottle+.19*bladeGroups*midDetail;
    woods*=float3(1+.10*spring+.39*autumn+.20*winter,1-.10*autumn-.12*winter,1+.15*winter);
    float bedding=across*.87+along*.16+2.8*mottle;
    float joint=.5+.37*(MemoryGroundHash(float2(floor(bedding),13))-.5);
    float crackDistance=abs(frac(bedding)-joint);
    float crack=(1-smoothstep(.016,.060+.5*fwidth(bedding),crackDistance))*midDetail;
    // Strata break off at weathered faces. Continuous dark stripes resemble a terrain grid.
    float exposed=smoothstep(-.20,.20,MemoryGroundNoise(float2(along*.31,bedding*.61)));
    float3 stone=lerp(float3(.085,.112,.14),float3(.55,.50,.424),sqrt(value));
    stone*=1+.36*mottle+.29*bladeGroups*midDetail+.24*bladeTips*fineDetail-.25*crack*exposed;
    #ifdef UNITY_COLORSPACE_GAMMA
        turf = sqrt(turf); stone = sqrt(stone); woods = sqrt(woods);
    #endif
    Painted = lerp(Painted, turf, cover.r * .68);
    Painted = lerp(Painted, stone, cover.g * .72);
    Painted = lerp(Painted, woods, cover.b * .36);
    Painted = MemorySnowPigment(Painted,snow);
}

// Cesium's Shader Graph supplies the building atlas and glTF UVs. The local survey's
// orthophoto uses the four-argument ground function directly.
void MemoryGroundPigments_float(float3 Source, float3 PositionWS, float Terrain,
                               float2 PhotoUV, UnityTexture2D Photo, out float3 Painted)
{
    if (Terrain < .5)
        Source = MemoryPhotographicFacade(Source, PositionWS, PhotoUV, Photo.texelSize.zw);
    MemoryGroundPigments_float(Source, PositionWS, Terrain, Painted);
}

void MemoryGroundPigments_half(half3 Source, float3 PositionWS, half Terrain,
                              float2 PhotoUV, UnityTexture2D Photo, out half3 Painted)
{
    float3 color;
    MemoryGroundPigments_float(Source, PositionWS, Terrain, PhotoUV, Photo, color);
    Painted = (half3)color;
}
#endif
