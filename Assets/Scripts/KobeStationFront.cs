using System.Collections.Generic;
using CesiumForUnity;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

// A site-specific exterior of JR Kobe Station's central entrance, looking from the north plaza.
// One atlas and one mesh keep the brickwork, seven window bays, clock and roof letters inexpensive in stereo.
public sealed class KobeStationFront : MonoBehaviour
{
    private readonly List<Vector3> vertices = new List<Vector3>();
    private readonly List<Vector2> uv = new List<Vector2>();
    private readonly List<int> triangles = new List<int>();
    private Mesh mesh;
    private Material material;
    private int currentTime = -1;
    private static readonly int TimeOfDay = Shader.PropertyToID("_MemoryTimeOfDay");
    private static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");

    public static GameObject Place(Transform world, Cesium3DTileset terrain, double height)
    {
        var texture = Resources.Load<Texture2D>("MemoryDoorJapan/KobeStationFront");
        var shader = Resources.Load<Shader>("MemoryDoorJapan/StationSurface");
        if (texture == null || shader == null) return null;
        var front = new GameObject("JR 神戸駅 北口駅舎");
        front.transform.SetParent(world, false);
        var anchor = front.AddComponent<CesiumGlobeAnchor>();
        anchor.longitudeLatitudeHeight = new double3(135.1779387, 34.6798000, height);
        anchor.rotationEastUpNorth = Quaternion.Euler(0, 96, 0);
        front.AddComponent<KobeStationFront>().Build(texture, shader);
        KobeStationPlaza.Place(front.transform, terrain, height);
        return front;
    }

    private void Build(Texture2D atlas, Shader shader)
    {
        // Local -Z faces the plaza. The wing cornices step down either side of the central hall.
        Box(-25,-14,-.8f,7.8f,.1f,4.5f,0,true);
        Box(14,25,-.8f,7.8f,.1f,4.5f,0,true);
        Box(-14,14,-.8f,10.65f,-.32f,5.5f,0,true);
        Box(-25,-14,7.62f,7.82f,-.16f,4.6f,7);
        Box(14,25,7.62f,7.82f,-.16f,4.6f,7);
        Box(-14.1f,14.1f,10.44f,10.67f,-.60f,5.56f,7);

        // Stone mullions stand proud of the glass; the central bay carries its turquoise clock face.
        for (int i = 0; i < 8; i++)
        {
            float x = (i - 3.5f) * 2.05f;
            Box(x-.19f,x+.19f,4.36f,8.02f,-.54f,-.32f,2,true);
            Box(x-.25f,x+.25f,4.35f,4.59f,-.64f,-.32f,3);
        }
        Box(-7.66f,7.66f,8f,8.19f,-.60f,-.30f,3);
        Box(-7.64f,7.64f,4.09f,4.38f,-.66f,-.30f,3);
        Face(-.87f,.87f,5.24f,6.98f,-.53f);

        Box(-8.1f,8.1f,3.56f,3.77f,-2.05f,-.30f,3);
        Box(-8.14f,8.14f,3.73f,3.81f,-2.11f,-.30f,2);
        foreach (float x in new[] {-7.8f,7.8f}) Box(x-.11f,x+.11f,0,3.58f,-1.91f,-1.68f,4);
        // Individual roof letters and their narrow mounting posts are alpha-tested against the actual sky.
        Face(-13.4f,13.4f,10.65f,12.4f,-.42f);

        mesh = new Mesh { name = "神戸駅北口の外壁" };
        mesh.SetVertices(vertices); mesh.SetUVs(0, uv); mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals(); mesh.RecalculateBounds();
        material = new Material(shader) { name = "神戸駅 北口レンガと時計" };
        material.SetTexture("_BaseMap", atlas);
        material.SetTexture("_MaterialRegions", Resources.Load<Texture2D>("MemoryDoorJapan/KobeStationSurface"));
        material.SetTexture("_EmissionMap", Resources.Load<Texture2D>("MemoryDoorJapan/KobeStationLights"));
        material.EnableKeyword("_EMISSION");
        material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        material.SetFloat("_Smoothness", .16f);
        material.SetFloat("_AlphaClip", 1);
        material.SetFloat("_Cutoff", .38f);
        material.EnableKeyword("_ALPHATEST_ON");
        material.SetOverrideTag("RenderType", "TransparentCutout");
        material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
        gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
        gameObject.AddComponent<MeshRenderer>().sharedMaterial = material;
    }

    private void OnEnable() => RenderPipelineManager.beginCameraRendering += UpdateLighting;
    private void OnDisable() => RenderPipelineManager.beginCameraRendering -= UpdateLighting;

    private void UpdateLighting(ScriptableRenderContext context, Camera camera)
    {
        if (material == null) return;
        int time = Mathf.RoundToInt(Shader.GetGlobalFloat(TimeOfDay));
        if (time == currentTime) return;
        currentTime = time;
        float light = time == (int)MemoryEffectController.TimeStyle.Night ? .91f :
            time == (int)MemoryEffectController.TimeStyle.Sunset ? .36f : 0;
        material.SetColor(EmissionColor, new Color(light, light, light));
    }

    private void Face(float x0, float x1, float y0, float y1, float z) => Quad(
        new Vector3(x0,y0,z), new Vector3(x0,y1,z), new Vector3(x1,y1,z), new Vector3(x1,y0,z), -1);

    private void Box(float x0, float x1, float y0, float y1, float z0, float z1, int swatch, bool frontArt = false)
    {
        Vector3 a=new Vector3(x0,y0,z0), b=new Vector3(x0,y1,z0), c=new Vector3(x1,y1,z0), e=new Vector3(x1,y0,z0);
        Vector3 depth = Vector3.forward * (z1-z0);
        Quad(a,b,c,e,frontArt ? -1 : swatch);
        Quad(e,c,c+depth,e+depth,swatch); Quad(b,a,a+depth,b+depth,swatch);
        Quad(c,b,b+depth,c+depth,swatch); Quad(a,e,e+depth,a+depth,swatch);
        Quad(e+depth,c+depth,b+depth,a+depth,swatch);
    }

    private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int swatch)
    {
        int start = vertices.Count;
        foreach (var point in new[] { a, b, c, d })
        {
            vertices.Add(point);
            uv.Add(swatch < 0 ? new Vector2((1024 + point.x*40) / 2048f, 1 - (700 - point.y*40) / 1024f)
                : new Vector2((32 + swatch*64) / 2048f, 1 - 882f/1024));
        }
        triangles.Add(start); triangles.Add(start+1); triangles.Add(start+2);
        triangles.Add(start); triangles.Add(start+2); triangles.Add(start+3);
    }

    private void OnDestroy()
    {
        if (material != null) Destroy(material);
        if (mesh != null) Destroy(mesh);
    }
}
