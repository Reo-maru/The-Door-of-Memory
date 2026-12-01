using System;
using System.Collections.Generic;
using UnityEngine;

// A batch contains many patches but uses only one renderer and a single draw material.
internal sealed class MappedGroundDetails
{
    readonly List<Vector3> vertices = new List<Vector3>();
    readonly List<Color32> colors = new List<Color32>();
    readonly List<Vector2> uv = new List<Vector2>();
    readonly List<Vector2> vegetation = new List<Vector2>();
    readonly List<Vector2> detailUV = new List<Vector2>();
    readonly List<int> triangles = new List<int>();
    Vector2 plant;
    static readonly Color GrassRoot = new Color(.22f,.33f,.15f), GrassTip = new Color(.62f,.72f,.29f);
    static readonly Color RockSide = new Color(.37f,.39f,.38f), RockTop = new Color(.59f,.58f,.53f);

    int Vertex(Vector3 p, Color color, Vector2 data, Vector2 textureUV = default)
    {
        int i = vertices.Count;
        vertices.Add(p); colors.Add(color); uv.Add(data); vegetation.Add(plant);
        detailUV.Add(textureUV);
        return i;
    }
    void Triangle(int a, int b, int c) { triangles.Add(a); triangles.Add(b); triangles.Add(c); }
    static float Range(System.Random r, float a, float b) => Mathf.Lerp(a, b, (float)r.NextDouble());

    public void AddGrass(Vector3 center, int seed)
    {
        var random = new System.Random(seed);
        float hue = Range(random, .82f, 1.12f);
        plant = new Vector2(1, Range(random,0f,1f));
        int clumps = random.Next(5,10);
        float height = Range(random,.73f,1.17f);
        for (int clump = 0; clump < clumps; clump++)
        {
            float angle = Range(random, 0f, 6.2832f);
            float radius = Range(random, 0f, 1.02f);
            var foot = center + new Vector3(Mathf.Sin(angle) * radius, -.055f, Mathf.Cos(angle) * radius);
            for (int blade = 0; blade < 4; blade++)
            {
                float turn = angle + blade * 2.40f;
                Vector3 dir = new Vector3(Mathf.Cos(turn),0f,Mathf.Sin(turn));
                Vector3 side = new Vector3(-dir.z,0f,dir.x) * Range(random,.014f,.041f);
                float h = Range(random, .16f, .42f) * height;
                Vector3 root = foot + dir * Range(random, .01f, .07f);
                Vector3 mid = root + dir * h * .24f + Vector3.up * h * .64f;
                int a = Vertex(root - side, GrassRoot * hue, Vector2.zero);
                int b = Vertex(root + side, GrassRoot * hue, Vector2.zero);
                int c = Vertex(mid - side * .52f, Color.Lerp(GrassRoot, GrassTip,.50f) * hue, new Vector2(0f,.50f));
                int d = Vertex(mid + side * .52f, Color.Lerp(GrassRoot, GrassTip,.68f) * hue, new Vector2(0f,.50f));
                int tip = Vertex(root + dir * h * .74f + Vector3.up * h, GrassTip * hue, Vector2.up);
                Triangle(a,c,b); Triangle(b,c,d); Triangle(c,tip,d);
            }
        }
    }

    public void AddRock(Vector3 center, int seed)
    {
        var r = new System.Random(seed);
        plant = Vector2.zero;
        Rock(center,r,Range(r,.38f,.98f));
        if (r.Next(3) != 0)
        {
            float a = Range(r,0f,Mathf.PI*2);
            Rock(center + new Vector3(Mathf.Cos(a)*.79f,0f,Mathf.Sin(a)*.79f), r, Range(r,.18f,.38f));
        }
    }

