using System.Text.RegularExpressions;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class MemoryWeatherController : MonoBehaviour
{
    public TrackedDoorPortal portal;
    [SerializeField, Tooltip("語られた季節に合わせて、地図から生成した樹木と草の色を変えます。")]
    bool colorFoliageFromMemory = true;
    [SerializeField, Tooltip("行き先と記憶から積雪・桜・夏の日差しを決定します。")]
    bool regionalSeasons = true;
    public MemoryWeather Current { get; private set; }
    public string SceneLabel { get; private set; } = "晴れ";
    static readonly int Rain = Shader.PropertyToID("_MemoryRainAmount");
    static readonly int Cover = Shader.PropertyToID("_MemoryCloudCover");
    static readonly int VegetationSeason = Shader.PropertyToID("_MemoryVegetationSeason");
    static readonly int SnowCover = Shader.PropertyToID("_MemorySeasonSnowCover");
    static readonly int Snowfall = Shader.PropertyToID("_MemorySeasonSnowfall");
    static readonly int Blossom = Shader.PropertyToID("_MemorySeasonBlossom");
    static readonly int BlossomPink = Shader.PropertyToID("_MemorySeasonBlossomPink");
    static readonly Regex ChangeRequest = new Regex("にして|変え[てる]|戻して|降らせて|降ってほしい|止めて|やめて|止ませて|咲かせて|見たい|ください|お願い");
    MemoryPrecipitationEffect precipitation;
    MemoryEffectController lighting;
    PlaceSearchMover mover;
    MemorySeasonClimate climate;
    string memory = "", snowInstruction = "";
    bool hasPlace, clearSkyOverride;
    float fallingSnow;
    float cloudCover, rainAmount;

    void Awake()
    {
        lighting = GetComponent<MemoryEffectController>();
        if (!TryGetComponent(out precipitation)) precipitation = gameObject.AddComponent<MemoryPrecipitationEffect>();
    }

    void OnEnable()
    {
        if (portal) portal.VisitorFinished += Clear;
        mover = portal ? portal.mover : null;
        if (mover)
        {
            mover.OnSearchStarted += ForgetPlace;
            mover.OnPlaceFound += PlaceFound;
            mover.OnMoveCompleted += ApplyScenery;
            mover.OnSearchFailed += ForgetPlace;
        }
        Clear();
    }

    public void ApplyMemory(string text)
    {
        memory = text ?? "";
        snowInstruction = "";
        clearSkyOverride = false;
        MemoryWeather.TryRead(memory, default, out var next);
        Set(next);
        ApplyScenery();
    }

    public bool TryChange(string request)
    {
        if (string.IsNullOrWhiteSpace(request)) return false;
        var season = MemoryFoliage.Read(request);
        bool snow = MemorySeasonClimate.HasSnowInstruction(request);
        bool seasonal = regionalSeasons && (season != MemoryFoliageSeason.Unspecified || snow) &&
            !JapanPlaceSearch.LooksLikeQuestion(request) && (ChangeRequest.IsMatch(request) || request.Trim().Length <= 4);
        if (seasonal)
        {
            if (!snow || MemoryFoliage.HasTimeOfYear(request))
            {
                memory = request;
                snowInstruction = "";
            }
            else snowInstruction = snowInstruction.Length == 0 ? request : snowInstruction + "、" + request;
            clearSkyOverride = false;
        }
        bool weather = MemoryWeather.TryRead(request, seasonal ? default : Current, out var next);
        if (!seasonal && !weather) return false;
        if (lighting) lighting.ApplyTimeFromMemory(request);
        if (!seasonal && weather && next.CloudCover == 0f && Regex.IsMatch(request, "晴|はれ|青空|快晴")) clearSkyOverride = true;
        Set(next);
        ApplyScenery();
        return true;
    }

    void PlaceFound(string _)
    {
        hasPlace = true;
        ApplyScenery();
    }

    void ForgetPlace(string _)
    {
        hasPlace = false;
        ApplyScenery();
    }

    void ApplyScenery()
    {
        string description = snowInstruction.Length == 0 ? memory : memory + "、" + snowInstruction;
        var season = MemoryFoliage.Read(description);
        climate = default;
        if (regionalSeasons && hasPlace && mover && mover.TryGetDestinationCoordinates(out double lat, out double lon))
            climate = MemorySeasonClimate.Evaluate(description, lat, lon, mover.DestinationGroundHeight);
        if (climate.Season != MemoryFoliageSeason.Unspecified) season = climate.Season;
        fallingSnow = clearSkyOverride || Current.RainAmount > 0f || Current.Thunder ? 0f : climate.Snowfall;
        Shader.SetGlobalFloat(VegetationSeason, colorFoliageFromMemory ? (float)season : 0f);
        Shader.SetGlobalFloat(SnowCover, climate.SnowCover);
        Shader.SetGlobalFloat(Snowfall, fallingSnow);
        Shader.SetGlobalFloat(Blossom, climate.Blossoms);
        Shader.SetGlobalFloat(BlossomPink, climate.BlossomPink);
        var seasonLabel = season == MemoryFoliageSeason.Spring ? "春" : season == MemoryFoliageSeason.Summer ? "夏" :
            season == MemoryFoliageSeason.Autumn ? "秋" : season == MemoryFoliageSeason.Winter ? "冬" : "";
        string sky = fallingSnow > .05f ? "雪" : Current.Label;
        SceneLabel = (seasonLabel.Length > 0 ? seasonLabel + "・" : "") + sky;
    }

    void Set(MemoryWeather next)
    {
        Current = next;
        if (precipitation) precipitation.SetWeather(portal, next.RainAmount, next.Thunder);
    }

    void Update()
    {
        float cloudTarget = Mathf.Max(Current.CloudCover, fallingSnow * .78f);
        if (cloudCover != cloudTarget || rainAmount != Current.RainAmount)
        {
            float step = Time.unscaledDeltaTime * .6f;
            cloudCover = Mathf.MoveTowards(cloudCover, cloudTarget, step);
            rainAmount = Mathf.MoveTowards(rainAmount, Current.RainAmount, step);
            Shader.SetGlobalFloat(Cover, cloudCover);
            Shader.SetGlobalFloat(Rain, rainAmount);
        }
        bool showingCity = portal && (portal.IsInsideMemory || (portal.IsDesktopMode ? portal.CityReady : portal.CanShowPortal));
        if (lighting)
        {
            lighting.SetWeatherCloudCover(showingCity ? cloudCover : 0);
            lighting.SetSeasonalSun(showingCity ? climate.SummerSun : 0, climate.SunElevation);
        }
    }

    void Clear()
    {
        Set(default);
        memory = snowInstruction = "";
        hasPlace = clearSkyOverride = false;
        ApplyScenery();
        cloudCover = rainAmount = 0;
        Shader.SetGlobalFloat(Cover, 0);
        Shader.SetGlobalFloat(Rain, 0);
        if (lighting) { lighting.SetWeatherCloudCover(0); lighting.SetSeasonalSun(0, 0); }
    }

    void OnDisable()
    {
        if (portal) portal.VisitorFinished -= Clear;
        if (mover)
        {
            mover.OnSearchStarted -= ForgetPlace;
            mover.OnPlaceFound -= PlaceFound;
            mover.OnMoveCompleted -= ApplyScenery;
            mover.OnSearchFailed -= ForgetPlace;
        }
        Clear();
    }
}
