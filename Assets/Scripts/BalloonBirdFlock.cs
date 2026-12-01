using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Three gulls circle the balloon in shallow banks, alternating flapping and gliding.</summary>
public sealed class BalloonBirdFlock : MonoBehaviour
{
    private const int Count = 3;
    private readonly Transform[] birds = new Transform[Count], left = new Transform[Count], right = new Transform[Count];
    private Mesh body, wing;
    private Material plumage;
    private float elapsed;

    private void Awake()
    {
        var shader = Resources.Load<Shader>("MemoryBalloon/BirdPlumage");
        if (!shader) return;
        plumage = new Material(shader) { name = "Gull feathers", enableInstancing = true };
        body = BodyMesh();
        wing = WingMesh();
        for (int i=0; i<Count; ++i)
        {
            birds[i]=new GameObject("Gull " + (i+1)).transform;
            birds[i].SetParent(transform, false);
            AddPart(birds[i], body);
            left[i]=CreateWing(birds[i],-1);
            right[i]=CreateWing(birds[i],1);
        }
        AnimateBirds();
    }

    private Transform CreateWing(Transform bird, int side)
    {
        var part = new GameObject(side < 0 ? "Left wing" : "Right wing").transform;
        part.SetParent(bird, false);
        part.localPosition = new Vector3(side * .045f, .028f, .018f);
        part.localScale = new Vector3(side,1,1);
        AddPart(part,wing);
        return part;
    }

    private void AddPart(Transform part, Mesh mesh)
    {
        part.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
        var renderer = part.gameObject.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = plumage;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
    }

    private void OnEnable() { elapsed=0; }
    private void Update()
    {
        if (!plumage) return;
        elapsed += Time.deltaTime;
        AnimateBirds();
    }

    private void AnimateBirds()
    {
        for (int i=0; i<Count; ++i)
        {
            float phase = elapsed*.24f + (i-1)*.21f;
            // A varying radius turns the birds toward and away from the passenger, revealing their wings.
            float radius = 12 + i*1.7f + 3.5f*Mathf.Sin(2*phase);
            float outward = 7*Mathf.Cos(2*phase);
            float bank = -9 + 5*Mathf.Sin(phase*1.7f);
            birds[i].localPosition = new Vector3(radius*Mathf.Sin(phase),
                4.0f + i*.75f + .85f*Mathf.Sin(phase*2+i), radius*Mathf.Cos(phase));
            var direction = new Vector3(outward*Mathf.Sin(phase)+radius*Mathf.Cos(phase),
                1.7f*Mathf.Cos(phase*2+i), outward*Mathf.Cos(phase)-radius*Mathf.Sin(phase));
            birds[i].localRotation = Quaternion.LookRotation(direction) * Quaternion.Euler(0,0,bank);
            float flapWindow = Mathf.SmoothStep(0,1,Mathf.Clamp01(2*Mathf.Sin(elapsed*1.07f+i*.9f)));
            float lift = 12 + flapWindow * 27 * Mathf.Sin(elapsed*8.5f+i*1.91f);
            right[i].localRotation = Quaternion.AngleAxis(lift, Vector3.forward);
            left[i].localRotation = Quaternion.AngleAxis(-lift, Vector3.forward);
        }
    }

    private static readonly Color White = new Color(.95f,.94f,.87f),
        Silver = new Color(.59f,.68f,.74f), Ink = new Color(.09f,.13f,.17f), Beak = new Color(.95f,.62f,.15f);

    private static Mesh BodyMesh()
    {
        var v = new List<Vector3>(); var c = new List<Color>(); var f = new List<int>();
        // Successive rings run from the tail base through the breast and forehead into the yellow bill.
        float[] z = { -.29f,-.20f,-.07f,.065f,.13f,.19f,.235f,.28f,.315f };
        float[] width = { .018f,.051f,.076f,.067f,.048f,.046f,.028f,.018f,.002f };
        float[] height = { .014f,.038f,.054f,.054f,.043f,.042f,.022f,.010f,.003f };
        float[] rise = { .005f,.014f,.018f,.022f,.043f,.056f,.050f,.042f,.035f };
        const int n=10;
        for (int j=0;j<z.Length;j++)
        for (int i=0;i<n;i++)
        {
            float a=i*2*Mathf.PI/n;
            v.Add(new Vector3(width[j]*Mathf.Cos(a),rise[j]+height[j]*Mathf.Sin(a),z[j]));
            c.Add(j>=7?Beak:j<=3 && Mathf.Sin(a)>.25f ? Silver : White);
            if(j==0) continue;
            int k=(j-1)*n+i, l=(j-1)*n+(i+1)%n;
            f.Add(k);f.Add(l);f.Add(k+n);f.Add(l);f.Add(l+n);f.Add(k+n);
        }
        foreach(int side in new[]{-1,1})
        {
            int j=v.Count;
            v.Add(new Vector3(0,.016f,-.18f)); v.Add(new Vector3(.065f*side,.025f,-.19f));
            v.Add(new Vector3(.11f*side,.003f,-.355f)); v.Add(new Vector3(.012f*side,.005f,-.325f));
            c.Add(Silver);c.Add(White);c.Add(White);c.Add(White);
            f.Add(j);f.Add(j+1);f.Add(j+2);f.Add(j);f.Add(j+2);f.Add(j+3);
        }
        return MakeMesh("Gull body and tail",v,c,f);
    }

    private static Mesh WingMesh()
    {
        var v = new List<Vector3>(); var c = new List<Color>(); var f = new List<int>();
        // Swept outer primaries and a raised wrist give the characteristic gull silhouette.
        float[] span = { 0,.15f,.30f,.40f,.49f,.57f,.63f };
        float[] leading = { .065f,.103f,.088f,.045f,-.024f,-.077f,-.13f };
        float[] trailing = { -.14f,-.16f,-.115f,-.128f,-.158f,-.16f,-.145f };
        float[] lift = { 0,.054f,.094f,.085f,.06f,.027f,0 };
        for(int i=0;i<span.Length;i++)
        {
            v.Add(new Vector3(span[i],lift[i],leading[i]));
            v.Add(new Vector3(span[i],lift[i]+.021f,Mathf.Lerp(leading[i],trailing[i],.43f)));
            v.Add(new Vector3(span[i],lift[i]-.006f,trailing[i]));
            Color coat = i<4?Silver:Ink;
            c.Add(i<5?coat:White);c.Add(coat);c.Add(i<4?White:Ink);
            if(i==0) continue;
            for(int j=0;j<2;j++)
            {
                int a=(i-1)*3+j;
                f.Add(a);f.Add(a+3);f.Add(a+1);f.Add(a+1);f.Add(a+3);f.Add(a+4);
            }
        }
        return MakeMesh("Gull flight feathers",v,c,f);
    }

    private static Mesh MakeMesh(string label, List<Vector3> vertices, List<Color> colors, List<int> faces)
    {
        var mesh = new Mesh { name=label };
        mesh.SetVertices(vertices); mesh.SetColors(colors); mesh.SetTriangles(faces,0);
        mesh.RecalculateNormals();
        return mesh;
    }

    private void OnDestroy()
    {
        if (body) Destroy(body);
        if (wing) Destroy(wing);
        if (plumage) Destroy(plumage);
    }
}
