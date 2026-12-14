using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace SolarVoyage.Client.Render
{
    /// <summary>
    /// 폭발 연기(Blast)를 작은 화면에 따로 그려 원래 화면에 합친다. 광선을 따라 쌓는 계산이 무거워서다.
    /// 합치는 것은 투명한 것들 사이에서 (파편보다 나중, 빛 번짐보다 먼저) 한 번 한다.
    /// </summary>
    public sealed class BlastPass : ScriptableRenderPass
    {
        private static readonly int LowTex = Shader.PropertyToID("_SV_BlastTex");
        private static BlastPass _it;
        private readonly List<(Renderer r, Material m)> _items = new();
        private readonly Material _join = RenderAssets.Material("BlastJoin");

        /// <summary>작은 화면의 세로 크기 한도 (px).</summary>
        public int MaxHeight = 600;

        private sealed class Data { public List<(Renderer r, Material m)> Items; }

        public static BlastPass Instance => _it ??= new BlastPass();

        private BlastPass()
        {
            renderPassEvent = RenderPassEvent.AfterRenderingSkybox;
            ConfigureInput(ScriptableRenderPassInput.Depth);
            RenderPipelineManager.beginCameraRendering += (_, cam) =>
            {
                if (_items.Count > 0 && cam.cameraType == CameraType.Game)
                    cam.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(this);
            };
        }

        public void Add(Renderer r, Material m) => _items.Add((r, m));
        public void Clear() => _items.Clear();

        /// <summary>이번 프레임에 합치는 그림을 넣는다.</summary>
        public void Submit()
        {
            if (_items.Count > 0)
                Graphics.RenderPrimitives(new RenderParams(_join) { worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e15f) }, MeshTopology.Triangles, 3);
        }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
        {
            var res = frame.Get<UniversalResourceData>();
            var size = frame.Get<UniversalCameraData>().cameraTargetDescriptor;
            var k = Mathf.Min(0.5f, MaxHeight / (float)size.height);
            var low = graph.CreateTexture(new TextureDesc(Mathf.Max(1, (int)(size.width * k)), Mathf.Max(1, (int)(size.height * k)))
            {
                name = "Blast Low", format = UnityEngine.Experimental.Rendering.GraphicsFormat.R16G16B16A16_SFloat,
                clearBuffer = true, clearColor = Color.clear, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
            });
            using var b = graph.AddRasterRenderPass<Data>("Blast Low", out var data);
            data.Items = _items;
            b.SetRenderAttachment(low, 0);
            if (res.cameraDepthTexture.IsValid())
                b.UseTexture(res.cameraDepthTexture);
            b.AllowPassCulling(false);
            b.SetGlobalTextureAfterPass(low, LowTex);
            b.SetRenderFunc(static (Data d, RasterGraphContext c) =>
            {
                foreach (var (r, m) in d.Items)
                    if (r != null)
                        c.cmd.DrawRenderer(r, m, 0, 0);
            });
        }
    }
}
