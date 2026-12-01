using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using CesiumForUnity;
using TMPro;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Networking;

public class PlaceSearchMover : MonoBehaviour
{
    [Header("Google Places API")]
    [SerializeField]
    private string apiKey;

    [Header("UI")]
    public TMP_InputField placeInput;
    public TMP_Text statusText;

    [Header("Cesium")]
    public CesiumFlyToController flyToController;

    // 高さ照会用。PLATEAUでは建物ではなく地形を接続します。
    public Cesium3DTileset surfaceTileset;
    public PlateauDemoSource plateauSource;
    public MemoryWorldLoader worldLoader;

    [Header("移動設定")]

    [Tooltip("取得した表面からの目線の高さ（メートル）")]
    public double heightOffset = 1.65;

    // 既存シーンとの互換性のため保持。高さ不明時は移動しないため使用しません。
    [HideInInspector] public double fallbackHeight = 200.0;
    public float yawAtDestination = 0.0f;
    public float pitchAtDestination = 0.0f;

    [Header("地上に近い着地点")]
    [Tooltip("検索地点と周囲16点から低い表面を選び、屋上への着地を減らします。道路判定ではありません。")]
    public bool preferNearbyGround = true;
    [Range(10f, 80f)] public float groundSearchRadius = 40f;
    [Min(5f)] public float heightQueryTimeout = 30f;

    // 案内UIは通知を購読するだけで、既存SearchButtonの接続は維持します。
    public event Action<string> OnSearchStarted;
    public event Action<string> OnPlaceFound;
    public event Action OnMoveStarted;
    public event Action OnMoveCompleted;
    public event Action<string> OnSearchFailed;
    public bool IsSearching => searching;
    public string DestinationName { get; private set; }
    public string DestinationArea { get; private set; }
    public bool IsNaturalDestination { get; private set; }
    public bool IsStationDestination { get; private set; }
    public bool IsWaterfallDestination { get; private set; }
    public bool IsMunicipalityDestination { get; private set; }
    public float ArrivalBalloonHeight { get; private set; }
    public double DestinationGroundHeight { get; private set; } = double.NaN;
    public GameObject DestinationLandmark => destinationLandmark;
    public Transform StationBuildingView => kyoto != null ? kyoto.StationBuilding : destinationLandmark != null ? destinationLandmark.transform : null;
    public bool HasLocalDestinationGround => kyoto != null;
    public bool TryLocalFlightSurface(double longitude, double latitude, out double ground, out double roof, bool basket = true)
    {
        ground = 0; roof = double.NegativeInfinity;
        return kyoto != null && kyoto.Sample(longitude, latitude, out ground, out roof, basket);
    }
    public bool HasSurveyedBuildingsNearby { get; private set; }

    private bool searching;
    private Location resolvedLocation;
    private GameObject destinationLandmark;
    private KyotoStationScenery kyoto;

    public bool TryGetDestinationCoordinates(out double latitude, out double longitude)
    {
        latitude = resolvedLocation?.latitude ?? 0;
        longitude = resolvedLocation?.longitude ?? 0;
        return resolvedLocation != null;
    }

    public void SearchAndMove()
    {
        if (searching)
        {
            SetStatus("移動先を準備中です。少しお待ちください");
            return;
        }
        if (placeInput == null || flyToController == null || !flyToController.isActiveAndEnabled ||
            (worldLoader == null && (surfaceTileset == null || !surfaceTileset.isActiveAndEnabled)))
        {
            SetStatus("場所入力・移動カメラ・街のTilesetの設定を確認してください");
            return;
        }
        string query = placeInput.text.Trim();
        if (string.IsNullOrEmpty(query))
        {
            SetStatus("場所を入力してください");
            return;
        }
        StartCoroutine(SearchPlace(query));
    }

