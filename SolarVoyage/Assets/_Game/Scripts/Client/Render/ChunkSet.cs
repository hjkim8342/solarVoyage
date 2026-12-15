using System;
using System.Collections.Generic;
using SolarVoyage.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace SolarVoyage.Client.Render
{
    /// <summary>
    /// 천체를 쪼갠 조각들 (반지름 1 단위). 씨앗 점마다 가장 가까운 영역을 잘라내서, 처음 자리에 놓으면 빈틈없이 원래 천체가 된다.
    /// 계산은 다른 스레드에서 하고 (공격이 날아오는 동안), 메시만 화면 스레드에서 만든다.
    /// </summary>
    public sealed class ChunkSet
    {
        public const int Count = 220;
        public Vector3[] Seeds { get; private set; }
        /// <summary>조각의 크기 (가장 먼 꼭짓점까지).</summary>
        public float[] Sizes { get; private set; }
        public Mesh Mesh { get; private set; }

        private Vector3[] _v, _n;
        private Vector2[] _id;
        private int[] _t;
        private readonly Background _work;

        private ChunkSet(int seed, Func<Vector3, float> outer) => _work = Background.Run(Make(seed, outer));

        private static ChunkSet _sphere;
        /// <summary>둥근 천체는 모두 같은 조각을 쓴다.</summary>
        public static ChunkSet Sphere => _sphere ??= new ChunkSet(7, _ => 1);

        /// <summary>모양이 울퉁불퉁한 작은 천체: 그 메시의 겉모양을 그대로 따른다 (경위도 격자 메시).</summary>
        public static ChunkSet ForRock(Mesh rock, int lon)
        {
            var v = rock.vertices;
            var row = lon + 1;
            var lat = lon / 2;
            var r = new float[v.Length];
            // 메시 꼭짓점은 방향도 조금 어긋나 있다 (납작한 모양): 방향별 거리를 격자로 다시 만든다
            var sum = new float[v.Length];
            for (var i = 0; i < v.Length; i++)
            {
                var d = v[i].normalized;
                var u = (Mathf.Atan2(d.z, d.x) / (2 * Mathf.PI) + 0.5f) * lon;
                var w = (Mathf.Asin(Mathf.Clamp(d.y, -1, 1)) / Mathf.PI + 0.5f) * lat;
                for (var a = -1; a <= 1; a++)
                for (var b = -1; b <= 1; b++)
                {
                    int x = Mathf.RoundToInt(u) + a, y = Mathf.Clamp(Mathf.RoundToInt(w) + b, 0, lat);
                    var k = 1f / (0.05f + (x - u) * (x - u) + (y - w) * (y - w));
                    x = (x % lon + lon) % lon;
                    r[y * row + x] += v[i].magnitude * k;
                    sum[y * row + x] += k;
                }
            }
            for (var i = 0; i < r.Length; i++)
                r[i] = sum[i] > 0 ? r[i] / sum[i] : 0;
            for (var y = 0; y <= lat; y++)
            {
                for (var x = 1; x < lon; x++)
                    if (r[y * row + x] == 0)
                        r[y * row + x] = r[y * row + x - 1];
                r[y * row + lon] = r[y * row];
            }
            return new ChunkSet(13, d =>
            {
                var u = Mathf.Clamp((Mathf.Atan2(d.z, d.x) / (2 * Mathf.PI) + 0.5f) * lon, 0, lon - 0.001f);
                var w = Mathf.Clamp((Mathf.Asin(Mathf.Clamp(d.y, -1, 1)) / Mathf.PI + 0.5f) * lat, 0, lat - 0.001f);
                int x = (int)u, y = (int)w;
                var i = y * row + x;
                return Mathf.Max(Mathf.Lerp(Mathf.Lerp(r[i], r[i + 1], u - x), Mathf.Lerp(r[i + row], r[i + row + 1], u - x), w - y), 0.2f);
            });
        }

        /// <summary>쓸 준비가 됐는지 (안 됐으면 기다려서라도 만든다).</summary>
        public void Ready()
        {
            if (Mesh != null)
                return;
            _work.Wait();
            if (_work.Error != null)
                throw _work.Error;
            Mesh = new Mesh { name = "Chunks", indexFormat = IndexFormat.UInt32 };
            Mesh.SetVertices(_v);
            Mesh.SetNormals(_n);
            Mesh.SetUVs(0, _id);
            Mesh.SetTriangles(_t, 0);
            Mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
            _v = _n = null;
            _id = null;
            _t = null;
        }

        private static void Icosphere(int sub, out Vector3[] verts, out int[] tris)
        {
            var g = (1 + Mathf.Sqrt(5)) / 2;
            var v = new List<Vector3>();
            foreach (var (a, b) in new[] { (-1f, g), (1f, g), (-1f, -g), (1f, -g) })
                v.Add(new Vector3(a, b, 0).normalized);
            foreach (var (a, b) in new[] { (-1f, g), (1f, g), (-1f, -g), (1f, -g) })
                v.Add(new Vector3(0, a, b).normalized);
            foreach (var (a, b) in new[] { (g, -1f), (g, 1f), (-g, -1f), (-g, 1f) })
                v.Add(new Vector3(a, 0, b).normalized);
            var t = new List<int>(new[]
            {
                0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
                3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
            });
            for (var s = 0; s < sub; s++)
            {
                var mid = new Dictionary<long, int>();
                int Mid(int a, int b)
                {
                    var key = ((long)Mathf.Min(a, b) << 32) | (uint)Mathf.Max(a, b);
                    if (!mid.TryGetValue(key, out var i))
                    {
                        mid[key] = i = v.Count;
                        v.Add(((v[a] + v[b]) / 2).normalized);
                    }
                    return i;
                }
                var next = new List<int>();
                for (var i = 0; i < t.Count; i += 3)
                {
                    int a = t[i], b = t[i + 1], c = t[i + 2], ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                    next.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
                }
                t = next;
            }
            verts = v.ToArray();
            tris = t.ToArray();
            // 모든 삼각형이 바깥에서 볼 때 시계 방향 (Unity 앞면)
            for (var i = 0; i < tris.Length; i += 3)
            {
                Vector3 a = verts[tris[i]], b = verts[tris[i + 1]], c = verts[tris[i + 2]];
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), a) < 0)
                    (tris[i + 1], tris[i + 2]) = (tris[i + 2], tris[i + 1]);
            }
        }

        private static Vector3 Wobble(Vector3 p)
        {
            static float S(float a, float b, float c) => Mathf.Sin(a * 5.1f + b * 3.3f + 1.7f * Mathf.Sin(c * 4.3f)) * 0.6f + Mathf.Sin(b * 11.7f - c * 9.1f + a * 4f) * 0.25f + Mathf.Sin(c * 23f + a * 19f - b * 7f) * 0.12f;
            return new Vector3(S(p.x, p.y, p.z), S(p.y + 3, p.z, p.x), S(p.z - 5, p.x, p.y)) * 0.05f;
        }

        private IEnumerable<int> Make(int seed, Func<Vector3, float> outer)
        {
            var rng = new System.Random(seed);
            float Rnd() => (float)rng.NextDouble();
            var seeds = new List<Vector3>();
            void Layer(int n, float r0, float r1)
            {
                for (var i = 0; i < n; i++)
                {
                    Vector3 best = default;
                    var bestD = -1f;
                    for (var k = 0; k < 14; k++)
                    {
                        var d = new Vector3(Rnd() * 2 - 1, Rnd() * 2 - 1, Rnd() * 2 - 1);
                        if (d.sqrMagnitude > 1 || d.sqrMagnitude < 1e-3f) { k--; continue; }
                        d = d.normalized;
                        var p = d * (Mathf.Lerp(r0, r1, Rnd()) * outer(d));
                        var near = float.MaxValue;
                        foreach (var q in seeds)
                            near = Mathf.Min(near, (q - p).sqrMagnitude);
                        near *= 0.35f + Rnd(); // 크기가 고르지 않게
                        if (near > bestD) { bestD = near; best = p; }
                    }
                    seeds.Add(best);
                }
            }
            Layer(8, 0.1f, 0.36f);
            Layer(50, 0.5f, 0.68f);
            yield return 0;
            Layer(Count - 58, 0.84f, 0.95f);
            yield return 0;
            Seeds = seeds.ToArray();
            Sizes = new float[Count];
            Icosphere(3, out var dirs, out var tri);
            int m = dirs.Length;
            _v = new Vector3[Count * m];
            _n = new Vector3[Count * m];
            _id = new Vector2[Count * m];
            _t = new int[Count * tri.Length];
            for (var c = 0; c < Count; c++)
            {
                yield return c;
                var s = Seeds[c];
                var other = new List<(float d, Vector3 n)>();
                for (var j = 0; j < Count; j++)
                    if (j != c)
                        other.Add(((Seeds[j] - s).magnitude, Seeds[j] - s));
                other.Sort((a, b) => a.d.CompareTo(b.d));
                for (var i = 0; i < m; i++)
                {
                    var d = dirs[i];
                    // 겉면까지
                    float lo = 0, hi = 2.5f;
                    for (var k = 0; k < 18; k++)
                    {
                        var mid = (lo + hi) / 2;
                        var p0 = s + d * mid;
                        if (p0.magnitude < outer(p0.normalized)) lo = mid; else hi = mid;
                    }
                    var t = lo;
                    var surface = true;
                    var normal = (s + d * t).normalized;
                    foreach (var (dist, n) in other)
                    {
                        if (dist / 2 > t)
                            break;
                        var k = Vector3.Dot(d, n);
                        if (k <= 1e-5f)
                            continue;
                        var x = dist * dist / 2 / k;
                        if (x >= t)
                            continue;
                        t = x;
                        surface = false;
                        normal = n / dist;
                    }
                    var p = s + d * t;
                    var w = p + Wobble(p);
                    if (surface)
                        w = w.normalized * outer(w.normalized);
                    else if (w.magnitude > outer(w.normalized))
                        w = w.normalized * outer(w.normalized);
                    var at = c * m + i;
                    _v[at] = w;
                    _n[at] = normal;
                    _id[at] = new Vector2(c, surface ? 1 : 0);
                    Sizes[c] = Mathf.Max(Sizes[c], (w - s).magnitude);
                }
                for (var i = 0; i < tri.Length; i++)
                    _t[c * tri.Length + i] = c * m + tri[i];
            }
        }
    }
}
