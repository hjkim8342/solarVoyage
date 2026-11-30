using System.IO;
using SolarVoyage.Core.Math;
using UnityEngine;
using UnityEngine.Rendering;

namespace SolarVoyage.Client.Render
{
    /// <summary>
    /// 하늘: 은하수 전천 지도 (NASA SVS Deep Star Maps 2020) + 밝은 별 점 (Hipparcos 약 11.8만 개, 실제 밝기 · 색).
    /// 방향은 적도 좌표 → 게임(황도) 좌표로 돌려 실제 하늘과 같다 (03 문서). 태양계 안에서는 지구 기준으로 충분하다.
    /// </summary>
    public sealed class SkyView
    {
        private readonly Material _sky;
        private readonly Mesh _stars;
        private readonly Material _starMat;

        public SkyView(string dataDir)
        {
            _sky = RenderAssets.Material("Sky");
            _sky.SetTexture("_MainTex", RenderAssets.Texture("milkyway"));
            _sky.SetFloat("_Exposure", 0.55f);
            _sky.renderQueue = 1000;
            RenderSettings.skybox = null;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.025f, 0.028f, 0.035f);
            Shader.SetGlobalMatrix("_SV_GameToEquatorial", Frames.GameToEquatorialMatrix());

            _starMat = RenderAssets.Material("Points");
            _starMat.SetFloat("_AtInfinity", 1);
            _starMat.SetFloat("_Intensity", 1);
            // 별도 하늘처럼 배경에서 먼저 (천체가 늘 별을 가린다).
            _starMat.SetFloat("_ZTest", (float)CompareFunction.Always);
            _starMat.renderQueue = 1001;
            _stars = BuildStars(Path.Combine(dataDir, "stars.bin"));
        }

        private static Mesh BuildStars(string path)
        {
            if (!File.Exists(path))
                return null;
            using var r = new BinaryReader(File.OpenRead(path));
            if (new string(r.ReadChars(4)) != "SVST")
                return null;
            var n = r.ReadInt32();
            var verts = new Vector3[n * 4];
            var uv = new Vector2[n * 4];
            var uv2 = new Vector2[n * 4];
            var colors = new Color[n * 4];
            var tris = new int[n * 6];
            var corners = new[] { new Vector2(-1, -1), new Vector2(1, -1), new Vector2(1, 1), new Vector2(-1, 1) };
            for (var i = 0; i < n; i++)
            {
                double x = r.ReadSingle(), y = r.ReadSingle(), z = r.ReadSingle();
                var mag = r.ReadSingle();
                var bv = r.ReadSingle();
                var dir = Frames.FromEquatorial(x, y, z).ToVector3();
                // 밝기: 등급 2 = 1. 너무 밝은 별(시리우스 −1.4)은 크기로 표현하고 밝기는 누른다.
                var flux = Mathf.Pow(10f, -0.4f * (mag - 2f));
                var size = Mathf.Clamp(1.1f + (6.5f - mag) * 0.32f, 0.9f, 3.6f);
                var intensity = Mathf.Min(flux, 6f) * 1.6f / (size * size * 0.35f);
                var col = StarColor(bv) * intensity;
                for (var k = 0; k < 4; k++)
                {
                    verts[i * 4 + k] = dir;
                    uv[i * 4 + k] = corners[k];
                    uv2[i * 4 + k] = new Vector2(size, 0);
                    colors[i * 4 + k] = col;
                }
                var b = i * 4;
                var t = i * 6;
                tris[t] = b; tris[t + 1] = b + 2; tris[t + 2] = b + 1;
                tris[t + 3] = b; tris[t + 4] = b + 3; tris[t + 5] = b + 2;
            }
            var mesh = new Mesh { name = "Stars", indexFormat = IndexFormat.UInt32 };
            mesh.vertices = verts;
            mesh.uv = uv;
            mesh.uv2 = uv2;
            mesh.colors = colors;
            mesh.triangles = tris;
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e15f);
            return mesh;
        }

        /// <summary>B−V 색지수 → 온도 (Ballesteros 2012) → RGB.</summary>
        public static Color StarColor(float bv)
        {
            bv = Mathf.Clamp(bv, -0.4f, 2.0f);
            var t = 4600f * (1f / (0.92f * bv + 1.7f) + 1f / (0.92f * bv + 0.62f));
            return TemperatureColor(t);
        }

        /// <summary>흑체 온도 (K) → 선형 RGB (최대 성분 = 1 근처).</summary>
        public static Color TemperatureColor(float kelvin)
        {
            var t = kelvin / 100f;
            float r, g, b;
            if (t <= 66) { r = 1; g = Mathf.Clamp01(0.39008f * Mathf.Log(t) - 0.63184f); }
            else { r = Mathf.Clamp01(1.29294f * Mathf.Pow(t - 60, -0.1332f)); g = Mathf.Clamp01(1.12989f * Mathf.Pow(t - 60, -0.0755f)); }
            if (t >= 66) b = 1;
            else if (t <= 19) b = 0;
            else b = Mathf.Clamp01(0.54321f * Mathf.Log(t - 10) - 1.19625f);
            // 채도를 조금 낮춰 눈에 보이는 별빛처럼
            var c = new Color(r, g, b);
            return Color.Lerp(c, Color.white, 0.35f).linear;
        }

        public void Draw()
        {
            var sphere = MeshFactory.Sphere(64);
            Graphics.RenderMesh(new RenderParams(_sky) { worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e15f) }, sphere, 0, Matrix4x4.identity);
            if (_stars != null)
                Graphics.RenderMesh(new RenderParams(_starMat) { worldBounds = _stars.bounds }, _stars, 0, Matrix4x4.identity);
        }
    }
}