    private IEnumerator SearchPlace(string query)
    {
        searching = true;
        resolvedLocation = null;
        DestinationName = DestinationArea = null;
        IsNaturalDestination = false;
        IsStationDestination = false;
        IsWaterfallDestination = IsMunicipalityDestination = false;
        ArrivalBalloonHeight = 0f;
        DestinationGroundHeight = double.NaN;
        HasSurveyedBuildingsNearby = false;
        ClearDestinationLandmark();
        Notify(OnSearchStarted, query);
        try
        {
            if (worldLoader != null && !worldLoader.IsReady)
            {
                SetStatus("街シーンを準備しています...");
                worldLoader.RequestLoad();
                float sceneDeadline = Time.realtimeSinceStartup + 60;
                while (worldLoader.IsLoading && Time.realtimeSinceStartup < sceneDeadline) yield return null;
                if (!worldLoader.IsReady)
                { Fail(worldLoader.IsLoading ? "街シーンの準備に時間がかかっています。少し待って再試行してください" : worldLoader.Status); yield break; }
            }
            if (surfaceTileset == null || !surfaceTileset.isActiveAndEnabled)
            { Fail("街の地形データの接続を確認してください"); yield break; }
            SetStatus("場所を検索中...");
            PlaceResult place = null;
            if (plateauSource != null && plateauSource.IsPlateau)
            {
                yield return JapanPlaceSearch.Find(query, match => place = new PlaceResult {
                    displayName = new DisplayName { text = match.Name }, formattedAddress = match.Area,
                    location = new Location { longitude = match.Longitude, latitude = match.Latitude },
                    japanPlace = match
                }, Fail);
            }
            else
            {
                yield return SearchGoogle(query, result => place = result);
            }
            if (place == null) yield break;
            string placeName = place.displayName != null ? place.displayName.text : query;
            resolvedLocation = place.location;
            DestinationName = placeName;
            DestinationArea = place.formattedAddress;
            IsNaturalDestination = place.japanPlace != null &&
                (place.japanPlace.IsWaterfall || place.japanPlace.ScenicViews != null);
            IsStationDestination = place.japanPlace != null && place.japanPlace.Name.EndsWith("駅", StringComparison.Ordinal);
            IsWaterfallDestination = place.japanPlace != null && place.japanPlace.IsWaterfall;
            IsMunicipalityDestination = place.japanPlace != null && place.japanPlace.IsMunicipality;
            Notify(OnPlaceFound, placeName);
            SetStatus(placeName + "\n目的地を見渡せる位置を確認中...");
            List<JapanArrivalView.View> views = null;
            Task<CesiumSampleHeightResult> roofProbe = null;
            double3[] candidates;
            bool showKobe = JapanArrivalView.IsKobeStation(place.japanPlace);
            bool showKanazawa = place.japanPlace?.Name == "金沢駅" && place.japanPlace.Prefecture == "石川県";
            bool showTakamatsu = place.japanPlace?.Name == "高松駅" && place.japanPlace.Prefecture == "香川県";
            bool addLandmark = showKobe || showKanazawa || showTakamatsu;
            bool showWaterfall = place.japanPlace?.Waterfall != null;
            if (place.japanPlace != null)
            {
                if (KyotoStationScenery.Matches(place.japanPlace))
                {
                    kyoto = KyotoStationScenery.Place(plateauSource.plateauRoot.transform);
                    if (kyoto != null) destinationLandmark = kyoto.gameObject;
                }
                plateauSource.SelectDestination(place.location.longitude, place.location.latitude, showKobe, kyoto != null);
                views = new List<JapanArrivalView.View>();
                yield return JapanArrivalView.Find(place.japanPlace, views, plateauSource);
                if (views.Count == 0)
                {
                    Fail("駅前の道路データを取得できませんでした。同じ駅で再試行してください");
                    yield break;
                }
                int landmarkSamples = showWaterfall ? WaterfallLandmark.SampleCount : addLandmark ? 1 : 0;
                candidates = new double3[views.Count * JapanArrivalView.SamplesPerView + landmarkSamples];
                for (int i = 0; i < views.Count; i++)
                    JapanArrivalView.AddSamples(candidates, i * JapanArrivalView.SamplesPerView, views[i]);
                if (showWaterfall)
                    WaterfallLandmark.AddSamples(candidates, candidates.Length - WaterfallLandmark.SampleCount, place.japanPlace);
                else if (addLandmark)
                    candidates[candidates.Length - 1] = new double3(showKanazawa ? KanazawaStationGate.Location : views[0].Target, 0);
                if (kyoto == null && plateauSource.buildings != null && plateauSource.buildings.isActiveAndEnabled)
                    roofProbe = plateauSource.buildings.SampleHeightMostDetailed(candidates);
            }
            else candidates = BuildGroundCandidates(place.location.longitude, place.location.latitude);
            var pendingHeight = kyoto != null ? Task.FromResult(kyoto.Sample(candidates, false)) :
                surfaceTileset.SampleHeightMostDetailed(candidates);
            float deadline = Time.realtimeSinceStartup + heightQueryTimeout;
            float roofDeadline = Time.realtimeSinceStartup + Mathf.Min(15f, heightQueryTimeout);
            while (!pendingHeight.IsCompleted && Time.realtimeSinceStartup < deadline)
                yield return null;
            if (!pendingHeight.IsCompleted)
            {
                // 照会自体はキャンセルできませんが、案内や検索コルーチンは無期限に待ちません。
                Fail("地面の読み込みがタイムアウトしました。通信を確認して再試行してください");
                yield break;
            }
            if (pendingHeight.IsFaulted || pendingHeight.IsCanceled)
            {
                Fail("地面の高さを確認できませんでした。現在位置を維持します");
                yield break;
            }
            var heights = pendingHeight.Result;
            while (kyoto == null && views != null && Time.realtimeSinceStartup < roofDeadline &&
                (!plateauSource.FootprintsReady || (roofProbe != null && !roofProbe.IsCompleted))) yield return null;
            var roofs = kyoto != null ? kyoto.Sample(candidates,true) :
                roofProbe != null && roofProbe.Status == TaskStatus.RanToCompletion ? roofProbe.Result : null;
            int selected = views == null ? SelectGroundCandidate(heights) : JapanArrivalView.Select(views, heights, roofs, plateauSource);
            if (selected < 0)
            {
                Fail("この場所で見通しのある地上位置を確認できませんでした。近くの入口や広場の名前でお試しください");
                yield break;
            }
            int eye = views == null ? selected : selected * JapanArrivalView.SamplesPerView;
            if (roofs != null && views != null && !IsNaturalDestination)
            {
                // Reuse this approach's height samples, including the facade across the street.
                for (int i = eye; i < eye + JapanArrivalView.SamplesPerView; i++)
                {
                    if (roofs.sampleSuccess[i] && heights.sampleSuccess[i] &&
                        roofs.longitudeLatitudeHeightPositions[i].z > heights.longitudeLatitudeHeightPositions[i].z + 3)
                    {
                        HasSurveyedBuildingsNearby = true;
                        break;
                    }
                }
            }
            double3 destination = heights.longitudeLatitudeHeightPositions[eye];
            if (views != null) plateauSource.LoadGroundAtViewpoint(destination.x, destination.y);
            double surfaceHeight = destination.z;
            DestinationGroundHeight = surfaceHeight;
            destination.z += Math.Max(0.5, heightOffset);
            ArrivalBalloonHeight = views == null ? 0f : views[selected].BalloonHeight;
            destination.z += ArrivalBalloonHeight;
            float heading = views == null ? yawAtDestination : views[selected].Heading;
            float pitch = views == null ? pitchAtDestination : JapanArrivalView.CameraPitch(place.japanPlace);
            if (showWaterfall)
                pitch = WaterfallCameraPitch(place.japanPlace.Waterfall, heights,
                    candidates.Length - WaterfallLandmark.SampleCount, destination, pitch);
            bool flightFinished = false;
            bool interrupted = false;
            CesiumFlyToController.CompletedFlightDelegate complete = () => flightFinished = true;
            CesiumFlyToController.InterruptedFlightDelegate interrupt = () => { interrupted = true; flightFinished = true; };
            flyToController.OnFlightComplete += complete;
            flyToController.OnFlightInterrupted += interrupt;
            try
            {
                Notify(OnMoveStarted);
                SetStatus(placeName + "\n目線の高さへ移動中...");
                flyToController.FlyToLocationLongitudeLatitudeHeight(destination,
                    heading, pitch, false);
                float flightDeadline = Time.realtimeSinceStartup + (float)flyToController.flyToDuration + 10f;
                while (!flightFinished && Time.realtimeSinceStartup < flightDeadline) yield return null;
                if (!flightFinished || interrupted)
                    Fail("移動が完了しませんでした。もう一度検索してください");
                else
                {
                    if (showWaterfall)
                    {
                        destinationLandmark = WaterfallLandmark.Place(plateauSource.plateauRoot.transform,
                            place.japanPlace, heights, candidates.Length - WaterfallLandmark.SampleCount, destination);
                        if (destinationLandmark == null)
                        {
                            Fail("滝の描画に必要な地形または水流のデータを読み込めませんでした。再試行してください");
                            yield break;
                        }
                    }
                    else if (addLandmark)
                    {
                        int entrance = candidates.Length - 1;
                        double height = heights.sampleSuccess[entrance] ? heights.longitudeLatitudeHeightPositions[entrance].z : surfaceHeight;
                        var world = plateauSource.plateauRoot.transform;
                        if (showKobe) destinationLandmark = KobeStationFront.Place(world, surfaceTileset, height);
                        else if (showKanazawa) destinationLandmark = KanazawaStationGate.Place(world, height);
                        else destinationLandmark = TakamatsuStationFront.Place(world, height);
                    }
                    string viewNote = views == null ? (selected > 0 ? "\n近くの低い表面へ移動しました" : "") : "\n" + views[selected].Description;
                    SetStatus(placeName + "\n" + place.formattedAddress + viewNote);
                    Notify(OnMoveCompleted);
                    var anchor = flyToController.GetComponentInParent<CesiumGlobeAnchor>();
                    if (anchor != null)
                        Debug.Log($"[MemoryDemo] {placeName} 到着 {destination.y:F7}, {destination.x:F7} / 方位 {heading:F1}° / 目線高さ {anchor.longitudeLatitudeHeight.z - surfaceHeight:F2}m / 候補 {selected}{viewNote}", this);
                }
            }
            finally
            {
                if (flyToController != null)
                {
                    flyToController.OnFlightComplete -= complete;
                    flyToController.OnFlightInterrupted -= interrupt;
                }
            }
        }
        finally { searching = false; }
    }

