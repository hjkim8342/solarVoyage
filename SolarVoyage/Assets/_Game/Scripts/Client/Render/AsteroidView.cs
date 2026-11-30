using System.IO;
using SolarVoyage.Core.Math;
using UnityEngine;

namespace SolarVoyage.Client.Render
{
    /// <summary>
    /// 소행성대 · 카이퍼 벨트: MPC에 있는 실제 소천체 약 159만 개를 실제 궤도대로 (밀도는 실제 그대로 — 01 문서 2번).
    /// 위치는 컴퓨트 셰이더가 매 프레임 계산하고, 밝기는 절대 등급과 거리로 정한다.
    /// </summary>
    public sealed class AsteroidView : System.IDisposable
    {
        private readonly ComputeShader _cs;
        private readonly ComputeBuffer _elements, _positions;
        private readonly Material _mat;
        private readonly int _count, _kernel;
        private readonly double _epochSeconds;
        public int Count => _count;

        public AsteroidView(string dataDir)
        {
            var path = Path.Combine(dataDir, "minor_planets.bin");
            _cs = RenderAssets.Compute("Asteroids");
            if (!File.Exists(path) || _cs == null || !SystemInfo.supportsComputeShaders)
                return;
            using var r = new BinaryReader(File.OpenRead(path));
            if (new string(r.ReadChars(4)) != "SVMP")
                return;
            _count = r.ReadInt32();
            var epochJd = r.ReadDouble();
            _epochSeconds = (epochJd - Units.J2000Jd) * Units.Day;
            var bytes = r.ReadBytes(_count * 7 * 4);
            var floats = new float[_count * 7];
            System.Buffer.BlockCopy(bytes, 0, floats, 0, bytes.Length);
            _elements = new ComputeBuffer(floats.Length, 4);
            _elements.SetData(floats);
            _positions = new ComputeBuffer(_count, 16);
            _kernel = _cs.FindKernel("Positions");
            _cs.SetBuffer(_kernel, "_Elements", _elements);
            _cs.SetBuffer(_kernel, "_Positions", _positions);
            _cs.SetInt("_Count", _count);
            _mat = RenderAssets.Material("Asteroids");
            _mat.SetBuffer("_Positions", _positions);
            _mat.SetFloat("_Intensity", 1f);
        }

        public void Draw(double time, Vec3d cameraPos)
        {
            if (_count == 0)
                return;
            var days = (time - _epochSeconds) / Units.Day;
            var hi = (float)days;
            _cs.SetFloat("_DaysHi", hi);
            _cs.SetFloat("_DaysLo", (float)(days - hi));
            _cs.Dispatch(_kernel, (_count + 255) / 256, 1, 1);
            var h = new Vector3((float)cameraPos.x, (float)cameraPos.y, (float)cameraPos.z);
            var l = new Vector3((float)(cameraPos.x - h.x), (float)(cameraPos.y - h.y), (float)(cameraPos.z - h.z));
            _mat.SetVector("_CamHelioHi", h);
            _mat.SetVector("_CamHelioLo", l);
            var rp = new RenderParams(_mat) { worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e15f) };
            Graphics.RenderPrimitives(rp, MeshTopology.Triangles, _count * 6);
        }

        public void Dispose()
        {
            _elements?.Release();
            _positions?.Release();
        }
    }
}
