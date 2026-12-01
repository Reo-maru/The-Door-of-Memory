using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>メッシュ・素材・Prefab・シーン参照はすべてUnity APIで生成する。</summary>
public static class MemoryNearFieldBuilder
{
    private const string Folder = "Assets/MemoryDemoNearField";

    // Unityの -executeMethod 用。Editor APIだけで既存Demo2を開いて設定する。
    public static void BuildFromCommandLine()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/demo2.unity");
        Build();
    }

    [MenuItem("Tools/Memory Demo/Add Conservative Near Field")]
    public static void Build()
    {
        var scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode || scene.path != "Assets/Scenes/demo2.unity" ||
            PrefabStageUtility.GetCurrentPrefabStage() != null)
            throw new InvalidOperationException("Demo2を開き、Play / Prefab Modeを終了してください。");
        var flow = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<DemoFlowController>(true)).Single();
        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets", "MemoryDemoNearField");
        var materials = new[] {
            MakeMaterial("Stone", new Color(0.34f,0.35f,0.35f), 0.12f),
            MakeMaterial("Graphite", new Color(0.07f,0.085f,0.09f), 0.38f, 0.65f),
            MakeMaterial("Wood", new Color(0.85f,0.78f,0.64f), 0.25f),
            MakeMaterial("Soil", new Color(0.075f,0.055f,0.035f), 0),
            MakeMaterial("LeavesDark", new Color(0.09f,0.17f,0.055f), 0.12f),
            MakeMaterial("LeavesLight", new Color(0.23f,0.31f,0.09f), 0.12f)
        };
        if (materials[2].mainTexture == null)
        {
            // プロジェクト内の木目を参照。元テクスチャのImport設定は変更しない。
            materials[2].mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Osaka_Land/textures/wood2.jpg");
            EditorUtility.SetDirty(materials[2]);
        }
        var bench = MakeModule("BenchModule", materials, false);
        var planter = MakeModule("PlanterModule", materials, true);
        var controller = flow.GetComponent<MemoryNearFieldController>();
        if (controller == null) controller = Undo.AddComponent<MemoryNearFieldController>(flow.gameObject);
        Undo.RecordObject(controller, "Connect conservative near field");
        controller.mover = flow.mover;
        controller.benchModule = bench;
        controller.planterModule = planter;
        EditorUtility.SetDirty(controller);
        PrefabUtility.RecordPrefabInstancePropertyModifications(controller);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        Validate();
        Debug.Log("[NearField] Demo2 saved: small side modules / original streets and buildings retained.");
    }

    private static Material MakeMaterial(string name, Color color, float smoothness, float metallic = 0)
    {
        string path = Folder + "/" + name + ".mat";
        var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing != null) return existing;
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) throw new Exception("URP Litが見つかりません。");
        var material = new Material(shader) { name = name, enableInstancing = true };
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Smoothness", smoothness);
        material.SetFloat("_Metallic", metallic);
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    private static GameObject MakeModule(string name, Material[] materials, bool planter)
    {
        string path = Folder + "/" + name + ".prefab";
        var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (existing != null) return existing;
        var mesh = new Geometry(materials.Length);
        mesh.Box(new Vector3(0,-0.12f,0), new Vector3(1.2f,0.25f,2.4f), 0, 0.015f);
        // 舗装の目地は実メッシュ。全体を1つのMeshRendererへまとめる。
        for (int x = 0; x < 3; x++)
            for (int z = 0; z < 6; z++)
                mesh.Box(new Vector3(-0.4f+x*0.4f,0.025f,-1+z*0.4f), new Vector3(0.392f,0.03f,0.392f), 0, 0.003f);
        if (planter) BuildPlanter(mesh);
        else BuildBench(mesh);
        var model = mesh.ToMesh(name);
        AssetDatabase.CreateAsset(model, Folder + "/" + name + ".asset");
        var root = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        try
        {
            root.GetComponent<MeshFilter>().sharedMesh = model;
            var renderer = root.GetComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = true;
            // 装飾はプレイヤーやCesiumの地面照会を妨げない。
            return PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
    }

    private static void BuildBench(Geometry g)
    {
        foreach (float z in new[] { -0.67f, 0.67f })
        {
            foreach (float x in new[] { -0.22f, 0.22f })
                g.Box(new Vector3(x,0.26f,z), new Vector3(0.055f,0.44f,0.06f), 1,0.006f);
            g.Box(new Vector3(0,0.42f,z),new Vector3(0.62f,0.06f,0.08f),1,0.006f);
            g.Box(new Vector3(0.25f,0.69f,z),new Vector3(0.055f,0.55f,0.055f),1,0.006f);
        }
        for (int i=0;i<6;i++)
            g.Box(new Vector3(-0.25f+i*0.1f,0.49f,0),new Vector3(0.09f,0.055f,1.88f),2,0.008f);
        for (int i=0;i<4;i++)
            g.Box(new Vector3(0.24f,0.66f+i*0.095f,0),new Vector3(0.055f,0.08f,1.88f),2,0.008f);
        foreach(float z in new[]{-0.84f,0.84f})
        {
            g.Box(new Vector3(-0.18f,0.61f,z),new Vector3(0.04f,0.22f,0.04f),1,0.005f);
            g.Box(new Vector3(0,0.73f,z),new Vector3(0.55f,0.045f,0.065f),1,0.008f);
        }
    }

    private static void BuildPlanter(Geometry g)
    {
        foreach(float x in new[]{-0.43f,0.43f})
            g.Box(new Vector3(x,0.35f,0),new Vector3(0.09f,0.62f,1.9f),1,0.01f);
        foreach(float z in new[]{-0.91f,0.91f})
            g.Box(new Vector3(0,0.35f,z),new Vector3(0.8f,0.62f,0.09f),1,0.01f);
        g.Box(new Vector3(0,0.58f,0),new Vector3(0.78f,0.08f,1.75f),3,0.005f);
        var random = new System.Random(8421);
        for(int tuft=0;tuft<9;tuft++)
        {
            var center = new Vector3((tuft%3-1)*0.24f,0.63f,(tuft/3-1)*0.58f);
            for(int blade=0;blade<16;blade++)
            {
                float angle=(float)random.NextDouble()*Mathf.PI*2;
                float length=0.30f+(float)random.NextDouble()*0.38f;
                Vector3 direction=new Vector3(Mathf.Sin(angle),0,Mathf.Cos(angle));
                Vector3 across=Vector3.Cross(Vector3.up,direction);
                for(int segment=0;segment<4;segment++)
                {
                    float a=segment/4f,b=(segment+1)/4f;
                    Vector3 p=center+Vector3.up*(length*(a-0.2f*a*a))+direction*(length*0.45f*a*a);
                    Vector3 q=center+Vector3.up*(length*(b-0.2f*b*b))+direction*(length*0.45f*b*b);
                    float wa=0.014f*(1-a)+0.001f,wb=0.014f*(1-b)+0.001f;
                    var face=new[]{p-across*wa,p+across*wa,q+across*wb,q-across*wb};
                    g.Face(face,Vector3.Cross(across,q-p),4+blade%2);
                    g.Face(face.Reverse().ToArray(),-Vector3.Cross(across,q-p),4+blade%2);
                }
            }
        }
    }

    private sealed class Geometry
    {
        private readonly List<Vector3> vertices=new List<Vector3>();
        private readonly List<Vector3> normals=new List<Vector3>();
        private readonly List<Vector2> uv=new List<Vector2>();
        private readonly List<int>[] triangles;
        public Geometry(int materials) { triangles=Enumerable.Range(0,materials).Select(_=>new List<int>()).ToArray(); }
        public void Face(Vector3[] points,Vector3 outward,int material)
        {
            if(Vector3.Dot(Vector3.Cross(points[1]-points[0],points[2]-points[0]),outward)<0) Array.Reverse(points);
            Vector3 normal=Vector3.Cross(points[1]-points[0],points[2]-points[0]).normalized;
            int start=vertices.Count;
            foreach(var p in points)
            {
                vertices.Add(p); normals.Add(normal);
                uv.Add(Mathf.Abs(normal.y)>0.5f?new Vector2(p.z,p.x):new Vector2(p.z+p.x,p.y));
            }
            for(int i=1;i<points.Length-1;i++) { triangles[material].Add(start);triangles[material].Add(start+i);triangles[material].Add(start+i+1); }
        }
        public void Box(Vector3 center,Vector3 size,int material,float bevel)
        {
            Vector3 h=size*0.5f;
            float b=Mathf.Min(bevel,Mathf.Min(h.x,Mathf.Min(h.y,h.z))*0.5f);
            Vector3 inner=h-Vector3.one*b;
            for(int axis=0;axis<3;axis++) for(int sign=-1;sign<=1;sign+=2)
            {
                int a=(axis+1)%3,c=(axis+2)%3;
                var points=new Vector3[4];
                for(int i=0;i<4;i++) { var p=Vector3.zero;p[axis]=sign*h[axis];p[a]=(i<2?-1:1)*inner[a];p[c]=(i==0||i==3?-1:1)*inner[c];points[i]=center+p; }
                var normal=Vector3.zero;normal[axis]=sign; Face(points,normal,material);
            }
            for(int edge=0;edge<3;edge++) for(int sa=-1;sa<=1;sa+=2) for(int sb=-1;sb<=1;sb+=2)
            {
                int a=(edge+1)%3,c=(edge+2)%3;
                var points=new Vector3[4];
                for(int i=0;i<4;i++) { var p=Vector3.zero;p[edge]=(i<2?-1:1)*inner[edge];bool first=i==0||i==3;p[a]=sa*(first?h[a]:inner[a]);p[c]=sb*(first?inner[c]:h[c]);points[i]=center+p; }
                var normal=Vector3.zero;normal[a]=sa;normal[c]=sb;Face(points,normal,material);
            }
            for(int sx=-1;sx<=1;sx+=2) for(int sy=-1;sy<=1;sy+=2) for(int sz=-1;sz<=1;sz+=2)
            {
                var sign=new Vector3(sx,sy,sz);var corner=Vector3.Scale(inner,sign);
                Face(new[]{center+corner+new Vector3(sx*b,0,0),center+corner+new Vector3(0,sy*b,0),center+corner+new Vector3(0,0,sz*b)},sign,material);
            }
        }
        public Mesh ToMesh(string name)
        {
            var mesh=new Mesh{name=name,indexFormat=IndexFormat.UInt32,subMeshCount=triangles.Length};
            mesh.SetVertices(vertices);mesh.SetNormals(normals);mesh.SetUVs(0,uv);
            for(int i=0;i<triangles.Length;i++) mesh.SetTriangles(triangles[i],i);
            mesh.RecalculateBounds(); return mesh;
        }
    }

    [MenuItem("Tools/Memory Demo/Validate Conservative Near Field")]
    public static void Validate()
    {
        var c=SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<MemoryNearFieldController>(true)).Single();
        if(c.mover==null || c.benchModule==null || c.planterModule==null) throw new Exception("近景の参照がありません。");
        foreach(var prefab in new[]{c.benchModule,c.planterModule})
        {
            var mesh=prefab.GetComponent<MeshFilter>().sharedMesh;
            if(mesh==null || mesh.vertexCount>30000 || mesh.bounds.size.x>1.21f || mesh.bounds.size.z>2.41f ||
                prefab.GetComponentsInChildren<Collider>().Length!=0) throw new Exception("モデルの範囲・負荷を確認してください。");
        }
        bool[] ok={true,true,true,true,true};
        if(!MemoryNearFieldController.TryGetBaseHeight(new[]{10.0,10.02,10.03,10.04,10.01},ok,10,0.18,out _) ||
            MemoryNearFieldController.TryGetBaseHeight(new[]{10.0,10.0,11.0,10.0,10.0},ok,10,0.18,out _) ||
            MemoryNearFieldController.TryGetBaseHeight(new[]{20.0,20.0,20.0,20.0,20.0},ok,10,0.18,out _) ||
            MemoryNearFieldController.TryGetBaseHeight(new[]{double.NaN,10.0,10.0,10.0,10.0},ok,10,0.18,out _))
            throw new Exception("地面判定テストに失敗しました。");
        Debug.Log("[NearField] Validation passed: compact meshes / footprint / valid ground / slopes and roofs rejected.");
    }

    [MenuItem("Tools/Memory Demo/Check Near Field in Play Mode")]
    public static void CheckRuntime()
    {
        if (!EditorApplication.isPlaying) throw new Exception("Play中に実行してください。");
        var scene = SceneManager.GetActiveScene();
        var controller = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<MemoryNearFieldController>()).Single();
        var mover = controller.mover;
        var tiles = mover.surfaceTileset;
        var camera = mover.flyToController.GetComponent<Camera>();
        var roots = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<Transform>())
            .Count(x => x.name == "Memory Near Field (Runtime)");
        Debug.Log($"[NearField] Runtime: modules={controller.ModuleCount}, preparing={controller.IsPreparing}, roots={roots}, " +
            $"searching={mover.IsSearching}, tilesActive={tiles.isActiveAndEnabled}, cameraActive={camera.isActiveAndEnabled}, " +
            $"load={tiles.ComputeLoadProgress():F1}, renderers={tiles.GetComponentsInChildren<MeshRenderer>().Length}");
        if (controller.IsPreparing || controller.ModuleCount < 1 || controller.ModuleCount > 4 || roots != 1)
            throw new Exception("[NearField] 表示確認未完了。街への到着と配置ログを確認してください。");
        var flow = controller.GetComponent<DemoFlowController>();
        if (flow.searchButton.onClick.GetPersistentEventCount() != 2 || flow.loadingScreen.IsCovered)
            throw new Exception("[NearField] 検索UIと暗幕の状態を確認してください。");
        Debug.Log("[NearField] Runtime check passed: models visible / one group / existing search connection / scene revealed.");
    }
}
