using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SolarVoyage.Client.Render
{
    /// <summary>너무 작아서 안 보이는 천체를 화면에 점으로 (실제 크기는 그대로, 표시만 돕는다 — 00 문서 3번).</summary>
    public sealed class DotsView
    {
        private readonly Mesh _mesh = new() { name = "Dots", indexFormat = IndexFormat.UInt32 };
        private readonly Material _mat;
        private readonly List<Vector3> _v = new();
        private readonly List<Vector2> _uv = new(), _uv2 = new();
        private readonly List<Color> _c = new();
        private readonly List<int> _t = new();
        private static readonly Vector2[] Corners = { new(-1, -1), new(1, -1), new(1, 1), new(-1, 1) };

        public DotsView()
        {
            _mat = RenderAssets.Material("Points");
            _mat.SetFloat("_AtInfinity", 0);
        }

        public void Begin()
        {
            _v.Clear(); _uv.Clear(); _uv2.Clear(); _c.Clear(); _t.Clear();
        }

        public void Add(Vector3 cameraRelative, float pixelRadius, Color color)
        {
            var b = _v.Count;
            for (var k = 0; k < 4; k++)
            {
                _v.Add(cameraRelative);
                _uv.Add(Corners[k]);
                _uv2.Add(new Vector2(pixelRadius, 0));
                _c.Add(color);
            }
            _t.Add(b); _t.Add(b + 2); _t.Add(b + 1);
            _t.Add(b); _t.Add(b + 3); _t.Add(b + 2);
        }

        public void Draw()
        {
            _mesh.Clear();
            if (_v.Count == 0)
                return;
            _mesh.SetVertices(_v);
            _mesh.SetUVs(0, _uv);
            _mesh.SetUVs(1, _uv2);
            _mesh.SetColors(_c);
            _mesh.SetTriangles(_t, 0);
            _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e15f);
            Graphics.RenderMesh(new RenderParams(_mat) { worldBounds = _mesh.bounds }, _mesh, 0, Matrix4x4.identity);
        }
    }
}
