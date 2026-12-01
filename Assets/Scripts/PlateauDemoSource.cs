using CesiumForUnity;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>検索地点に合わせ、全国の地形に重ねるPLATEAU建物データを選ぶ。</summary>
public class PlateauDemoSource : MonoBehaviour
{
    private const string NationwideBuildings =
        "https://api.plateauview.mlit.go.jp/datacatalog/3dtiles/all-bldg-maxlod3-latest/tileset.json";
    private const string ShibuyaBuildings =
        "https://api.plateauview.mlit.go.jp/datacatalog/3dtiles/13113-bldg-lod2-texture-2025/tileset.json";

    public PlaceSearchMover mover;
    public DemoFlowController flow;
    public Cesium3DTileset originalSurface;
    public Cesium3DTileset originalCity;
    public bool originalPreferNearbyGround;
    public bool placeholderCaptured;
    public string originalPlaceholder;
    public GameObject plateauRoot;
    public Cesium3DTileset terrain;
    public Cesium3DTileset buildings;
    public GameObject attribution;
    private GsiLocalBuildings localBuildings;
    private MappedGroundCover groundCover;
    private bool useDistricts;
    private double districtLongitude, districtLatitude;
    private string selectedDistrictUrl;
    private string failedDistrictUrl;
    private Coroutine refreshing;
    private bool catalogRefreshed;
    public bool HasLocalBuildings => localBuildings != null && localBuildings.IsVisible;
    public bool HasVisibleLocalBuildings(Camera camera, Plane[] frustum) =>
        localBuildings != null && localBuildings.HasVisibleBuildingIn(camera, frustum);
    public bool FootprintsReady => localBuildings != null && localBuildings.FootprintsReady;
    public bool HasMappedBuildings => localBuildings != null && localBuildings.HasMappedBuildings;
    internal bool TryGroundHeight(double longitude, double latitude, out double ellipsoidHeight)
    {
        ellipsoidHeight = 0;
        if (mover && mover.TryLocalFlightSurface(longitude, latitude, out ellipsoidHeight, out _, false)) return true;
        return localBuildings && localBuildings.TryGroundHeight(longitude, latitude, out ellipsoidHeight);
    }
    public bool IsAwaitingDetailAt(Vector3 position) => localBuildings != null && localBuildings.IsAwaitingDetailAt(position);
    public bool TryArrivalClearance(double longitude, double latitude, float heading, out float meters)
    {
        meters = 0;
        return localBuildings != null && localBuildings.TryArrivalClearance(longitude, latitude, heading, out meters);
    }
    public bool IsPlateau => plateauRoot != null && plateauRoot.activeSelf && mover != null && mover.surfaceTileset == terrain;

    private void OnEnable()
    {
        Cesium3DTileset.OnCesium3DTilesetLoadFailure += DistrictFailed;
        if (mover != null)
        {
            mover.OnSearchStarted += ClearLocalBuildings;
            mover.OnSearchFailed += ClearGroundCover;
        }
        var credit = attribution != null ? attribution.GetComponent<TMPro.TMP_Text>() : null;
        const string footprintCredit = "建物外形：国土地理院最適化ベクトルタイルを加工（高さ・外観は演出）";
        if (credit != null && !credit.text.Contains(footprintCredit)) credit.text += "\n" + footprintCredit;
        const string kyotoCredit = "京都駅周辺：国土交通省 PLATEAU 京都市（2025年度）・国土地理院 全国最新写真・配信地形を加工";
        if (credit != null && !credit.text.Contains(kyotoCredit)) credit.text += "\n" + kyotoCredit;
        const string coverCredit = "地表分類・補完建物外形：OpenFreeMap / © OpenMapTiles / © OpenStreetMap contributors (ODbL)";
        if (credit != null && !credit.text.Contains(coverCredit)) credit.text += "\n" + coverCredit;
    }
    private void ClearLocalBuildings(string message)
    {
        if (localBuildings != null) localBuildings.Clear();
        ClearGroundCover(message);
    }
    private void ClearGroundCover(string _)
    {
        if (groundCover == null) return;
        groundCover.gameObject.SetActive(false);
        Destroy(groundCover.gameObject);
        groundCover = null;
    }
    private void OnDisable()
    {
        Cesium3DTileset.OnCesium3DTilesetLoadFailure -= DistrictFailed;
        if (refreshing != null) StopCoroutine(refreshing);
        refreshing = null;
        useDistricts = false;
        if (mover != null)
        {
            mover.OnSearchStarted -= ClearLocalBuildings;
            mover.OnSearchFailed -= ClearGroundCover;
        }
        ClearLocalBuildings(null);
    }

