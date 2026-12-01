using CesiumForUnity;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

/// <summary>Paint the virtual city before the door aperture and guide overlay are composited.</summary>
public sealed class MemoryCityColorPass : FullScreenPassRendererFeature
{
    public Material illustratedSky;
    private HazePass haze;

    public override void Create()
    {
        base.Create();
        haze = new HazePass();
        haze.ConfigureInput(ScriptableRenderPassInput.Depth);
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData data)
    {
        var camera = data.cameraData.camera;
        if (camera.cameraType != CameraType.Game || illustratedSky == null || RenderSettings.skybox != illustratedSky) return;
        if (camera.TryGetComponent<DoorPortalView>(out var door))
        {
            if (!door.DrawingAperture) return;
        }
        else if (!camera.TryGetComponent<CesiumFlyToController>(out _)) return;
        base.AddRenderPasses(renderer, ref data);
        if (passMaterial == null || passMaterial.passCount < 2) return;
        haze.material = passMaterial;
        haze.renderPassEvent = (RenderPassEvent)injectionPoint;
        renderer.EnqueuePass(haze);
    }

    // Blend mist onto the city colour directly. Depth keeps nearby subjects sharp and the sky untouched.
    private sealed class HazePass : ScriptableRenderPass
    {
        public Material material;
        private sealed class Data { public Material material; }
        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
        {
            var resources = frame.Get<UniversalResourceData>();
            if (!resources.cameraDepthTexture.IsValid()) return;
            using (var builder = graph.AddRasterRenderPass<Data>("Illustrated city aerial perspective", out var data))
            {
                data.material = material;
                builder.UseTexture(resources.cameraDepthTexture, AccessFlags.Read);
                builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                builder.SetRenderFunc(static (Data d, RasterGraphContext context) =>
                    context.cmd.DrawProcedural(Matrix4x4.identity, d.material, 1, MeshTopology.Triangles, 3, 1));
            }
        }
    }
}
