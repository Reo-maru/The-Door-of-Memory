using System.Collections.Generic;
using CesiumForUnity;
using UnityEngine;

/// <summary>PLATEAU建物の写真を保ち、画像のない不透明な建物には実形状に沿って窓や色を描きます。</summary>
[RequireComponent(typeof(Cesium3DTileset))]
public class PlateauTextureAppearance : MonoBehaviour
{
    [Range(0, 1)] public float maximumMetallic = 0.05f;
    [Range(0, 1)] public float minimumRoughness = 0.8f;
    [Range(1, 16)] public int textureAnisotropy = 8;
    [Range(-0.5f, 0)] public float textureMipBias = -0.25f;
    public bool preserveMoodColors = true;
    [SerializeField] private Shader illustratedLit;
    [SerializeField] private Shader illustratedUnlit;
    public int AdjustedMaterialCount => factors.Count;
    public int AdjustedTextureCount => textures.Count;
    public int IllustratedMaterialCount => originalUntextured.Count;

    private Cesium3DTileset tileset;
    private readonly Dictionary<Material, SurfaceFactors> factors = new Dictionary<Material, SurfaceFactors>();
    private readonly Dictionary<Texture, TextureState> textures = new Dictionary<Texture, TextureState>();
    private readonly Dictionary<Material, Material> originalUntextured = new Dictionary<Material, Material>();
    private Material facade;
    private Shader cesiumLit, cesiumUnlit;
    private Texture defaultPbrMap;
    private float nextCleanup;
    private static readonly int Factor = Shader.PropertyToID("_metallicRoughnessFactor");
    private static readonly int BaseTexture = Shader.PropertyToID("_baseColorTexture");
    private static readonly int BaseFactor = Shader.PropertyToID("_baseColorFactor");
    private static readonly int BaseUV = Shader.PropertyToID("_baseColorTextureCoordinateIndex");
    private static readonly int PbrMap = Shader.PropertyToID("_metallicRoughnessTexture");
    private static readonly int PbrUV = Shader.PropertyToID("_metallicRoughnessTextureCoordinateIndex");

    private struct SurfaceFactors
    {
        public Vector4 original;
        public bool authored;
    }

    private struct TextureState
    {
        public FilterMode filter;
        public int anisotropy;
        public float bias;
    }

    private void OnEnable()
    {
        if (!Application.isPlaying) return;
        facade = Resources.Load<Material>("MemoryDoorJapan/BuildingSurfaceMaterial");
        var cesiumDefault = Resources.Load<Material>("CesiumDefaultTilesetMaterial");
        var cesiumUnlitMaterial = Resources.Load<Material>("CesiumUnlitTilesetMaterial");
        cesiumLit = cesiumDefault != null ? cesiumDefault.shader : null;
        cesiumUnlit = cesiumUnlitMaterial != null ? cesiumUnlitMaterial.shader : null;
        defaultPbrMap = cesiumDefault != null && cesiumDefault.HasProperty(PbrMap) ? cesiumDefault.GetTexture(PbrMap) : null;
        tileset = GetComponent<Cesium3DTileset>();
        tileset.OnTileGameObjectCreated += ApplyTile;
        ApplyTile(gameObject); // 既に読み込んだタイルも、比較用の再ON時に適用する。
    }

