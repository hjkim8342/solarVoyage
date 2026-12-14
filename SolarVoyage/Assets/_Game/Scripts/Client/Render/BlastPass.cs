using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace SolarVoyage.Client.Render
{
    /// <summary>
    /// 초신성의 성운(Blast)을 작은 화면에 따로 그려 원래 화면에 합친다. 광선을 따라 쌓는 계산이 무거워서다.
    /// 불투명한 것(우주선 · 천체)을 다 그린 뒤에 합치고, 그 깊이를 직접 읽어 앞에 있는 것은 가리지 않는다.
    /// (URP의 _CameraDepthTexture는 이때 비어 있어서 성운이 우주선 앞에 나왔다.)
    /// </summary>
    public sealed class BlastPass : ScriptableRenderPass
    {
        private static readonly int LowTex = Shader.PropertyToID("_SV_BlastTex"), DepthTex = Shader.PropertyToID("_SV_Depth"),
            LowSize = Shader.PropertyToID("_SV_LowSize");
        private static BlastPass _it;
        private readonly List<(Renderer r, Material m)> _items = new();
        private readonly Material _join = RenderAssets.Material("BlastJoin");

        /// <summary>작은 화면의 세로 크기 한도 (px).</summary>
        public int MaxHeight = 600;

        private sealed class Data
        {
            public List<(Renderer r, Material m)> Items;
            public Material Join;
            public TextureHandle Low, Depth;
            public Vector4 Size;
        }

        public static BlastPass Instance => _it ??= new BlastPass();

        private BlastPass()
        {
            renderPassEvent = RenderPassEvent.AfterRenderingSkybox;
            RenderPipelineManager.beginCameraRendering += (_, cam) =>
            {
                if (_items.Count > 0 && cam.cameraType == CameraType.Game)
                    cam.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(this);
            };
        }

        public void Add(Renderer r, Material m) => _items.Add((r, m));
        public void Clear() => _items.Clear();

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
        {
            var res = frame.Get<UniversalResourceData>();
            var size = frame.Get<UniversalCameraData>().cameraTargetDescriptor;
            var k = Mathf.Min(0.5f, MaxHeight / (float)size.height);
            int w = Mathf.Max(1, (int)(size.width * k)), h = Mathf.Max(1, (int)(size.height * k));
            var low = graph.CreateTexture(new TextureDesc(w, h)
            {
                name = "Blast Low", format = UnityEngine.Experimental.Rendering.GraphicsFormat.R16G16B16A16_SFloat,
                clearBuffer = true, clearColor = Color.clear, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
            });
            var depth = res.activeDepthTexture;
            using (var b = graph.AddRasterRenderPass<Data>("Blast Low", out var data))
            {
                data.Items = _items;
                data.Size = new Vector4(w, h);
                data.Depth = depth;
                b.SetRenderAttachment(low, 0);
                b.UseTexture(depth);
                b.AllowGlobalStateModification(true);
                b.SetRenderFunc(static (Data d, RasterGraphContext c) =>
                {
                    c.cmd.SetGlobalTexture(DepthTex, d.Depth, RenderTextureSubElement.Depth);
                    c.cmd.SetGlobalVector(LowSize, d.Size);
                    foreach (var (r, m) in d.Items)
                        if (r != null)
                            c.cmd.DrawRenderer(r, m, 0, 0);
                });
            }
            using (var b = graph.AddRasterRenderPass<Data>("Blast Join", out var data))
            {
                data.Join = _join;
                data.Low = low;
                data.Depth = depth;
                b.SetRenderAttachment(res.activeColorTexture, 0);
                b.UseTexture(low);
                b.UseTexture(depth);
                b.AllowGlobalStateModification(true);
                b.SetRenderFunc(static (Data d, RasterGraphContext c) =>
                {
                    c.cmd.SetGlobalTexture(DepthTex, d.Depth, RenderTextureSubElement.Depth);
                    c.cmd.SetGlobalTexture(LowTex, d.Low);
                    c.cmd.DrawProcedural(Matrix4x4.identity, d.Join, 0, MeshTopology.Triangles, 3);
                });
            }
        }
    }
}
