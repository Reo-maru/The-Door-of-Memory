using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>気球の籠の床を基準に、乗客用の機体・バーナー・鳥を配置する。</summary>
public sealed class BalloonRideVisuals : MonoBehaviour
{
    private MemoryBalloonBasket basket;
    private Transform flame;
    private Light flameLight;
    private float climb, heat;
    private Mesh burnerMesh, flameMesh;
    private Material metal, fire;

    public static BalloonRideVisuals Create(Transform rideRoot, GameObject balloonModel, BalloonBasketLayout layout, float doorOpeningWidth)
    {
        var visuals = new GameObject("Balloon ride visuals").AddComponent<BalloonRideVisuals>();
        visuals.transform.SetParent(rideRoot, false);
        if (balloonModel) visuals.FitBalloon(balloonModel);
        visuals.BuildBurner();
        visuals.basket = new MemoryBalloonBasket(visuals.transform, visuals.metal);
        visuals.SetDoorOpening(layout, doorOpeningWidth);
        var flock = new GameObject("Bird flock");
        flock.transform.SetParent(visuals.transform, false);
        flock.AddComponent<BalloonBirdFlock>();
        return visuals;
    }

    public void SetDoorOpening(BalloonBasketLayout layout, float doorOpeningWidth) => basket.Fit(layout, doorOpeningWidth);

    public void SetClimb(float signedVerticalInput) => climb = Mathf.Clamp01(signedVerticalInput);

    private void FitBalloon(GameObject asset)
    {
        var holder = new GameObject("Balloon model").transform;
        holder.SetParent(transform, false);
        var model = Instantiate(asset, holder, false);
        var renderers = model.GetComponentsInChildren<MeshRenderer>(true);
        if (renderers.Length == 0) return;

        Bounds box = ModelBounds(renderers);
        // FBX exporters may leave the long axis in Z. Keep this correction on the model, never the rider.
        if (box.size.z > box.size.y)
            holder.localRotation = Quaternion.Euler(-90, 0, 0);
        box = ModelBounds(renderers);
        if (box.size.y <= .001f) return;
        // The ride FBX retains the original envelope and upper ring, which span 2.53 to 8.73 metres above the deck.
        float scale = 6.20f / box.size.y;
        // Put the arrival landmark between two suspension lines instead of behind the central one.
        var opening = Quaternion.AngleAxis(22.5f, Vector3.up);
        holder.localRotation = opening * holder.localRotation;
        holder.localScale = Vector3.one * scale;
        // Anchor the cropped ring at its original height independently of the basket dimensions.
        holder.localPosition = Vector3.up * 2.53f - opening * (new Vector3(box.center.x, box.min.y, box.center.z) * scale);
        var woven = Resources.Load<Material>("MemoryBalloon/WovenBalloon");
        if (woven)
            foreach (var renderer in renderers) renderer.sharedMaterial = woven;
    }

    private Bounds ModelBounds(MeshRenderer[] renderers)
    {
        Bounds bounds = default;
        bool started = false;
        foreach (var renderer in renderers)
        {
            Bounds box = renderer.localBounds;
            var toRide = transform.worldToLocalMatrix * renderer.localToWorldMatrix;
            for (int i = 0; i < 8; ++i)
            {
                var corner = new Vector3((i & 1) == 0 ? box.min.x : box.max.x,
                    (i & 2) == 0 ? box.min.y : box.max.y, (i & 4) == 0 ? box.min.z : box.max.z);
                var position = toRide.MultiplyPoint3x4(corner);
                if (!started) { bounds = new Bounds(position, Vector3.zero); started = true; }
                else bounds.Encapsulate(position);
            }
        }
        return bounds;
    }