    void Rock(Vector3 center, System.Random r, float width)
    {
        float turn = Range(r,0f,6.2832f);
        float depth = width * Range(r,.57f,.96f), height = width * Range(r,.38f,.91f);
        float shade = Range(r,.86f,1.13f);
        var right = new Vector3(Mathf.Cos(turn),0f,Mathf.Sin(turn));
        var forward = new Vector3(-right.z,0f,right.x);
        const int sides = 7;
        var baseRing = new Vector3[sides]; var ledge = new Vector3[sides];
        for (int i=0; i<sides; i++)
        {
            float a = i * Mathf.PI * 2 / sides + Range(r,-.13f,.13f);
            Vector3 rad = (right * (Mathf.Cos(a)*width) + forward * (Mathf.Sin(a)*depth)) * Range(r,.77f,1.03f);
            baseRing[i] = center + rad - Vector3.up * .25f;
            ledge[i] = center + rad * Range(r,.58f,.83f) + Vector3.up * height * Range(r,.45f,.81f);
        }
        Vector3 crown = center + right * width * Range(r,-.26f,.26f) + Vector3.up * height;
        for (int i=0; i<sides; i++)
        {
            int next = (i+1)%sides;
            float facet = Range(r,.92f,1.08f)*shade;
            int a = Vertex(baseRing[i], RockSide*facet, Vector2.right);
            int b = Vertex(baseRing[next], RockSide*facet, Vector2.right);
            int c = Vertex(ledge[i], RockTop*facet, Vector2.right);
            int d = Vertex(ledge[next], RockTop*facet, Vector2.right);
            Triangle(a,c,b); Triangle(b,c,d);
            int top = Vertex(crown, RockTop*shade, Vector2.right);
            Triangle(c,top,d);
        }
    }

