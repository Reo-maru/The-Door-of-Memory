#ifndef MEMORY_DOOR_PHOTOGRAPHIC_FACADE
#define MEMORY_DOOR_PHOTOGRAPHIC_FACADE
float _MemoryGroundFrameEnabled;

// Recover a plausible facade only when a metre of actual wall has too few
// photograph samples AND a viewer is close enough to see that enlargement.
float3 MemoryPhotographicFacade(float3 colour, float3 ws, float2 uv, float2 imageSize)
{
    float distanceToEye = length(GetWorldSpaceViewDir(ws));
    if (distanceToEye >= 104 || min(imageSize.x,imageSize.y) <= 4) return colour;
    float3 x = ddx(ws), y = ddy(ws);
    float3 face = cross(x,y);
    float area2 = dot(face,face);
    if (area2 <= 1e-14) return colour;
    face *= rsqrt(area2);
    if (abs(face.y) >= .46) return colour;

    // Singular values of the triangle's UV mapping, in source texels / world metre.
    // Use the glTF sampler's transformed UV set. Atlas dimensions alone say
    // nothing about the few texels assigned to one particular building wall.
    float2 u = ddx(uv)*imageSize, v = ddy(uv)*imageSize;
    float texelArea = abs(u.x*v.y - u.y*v.x);
    float sum2 = (dot(y,y)*dot(u,u) + dot(x,x)*dot(v,v) - 2*dot(x,y)*dot(u,v))/area2;
    float product2 = texelArea*texelArea/area2;
    float major2 = max(1e-6,.5*(sum2 + sqrt(max(0,sum2*sum2-4*product2))));
    float minor = sqrt(product2/major2);
    if (minor >= 6.5) return colour;
    float stretch = sqrt(major2)/max(.001,minor);
    float undersampled = max(1-smoothstep(1.3,2.8,minor),smoothstep(1.30,2.00,stretch));
    float minTexelsPerPixel = texelArea/max(.001,max(length(u),length(v)));
    float repair = (1-smoothstep(3.5,6.5,minor))*undersampled *
        (1-smoothstep(.38,1.15,minTexelsPerPixel))*(1-smoothstep(48,104,distanceToEye)) *
        (1-smoothstep(.20,.46,abs(face.y)));
    if (repair < .002) return colour;

    // Project in the local east/up/north map frame so the pattern stays attached
    // to the measured plane as the balloon moves and Cesium shifts its origin.
    float3 site = ws - TransformObjectToWorld(float3(0,0,0));
    if (_MemoryGroundFrameEnabled > .5)
        site = (mul(_MemoryWorldToGroundUV,float4(ws,1)).xyz - float3(.5,0,.5))*float3(512,1,512);
    float2 normal = normalize(round(face.xz*24.0));
    if (normal.x < 0 || (normal.x==0 && normal.y<0)) normal=-normal;
    float2 along = float2(normal.y,-normal.x);
    float plane = floor(dot(site.xz,normal)*.12+.5);
    float tint = frac(plane*.618034 + normal.x*2.71+normal.y*.43);
    float2 grid = float2(dot(site.xz,along)/(2.05+1.25*tint),site.y/(3.28+.26*tint));
    float2 at = frac(grid);
    float2 aa = clamp(fwidth(grid),.002,.18);
    float2 edge = min(at,1-at);
    float jamb = lerp(.057,.16,smoothstep(.28,.72,tint));
    float horizontal = smoothstep(jamb-aa.x,jamb+aa.x,edge.x);
    float vertical = smoothstep(.18-aa.y,.18+aa.y,at.y)*(1-smoothstep(.86-aa.y,.86+aa.y,at.y));
    float aperture = horizontal*vertical;
    float mullion = 1-smoothstep(.009-aa.x,.009+aa.x,abs(at.x-.5));
    float lintel = 1-smoothstep(.02-aa.y,.02+aa.y,abs(at.y-.865));
    float sill = 1-smoothstep(.014-aa.y,.014+aa.y,abs(at.y-.167));
    float topShade = smoothstep(.70,.855,at.y);
    float transom = 1-smoothstep(.009-aa.y,.009+aa.y,abs(at.y-.69));
    float seam = 1-smoothstep(.006-aa.x,.006+aa.x,edge.x);
    float room = frac(sin(dot(floor(grid),float2(43.7,15.3)))*1931.1);

#ifndef UNITY_COLORSPACE_GAMMA
    float3 photo = sqrt(saturate(colour));
#else
    float3 photo = saturate(colour);
#endif
    // Painted lettering and coloured signs can remain identifiable even in a sparse atlas.
    float chroma = max(photo.r,max(photo.g,photo.b))-min(photo.r,min(photo.g,photo.b));
    repair *= 1-smoothstep(.20,.39,chroma);
    // Retain the source palette and broad lighting. Only the missing architectural
    // detail is illustrative; no words or signage are synthesized from a blurry patch.
    float3 plaster = lerp(float3(.65,.66,.65),photo,.42)*(1-.08*seam+.09*lintel+.14*sill*horizontal);
    float3 glass = lerp(float3(.28,.41,.47),photo*.78,.36);
    glass *= (.73+.32*room+.23*at.y)*(1-.18*topShade);
    float3 glazed = lerp(glass,plaster*.86,max(mullion,transom*step(.34,tint))*.84);
    float3 finish = lerp(plaster,glazed,aperture);
#ifndef UNITY_COLORSPACE_GAMMA
    finish *= finish;
#endif
    return lerp(colour,finish,repair*.94);
}
#endif