    private void BuildBurner()
    {
        const float height = 2.24f;
        var verts = new List<Vector3>();
        var tris = new List<int>();
        var center = new Vector3(0, height, .25f);
        // Open burner coils and support arms allow the flame to be seen from the basket below.
        const int sections = 20;
        for (int row = 0; row < 4; ++row)
        {
            for (int i = 0; i < sections; ++i)
            {
                Vector3 RingPoint(int step)
                {
                    float a = 2 * Mathf.PI * step / sections;
                    return center + new Vector3(.17f * Mathf.Cos(a), .035f * row, .17f * Mathf.Sin(a));
                }
                Tube(verts, tris, RingPoint(i), RingPoint(i+1), .016f);
            }
        }
        for (int side = -1; side <= 1; side += 2)
        {
            var brace = center + new Vector3(side * .68f, -.10f, 0);
            Tube(verts, tris, brace, center + new Vector3(side * .15f, .02f, 0), .026f);
        }
        metal = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Burner steel" };
        metal.SetColor("_BaseColor", new Color(.32f, .36f, .40f));
        metal.SetFloat("_Metallic", .72f);
        metal.SetFloat("_Smoothness", .64f);
        burnerMesh = new Mesh { name = "Burner coils and braces" };
        burnerMesh.SetVertices(verts);
        burnerMesh.SetTriangles(tris, 0);
        burnerMesh.RecalculateNormals();
        AddMesh("Burner frame", burnerMesh, metal);

        var fireShader = Resources.Load<Shader>("MemoryBalloon/BurnerFlame");
        if (!fireShader) return;
        fire = new Material(fireShader) { name = "Burner flame" };
        flameMesh = CreatePlume();
        flame = AddMesh("Burner flame", flameMesh, fire);
        flame.localPosition = center + Vector3.up * .07f;
        flame.localScale = new Vector3(.62f,.27f,.62f);
        var glow = new GameObject("Burner glow");
        glow.transform.SetParent(transform, false);
        glow.transform.localPosition = center + Vector3.up*.35f;
        flameLight = glow.AddComponent<Light>();
        flameLight.type = LightType.Point;
        flameLight.color = new Color(1f, .49f, .17f);
        flameLight.range = 4f;
        flameLight.intensity = .42f;
        flameLight.shadows = LightShadows.None;
    }

    private Transform AddMesh(string label, Mesh mesh, Material material)
    {
        var child = new GameObject(label);
        child.transform.SetParent(transform, false);
        child.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = child.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        return child.transform;
    }

    internal static void Tube(List<Vector3> vertices, List<int> triangles, Vector3 a, Vector3 b, float radius)
    {
        Vector3 axis = (b-a).normalized;
        Vector3 u = Vector3.Cross(axis, Mathf.Abs(axis.y) < .9f ? Vector3.up : Vector3.forward).normalized;
        Vector3 v = Vector3.Cross(axis, u);
        int start = vertices.Count;
        const int sides = 6;
        for (int i=0; i<sides; i++)
        {
            float angle = i * (2 * Mathf.PI / sides);
            Vector3 offset = radius * (Mathf.Cos(angle)*u + Mathf.Sin(angle)*v);
            vertices.Add(a+offset); vertices.Add(b+offset);
        }
        for(int i=0; i<sides; i++)
        {
            int left=start+2*i, right=start+2*((i+1)%sides);
            triangles.Add(left); triangles.Add(right); triangles.Add(left+1);
            triangles.Add(right); triangles.Add(right+1); triangles.Add(left+1);
        }
    }

    private static Mesh CreatePlume()
    {
        float[] heights = { 0, .08f, .23f, .45f, .67f, .84f, 1f };
        float[] radii = { .068f, .10f, .14f, .15f, .12f, .075f, .006f };
        var vertices = new List<Vector3>();
        var uv = new List<Vector2>();
        var indices = new List<int>();
        const int slices = 18;
        for (int row=0; row<heights.Length; row++)
        {
            for (int i=0; i<=slices; i++)
            {
                float angle=i*2*Mathf.PI/slices;
                float radius=radii[row]*(1+.09f*Mathf.Cos(3*angle+heights[row]*6));
                vertices.Add(new Vector3(radius*Mathf.Cos(angle), heights[row], radius*Mathf.Sin(angle)));
                uv.Add(new Vector2((float)i/slices, heights[row]));
                if(row==0 || i==slices) continue;
                int a=(row-1)*(slices+1)+i, b=a+slices+1;
                indices.Add(a); indices.Add(b); indices.Add(a+1);
                indices.Add(a+1); indices.Add(b); indices.Add(b+1);
            }
        }
        var mesh = new Mesh { name="Burner gas plume" };
        mesh.SetVertices(vertices); mesh.SetUVs(0,uv); mesh.SetTriangles(indices,0);
        mesh.bounds = new Bounds(Vector3.up*.5f,new Vector3(.6f,1.1f,.6f));
        return mesh;
    }

    private void Update()
    {
        if (!flame) return;
        heat = Mathf.MoveTowards(heat, climb, Time.deltaTime * (climb > heat ? 2.4f : 1.5f));
        float pulse = .97f + .03f * Mathf.Sin(Time.time * 8f);
        float width = Mathf.Lerp(.62f, 1.2f, heat);
        flame.localScale = new Vector3(width, (.27f + heat * 1.15f) * pulse, width);
        flameLight.intensity = (.42f + 3.2f * heat) * pulse;
    }

    private void OnDisable() { climb = heat = 0; }

    private void OnDestroy()
    {
        basket?.Dispose();
        if (flameMesh) Destroy(flameMesh);
        if (burnerMesh) Destroy(burnerMesh);
        if (metal) Destroy(metal);
        if (fire) Destroy(fire);
    }
}