    // The desktop and portal preview camera frame the drop. The visitor's tracked head keeps its own pitch.
    private static float WaterfallCameraPitch(JapanWaterfallSite site, CesiumSampleHeightResult terrain,
        int lipIndex, double3 eye, float fallback)
    {
        int toeIndex = lipIndex + 1;
        if (!terrain.sampleSuccess[toeIndex]) return fallback;
        var toe = terrain.longitudeLatitudeHeightPositions[toeIndex];
        var lip = terrain.longitudeLatitudeHeightPositions[lipIndex];
        if (!math.isfinite(toe.z)) return fallback;
        bool lipMeasured = terrain.sampleSuccess[lipIndex] && math.all(math.isfinite(lip));
        double drop = lipMeasured ? math.max(site.HeightMeters, lip.z - toe.z) : site.HeightMeters;
        double2 focus = lipMeasured ? math.lerp(toe.xy, lip.xy, .5) : toe.xy;
        double2 metersPerDegree = new double2(111320 * math.cos(math.radians(eye.y)), 111132);
        double distance = math.length((focus - eye.xy) * metersPerDegree);
        double elevation = math.atan2(toe.z + drop * .50 - eye.z, math.max(distance, 1));
        return (float)math.clamp(-math.degrees(elevation), -32, 32);
    }

