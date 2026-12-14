using System.Collections.Generic;
using UnityEngine;

namespace SolarVoyage.Client.Render
{
    /// <summary>
    /// 둥근 우주선 모양을 코드로 만든다 (10 문서, 외부 모델 없음). 옆모습 선을 앞뒤 축(Z) 둘레로 돌린 회전체와
    /// 조종석 안의 상자들로 되어 있다. 앞 = +Z, 반지름 12 m. 겉면 무늬는 Ship 셰이더가 그린다.
    /// </summary>
    public static class ShipMeshes
    {
        public const float R = 12f;
        /// <summary>창 · 빛나는 고리 · 엔진 자리의 반지름 (m).</summary>
        public const float WindowR = 6.2f, RingR = 10.2f, EngineR = 7.6f;

        private static float SphereZ(float r) => Mathf.Sqrt(R * R - r * r);

        /// <summary>구 겉면을 따라가는 옆모습 점 (앞 반지름 r0 → 뒤 반지름 r1, 앞쪽 · 뒤쪽 반구).</summary>
        private static List<Vector2> Arc(float r0, bool front0, float r1, bool front1, int n, float radius = R)
        {
            float A(float r, bool f) { var a = Mathf.Asin(Mathf.Clamp01(r / radius)); return f ? a : Mathf.PI - a; }
            float a0 = A(r0, front0), a1 = A(r1, front1);
            var l = new List<Vector2>();
            for (var i = 0; i <= n; i++)
            {
                var a = Mathf.Lerp(a0, a1, i / (float)n);
                l.Add(new Vector2(Mathf.Sin(a) * radius, Mathf.Cos(a) * radius));
            }
            return l;
        }

