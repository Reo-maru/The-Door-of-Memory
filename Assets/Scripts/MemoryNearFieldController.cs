using System;
using System.Collections;
using System.Threading.Tasks;
using CesiumForUnity;
using Unity.Mathematics;
using UnityEngine;

/// <summary>元の街を残し、到着地点の左右だけに小さな近景モデルを補う。</summary>
public class MemoryNearFieldController : MonoBehaviour
{
    public PlaceSearchMover mover;
    public GameObject benchModule;
    public GameObject planterModule;
    [Range(3, 8)] public float sideOffset = 4;
    [Min(1)] public float queryTimeout = 12;
    [Range(0.02f, 0.3f)] public float maximumSurfaceVariation = 0.18f;
    public bool IsPreparing { get; private set; }
    public int ModuleCount => content != null ? content.transform.childCount : 0;
    private GameObject content;
    private Task<CesiumSampleHeightResult> pending;

    // 1.2 x 2.4mの中心と四隅。視線の中央を避けるが、道路・歩道の識別ではない。
    private static readonly Vector2[] Probes = {
        Vector2.zero, new Vector2(-0.6f, -1.2f), new Vector2(0.6f, -1.2f),
        new Vector2(-0.6f, 1.2f), new Vector2(0.6f, 1.2f)
    };

    private void OnEnable()
    {
        if (mover == null) return;
        mover.OnMoveStarted += Clear;
        mover.OnMoveCompleted += Prepare;
    }

    private void Prepare()
    {
        Clear();
        // The national basemap has no location evidence for these decorative props.
        if (mover.plateauSource != null && mover.plateauSource.IsPlateau) return;
        StartCoroutine(BuildNearby());
    }

    private IEnumerator BuildNearby()
    {
        IsPreparing = true;
        try
        {
            if (mover == null || mover.surfaceTileset == null || !mover.surfaceTileset.isActiveAndEnabled ||
                mover.flyToController == null || benchModule == null || planterModule == null) yield break;
            var geo = mover.surfaceTileset.GetComponentInParent<CesiumGeoreference>();
            var cameraAnchor = mover.flyToController.GetComponent<CesiumGlobeAnchor>();
            if (geo == null || cameraAnchor == null) yield break;
            float deadline = Time.realtimeSinceStartup + queryTimeout;
            while (pending != null && !pending.IsCompleted && Time.realtimeSinceStartup < deadline) yield return null;
            if (pending != null && !pending.IsCompleted) yield break;
            // キャンセルできない古い照会の例外を観測してから、新しい要求へ進む。
            if (pending != null && pending.IsFaulted) _ = pending.Exception;

            double3 origin = cameraAnchor.longitudeLatitudeHeight;
            double referenceHeight = origin.z - mover.heightOffset;
            Vector3 forward = geo.transform.InverseTransformDirection(mover.flyToController.transform.forward);
            forward.y = 0;
            forward = forward.sqrMagnitude < 0.01f ? Vector3.forward : forward.normalized;
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            double longitudeScale = 111320 * Math.Max(0.01, Math.Cos(origin.y * Math.PI / 180));
            var positions = new double3[20];
            for (int module = 0; module < 4; module++)
            {
                float side = module % 2 == 0 ? -1 : 1;
                float distance = module < 2 ? 3 : 13;
                for (int p = 0; p < Probes.Length; p++)
                {
                    Vector3 offset = right * (side * sideOffset + Probes[p].x) + forward * (distance + Probes[p].y);
                    positions[module * 5 + p] = new double3(
                        (origin.x + offset.x / longitudeScale + 540) % 360 - 180,
                        Math.Max(-89.999, Math.Min(89.999, origin.y + offset.z / 111320)), 0);
                }
            }
            pending = mover.surfaceTileset.SampleHeightMostDetailed(positions);
            deadline = Time.realtimeSinceStartup + queryTimeout;
            while (!pending.IsCompleted && Time.realtimeSinceStartup < deadline) yield return null;
            if (!pending.IsCompleted || pending.IsFaulted || pending.IsCanceled)
            {
                if (pending.IsFaulted) _ = pending.Exception;
                Debug.LogWarning("[NearField] 地面照会が完了しなかったため補完を見送りました。探索は続行できます。", this);
                yield break;
            }
            var result = pending.Result;
            content = new GameObject("Memory Near Field (Runtime)");
            content.transform.SetParent(geo.transform, false);
            content.SetActive(false);
            var heights = new double[5];
            var success = new bool[5];
            for (int module = 0; module < 4; module++)
            {
                for (int p = 0; p < 5; p++)
                {
                    int index = module * 5 + p;
                    heights[p] = result.longitudeLatitudeHeightPositions[index].z;
                    success[p] = result.sampleSuccess[index];
                }
                if (!TryGetBaseHeight(heights, success, referenceHeight, maximumSurfaceVariation, out double height)) continue;
                var instance = Instantiate(module < 2 ? benchModule : planterModule, content.transform);
                instance.name = (module < 2 ? "Bench" : "Planter") + (module % 2 == 0 ? " Left" : " Right");
                instance.transform.localRotation = Quaternion.LookRotation(forward * (module % 2 == 0 ? -1 : 1), Vector3.up);
                var anchor = instance.AddComponent<CesiumGlobeAnchor>();
                double3 position = result.longitudeLatitudeHeightPositions[module * 5];
                position.z = height;
                anchor.longitudeLatitudeHeight = position;
            }
            content.SetActive(true);
            Debug.Log($"[NearField] Placed {ModuleCount}/4 small modules. Original city geometry retained.", this);
        }
        finally { IsPreparing = false; }
    }

    public static bool TryGetBaseHeight(double[] heights, bool[] success, double reference, double tolerance, out double height)
    {
        height = 0;
        if (heights == null || success == null || heights.Length != 5 || success.Length != 5 ||
            double.IsNaN(reference) || double.IsInfinity(reference)) return false;
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        for (int i = 0; i < 5; i++)
        {
            if (!success[i] || double.IsNaN(heights[i]) || double.IsInfinity(heights[i])) return false;
            min = Math.Min(min, heights[i]); max = Math.Max(max, heights[i]);
        }
        if (max - min > tolerance || Math.Abs((max + min) * 0.5 - reference) > 1) return false;
        // 上面は最高サンプルより約4cm高く、土台は25cm下まで延びて隙間を隠す。
        height = max;
        return true;
    }

    private void Clear()
    {
        StopAllCoroutines();
        IsPreparing = false;
        if (content != null) { content.SetActive(false); Destroy(content); content = null; }
    }

    private void OnDisable()
    {
        if (mover != null) { mover.OnMoveStarted -= Clear; mover.OnMoveCompleted -= Prepare; }
        Clear();
    }
}
