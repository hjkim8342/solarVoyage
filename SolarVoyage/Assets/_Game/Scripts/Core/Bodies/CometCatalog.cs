using System.IO;
using SolarVoyage.Core.Math;

namespace SolarVoyage.Core.Bodies
{
    /// <summary>
    /// 혜성 목록 (JPL SBDB, comet_catalog.bin). 닫힌(타원) 궤도만: 한 번 지나가고 떠나는 포물선 · 쌍곡선 궤도와
    /// 부서져 사라진 혜성(D/) · 궤도가 불확실한 혜성(X/)은 뺐다. 목록에서 고르면 그때 SolarSystem에 천체로 넣는다.
    /// </summary>
    public sealed class CometCatalog
    {
        /// <summary>핵 크기를 모르는 혜성의 반지름 가정 (m). 측정된 혜성 핵은 대부분 반지름 0.5 ~ 10 km.</summary>
        public const double AssumedRadius = 1000.0;
        /// <summary>혜성 핵 밀도 가정 (kg/m³). 67P 탐사(로제타)에서 잰 값 약 530.</summary>
        public const double AssumedDensity = 530.0;

        public int Count { get; }
        private readonly int[] _number;
        private readonly float[] _diameterKm, _rotationHours;
        private readonly string[] _korean, _designation;
        private readonly double[] _aAu, _e;
        private readonly HeliocentricOrbit[] _orbits;

        private CometCatalog(int count)
        {
            Count = count;
            _number = new int[count];
            _diameterKm = new float[count];
            _rotationHours = new float[count];
            _korean = new string[count];
            _designation = new string[count];
            _aAu = new double[count];
            _e = new double[count];
            _orbits = new HeliocentricOrbit[count];
        }

        public static CometCatalog Load(string path)
        {
            if (!File.Exists(path))
                return new CometCatalog(0);
            using var r = new BinaryReader(File.OpenRead(path));
            if (new string(r.ReadChars(4)) != "SVCO")
                return new CometCatalog(0);
            var c = new CometCatalog(r.ReadInt32());
            var el = new double[8];
            for (var i = 0; i < c.Count; i++)
            {
                c._number[i] = r.ReadInt32();
                c._diameterKm[i] = r.ReadSingle();
                c._rotationHours[i] = r.ReadSingle();
                for (var k = 0; k < 8; k++)
                    el[k] = r.ReadDouble(); // epochJd, a, e, i, node, peri, M, n
                c._korean[i] = System.Text.Encoding.UTF8.GetString(r.ReadBytes(r.ReadByte()));
                c._designation[i] = System.Text.Encoding.UTF8.GetString(r.ReadBytes(r.ReadByte()));
                c._aAu[i] = el[1];
                c._e[i] = el[2];
                c._orbits[i] = new HeliocentricOrbit(el[1], el[2], el[3], el[4], el[5], el[6], el[7], el[0]);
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

        /// <summary>주기 혜성 번호 (1P = 1). 번호 없는 혜성은 0.</summary>
        public int Number(int i) => _number[i];
        /// <summary>정식 이름 (예: 1P/Halley, C/1995 O1 (Hale-Bopp)).</summary>
        public string Designation(int i) => _designation[i];
        /// <summary>화면 이름: 널리 알려진 혜성은 한국어, 나머지는 정식 이름.</summary>
        public string Name(int i) => _korean[i].Length > 0 ? _korean[i] : _designation[i];
        public string Id(int i) => "comet_" + _designation[i];
        /// <summary>핵 지름 (km). 모르면 0.</summary>
        public double DiameterKm(int i) => _diameterKm[i];
        public double RotationHours(int i) => _rotationHours[i];
        public double SemiMajorAxisAu(int i) => _aAu[i];
        public double Eccentricity(int i) => _e[i];
        public HeliocentricOrbit Orbit(int i) => _orbits[i];
        public Vec3d HeliocentricPosition(int i, double t) => _orbits[i].RelativePosition(t);
    }
}
