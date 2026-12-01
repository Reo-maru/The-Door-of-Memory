using System.Collections.Generic;
using UnityEngine;

// Mapped roof outline: OSM way 469908912. The shrine publishes a 12 m height, 9.1 m
// pillar spacing, 1.2 m pillar diameter and a 17 m kasagi at https://www.meijijingu.or.jp/guide/
internal sealed class MeijiOtorii : MonoBehaviour
{
    internal const double Longitude = 139.7013086, Latitude = 35.6740966;
    Material wood, copper;
    readonly List<Mesh> beams = new List<Mesh>();

    internal static MeijiOtorii Place(Transform parent, Vector2 location, float ground)
    {
        var go = new GameObject("明治神宮 大鳥居");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = new Vector3(location.x, ground, location.y);
        // Along the top beam the north end lies about 1.1 metres west of the south end.
        go.transform.localRotation = Quaternion.Euler(0, -93.7f, 0);
        var gate = go.AddComponent<MeijiOtorii>();
        gate.Build();
        return gate;
    }

    internal static bool IsOutline(GsiBuildingFootprints.Building b, Vector2 gate)
    {
        var size = b.max - b.min;
        return (b.center - gate).sqrMagnitude < 3.5f * 3.5f && size.x < 7 && size.y > 10 && size.y < 22;
    }
    internal static bool BelowBeam(Vector2 offset, float margin)
    {
        var along = new Vector2(-.0645f,.9979f);
        return Mathf.Abs(Vector2.Dot(offset,along)) <= 8.55f+margin &&
               Mathf.Abs(Vector2.Dot(offset,Vector2.Perpendicular(along))) <= .6f+margin;
    }

    void Build()
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        var timber = Resources.Load<Material>("MemoryBalloon/BasketTimber");
        wood = timber ? new Material(timber) : new Material(shader);
        wood.name = "大鳥居の木部";
        wood.color = timber ? new Color(.90f,.84f,.73f) : new Color(.44f,.34f,.24f);
        if (timber && wood.mainTexture)
        {
            wood.EnableKeyword("_EMISSION");
            wood.SetTexture("_EmissionMap",wood.mainTexture);
            wood.SetColor("_EmissionColor",new Color(.18f,.16f,.13f));
        }
        copper = new Material(shader) { name="大鳥居の笠木の覆い", color=new Color(.25f,.31f,.29f) };
        wood.SetFloat("_Smoothness", .24f);
        copper.SetFloat("_Smoothness", .33f);
        Mesh pillar = null;
        for (int side=-1; side<=1; side+=2)
        {
            var foot = new Vector3(side*4.55f,-.35f,0);
            var top = new Vector3(side*4.15f,10.9f,0);
            var obj=GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            obj.name="柱";
            obj.transform.SetParent(transform,false);
            obj.transform.localPosition=(foot+top)*.5f;
            obj.transform.localRotation=Quaternion.FromToRotation(Vector3.up,top-foot);
            obj.transform.localScale=new Vector3(1.2f,Vector3.Distance(top,foot)*.5f,1.2f);
            Destroy(obj.GetComponent<Collider>());
            var filter = obj.GetComponent<MeshFilter>();
            if (!pillar)
            {
                pillar = Instantiate(filter.sharedMesh);
                var uv = pillar.uv;
                for (int i=0;i<uv.Length;i++) uv[i] = new Vector2(uv[i].y*3f,uv[i].x*1.5f);
                pillar.uv = uv; beams.Add(pillar);
            }
            filter.sharedMesh=pillar;
            obj.GetComponent<MeshRenderer>().sharedMaterial=wood;
        }
        Beam("貫",6.45f,7.72f,.64f,.52f,.06f,wood);
        Beam("額束",.46f,8.32f,2.2f,.49f,0,wood);
        Beam("島木",7.95f,10.28f,.64f,.79f,.56f,wood);
        Beam("笠木",8.55f,10.87f,.48f,1.14f,.6f,wood);
        Beam("笠木覆い",8.55f,11.33f,.07f,1.19f,.6f,copper);
    }

    void Beam(string label, float halfSpan, float baseY, float height, float depth, float rise, Material material)
    {
        const int segments=16;
        var vertices=new List<Vector3>(); var uvs=new List<Vector2>(); var triangles=new List<int>();
        Vector3[] Section(float t)
        {
            float x=halfSpan*t, y=baseY+rise*t*t*t*t, z=depth*.5f;
            return new[]{new Vector3(x,y,-z),new Vector3(x,y+height,-z),new Vector3(x,y+height,z),new Vector3(x,y,z)};
        }
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int n=vertices.Count; vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            triangles.Add(n); triangles.Add(n+1); triangles.Add(n+2); triangles.Add(n); triangles.Add(n+2); triangles.Add(n+3);
        }
        var previous=Section(-1);
        Quad(previous[3],previous[2],previous[1],previous[0]);
        for (int i=1;i<=segments;i++)
        {
            var next=Section(2f*i/segments-1);
            for (int j=0;j<4;j++) { int k=(j+1)%4; Quad(previous[j],previous[k],next[k],next[j]); }
            previous=next;
        }
        Quad(previous[0],previous[1],previous[2],previous[3]);
        foreach (var v in vertices)
            uvs.Add(halfSpan > 1 ? new Vector2(v.x*.26f,(v.y+v.z)*.8f) : new Vector2(v.y*.26f,(v.x+v.z)*.8f));
        var mesh=new Mesh {name=label}; mesh.SetVertices(vertices); mesh.SetTriangles(triangles,0);
        mesh.SetUVs(0,uvs);
        mesh.RecalculateNormals(); mesh.UploadMeshData(true); beams.Add(mesh);
        var obj=new GameObject(label,typeof(MeshFilter),typeof(MeshRenderer));
        obj.transform.SetParent(transform,false);
        obj.GetComponent<MeshFilter>().sharedMesh=mesh;
        obj.GetComponent<MeshRenderer>().sharedMaterial=material;
    }

    void OnDestroy()
    {
        foreach (var mesh in beams) if (mesh) Destroy(mesh);
        if (wood) Destroy(wood);
        if (copper) Destroy(copper);
    }
}
