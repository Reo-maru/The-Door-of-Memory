#ifndef MEMORY_DOOR_SNOW_INCLUDED
#define MEMORY_DOOR_SNOW_INCLUDED

float _MemorySeasonSnowCover;

// Exposure is supplied by mapped land use or the sky-facing side of a roof.
// Low snow leaves broken patches, deep snow still retains a little of the source texture.
float MemorySnowAmount(float exposure, float2 metres)
{
    if (_MemorySeasonSnowCover <= 0 || exposure <= 0) return 0;
    float drifts = sin(metres.x*.32 + sin(metres.y*.23)*1.8)
                 * cos(metres.y*.41 + metres.x*.11);
    float threshold = .10 + .20 * (.5 + .5 * drifts);
    return exposure * .91 * smoothstep(threshold, threshold + .50, _MemorySeasonSnowCover);
}

float3 MemorySnowPigment(float3 source, float amount)
{
    float value = saturate(dot(source, float3(.22,.64,.14)));
    #ifdef UNITY_COLORSPACE_GAMMA
    float3 snow = float3(.85,.90,.96) * (.73 + .27 * value);
    #else
    float3 snow = float3(.70,.79,.91) * (.56 + .44 * sqrt(value));
    #endif
    return lerp(source,snow,amount);
}
#endif
