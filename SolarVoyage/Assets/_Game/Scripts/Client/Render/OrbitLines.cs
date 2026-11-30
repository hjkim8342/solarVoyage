using System.Collections.Generic;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Math;
using UnityEngine;
using UnityEngine.Rendering;

namespace SolarVoyage.Client.Render
{
    /// <summary>궤도선 · 진행 방향 선 (전술 오버레이에 포함, Cmd/Ctrl+V로 켜고 끔).</summary>
    public sealed class OrbitLines
    {
        private const int Samples = 384;
        private readonly Mesh _mesh = new() { name = "OrbitLines", indexFormat = IndexFormat.UInt32 };
        private readonly Material _mat = RenderAssets.Material("Line");
        private readonly List<Vector3> _v = new();
        private readonly List<Color> _c = new();
        private readonly List<int> _i = new();

        public static readonly Color PlanetColor = new(0.35f, 0.55f, 0.95f, 0.22f);
        public static readonly Color MoonColor = new(0.55f, 0.65f, 0.85f, 0.22f);
        public static readonly Color SelectedColor = new(0.45f, 0.9f, 1f, 0.75f);

        public void Begin()
        {
            _v.Clear(); _c.Clear(); _i.Clear();
        }

        /// <summary>천체 궤도 한 바퀴. 지금 위치 근처는 촘촘하게 (긴 궤도에서도 선이 천체를 지나가게).</summary>
        public void AddOrbit(Body b, double time, Vec3d cameraPos, Color color)
        {
            if (b.Orbit == null || b.Orbit.SemiMajorAxis <= 0)
                return;
            var parentPos = b.Parent != null ? b.Parent.Position : Vec3d.Zero;
            var now = b.Orbit.CurrentFraction(time);
            var start = _v.Count;
            for (var k = 0; k <= Samples; k++)
            {
                var u = (double)k / Samples - 0.5; // -0.5 ~ 0.5
                var f = now + 0.5 * System.Math.Sign(u) * System.Math.Pow(System.Math.Abs(2 * u), 3);
                var p = k == Samples / 2 ? b.Position : parentPos + b.Orbit.PointOnOrbit(time, f);
                _v.Add((p - cameraPos).ToVector3());
                var fade = 0.35f + 0.65f * (1f - Mathf.Abs((float)u) * 2f);
                _c.Add(new Color(color.r, color.g, color.b, color.a * fade));
                if (k > 0)
                {
                    _i.Add(start + k - 1);
                    _i.Add(start + k);
                }
            }
        }

        public void AddSegment(Vector3 a, Vector3 b, Color color) => AddSegment(a, b, color, color);

        public void AddSegment(Vector3 a, Vector3 b, Color ca, Color cb)
        {
            var s = _v.Count;
            _v.Add(a); _v.Add(b);
            _c.Add(ca); _c.Add(cb);
            _i.Add(s); _i.Add(s + 1);
        }

        /// <summary>
        /// 원 (선회 경로). angle이 있으면 그 지점부터 진행 방향으로 밝게 시작해 한 바퀴 돌며 흐려진다.
        /// </summary>
        public void AddCircle(Vec3d center, Vec3d e1, Vec3d e2, double radius, double angle, Vec3d cameraPos, Color color)
        {
            const int n = 256;
            var known = !double.IsNaN(angle);
            var a0 = known ? angle : 0;
            var start = _v.Count;
            for (var k = 0; k <= n; k++)
            {
                var th = a0 + 2 * System.Math.PI * k / n;
                var p = center + (e1 * System.Math.Cos(th) + e2 * System.Math.Sin(th)) * radius;
                _v.Add((p - cameraPos).ToVector3());
                var f = known ? 1f - 0.75f * k / n : 0.7f;
                _c.Add(new Color(color.r, color.g, color.b, color.a * f));
                if (k > 0)
                {
                    _i.Add(start + k - 1);
                    _i.Add(start + k);
                }
            }
        }

        public void Draw()
        {
            _mesh.Clear();
            if (_v.Count == 0)
                return;
            _mesh.SetVertices(_v);
            _mesh.SetColors(_c);
            _mesh.SetIndices(_i, MeshTopology.Lines, 0);
            _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e15f);
            Graphics.RenderMesh(new RenderParams(_mat) { worldBounds = _mesh.bounds }, _mesh, 0, Matrix4x4.identity);
        }
    }
}
