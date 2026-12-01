using CesiumForUnity;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Rain or snow around the street or balloon, and occasional lightning in the distant sky.</summary>
[DefaultExecutionOrder(120), DisallowMultipleComponent]
public sealed class MemoryPrecipitationEffect : MonoBehaviour
{
    const float FlashSeconds = .85f;
    static readonly int Flash = Shader.PropertyToID("_MemoryLightningFlash");
    static readonly int RainOffset = Shader.PropertyToID("_RainOffset");
    static readonly int RainDensity = Shader.PropertyToID("_RainDensity");
    static readonly int Snowfall = Shader.PropertyToID("_MemorySeasonSnowfall");
    static readonly int Shelter = Shader.PropertyToID("_ShelterRadius");

    readonly System.Random random = new System.Random(7451);
    readonly LineRenderer[] bolts = new LineRenderer[3];
    TrackedDoorPortal portal;
    Transform site, field, snow, strike;
    CesiumGlobeAnchor siteAnchor;
    Mesh drops;
    Material rainMaterial, snowMaterial, boltMaterial;
    float amount, clock, nextStrike, strikeStart;
    bool thunder, inside, showingFlash;

    public void SetWeather(TrackedDoorPortal owner, float rainAmount, bool lightning)
    {
        if (portal != owner) Hide();
        portal = owner;
        amount = Mathf.Clamp01(rainAmount);
        if (lightning != thunder) ResetLightning();
        thunder = lightning;
        if (rainMaterial) rainMaterial.SetFloat(RainDensity, amount);
        if (field) field.gameObject.SetActive(amount > 0);
        if (amount <= 0 && !thunder && Shader.GetGlobalFloat(Snowfall) <= 0) Hide();
    }