    public void SelectDestination(double longitude, double latitude, bool reserveKobeFront = false, bool localKyoto = false)
    {
        if (!IsPlateau || buildings == null) return;
        useDistricts = !localKyoto && !Contains(longitude, latitude);
        failedDistrictUrl = null;
        districtLongitude = longitude;
        districtLatitude = latitude;
        if (useDistricts)
        {
            SelectDistricts();
            if (!catalogRefreshed && refreshing == null) refreshing = StartCoroutine(RefreshDistricts());
        }
        else
        {
            selectedDistrictUrl = null;
            string url = localKyoto ? new System.Uri(System.IO.Path.Combine(Application.streamingAssetsPath,
                "MemoryDoorKyoto/Surroundings.json")).AbsoluteUri : ShibuyaBuildings;
            if (buildings.url != url) buildings.url = url;
        }
        if (localBuildings == null) localBuildings = gameObject.AddComponent<GsiLocalBuildings>();
        localBuildings.Load(this, longitude, latitude, reserveKobeFront);
    }

    private void SelectDistricts()
    {
        selectedDistrictUrl = PlateauDistrictCatalog.Near(districtLongitude, districtLatitude, NationwideBuildings);
        if (selectedDistrictUrl == failedDistrictUrl) selectedDistrictUrl = NationwideBuildings;
        if (buildings.url != selectedDistrictUrl) buildings.url = selectedDistrictUrl;
    }

    private IEnumerator RefreshDistricts()
    {
        // Start immediately with the bundled ministry index, then use the current edition
        // if a dataset was republished. No network wait is added to destination search.
        using (var request = UnityWebRequest.Get(NationwideBuildings))
        {
            request.timeout = 8;
            yield return request.SendWebRequest();
            if (request.result == UnityWebRequest.Result.Success && PlateauDistrictCatalog.Read(request.downloadHandler.text))
            {
                catalogRefreshed = true;
                if (useDistricts && buildings) SelectDistricts();
            }
        }
        refreshing = null;
    }

    private void DistrictFailed(Cesium3DTilesetLoadFailureDetails failure)
    {
        if (useDistricts && buildings && failure.tileset == buildings && buildings.url == selectedDistrictUrl &&
            selectedDistrictUrl != NationwideBuildings)
            StartCoroutine(FallbackDistrict(selectedDistrictUrl));
    }
    private IEnumerator FallbackDistrict(string failed)
    {
        // The native load-failure notification runs during a tileset update.
        yield return null;
        if (useDistricts && buildings && buildings.url == failed)
        {
            failedDistrictUrl = failed;
            selectedDistrictUrl = NationwideBuildings;
            buildings.url = NationwideBuildings;
        }
    }

    internal void LoadGroundAtViewpoint(double longitude, double latitude)
    {
        ClearGroundCover(null);
        if (IsPlateau && localBuildings != null) localBuildings.Refocus(longitude, latitude);
        if (IsPlateau && terrain) groundCover = MappedGroundCover.Load(this, longitude, latitude);
    }

    // 渋谷の既存展示モデルを優先する範囲。全国検索の対象範囲とは独立。
    public bool Contains(double longitude, double latitude)
    {
        double north = (latitude - 35.6595) * 111320;
        double east = (longitude - 139.7005) * 90450;
        return north * north + east * east <= 750 * 750;
    }
}
