using System;
using System.Collections;
using System.Threading.Tasks;
using CesiumForUnity;
using Unity.Mathematics;
using UnityEngine;

/// <summary>到着地点の周辺だけに、夜の演出用街灯を配置。道路の自動認識ではありません。</summary>
public class MemoryStreetlightController : MonoBehaviour
{
    public PlaceSearchMover mover;
    public MemoryEffectController timeController;
    public GameObject streetlightPrefab;
    [Range(2, 10)] public float sideOffset = 4.5f;
    [Range(6, 20)] public float spacing = 11;
    [Range(0.5f, 5)] public float maximumHeightDifference = 2.5f;
    [Min(1)] public float queryTimeout = 15;
    public int LampCount => content != null ? content.transform.childCount : 0;
    public bool IsPlacing { get; private set; }
    public bool IsLit => content != null && content.activeInHierarchy && LampCount > 0;
    private GameObject content;
    private Task<CesiumSampleHeightResult> pendingHeight;
    private bool wasNight;
    private bool attempted;

    private bool Night => timeController != null && timeController.timeStyle == MemoryEffectController.TimeStyle.Night;

    private void OnEnable()
    {
        if (mover == null) return;
        mover.OnMoveStarted += Clear;
        mover.OnMoveCompleted += Arrived;
        attempted = false;
    }

    private void Update()
    {
        bool night = Night;
        if (content != null && night != wasNight) content.SetActive(night);
        wasNight = night;
        if (night && !attempted && mover != null && !mover.IsSearching) Arrived();
    }

    private void Arrived()
    {
        Clear();
        if (!Night) return;
        attempted = true;
        StartCoroutine(Place());
    }

    private IEnumerator Place()
    {
        IsPlacing = true;
        try
        {
            if (mover == null || mover.surfaceTileset == null || !mover.surfaceTileset.isActiveAndEnabled ||
                mover.flyToController == null || streetlightPrefab == null) yield break;
            var geo = mover.surfaceTileset.GetComponentInParent<CesiumGeoreference>();
            var cameraAnchor = mover.flyToController.GetComponent<CesiumGlobeAnchor>();
            if (geo == null || cameraAnchor == null) yield break;
            // 前の照会はネイティブ側でキャンセル不可。重複要求を増やさず、待ちには上限を置く。
            float deadline = Time.realtimeSinceStartup + queryTimeout;
            while (pendingHeight != null && !pendingHeight.IsCompleted && Time.realtimeSinceStartup < deadline)
                yield return null;
            if (pendingHeight != null && !pendingHeight.IsCompleted) yield break;

            double3 origin = cameraAnchor.longitudeLatitudeHeight;
            double ground = origin.z - mover.heightOffset;
            Vector3 forward = geo.transform.InverseTransformDirection(mover.flyToController.transform.forward);
            forward.y = 0;
            forward = forward.sqrMagnitude < 0.01f ? Vector3.forward : forward.normalized;
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            var points = new double3[6];
            double longitudeScale = 111320 * Math.Max(0.01, Math.Cos(origin.y * Math.PI / 180));
            for (int i = 0; i < points.Length; i++)
            {
                Vector3 offset = right * (i % 2 == 0 ? -sideOffset : sideOffset) + forward * (6 + i / 2 * spacing);
                points[i] = new double3((origin.x + offset.x / longitudeScale + 540) % 360 - 180,
                    Math.Max(-89.999, Math.Min(89.999, origin.y + offset.z / 111320)), 0);
            }
            // 6点を一括照会。街のCollider生成や待機UIの完了条件は変更しない。
            pendingHeight = mover.surfaceTileset.SampleHeightMostDetailed(points);
            deadline = Time.realtimeSinceStartup + queryTimeout;
            while (!pendingHeight.IsCompleted && Time.realtimeSinceStartup < deadline) yield return null;
            if (!pendingHeight.IsCompleted || pendingHeight.IsFaulted || pendingHeight.IsCanceled)
            {
                Debug.LogWarning("[Streetlights] 地面照会が未完了のため配置を見送りました。街の探索は続けられます。", this);
                yield break;
            }
            var result = pendingHeight.Result;
            content = new GameObject("Memory Streetlights (Runtime)");
            content.transform.SetParent(geo.transform, false);
            content.SetActive(false);
            for (int i = 0; i < points.Length; i++)
            {
                if (!result.sampleSuccess[i]) continue;
                double3 position = result.longitudeLatitudeHeightPositions[i];
                if (!IsSuitableHeight(position.z, ground, maximumHeightDifference)) continue;
                var lamp = Instantiate(streetlightPrefab, content.transform);
                lamp.name = "Streetlight " + (i + 1);
                lamp.transform.localRotation = Quaternion.LookRotation(right * (i % 2 == 0 ? 1 : -1), Vector3.up);
                // GlobeAnchorで原点移動後も同じ地理的位置を維持。
                var anchor = lamp.AddComponent<CesiumGlobeAnchor>();
                position.z += 0.03;
                anchor.longitudeLatitudeHeight = position;
            }
            content.SetActive(Night);
            Debug.Log($"[Streetlights] Placed {LampCount}/6 grounded lamps. Night={Night}", this);
        }
        finally { IsPlacing = false; }
    }

    public static bool IsSuitableHeight(double height, double ground, double tolerance)
    {
        return !double.IsNaN(height) && !double.IsInfinity(height) &&
            !double.IsNaN(ground) && !double.IsInfinity(ground) && Math.Abs(height - ground) <= tolerance;
    }

    private void Clear()
    {
        StopAllCoroutines();
        IsPlacing = false;
        attempted = false;
        if (content != null) { content.SetActive(false); Destroy(content); content = null; }
    }

    private void OnDisable()
    {
        if (mover != null) { mover.OnMoveStarted -= Clear; mover.OnMoveCompleted -= Arrived; }
        Clear();
    }
}
