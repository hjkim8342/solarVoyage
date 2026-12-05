using System.IO;
using SolarVoyage.Core.Math;

namespace SolarVoyage.Core.Bodies
{
    /// <summary>
    /// 이름 있는 소천체 목록 (MPC에서 이름을 받은 약 2.6만 개, minor_catalog.bin).
    /// 화면의 소천체 점 약 159만 개 가운데 이것만 클릭으로 고를 수 있다 (이름 · 궤도 정보가 있는 것).
    /// 고르면 그때 SolarSystem에 천체로 넣는다 (Materialize).
    /// </summary>
    public sealed class MinorCatalog
    {
        public int Count { get; }
        private readonly int[] _number;
        private readonly string[] _name;
        private readonly float[] _h;
        private readonly double[] _el; // epochJd, a, e, i, node, peri, M, n
        private readonly HeliocentricOrbit[] _orbits;

        private MinorCatalog(int count)
        {
            Count = count;
            _number = new int[count];
            _name = new string[count];
            _h = new float[count];
            _el = new double[count * 8];
            _orbits = new HeliocentricOrbit[count];
        }

        public static MinorCatalog Load(string path)
        {
            if (!File.Exists(path))
                return new MinorCatalog(0);
            using var r = new BinaryReader(File.OpenRead(path));
            if (new string(r.ReadChars(4)) != "SVMC")
                return new MinorCatalog(0);
            var c = new MinorCatalog(r.ReadInt32());
            for (var i = 0; i < c.Count; i++)
            {
                c._number[i] = r.ReadInt32();
                c._h[i] = r.ReadSingle();
                for (var k = 0; k < 8; k++)
                    c._el[i * 8 + k] = r.ReadDouble();
                c._name[i] = System.Text.Encoding.UTF8.GetString(r.ReadBytes(r.ReadByte()));
                var e = i * 8;
                c._orbits[i] = new HeliocentricOrbit(c._el[e + 1], c._el[e + 2], c._el[e + 3], c._el[e + 4], c._el[e + 5],
                    c._el[e + 6], c._el[e + 7], c._el[e]);
            }
            return c;
        }

        /// <summary>목록에서 가장 먼 원일점 (m). 갈 수 있는 끝을 정할 때 쓴다.</summary>
        public double FarthestAphelion()
        {
            var max = 0.0;
            foreach (var o in _orbits)
                max = System.Math.Max(max, o.Aphelion);
            return max;
        }

        public int Number(int i) => _number[i];
        public string Name(int i) => _name[i];
        public float H(int i) => _h[i];
        public string Id(int i) => "mp_" + _number[i];

        /// <summary>태양 기준 위치 (게임 좌표, m).</summary>
        public Vec3d HeliocentricPosition(int i, double t) => _orbits[i].RelativePosition(t);

        /// <summary>
        /// 절대 등급 H로 추정한 지름 (km): D = 1329 / √p × 10^(−H/5), 반사율 p = 0.14 (소행성 평균 정도).
        /// 실제 반사율은 0.03 ~ 0.5라 지름이 2배 정도 틀릴 수 있다.
        /// </summary>
        public static double DiameterFromH(double h, double albedo = 0.14)
            => 1329.0 / System.Math.Sqrt(albedo) * System.Math.Pow(10, -h / 5);

        public HeliocentricOrbit Orbit(int i) => _orbits[i];

        public double SemiMajorAxisAu(int i) => _el[i * 8 + 1];
        public double Eccentricity(int i) => _el[i * 8 + 2];
        /// <summary>궤도 분류 (JPL 기준, MinorClasses).</summary>
        public MinorClass Class(int i) => MinorClasses.Classify(SemiMajorAxisAu(i), Eccentricity(i));
    }
}
