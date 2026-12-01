using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

/// <summary>Unity 6 RenderGraph。街の描画を残す画素はdiscard、それ以外は透明にする。</summary>
public sealed class DoorPortalRendererFeature : ScriptableRendererFeature
{
    public Shader portalShader;
    private Material material;
    private PortalPass pass;

    public override void Create()
    {
        CoreUtils.Destroy(material);
        if (portalShader != null) material = CoreUtils.CreateEngineMaterial(portalShader);
        pass = new PortalPass { renderPassEvent = RenderPassEvent.AfterRenderingTransparents };
    }
    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData data)
    {
        var view = data.cameraData.camera.GetComponent<DoorPortalView>();
        if (material == null || view == null || !view.isActiveAndEnabled || !(view.NeedsDoorMask || view.ShowingSafetyFrame)) return;
        pass.material = material;
        renderer.EnqueuePass(pass);
    }
    protected override void Dispose(bool disposing) => CoreUtils.Destroy(material);

    private sealed class PortalPass : ScriptableRenderPass
    {
        public Material material;
        private sealed class Data { public Material material; public MaterialPropertyBlock properties; public int shaderPass; }
        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
        {
            var resources = frame.Get<UniversalResourceData>();
            var camera = frame.Get<UniversalCameraData>().camera;
            var view = camera.GetComponent<DoorPortalView>();
            if (view == null) return;
            bool safety = view.ShowingSafetyFrame;
            if (!safety && !view.NeedsDoorMask) return;
            using (var builder = graph.AddRasterRenderPass<Data>(safety ? "Loading Safety Film" : "Tracked Door Passthrough Aperture", out var data))
            {
                data.material = material;
                data.properties = new MaterialPropertyBlock();
                data.shaderPass = safety ? 1 : 0;
                if (safety) view.FillSafetyProperties(data.properties);
                else view.FillProperties(data.properties);
                // 部分描画なので既存の街の色をloadする。テクスチャ複製や単眼RTは不要。
                builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                builder.SetRenderFunc(static (Data d, RasterGraphContext context) =>
                    context.cmd.DrawProcedural(Matrix4x4.identity, d.material, d.shaderPass, MeshTopology.Triangles, 3, 1, d.properties));
            }
        }
    }
}
