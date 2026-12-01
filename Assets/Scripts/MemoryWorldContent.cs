using CesiumForUnity;
using UnityEngine;

/// <summary>MemoryWorldシーン内の参照だけを保存する。共通側の座標とは実行中に同期する。</summary>
public sealed class MemoryWorldContent : MonoBehaviour
{
    public CesiumGeoreference georeference;
    public CesiumCameraManager cameraManager;
    public Cesium3DTileset surface;
    public Cesium3DTileset city;
    public Cesium3DTileset originalSurface;
    public Cesium3DTileset originalCity;
    public GameObject plateauRoot;
    public Cesium3DTileset terrain;
    public Cesium3DTileset buildings;
    public PlateauTextureAppearance appearance;
    private CesiumGeoreference sharedCoordinates;

    public void Connect(CesiumGeoreference coordinates, Camera loadingCamera)
    {
        Disconnect();
        sharedCoordinates = coordinates;
        georeference.Initialize(); coordinates.Initialize();
        coordinates.changed += SyncCoordinates;
        cameraManager.additionalCameras.Clear();
        cameraManager.additionalCameras.Add(loadingCamera);
        cameraManager.useMainCamera = true;
        SyncCoordinates();
    }

    // カメラ側の浮動原点が動いた同じタイミングで街側も更新する。
    // XR Originを街シーンへ移さないため、校正したドアの所有元は常にDemo2のまま。
    public void SyncCoordinates()
    {
        if (sharedCoordinates == null || georeference == null) return;
        georeference.transform.SetPositionAndRotation(sharedCoordinates.transform.position, sharedCoordinates.transform.rotation);
        georeference.transform.localScale = sharedCoordinates.transform.lossyScale;
        if (georeference.scale != sharedCoordinates.scale) georeference.scale = sharedCoordinates.scale;
        georeference.SetOriginEarthCenteredEarthFixed(sharedCoordinates.ecefX, sharedCoordinates.ecefY, sharedCoordinates.ecefZ);
    }
    public void Disconnect()
    {
        if (sharedCoordinates != null) sharedCoordinates.changed -= SyncCoordinates;
        sharedCoordinates = null;
    }
    private void OnDisable() => Disconnect();
}
