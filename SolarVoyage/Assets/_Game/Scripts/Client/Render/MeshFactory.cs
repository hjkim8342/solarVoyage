using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SolarVoyage.Client.Render
{
    /// <summary>코드로 만드는 메시: 구(경위도, 지도 텍스처용) · 고리 · 바위 · 사각형.</summary>
    public static class MeshFactory
    {
        private static readonly Dictionary<int, Mesh> Spheres = new();

        /// <summary>
        /// 반지름 1 구. 로컬 +y = 북극, +x = 경도 0°, +z = 동경 90°.
        /// uv.x = (경도 + 180°) / 360° (지도 가운데 = 경도 0°, 동쪽이 오른쪽), uv.y = (위도 + 90°) / 180°.
        /// </summary>
        public static Mesh Sphere(int lonSegments)
        {
            if (Spheres.TryGetValue(lonSegments, out var cached))
                return cached;
            var latSegments = lonSegments / 2;
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tangents = new List<Vector4>();
            for (var j = 0; j <= latSegments; j++)
            {
                var v = (float)j / latSegments;
                var lat = (v - 0.5f) * Mathf.PI;
                for (var i = 0; i <= lonSegments; i++)
                {
                    var u = (float)i / lonSegments;
                    var lon = (u - 0.5f) * 2 * Mathf.PI;
                    var p = new Vector3(Mathf.Cos(lat) * Mathf.Cos(lon), Mathf.Sin(lat), Mathf.Cos(lat) * Mathf.Sin(lon));
                    verts.Add(p);
                    normals.Add(p);
                    uvs.Add(new Vector2(u, v));
                    // 접선 = 경도가 커지는 방향 (동쪽)
                    var t = new Vector3(-Mathf.Sin(lon), 0, Mathf.Cos(lon));
                    tangents.Add(new Vector4(t.x, t.y, t.z, -1f));
                }
            }
            var tris = new List<int>();
            var row = lonSegments + 1;
            for (var j = 0; j < latSegments; j++)
            for (var i = 0; i < lonSegments; i++)
            {
                int a = j * row + i, b = a + 1, c = a + row, d = c + 1;
                // 바깥에서 볼 때 시계 방향 (Unity 앞면)
                tris.Add(a); tris.Add(c); tris.Add(b);
                tris.Add(b); tris.Add(c); tris.Add(d);
            }
            var mesh = new Mesh { name = $"Sphere{lonSegments}", indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTangents(tangents);
            mesh.SetTriangles(tris, 0);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2.2f);
            Spheres[lonSegments] = mesh;
            return mesh;
        }

        /// <summary>고리: 반지름 inner ~ 1 (바깥 = 1), y = 0 평면. uv.x = 안 → 밖.</summary>
        public static Mesh Ring(float inner, int segments = 256)
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            for (var i = 0; i <= segments; i++)
            {
                var a = (float)i / segments * 2 * Mathf.PI;
                var d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                verts.Add(d * inner);
                uvs.Add(new Vector2(0, (float)i / segments));
                verts.Add(d);
                uvs.Add(new Vector2(1, (float)i / segments));
                if (i < segments)
                {
                    var k = i * 2;
                    tris.Add(k); tris.Add(k + 1); tris.Add(k + 2);
                    tris.Add(k + 1); tris.Add(k + 3); tris.Add(k + 2);
                }
            }
            var mesh = new Mesh { name = "Ring" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(2.2f, 0.1f, 2.2f));
            return mesh;
        }

        /// <summary>울퉁불퉁한 바위 (모양을 모르는 작은 천체, 같은 씨앗 = 같은 모양). 반지름 약 1.</summary>
        public static Mesh Rock(int seed, float roughness = 0.35f)
        {
            var baseMesh = Sphere(64);
            var src = baseMesh.vertices;
            var uv = baseMesh.uv;
            var verts = new Vector3[src.Length];
            var rng = new System.Random(seed);
            var offs = new Vector3((float)rng.NextDouble() * 100, (float)rng.NextDouble() * 100, (float)rng.NextDouble() * 100);
            var stretch = new Vector3(1f, 0.65f + (float)rng.NextDouble() * 0.35f, 0.75f + (float)rng.NextDouble() * 0.25f);
            // 큰 크레이터 몇 개의 자리와 크기. 점마다 새로 만들면 천체 400여 개에 메모리 1.6 GB가 쓰레기로 쌓인다 (웹은 시작이 끝나야 치운다)
            var craters = new Vector4[6];
            for (var k = 0; k < craters.Length; k++)
            {
                var cr = new System.Random(seed * 31 + k);
                var c = new Vector3((float)cr.NextDouble() * 2 - 1, (float)cr.NextDouble() * 2 - 1, (float)cr.NextDouble() * 2 - 1).normalized;
                craters[k] = new Vector4(c.x, c.y, c.z, 0.25f + (float)cr.NextDouble() * 0.35f);
            }
            for (var i = 0; i < src.Length; i++)
            {
                var p = src[i];
                var n = Fbm(p * 1.6f + offs) * roughness + Fbm(p * 5f + offs * 2) * roughness * 0.25f;
                var crater = 0f;
                foreach (var c in craters)
                {
                    var d = Vector3.Distance(p, c) / c.w;
                    if (d < 1)
                        crater -= (1 - d * d) * 0.12f;
                    else if (d < 1.3f)
                        crater += (1.3f - d) * 0.08f;
                }
                verts[i] = Vector3.Scale(p, stretch) * (1 + n - roughness * 0.5f + crater);
            }
            var mesh = new Mesh { name = $"Rock{seed}", indexFormat = IndexFormat.UInt32 };
            mesh.vertices = verts;
            mesh.uv = uv;
            mesh.triangles = baseMesh.triangles;
            mesh.RecalculateNormals();
            // 경도 이음매에서 법선이 갈라지지 않게 맞춘다.
            var normals = mesh.normals;
            var row = 65;
            for (var j = 0; j < verts.Length / row; j++)
            {
                var a = j * row;
                var b = a + row - 1;
                var nn = (normals[a] + normals[b]).normalized;
                normals[a] = normals[b] = nn;
            }
            mesh.normals = normals;
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static float Fbm(Vector3 p)
        {
            float v = 0, a = 0.5f;
            for (var i = 0; i < 4; i++)
            {
                v += a * (Perlin3(p) * 2 - 1);
                p *= 2.1f;
                a *= 0.5f;
            }
            return v;
        }

        private static float Perlin3(Vector3 p)
        {
            var xy = Mathf.PerlinNoise(p.x, p.y);
            var yz = Mathf.PerlinNoise(p.y + 31.4f, p.z);
            var zx = Mathf.PerlinNoise(p.z + 7.7f, p.x + 3.3f);
            return (xy + yz + zx) / 3f;
        }

        public static Mesh Quad()
        {
            var mesh = new Mesh { name = "Quad" };
            mesh.vertices = new[] { new Vector3(-1, -1, 0), new Vector3(1, -1, 0), new Vector3(1, 1, 0), new Vector3(-1, 1, 0) };
            mesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2);
            return mesh;
        }
    }
}
