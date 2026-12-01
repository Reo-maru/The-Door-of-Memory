using System.Collections.Generic;
using CesiumForUnity;
using Unity.Mathematics;
using UnityEngine;

// East concourse overlooking Sunport's circular plaza. The geometry follows the arched glass hall,
// including its protruding canopy and frame. The original atlas is drawn for this station only.
public sealed class TakamatsuStationFront : MonoBehaviour
{
    private Mesh mesh;
    private Material material;

    public static GameObject Place(Transform world, double groundHeight)
    {
        var atlas = Resources.Load<Texture2D>("MemoryDoorJapan/TakamatsuStationGlass");
        var shader = Resources.Load<Shader>("MemoryDoorJapan/StationSurface");
        if (atlas == null || shader == null) return null;
        var hall = new GameObject("JR 高松駅 東口ガラスコンコース");
        hall.transform.SetParent(world, false);
        var anchor = hall.AddComponent<CesiumGlobeAnchor>();
        anchor.longitudeLatitudeHeight = new double3(134.0470487, 34.3509610, groundHeight);
        anchor.rotationEastUpNorth = Quaternion.Euler(0, 243, 0);
        hall.AddComponent<TakamatsuStationFront>().Build(atlas, shader);
        return hall;
    }

    private void Build(Texture2D atlas, Shader shader)
    {
        var vertices = new List<Vector3>();
        var texcoords = new List<Vector2>();
        var indices = new List<int>();
        const int sections = 28;
        const float halfWidth = 13;
        float FaceZ(float x) => -2.05f + 1.1f*x*x/(halfWidth*halfWidth);
        float RoofY(float x) => 22.9f - 4.8f*x*x/(halfWidth*halfWidth);
        // The surveyed roof crown is 2.4 m along the frontage from the entrance node.
        // The public LOD2 geometry closes the station's open arcade with a solid 4 m wall.
        // Place the doors on its plaza-facing edge and keep the projecting sign slightly ahead.
        const float doorwayZ = -3.15f;
        const float signageZ = -3.65f;
        for (int s=0; s<sections; s++)
        {
            float left = Mathf.Lerp(-halfWidth,halfWidth,s/(float)sections);
            float right = Mathf.Lerp(-halfWidth,halfWidth,(s+1)/(float)sections);
            float zl=FaceZ(left), zr=FaceZ(right), hl=RoofY(left), hr=RoofY(right);
            var topL=new Vector3(left,hl,zl); var topR=new Vector3(right,hr,zr);
            Quad(new Vector3(left,5.69f,zl),topL,topR,new Vector3(right,5.69f,zr));
            Quad(new Vector3(left,-.65f,doorwayZ),new Vector3(left,3.74f,doorwayZ),
                 new Vector3(right,3.74f,doorwayZ),new Vector3(right,-.65f,doorwayZ));
            // The rolled metal roof edge follows the arch in elevation, with a short return into the station.
            Vector3 apron = new Vector3(0,-.19f,-.21f), lip = new Vector3(0,.10f,-.25f);
            Quad(topL+apron,topL+lip,topR+lip,topR+apron,1);
            Quad(topL+lip,topL+new Vector3(0,.16f,.17f),topR+new Vector3(0,.16f,.17f),topR+lip,2);
            Quad(topL+new Vector3(0,.16f,.17f),topL+Vector3.forward*3,topR+Vector3.forward*3,topR+new Vector3(0,.16f,.17f),0);
            // Entrance fascia projects from the glazed elevation. Its artwork carries the name and clock.
            var l0=new Vector3(left,3.74f,signageZ); var r0=new Vector3(right,3.74f,signageZ);
            var l1=new Vector3(left,5.69f,signageZ); var r1=new Vector3(right,5.69f,signageZ);
            Quad(l0,l1,r1,r0);
            Quad(l1,new Vector3(left,l1.y,zl),new Vector3(right,r1.y,zr),r1,1);
            Quad(r0,r0+Vector3.forward,l0+Vector3.forward,l0,3);
        }
        foreach (int side in new[] {-1,1})
        {
            float x=side*halfWidth, z=FaceZ(x);
            var foot = new Vector3(x,-.65f,z); var eave = new Vector3(x,RoofY(x),z);
            if (side>0) Quad(foot,eave,eave+Vector3.forward*3,foot+Vector3.forward*3,0);
            else Quad(foot+Vector3.forward*3,eave+Vector3.forward*3,eave,foot,0);
        }

        mesh = new Mesh { name="高松駅東口 銀色の屋根とガラス面" };
        mesh.SetVertices(vertices); mesh.SetUVs(0,texcoords); mesh.SetTriangles(indices,0);
        mesh.RecalculateNormals(); mesh.RecalculateBounds();
        material = new Material(shader) { name="高松駅のガラスと駅名" };
        material.SetTexture("_BaseMap",atlas);
        material.SetTexture("_MaterialRegions",Resources.Load<Texture2D>("MemoryDoorJapan/TakamatsuStationSurface"));
        material.SetTexture("_EmissionMap",atlas);
        material.SetColor("_EmissionColor",new Color(.16f,.16f,.16f));
        material.EnableKeyword("_EMISSION");
        material.SetFloat("_Smoothness",.27f);
        gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
        gameObject.AddComponent<MeshRenderer>().sharedMaterial=material;

        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int swatch=-1)
        {
            int start=vertices.Count;
            foreach (var p in new[] {a,b,c,d})
            {
                vertices.Add(p + Vector3.right * 2.4f);
                float paintedY = p.y > 5.69f ? 5.69f + (p.y - 5.69f) * .90f : p.y;
                texcoords.Add(swatch<0 ? new Vector2((768+p.x*52)/1536,1-(950-paintedY*42)/1024)
                    : new Vector2((35+60*swatch)/1536f,1-1001f/1024));
            }
            indices.Add(start); indices.Add(start+1); indices.Add(start+2);
            indices.Add(start); indices.Add(start+2); indices.Add(start+3);
        }
    }

    private void OnDestroy()
    {
        if (mesh) Destroy(mesh);
        if (material) Destroy(material);
    }
}