    void LateUpdate()
    {
        float flakes=Mathf.Clamp01(Shader.GetGlobalFloat(Snowfall));
        if (!portal || !portal.isActiveAndEnabled || !portal.CityReady || (amount <= 0 && flakes <= 0 && !thunder))
        {
            if (site && site.gameObject.activeSelf) Hide();
            return;
        }
        Camera view = !portal.IsDesktopMode && portal.IsInsideMemory ? portal.headCamera : portal.cityCamera;
        if (!view || !portal.cityCamera) return;
        if (!site && !Build()) return;
        if (!site.gameObject.activeSelf)
        {
            site.gameObject.SetActive(true);
            site.SetPositionAndRotation(view.transform.position, Quaternion.identity);
            if (siteAnchor) siteAnchor.Sync();
            clock = 0;
            ResetLightning();
            field.gameObject.SetActive(amount > 0);
            rainMaterial.SetFloat(RainDensity, amount);
            inside = portal.IsInsideMemory;
        }
        // The anchored site keeps the rain and a lit bolt in the same geographical
        // location when Cesium shifts the floating origin during a balloon ride.
        clock += Time.unscaledDeltaTime;
        Vector3 observer = site.InverseTransformPoint(view.transform.position);
        if (snow.gameObject.activeSelf != (flakes>0)) snow.gameObject.SetActive(flakes>0);
        if (amount > 0 || flakes > 0)
        {
            var offset = new Vector4(observer.x, observer.y, observer.z, clock);
            bool inBasket = portal.BalloonRide && portal.BalloonRide.IsBoarded;
            float shelter = inBasket ? 2.15f : .8f;
            if (amount>0)
            {
                field.localPosition=observer;
                rainMaterial.SetVector(RainOffset,offset);
                rainMaterial.SetFloat(Shelter,shelter);
            }
            if (flakes>0)
            {
                snow.localPosition=observer;
                snowMaterial.SetVector(RainOffset,offset);
                snowMaterial.SetFloat(Shelter,shelter);
            }
        }
        if (thunder)
        {
            if (portal.IsInsideMemory != inside) ResetLightning();
            if (!showingFlash && clock >= nextStrike) BeginStrike(view.transform);
            if (showingFlash)
            {
                float age = clock - strikeStart;
                float intensity = Mathf.SmoothStep(0, 1, age / .16f) *
                                  (1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.16f, FlashSeconds, age)));
                Shader.SetGlobalFloat(Flash, intensity);
                if (age >= FlashSeconds)
                {
                    showingFlash = false;
                    strike.gameObject.SetActive(false);
                }
            }
        }
        inside = portal.IsInsideMemory;
    }

    bool Build()
    {
        var shader = Resources.Load<Shader>("MemoryDoorJapan/WeatherStrokes");
        if (!shader)
        {
            Debug.LogError("街の雨・雪・雷のシェーダーを読み込めませんでした。", this);
            enabled = false;
            return false;
        }
        site = new GameObject("目的地の天候").transform;
        var geo = portal.cityCamera.GetComponentInParent<CesiumGeoreference>();
        site.SetParent(geo ? geo.transform : transform, false);
        if (geo)
        {
            siteAnchor = site.gameObject.AddComponent<CesiumGlobeAnchor>();
            siteAnchor.adjustOrientationForGlobeWhenMoving = false;
        }
        rainMaterial = new Material(shader) { name = "街の雨粒" };
        snowMaterial = new Material(shader) { name = "街の雪片" };
        snowMaterial.EnableKeyword("_FALLING_SNOW");
        boltMaterial = new Material(shader) { name = "稲妻の光" };
        boltMaterial.EnableKeyword("_DISTANT_LIGHTNING");
        field = new GameObject("街の雨", typeof(MeshFilter), typeof(MeshRenderer)).transform;
        field.SetParent(site, false);
        drops = MakeDrops();
        field.GetComponent<MeshFilter>().sharedMesh = drops;
        var rain = field.GetComponent<MeshRenderer>();
        rain.sharedMaterial = rainMaterial;
        SetUnlit(rain);
        snow = new GameObject("街の降雪",typeof(MeshFilter),typeof(MeshRenderer)).transform;
        snow.SetParent(site,false);
        snow.GetComponent<MeshFilter>().sharedMesh=drops;
        var flurries=snow.GetComponent<MeshRenderer>();
        flurries.sharedMaterial=snowMaterial;
        SetUnlit(flurries);
        strike = new GameObject("遠雷").transform;
        strike.SetParent(site, false);
        for (int i = 0; i < bolts.Length; i++)
        {
            var line = new GameObject(i == 0 ? "稲妻" : "稲妻の枝").AddComponent<LineRenderer>();
            line.transform.SetParent(strike, false);
            line.useWorldSpace = false;
            line.sharedMaterial = boltMaterial;
            line.textureMode = LineTextureMode.Stretch;
            line.startWidth = i == 0 ? 2.1f : 1.15f;
            line.endWidth = i == 0 ? .85f : .18f;
            line.startColor = Color.white;
            line.endColor = new Color(1, 1, 1, i == 0 ? .72f : .18f);
            line.numCornerVertices = 2;
            SetUnlit(line);
            bolts[i] = line;
        }
        strike.gameObject.SetActive(false);
        site.gameObject.SetActive(false);
        return true;
    }

    static void SetUnlit(Renderer renderer)
    {
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    static Mesh MakeDrops()
    {
        // Each set of four vertices shares one drop seed. Its corners are expanded
        // on the GPU. This keeps a downpour to one small transparent draw per view.
        const int count = 1840;
        var seeds = new System.Random(4987);
        var points = new Vector3[count * 4];
        var uv = new Vector2[points.Length];
        var colors = new Color32[points.Length];
        var triangles = new int[count * 6];
        for (int i = 0; i < count; i++)
        {
            var center = new Vector3((float)seeds.NextDouble(), (float)seeds.NextDouble(), (float)seeds.NextDouble());
            var color = new Color32((byte)seeds.Next(256), (byte)seeds.Next(256), (byte)seeds.Next(256), 255);
            int v = i * 4;
            for (int j = 0; j < 4; j++)
            {
                points[v + j] = center;
                colors[v + j] = color;
            }
            uv[v] = Vector2.zero; uv[v + 1] = Vector2.right; uv[v + 2] = Vector2.one; uv[v + 3] = Vector2.up;
            int t = i * 6;
            triangles[t] = v; triangles[t + 1] = v + 1; triangles[t + 2] = v + 2;
            triangles[t + 3] = v; triangles[t + 4] = v + 2; triangles[t + 5] = v + 3;
        }
        var mesh = new Mesh { name = "雨粒・雪片の分布", vertices = points, colors32 = colors, uv = uv, triangles = triangles };
        mesh.bounds = new Bounds(Vector3.zero, new Vector3(25, 17, 25));
        mesh.UploadMeshData(true);
        return mesh;
    }

    void BeginStrike(Transform eye)
    {
        Vector3 forward = Vector3.ProjectOnPlane(eye.forward, Vector3.up);
        if (forward.sqrMagnitude < .001f) forward = Vector3.forward;
        forward = Quaternion.AngleAxis(Range(-24, 24), Vector3.up) * forward.normalized;
        strike.SetPositionAndRotation(eye.position + forward * 165, Quaternion.LookRotation(forward));
        var path = new Vector3[12];
        path[0] = new Vector3(Range(-10, 10), 108, 0);
        for (int i = 1; i < path.Length; i++)
            path[i] = path[i - 1] + new Vector3(Range(-7, 5), -Range(6.5f, 10), Range(-3, 3));
        bolts[0].positionCount = path.Length;
        bolts[0].SetPositions(path);
        for (int i = 1; i < bolts.Length; i++)
        {
            Vector3 point = path[i == 1 ? 3 : 6];
            var line = bolts[i];
            line.positionCount = 5;
            line.SetPosition(0, point);
            for (int j = 1; j < line.positionCount; j++)
            {
                point += new Vector3((i == 1 ? -1 : 1) * Range(2, 7), -Range(3, 7), Range(-2, 2));
                line.SetPosition(j, point);
            }
        }
        strike.gameObject.SetActive(true);
        showingFlash = true;
        strikeStart = clock;
        nextStrike = clock + Range(11, 19);
    }

    float Range(float low, float high) => Mathf.Lerp(low, high, (float)random.NextDouble());

    void ResetLightning()
    {
        Shader.SetGlobalFloat(Flash, 0);
        if (strike) strike.gameObject.SetActive(false);
        showingFlash = false;
        nextStrike = clock + 1.8f;
    }

    void Hide()
    {
        if (site) site.gameObject.SetActive(false);
        ResetLightning();
    }

    void OnDisable() => Hide();

    void OnDestroy()
    {
        if (site) Destroy(site.gameObject);
        if (drops) Destroy(drops);
        if (rainMaterial) Destroy(rainMaterial);
        if (snowMaterial) Destroy(snowMaterial);
        if (boltMaterial) Destroy(boltMaterial);
    }
}
