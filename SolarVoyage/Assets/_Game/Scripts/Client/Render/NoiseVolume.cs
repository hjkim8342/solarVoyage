using System.Collections.Generic;
using SolarVoyage.Core;
using UnityEngine;

namespace SolarVoyage.Client.Render
{
    /// <summary>연기 · 불덩어리용 3차원 무늬 (64³, 이어 붙는다). 시작할 때 따로 만들어 두고 다 되면 올린다.</summary>
    public static class NoiseVolume
    {
        private const int N = 64;
        private static Background _work;
        private static readonly Color32[] Px = new Color32[N * N * N];
        private static Texture3D _tex;

        public static void Begin() => _work ??= Background.Run(Make());

        /// <summary>다 만들어졌으면 셰이더에 올린다.</summary>
        public static void Upload()
        {
            if (_tex != null || _work == null || !_work.Done)
                return;
            _tex = new Texture3D(N, N, N, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, name = "NoiseVolume" };
            _tex.SetPixels32(Px);
            _tex.Apply(true, true);
            Shader.SetGlobalTexture("_SV_NoiseVol", _tex);
        }

        private static float Hash(int x, int y, int z, int period, int seed)
        {
            x = (x % period + period) % period; y = (y % period + period) % period; z = (z % period + period) % period;
            var h = unchecked((uint)(x * 374761393 + y * 668265263 + z * 1274126177 + seed * 69069));
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xffffff) / 16777215f;
        }

        private static float Value(float x, float y, float z, int period, int seed)
        {
            int ix = (int)x, iy = (int)y, iz = (int)z;
            float fx = x - ix, fy = y - iy, fz = z - iz;
            fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy); fz = fz * fz * (3 - 2 * fz);
            float L(float a, float b, float t) => a + (b - a) * t;
            float C(int a, int b, int c) => Hash(ix + a, iy + b, iz + c, period, seed);
            return L(L(L(C(0, 0, 0), C(1, 0, 0), fx), L(C(0, 1, 0), C(1, 1, 0), fx), fy), L(L(C(0, 0, 1), C(1, 0, 1), fx), L(C(0, 1, 1), C(1, 1, 1), fx), fy), fz);
        }

        private static float Cell(float x, float y, float z, int period, int seed)
        {
            int ix = (int)x, iy = (int)y, iz = (int)z;
            var best = 9f;
            for (var a = -1; a <= 1; a++)
            for (var b = -1; b <= 1; b++)
            for (var c = -1; c <= 1; c++)
            {
                var dx = ix + a + Hash(ix + a, iy + b, iz + c, period, seed) - x;
                var dy = iy + b + Hash(ix + a, iy + b, iz + c, period, seed + 1) - y;
                var dz = iz + c + Hash(ix + a, iy + b, iz + c, period, seed + 2) - z;
                best = Mathf.Min(best, dx * dx + dy * dy + dz * dz);
            }
            return 1 - Mathf.Min(Mathf.Sqrt(best), 1);
        }

        private static IEnumerable<int> Make()
        {
            for (var k = 0; k < N; k++)
            {
                yield return k;
                for (var j = 0; j < N; j++)
                for (var i = 0; i < N; i++)
                {
                    float x = (float)i / N, y = (float)j / N, z = (float)k / N;
                    float f = 0, amp = 0.5f;
                    for (int o = 0, p = 4; o < 4; o++, p *= 2, amp *= 0.5f)
                        f += amp * Value(x * p, y * p, z * p, p, 11 + o);
                    var w = Cell(x * 4, y * 4, z * 4, 4, 51) * 0.6f + Cell(x * 9, y * 9, z * 9, 9, 71) * 0.4f;
                    f = Mathf.Clamp01((f - 0.47f) * 1.9f + 0.5f);
                    w = Mathf.Clamp01((w - 0.45f) * 1.8f + 0.5f);
                    Px[i + N * (j + N * k)] = new Color32((byte)(Mathf.Lerp(f, w, 0.35f) * 255), (byte)(Mathf.Lerp(w, f, 0.35f) * 255), 0, 255);
                }
            }
        }
    }
}