        /// <summary>
        /// 옆모습 선 (반지름, z)을 Z축 둘레로 돌린다. 선이 나아가는 방향의 왼쪽(−dz, dr)이 바깥면.
        /// 꺾인 각이 30° 넘으면 모서리를 또렷하게 한다.
        /// </summary>
        public static Mesh Revolve(IList<Vector2> p, int seg = 128, Vector2 center = default)
        {
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var tris = new List<int>();
            Vector2 N(int k) { var d = p[k + 1] - p[k]; return new Vector2(-d.y, d.x).normalized; }
            void Row(Vector2 q, Vector2 n)
            {
                for (var j = 0; j <= seg; j++)
                {
                    var t = j / (float)seg * Mathf.PI * 2;
                    float c = Mathf.Cos(t), s = Mathf.Sin(t);
                    verts.Add(new Vector3(c * q.x + center.x, s * q.x + center.y, q.y));
                    normals.Add(new Vector3(c * n.x, s * n.x, n.y));
                }
            }
            for (var k = 0; k < p.Count - 1; k++)
            {
                var n = N(k);
                var a = k > 0 && Vector2.Angle(N(k - 1), n) < 30 ? (N(k - 1) + n).normalized : n;
                var b = k < p.Count - 2 && Vector2.Angle(N(k + 1), n) < 30 ? (N(k + 1) + n).normalized : n;
                var o = verts.Count;
                Row(p[k], a);
                Row(p[k + 1], b);
                for (var j = 0; j < seg; j++)
                {
                    int i0 = o + j, i1 = i0 + 1, i2 = i0 + seg + 1, i3 = i2 + 1;
                    tris.AddRange(new[] { i0, i1, i2, i1, i3, i2 });
                }
            }
            // 감는 방향을 법선에 맞춘다 (Unity 앞면 = 시계 방향).
            for (var k = 0; k < tris.Count; k += 3)
            {
                Vector3 a = verts[tris[k]], b = verts[tris[k + 1]], c = verts[tris[k + 2]];
                var f = Vector3.Cross(b - a, c - a);
                if (Vector3.Dot(f, normals[tris[k]] + normals[tris[k + 1]] + normals[tris[k + 2]]) < 0)
                    (tris[k + 1], tris[k + 2]) = (tris[k + 2], tris[k + 1]);
            }
            var m = new Mesh { name = "Revolve", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            m.SetVertices(verts);
            m.SetNormals(normals);
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>겉면 앞쪽: 창틀 바깥 → 빛나는 고리 홈.</summary>
        public static Mesh HullFront() => Revolve(Arc(WindowR + 0.75f, true, RingR - 0.22f, true, 24), 192);

        /// <summary>겉면 뒤쪽: 빛나는 고리 홈 → 엔진 자리 테두리.</summary>
        public static Mesh HullBack() => Revolve(Arc(RingR + 0.2f, true, EngineR + 0.5f, false, 96), 192);

        /// <summary>빛나는 고리가 든 홈의 벽.</summary>
        public static Mesh RingGroove()
        {
            float a = RingR - 0.22f, b = RingR + 0.2f, za = SphereZ(a), zb = SphereZ(b);
            return Revolve(new[] { new Vector2(a, za), new Vector2(a - 0.2f, za - 0.3f), new Vector2(b - 0.22f, zb - 0.3f), new Vector2(b, zb) }, 192);
        }

        /// <summary>빛나는 고리.</summary>
        public static Mesh RingLight()
        {
            float a = RingR - 0.22f, b = RingR + 0.2f;
            return Revolve(new[] { new Vector2(a - 0.12f, SphereZ(a) - 0.17f), new Vector2(b - 0.12f, SphereZ(b) - 0.17f) }, 192);
        }

        /// <summary>창틀: 안쪽으로 살짝 들어간 두꺼운 테.</summary>
        public static Mesh WindowFrame()
        {
            float z = SphereZ(WindowR), zo = SphereZ(WindowR + 0.75f);
            return Revolve(new[]
            {
                new Vector2(WindowR - 0.05f, z - 0.55f), new Vector2(WindowR - 0.02f, z + 0.12f), new Vector2(WindowR + 0.1f, z + 0.24f),
                new Vector2(WindowR + 0.52f, z - 0.02f), new Vector2(WindowR + 0.62f, zo + 0.02f), new Vector2(WindowR + 0.75f, zo - 0.02f),
            }, 160);
        }

        /// <summary>볼록한 유리.</summary>
        public static Mesh Window()
        {
            var l = Arc(0.001f, true, WindowR, true, 24);
            for (var i = 0; i < l.Count; i++)
                l[i] = new Vector2(l[i].x, l[i].y - 0.1f);
            return Revolve(l, 128);
        }

        /// <summary>조종석 안쪽 벽 (앞이 트인 둥근 방).</summary>
        public static Mesh CabinWall()
        {
            var z = SphereZ(WindowR);
            return Revolve(new[]
            {
                new Vector2(0.001f, 4.2f), new Vector2(4.6f, 4.2f), new Vector2(5.8f, 4.9f), new Vector2(6.5f, 6.2f), new Vector2(6.6f, 8.2f),
                new Vector2(WindowR - 0.05f, z - 0.55f),
            }, 96);
        }

        /// <summary>엔진 자리: 테두리 → 움푹한 벽 → 바닥.</summary>
        public static Mesh EngineBay()
        {
            float zo = -SphereZ(EngineR + 0.5f), z = -SphereZ(EngineR);
            return Revolve(new[]
            {
                new Vector2(EngineR + 0.5f, zo), new Vector2(EngineR + 0.36f, zo - 0.28f), new Vector2(EngineR + 0.08f, zo - 0.28f),
                new Vector2(EngineR - 0.05f, z + 0.1f), new Vector2(EngineR - 0.35f, -7.0f), new Vector2(0.001f, -7.0f),
            }, 160);
        }

        /// <summary>엔진 하나: 종 모양 분사구 (바깥면 · 안쪽면). c = 중심, r = 끝 반지름.</summary>
        public static Mesh Nozzle(Vector2 c, float r) => Revolve(new[]
        {
            new Vector2(r * 0.55f, -7.0f), new Vector2(r * 0.6f, -7.4f), new Vector2(r * 0.82f, -8.2f), new Vector2(r, -9.4f),
            new Vector2(r * 0.93f, -9.42f), new Vector2(r * 0.74f, -8.2f), new Vector2(r * 0.45f, -7.3f),
        }, 56, c);

        /// <summary>엔진 안쪽의 빛나는 바닥.</summary>
        public static Mesh NozzleGlow(Vector2 c, float r) => Revolve(new[] { new Vector2(r * 0.72f, -8.1f), new Vector2(r * 0.45f, -7.45f), new Vector2(0.001f, -7.4f) }, 40, c);

        /// <summary>작은 분사구: 겉면에 박힌 짧은 관 (앞 +Z).</summary>
        public static Mesh Jet(float r = 0.34f) => Revolve(new[]
        {
            new Vector2(0.001f, -0.25f), new Vector2(r * 0.6f, -0.25f), new Vector2(r, 0.22f), new Vector2(r * 1.25f, 0.22f), new Vector2(r * 1.35f, -0.5f),
        }, 28);

        public static Mesh Boxes(params (Vector3 center, Vector3 size, Vector3 euler)[] boxes)
        {
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var t = new List<int>();
            foreach (var (c, size, euler) in boxes)
            {
                var q = Quaternion.Euler(euler);
                foreach (var d in new[] { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back })
                {
                    var a = Mathf.Abs(d.y) > 0.5f ? Vector3.right : Vector3.up;
                    var b = Vector3.Cross(d, a);
                    var o = v.Count;
                    foreach (var (x, y) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
                    {
                        v.Add(c + q * Vector3.Scale(d + a * x + b * y, size * 0.5f));
                        n.Add(q * d);
                    }
                    t.AddRange(Vector3.Dot(Vector3.Cross(v[o + 1] - v[o], v[o + 2] - v[o]), q * d) > 0
                        ? new[] { o, o + 1, o + 2, o, o + 2, o + 3 } : new[] { o, o + 2, o + 1, o, o + 3, o + 2 });
                }
            }
            var m = new Mesh { name = "Boxes" };
            m.SetVertices(v);
            m.SetNormals(n);
            m.SetTriangles(t, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// 분사 불꽃 모양: 뒤(-Z)로 길이 1, 반지름 1에서 시작해 끝으로 갈수록 좁아지는 관.
        /// UV.y = 0 (분사구) → 1 (끝).
        /// </summary>
        public static Mesh Plume(float tipRadius = 0.15f, float bulge = 1.15f)
        {
            const int rings = 24, seg = 24;
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            for (var i = 0; i <= rings; i++)
            {
                var v = i / (float)rings;
                // 분사구에서 조금 부풀었다가 끝으로 좁아진다.
                var r = Mathf.Lerp(1f, tipRadius, Mathf.Pow(v, 0.8f)) * (1 + (bulge - 1) * Mathf.Sin(Mathf.Min(v * 4, 1) * Mathf.PI * 0.5f) * (1 - v));
                for (var j = 0; j <= seg; j++)
                {
                    var t = j / (float)seg * Mathf.PI * 2;
                    verts.Add(new Vector3(Mathf.Cos(t) * r, Mathf.Sin(t) * r, -v));
                    uvs.Add(new Vector2(j / (float)seg, v));
                }
            }
            for (var i = 0; i < rings; i++)
            for (var j = 0; j < seg; j++)
            {
                var a = i * (seg + 1) + j;
                var b = a + 1;
                var c = a + seg + 1;
                var d = c + 1;
                tris.AddRange(new[] { a, b, c, b, d, c });
            }
            var m = new Mesh { name = "Plume" };
            m.SetVertices(verts);
            m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.bounds = new Bounds(new Vector3(0, 0, -0.5f), new Vector3(3, 3, 1.5f));
            return m;
        }
    }
}
