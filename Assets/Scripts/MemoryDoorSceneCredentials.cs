using System.Collections;
using System.Collections.Generic;
using CesiumForUnity;
using UnityEngine;

/// <summary>CesiumのOnEnableより先に、このSceneのローカル資格情報を接続する。</summary>
[DefaultExecutionOrder(-32000)]
[DisallowMultipleComponent]
public sealed class MemoryDoorSceneCredentials : MonoBehaviour
{
    private readonly List<Behaviour> delayed = new List<Behaviour>();

    private void Awake()
    {
        if (MemoryDoorLocalSecrets.PrepareScene(gameObject.scene)) return;
        // Android APK内JSONだけは非同期。空トークンで先に通信しないよう一時停止する。
        foreach (var root in gameObject.scene.GetRootGameObjects())
        {
            foreach (var tileset in root.GetComponentsInChildren<Cesium3DTileset>(true))
                if (tileset.tilesetSource == CesiumDataSource.FromCesiumIon || MemoryDoorLocalSecrets.IsGoogleTilesUrl(tileset.url)) Delay(tileset);
            foreach (var overlay in root.GetComponentsInChildren<CesiumIonRasterOverlay>(true)) Delay(overlay);
            foreach (var overlay in root.GetComponentsInChildren<CesiumGeoJsonDocumentRasterOverlay>(true))
                if (overlay.source == CesiumGeoJsonDocumentRasterOverlaySource.FromCesiumIon) Delay(overlay);
        }
    }

    private void Delay(Behaviour component)
    {
        if (!component.enabled) return;
        delayed.Add(component); component.enabled = false;
    }

    private IEnumerator Start()
    {
        yield return MemoryDoorLocalSecrets.EnsureLoaded();
        MemoryDoorLocalSecrets.PrepareScene(gameObject.scene);
        foreach (var component in delayed) if (component != null) component.enabled = true;
        delayed.Clear();
    }
}