    private void ApplyTile(GameObject tile)
    {
        foreach (var renderer in tile.GetComponentsInChildren<MeshRenderer>(true))
        foreach (var material in renderer.sharedMaterials)
        {
            if (material == null) continue;
            // Cesium picks Lit or Unlit per glTF primitive before this callback. Keep that
            // choice, especially for photos with baked lighting and no mesh normals.
            SwitchTileShader(material, cesiumLit, illustratedLit, cesiumUnlit, illustratedUnlit);
            if (!material.HasProperty(Factor)) continue;
            var texture = material.HasProperty(BaseTexture) ? material.GetTexture(BaseTexture) : null;
            var filter = renderer.GetComponent<MeshFilter>();
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            bool hasImage = texture != null && texture != Texture2D.whiteTexture &&
                mesh != null && HasUv(mesh, material, BaseUV);
            // Both default Cesium shaders label even opaque glTFs as TransparentCutout
            // for clipping overlays. The actual glTF alpha comes from a texture, a color
            // attribute or its base-color factor, none of which is present on plain LOD1.
            bool opaque = material.renderQueue <= 2500 &&
                (!material.HasProperty(BaseFactor) || material.GetVector(BaseFactor).w >= .999f) &&
                mesh != null && !mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Color);
            if (!hasImage && opaque && facade != null)
            {
                if (!originalUntextured.ContainsKey(material))
                {
                    // Cesium owns and destroys this runtime material. Keep its identity and
                    // restore all of its original shader properties when the effect is disabled.
                    originalUntextured.Add(material, new Material(material));
                    var pivot = renderer.localBounds.center;
                    material.shader = facade.shader;
                    material.CopyPropertiesFromMaterial(facade);
                    material.EnableKeyword("_PLATEAU_MAPPED_FACADE");
                    material.SetVector("_PlateauOriginOS", new Vector4(pivot.x, pivot.y, pivot.z,
                        Mathf.Max(3f, renderer.bounds.size.y)));
                    material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;
                }
                continue;
            }
            // Cesiumが生成したマテリアルを使用。複製や元アセットの編集はしない。
            if (!factors.TryGetValue(material, out SurfaceFactors surface))
            {
                var original = material.GetVector(Factor);
                var map = material.HasProperty(PbrMap) ? material.GetTexture(PbrMap) : null;
                // Cesium's default material supplies its own 1x1 green texture even
                // when a glTF has no roughness map. Only a real map or non-default
                // glTF factors indicate an authored photographic surface.
                bool hasMap = map != null && map != defaultPbrMap && map != Texture2D.whiteTexture &&
                    map != Texture2D.blackTexture && map != Texture2D.grayTexture && mesh != null && HasUv(mesh, material, PbrUV);
                surface = new SurfaceFactors { original = original, authored = hasImage &&
                    (hasMap || !Mathf.Approximately(original.x, 1f) || !Mathf.Approximately(original.y, 1f)) };
                factors.Add(material, surface);
            }
            if (!surface.authored) material.SetVector(Factor, EffectiveFactors(surface));

            if (!hasImage || texture.width <= 4 || texture.height <= 4) continue;
            if (!textures.ContainsKey(texture)) textures.Add(texture, new TextureState {
                filter = texture.filterMode, anisotropy = texture.anisoLevel, bias = texture.mipMapBias
            });
            texture.filterMode = FilterMode.Trilinear;
            texture.anisoLevel = textureAnisotropy;
            texture.mipMapBias = textureMipBias;
        }
    }

    private static bool HasUv(Mesh mesh, Material material, int uvProperty)
    {
        int set = material.HasProperty(uvProperty) ? Mathf.Clamp(Mathf.RoundToInt(material.GetFloat(uvProperty)), 0, 7) : 0;
        return mesh.HasVertexAttribute((UnityEngine.Rendering.VertexAttribute)((int)UnityEngine.Rendering.VertexAttribute.TexCoord0 + set));
    }

    private static void SwitchTileShader(Material material, Shader lit, Shader replacementLit,
        Shader unlit, Shader replacementUnlit)
    {
        Shader current = material.shader;
        Shader target = current == lit ? replacementLit : current == unlit ? replacementUnlit : null;
        if (!target || current == target) return;
        int queue = material.renderQueue;
        var keywords = material.shaderKeywords;
        material.shader = target;
        material.shaderKeywords = keywords;
        material.renderQueue = queue;
    }

    private Vector4 EffectiveFactors(SurfaceFactors surface)
    {
        var result = surface.original;
        if (!surface.authored)
        {
            result.x = Mathf.Min(result.x, maximumMetallic);
            result.y = Mathf.Max(result.y, minimumRoughness);
        }
        return result;
    }

    public bool HasExpectedSurface(Material material) => factors.TryGetValue(material, out var surface) &&
        (material.GetVector(Factor) - EffectiveFactors(surface)).sqrMagnitude < .000001f;

    private void Update()
    {
        if (Time.unscaledTime < nextCleanup) return;
        nextCleanup = Time.unscaledTime + 30;
        // ストリーミングで破棄済みのタイル参照を長時間保持しない。
        var deadMaterials = new List<Material>();
        foreach (var item in factors) if (item.Key == null) deadMaterials.Add(item.Key);
        foreach (var item in deadMaterials) factors.Remove(item);
        deadMaterials.Clear();
        foreach (var item in originalUntextured) if (item.Key == null) deadMaterials.Add(item.Key);
        foreach (var item in deadMaterials)
        {
            Destroy(originalUntextured[item]);
            originalUntextured.Remove(item);
        }
        var deadTextures = new List<Texture>();
        foreach (var item in textures) if (item.Key == null) deadTextures.Add(item.Key);
        foreach (var item in deadTextures) textures.Remove(item);
    }

    private void OnDisable()
    {
        if (tileset != null) tileset.OnTileGameObjectCreated -= ApplyTile;
        foreach (var item in originalUntextured)
        {
            if (item.Key != null)
            {
                item.Key.shader = item.Value.shader;
                item.Key.CopyPropertiesFromMaterial(item.Value);
            }
            Destroy(item.Value);
        }
        originalUntextured.Clear();
        if (illustratedLit || illustratedUnlit)
            foreach (var renderer in GetComponentsInChildren<MeshRenderer>(true))
                foreach (var material in renderer.sharedMaterials)
                    if (material) SwitchTileShader(material, illustratedLit, cesiumLit, illustratedUnlit, cesiumUnlit);
        foreach (var item in factors) if (item.Key != null) item.Key.SetVector(Factor, item.Value.original);
        foreach (var item in textures)
        {
            if (item.Key == null) continue;
            item.Key.filterMode = item.Value.filter;
            item.Key.anisoLevel = item.Value.anisotropy;
            item.Key.mipMapBias = item.Value.bias;
        }
        factors.Clear();
        textures.Clear();
    }
}