    // The individual trunks illustrate the mapped woodland extent. Fruit rows stay
    // low, scrub stays close to the ground, and broadleaf and conifer crowns differ in silhouette.
    public void AddTree(Vector3 foot, int seed, JapanLandCover.Kind kind, bool close = true)
    {
        var r = new System.Random(seed);
        bool orchard = kind == JapanLandCover.Kind.Orchard, scrub = kind == JapanLandCover.Kind.Scrub;
        bool cherry = kind == JapanLandCover.Kind.Cherry;
        bool evergreen = kind == JapanLandCover.Kind.Wood && r.Next(5) == 0;
        float h = scrub ? Range(r,.7f,2.1f) : orchard ? Range(r,2.8f,4.3f) : Range(r,6.6f,11.7f);
        float width = h * (scrub ? Range(r,.63f,1.1f) : cherry ? Range(r,.32f,.45f) :
            evergreen ? Range(r,.18f,.24f) : Range(r,.25f,.35f));
        float turn = Range(r,0,Mathf.PI*2);
        plant = Vector2.zero;
        var wood = Color.Lerp(new Color(.27f,.21f,.17f),new Color(.46f,.38f,.27f),Range(r,0f,1f));
        var fork = foot + new Vector3(Mathf.Cos(turn)*.045f,cherry ? .31f : orchard ? .36f : .44f,Mathf.Sin(turn)*.045f)*h;
        var tip = fork + Vector3.up*(h*.35f);
        if (!scrub)
        {
            Branch(foot-Vector3.up*.13f,fork,h*.028f,h*.019f,wood);
            Branch(fork,tip,h*.019f,h*.008f,wood);
        }
        Color leaf = evergreen ? new Color(.19f,.38f,.29f) :
            Color.Lerp(new Color(.24f,.43f,.24f),new Color(.42f,.58f,.23f),Range(r,0,1));
        float variety = Range(r,0f,1f);
        if (evergreen)
        {
            plant = new Vector2(3,variety);
            for (int tier=0; tier<3; tier++)
                Crown(foot + Vector3.up * h*(.28f + tier*.18f),width*(1f-tier*.22f),
                    h*(.43f-tier*.035f),turn + tier*.55f,leaf,r,true,false);
            return;
        }
        plant = new Vector2(cherry ? 4 : 2,variety);
        Crown(foot + Vector3.up*h*(cherry ? .64f : .43f),width*(cherry ? .58f : .83f),
            h*(cherry ? .30f : .57f),turn,leaf,r,false,close);
        int arms = scrub ? 3 : cherry ? r.Next(5,7) : r.Next(3,5);
        for (int i=0; i<arms; i++)
        {
            float angle = turn + Mathf.PI*2*i/arms + Range(r,-.23f,.23f);
            var offset = new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle))*width*
                (cherry ? Range(r,.57f,1.05f) : Range(r,.38f,.62f));
            var baseOfCrown = foot + offset + Vector3.up*h*(cherry ? Range(r,.42f,.62f) : Range(r,.31f,.47f));
            if (!scrub)
            {
                plant = Vector2.zero;
                if (cherry)
                {
                    var elbow=Vector3.Lerp(fork,baseOfCrown,.52f)-Vector3.up*.05f*h;
                    Branch(fork,elbow,h*.016f,h*.011f,wood);
                    Branch(elbow,baseOfCrown+Vector3.up*.08f*h,h*.011f,h*.004f,wood);
                }
                else Branch(fork-Vector3.up*.10f*h,baseOfCrown+Vector3.up*.20f*h,h*.013f,h*.005f,wood);
            }
            plant = new Vector2(cherry ? 4 : 2,variety);
            Crown(baseOfCrown,width*Range(r,.54f,.74f),h*(cherry ? Range(r,.21f,.36f) : Range(r,.34f,.51f)),
                angle,leaf*Range(r,.90f,1.06f),r,false,close);
        }
    }

    void Branch(Vector3 start, Vector3 end, float baseRadius, float topRadius, Color bark)
    {
        const int sides = 6;
        var axis = (end-start).normalized;
        var x = Vector3.Cross(axis,Vector3.forward).normalized;
        var z = Vector3.Cross(x,axis);
        int first = vertices.Count;
        float repeats=(end-start).magnitude / Mathf.Max(.2f,baseRadius*5f);
        for (int i=0; i<=sides; i++)
        {
            float a = i*Mathf.PI*2/sides;
            var radial = x*Mathf.Cos(a) + z*Mathf.Sin(a);
            Vertex(start+radial*baseRadius,bark*.72f,new Vector2(3,0),new Vector2((float)i/sides,0));
            Vertex(end+radial*topRadius,bark,new Vector2(3,0),new Vector2((float)i/sides,repeats));
        }
        for (int i=0; i<sides; i++)
        {
            int a=first+i*2, b=first+(i+1)*2;
            Triangle(a,a+1,b); Triangle(b,a+1,b+1);
        }
    }

    void Crown(Vector3 bottom, float radius, float height, float turn, Color leaves, System.Random r, bool pointed, bool close)
    {
        const int sides = 8;
        bool cherry=plant.x==4;
        var sway = new Vector2(cherry ? 5 : 4,.68f);
        int low = Vertex(bottom,leaves*.62f,sway);
        int lower = vertices.Count;
        for (int i=0; i<sides; i++)
        {
            float a = turn + i*Mathf.PI*2/sides;
            var radial = new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
            float breadth = radius*Range(r,.82f,1.08f);
            Vertex(bottom+radial*breadth+Vector3.up*height*Range(r,.12f,.29f),leaves*Range(r,.71f,.91f),sway);
            Vertex(bottom+radial*breadth*(pointed ? .38f : .83f)+Vector3.up*height*Range(r,.57f,.75f),
                leaves*Range(r,.94f,1.12f),sway);
            Vertex(bottom+radial*breadth*(pointed ? .15f : .49f)+Vector3.up*height*Range(r,.84f,.92f),
                leaves*Range(r,1.01f,1.15f),sway);
        }
        int top = Vertex(bottom+Vector3.up*height,leaves*1.20f,sway);
        for (int i=0; i<sides; i++)
        {
            int a=lower+3*i, b=lower+3*((i+1)%sides);
            Triangle(low,a,b); Triangle(a,a+1,b); Triangle(b,a+1,b+1);
            Triangle(a+1,a+2,b+1); Triangle(b+1,a+2,b+2); Triangle(a+2,top,b+2);
        }
        if (!close && !cherry) return;
        // Real alpha-cut leaf sprigs soften the silhouette near the balloon.
        // The opaque crown underneath keeps the distant canopy stable between both eyes.
        var leafSway = new Vector2(2,1);
        int sprays = close ? (radius > 1.5f ? 15 : 9) : 5;
        for (int i=0; i<sprays; i++)
        {
            float a=turn+i*2.39996f+Range(r,-.28f,.28f);
            var outwards=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
            var across=new Vector3(-outwards.z,0,outwards.x);
            float sector=Mathf.Repeat(a-turn,Mathf.PI*2)*sides/(Mathf.PI*2);
            int sideIndex=Mathf.FloorToInt(sector);
            float layer=Range(r,.03f,1.75f);
            int ring=Mathf.FloorToInt(layer);
            int left=lower+3*sideIndex+ring, right=lower+3*((sideIndex+1)%sides)+ring;
            var edge=Vector3.Lerp(vertices[left],vertices[right],sector-sideIndex);
            var nextEdge=Vector3.Lerp(vertices[left+1],vertices[right+1],sector-sideIndex);
            float size=Mathf.Clamp(radius*Range(r,.38f,.63f),.23f,1.05f);
            var stem=Vector3.Lerp(edge,nextEdge,layer-ring)-outwards*size*.075f;
            var hanging=stem+outwards*(size*.48f)-Vector3.up*(size*.75f);
            var side=across*(size*.51f);
            var color=leaves*Range(r,.93f,1.14f);
            if (cherry)
            {
                // Clusters sit at the tips of the crown's own lateral branches.
                // Their season weight is evaluated per spray by the shared shader.
                Vector2 foliage=plant;
                plant=new Vector2(4,Range(r,.04f,.81f));
                Vector3 flowerCentre=stem+outwards*size*.26f+Vector3.up*size*.04f;
                Vector3 flowerSide=across*size*Range(r,.28f,.46f);
                Vector3 flowerUp=(Vector3.up*.85f-outwards*.35f)*flowerSide.magnitude;
                var petals=new Vector2(6,.92f);
                int flower=Vertex(flowerCentre-flowerSide-flowerUp,Color.white,petals,Vector2.zero);
                Vertex(flowerCentre+flowerSide-flowerUp,Color.white,petals,Vector2.right);
                Vertex(flowerCentre-flowerSide+flowerUp,Color.white,petals,Vector2.up);
                Vertex(flowerCentre+flowerSide+flowerUp,Color.white,petals,Vector2.one);
                Triangle(flower,flower+2,flower+1); Triangle(flower+2,flower+3,flower+1);
                plant=foliage;
            }
            if (!close) continue;
            int start=Vertex(stem-side,color,leafSway,new Vector2(0,1));
            Vertex(stem+side,color,leafSway,new Vector2(1,1));
            Vertex(hanging-side,color,leafSway,new Vector2(0,0));
            Vertex(hanging+side,color,leafSway,new Vector2(1,0));
            Triangle(start,start+1,start+2); Triangle(start+2,start+1,start+3);
        }
    }

    internal Mesh ToMesh()
    {
        if (vertices.Count == 0) return null;
        var mesh = new Mesh { name = "地図の植生・露岩" };
        if (vertices.Count>65535) mesh.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(vertices); mesh.SetColors(colors); mesh.SetUVs(0,uv);
        mesh.SetUVs(1,vegetation);
        mesh.SetUVs(2,detailUV);
        mesh.SetTriangles(triangles,0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
        mesh.UploadMeshData(true);
        return mesh;
    }
}