    private IEnumerator SearchGoogle(string query, Action<PlaceResult> found)
    {
        yield return MemoryDoorLocalSecrets.EnsureLoaded();
        string resolvedApiKey = MemoryDoorLocalSecrets.GoogleApiKeyFor(this, apiKey);
        if (string.IsNullOrWhiteSpace(resolvedApiKey))
        {
            Fail("Google PlacesのAPIキーをローカル設定または環境変数に設定してください");
            yield break;
        }
        var requestData = new TextSearchRequest { textQuery = query, pageSize = 1, languageCode = "ja" };
        using (var request = new UnityWebRequest("https://places.googleapis.com/v1/places:searchText", "POST"))
        {
            request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(requestData)));
            request.downloadHandler = new DownloadHandlerBuffer();
            request.timeout = 20;
            request.SetRequestHeader("Content-Type", "application/json");
            request.SetRequestHeader("X-Goog-Api-Key", resolvedApiKey);
            request.SetRequestHeader("X-Goog-FieldMask", "places.displayName,places.formattedAddress,places.location");
            yield return request.SendWebRequest();
            if (request.result != UnityWebRequest.Result.Success)
            {
                Fail("場所検索に失敗しました。通信とAPI設定を確認してください");
                yield break;
            }
            PlaceSearchResponse response = JsonUtility.FromJson<PlaceSearchResponse>(request.downloadHandler.text);
            if (response == null || response.places == null || response.places.Length == 0 || response.places[0].location == null)
            {
                Fail("場所が見つかりませんでした");
                yield break;
            }
            found(response.places[0]);
        }
    }

    private double3[] BuildGroundCandidates(double longitude, double latitude)
    {
        var points = new double3[preferNearbyGround ? 17 : 1];
        points[0] = new double3(longitude, latitude, 0);
        // 半径20m/40m（初期値）の2リング。1回の照会にまとめて近隣タイルを共有します。
        double longitudeScale = 111320.0 * Math.Max(0.01, Math.Cos(latitude * Math.PI / 180.0));
        for (int i = 1; i < points.Length; i++)
        {
            double angle = ((i - 1) % 8) * Math.PI / 4.0;
            double radius = groundSearchRadius * (i <= 8 ? 0.5 : 1.0);
            double lon = longitude + Math.Sin(angle) * radius / longitudeScale;
            lon = (lon + 540.0) % 360.0 - 180.0;
            points[i] = new double3(lon, Math.Max(-89.999, Math.Min(89.999,
                latitude + Math.Cos(angle) * radius / 111320.0)), 0);
        }
        return points;
    }

    // 最低面から1m以内の候補のうち、検索地点に近いものを優先します。
    // 高さだけでは道路・屋根・水面を区別できないため、地上を保証する判定ではありません。
    public static int SelectGroundCandidate(CesiumSampleHeightResult heights)
    {
        if (heights == null || heights.sampleSuccess == null || heights.longitudeLatitudeHeightPositions == null) return -1;
        int count = Math.Min(heights.sampleSuccess.Length, heights.longitudeLatitudeHeightPositions.Length);
        double lowest = double.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            double h = heights.longitudeLatitudeHeightPositions[i].z;
            if (heights.sampleSuccess[i] && !double.IsNaN(h) && !double.IsInfinity(h)) lowest = Math.Min(lowest, h);
        }
        if (double.IsPositiveInfinity(lowest)) return -1;
        for (int i = 0; i < count; i++)
        {
            double h = heights.longitudeLatitudeHeightPositions[i].z;
            if (heights.sampleSuccess[i] && !double.IsNaN(h) && !double.IsInfinity(h) && h <= lowest + 1.0) return i;
        }
        return -1;
    }

    internal void Fail(string message)
    {
        Debug.LogWarning("[MemoryDemo] " + (DestinationName ?? placeInput?.text) + " / " + message, this);
        ClearDestinationLandmark();
        resolvedLocation = null;
        DestinationName = DestinationArea = null;
        SetStatus(message);
        Notify(OnSearchFailed, message);
    }

    // 案内側の不具合が場所検索・移動を止めないよう、通知先を分離します。
    private void Notify(Action callback)
    {
        if (callback == null) return;
        foreach (Action listener in callback.GetInvocationList())
            try { listener(); } catch (Exception exception) { Debug.LogException(exception, this); }
    }

    private void Notify(Action<string> callback, string message)
    {
        if (callback == null) return;
        foreach (Action<string> listener in callback.GetInvocationList())
            try { listener(message); } catch (Exception exception) { Debug.LogException(exception, this); }
    }

    private void SetStatus(string message)
    {
        if (statusText != null) statusText.text = message;
    }

    private void ClearDestinationLandmark()
    {
        if (destinationLandmark != null)
        {
            destinationLandmark.SetActive(false);
            Destroy(destinationLandmark);
        }
        destinationLandmark = null;
        kyoto = null;
    }

    private void OnDestroy() => ClearDestinationLandmark();

    [Serializable]
    private class TextSearchRequest
    {
        public string textQuery;
        public int pageSize;
        public string languageCode;
    }

    [Serializable]
    private class PlaceSearchResponse
    {
        public PlaceResult[] places;
    }

    [Serializable]
    private class PlaceResult
    {
        public DisplayName displayName;
        public string formattedAddress;
        public Location location;
        [NonSerialized] public JapanPlaceSearch.Place japanPlace;
    }

    [Serializable]
    private class DisplayName
    {
        public string text;
        public string languageCode;
    }

    [Serializable]
    private class Location
    {
        public double latitude;
        public double longitude;
    }
}
