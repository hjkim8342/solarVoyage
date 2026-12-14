using SolarVoyage.Core.Data.Bodies;
using SolarVoyage.Core.Math;

namespace SolarVoyage.Core.Bodies
{
    /// <summary>부모 천체 기준 위치 (게임 좌표, m).</summary>
    public interface IOrbit
    {
        Vec3d RelativePosition(double secondsSinceJ2000);
        /// <summary>궤도선 그리기용: 한 바퀴 동안의 위치 (평균 근점 이각 0~2π 대신 비율 0~1).</summary>
        Vec3d PointOnOrbit(double secondsSinceJ2000, double fraction);
        /// <summary>지금 평균 근점 이각 / 2π (궤도선을 천체 근처에서 촘촘히 그리는 데 쓴다).</summary>
        double CurrentFraction(double secondsSinceJ2000);
        /// <summary>한 바퀴 시간 (초).</summary>
        double Period { get; }
        /// <summary>긴반지름 (m).</summary>
        double SemiMajorAxis { get; }
    }

    /// <summary>행성: JPL 근사 궤도 요소 (태양 중심, J2000 황도).</summary>
    public sealed class PlanetOrbit : IOrbit
    {
        private readonly StandishElements _el;

        public PlanetOrbit(StandishElements el)
        {
            _el = el;
            SemiMajorAxis = el.A * Units.AU;
            Period = 360.0 / el.LDot * Units.JulianCentury;
        }

        public double Period { get; }
        public double SemiMajorAxis { get; }

        private void Elements(double t, out double a, out double e, out double i, out double node, out double peri, out double m)
        {
            var T = t / Units.JulianCentury;
            // 궤도의 크기 · 모양 · 기울기가 변하는 값은 표가 맞는 기간(기원전 3000 ~ 서기 3000년)까지만 쓴다.
            // 그대로 늘이면 수십만 년 뒤 이심률이 0 아래로 내려가 궤도가 깨진다.
            var Tc = System.Math.Clamp(T, -50, 10);
            a = (_el.A + _el.ADot * Tc) * Units.AU;
            e = _el.E + _el.EDot * Tc;
            i = (_el.I + _el.IDot * Tc) * Units.DegToRad;
            var L = _el.L + _el.LDot * T;
            var varpi = _el.Peri + _el.PeriDot * T;
            node = (_el.Node + _el.NodeDot * T) * Units.DegToRad;
            peri = (varpi - (_el.Node + _el.NodeDot * T)) * Units.DegToRad;
            var M = L - varpi + _el.B * T * T;
            if (_el.F != 0)
                M += _el.C * System.Math.Cos(_el.F * T * Units.DegToRad) + _el.S * System.Math.Sin(_el.F * T * Units.DegToRad);
            m = M * Units.DegToRad;
        }

        public Vec3d RelativePosition(double t)
        {
            Elements(t, out var a, out var e, out var i, out var node, out var peri, out var m);
            Kepler.OrbitalPlane(a, e, m, out var x, out var y);
            Kepler.ToReference(x, y, i, node, peri, out var rx, out var ry, out var rz);
            return Frames.FromEcliptic(rx, ry, rz);
        }

        public double CurrentFraction(double t)
        {
            Elements(t, out _, out _, out _, out _, out _, out var m);
            return m / (2 * System.Math.PI);
        }

        public Vec3d PointOnOrbit(double t, double fraction)
        {
            Elements(t, out var a, out var e, out var i, out var node, out var peri, out _);
            Kepler.OrbitalPlane(a, e, fraction * 2 * System.Math.PI, out var x, out var y);
            Kepler.ToReference(x, y, i, node, peri, out var rx, out var ry, out var rz);
            return Frames.FromEcliptic(rx, ry, rz);
        }
    }

    /// <summary>
    /// 지구: 지구-달 질량 중심 궤도에서 달의 지구 중심 위치 × 달 질량 비율만큼 뺀다.
    /// 달의 궤도는 지구 기준이므로 달은 그대로 지구 자식으로 둔다.
    /// </summary>
    public sealed class EarthOrbit : IOrbit
    {
        private readonly IOrbit _barycenter;
        public IOrbit Moon { get; set; }

        public EarthOrbit(IOrbit barycenter) => _barycenter = barycenter;

        public double Period => _barycenter.Period;
        public double SemiMajorAxis => _barycenter.SemiMajorAxis;

        public Vec3d RelativePosition(double t)
        {
            var emb = _barycenter.RelativePosition(t);
            return Moon == null ? emb : emb - Moon.RelativePosition(t) * PlanetData.MoonMassFraction;
        }

        public Vec3d PointOnOrbit(double t, double fraction) => _barycenter.PointOnOrbit(t, fraction);
        public double CurrentFraction(double t) => _barycenter.CurrentFraction(t);
    }

    public enum SatelliteFrame
    {
        Ecliptic,
        Laplace,
        Equatorial,
    }

    /// <summary>
    /// 위성: JPL SSD 평균 궤도 요소. 근점 · 교점은 주기(Papsis, Pnode)에 따라 돈다 (근점은 앞으로, 교점은 거꾸로).
    /// 기준면: 황도 / 라플라스 면 (북극 적경 · 적위) / 행성 적도.
    /// 라플라스 · 적도 면의 교점 경도는 그 면이 ICRF 적도와 만나는 오름 교점에서 잰다.
    /// </summary>
    public sealed class SatelliteOrbit : IOrbit
    {
        private readonly double _a, _e, _peri0, _m0, _i, _node0, _n, _periRate, _nodeRate, _epoch;
        private readonly SatelliteFrame _frame;
        private readonly Mat3d _toEquatorial;

        public SatelliteOrbit(double aKm, double e, double periDeg, double meanAnomalyDeg, double iDeg, double nodeDeg,
            double periodDays, double apsisPeriodYears, double nodePeriodYears, double epochJd, SatelliteFrame frame,
            double poleRaDeg, double poleDecDeg)
        {
            _a = aKm * 1000.0;
            _e = e;
            _peri0 = periDeg * Units.DegToRad;
            _m0 = meanAnomalyDeg * Units.DegToRad;
            _i = iDeg * Units.DegToRad;
            _node0 = nodeDeg * Units.DegToRad;
            _n = periodDays > 0 ? 2 * System.Math.PI / (periodDays * Units.Day) : 0;
            _periRate = apsisPeriodYears > 0 ? 2 * System.Math.PI / (apsisPeriodYears * Units.Year) : 0;
            _nodeRate = nodePeriodYears > 0 ? -2 * System.Math.PI / (nodePeriodYears * Units.Year) : 0;
            _epoch = (epochJd - Units.J2000Jd) * Units.Day;
            _frame = frame;
            Period = periodDays * Units.Day;
            SemiMajorAxis = _a;
            if (frame != SatelliteFrame.Ecliptic)
            {
                // 기준면 → 적도: Rz(α + 90°) · Rx(90° − δ)
                var ra = poleRaDeg * Units.DegToRad;
                var dec = poleDecDeg * Units.DegToRad;
                _toEquatorial = Mat3d.RotZ(ra + System.Math.PI / 2) * Mat3d.RotX(System.Math.PI / 2 - dec);
            }
        }

        public double Period { get; }
        public double SemiMajorAxis { get; }

        private Vec3d Place(double t, double meanAnomaly)
        {
            var dt = t - _epoch;
            var peri = _peri0 + _periRate * dt;
            var node = _node0 + _nodeRate * dt;
            Kepler.OrbitalPlane(_a, _e, meanAnomaly, out var x, out var y);
            Kepler.ToReference(x, y, _i, node, peri, out var rx, out var ry, out var rz);
            if (_frame == SatelliteFrame.Ecliptic)
                return Frames.FromEcliptic(rx, ry, rz);
            _toEquatorial.Apply(rx, ry, rz, out var qx, out var qy, out var qz);
            return Frames.FromEquatorial(qx, qy, qz);
        }

        public Vec3d RelativePosition(double t) => Place(t, _m0 + _n * (t - _epoch));
        public double CurrentFraction(double t) => (_m0 + _n * (t - _epoch)) / (2 * System.Math.PI);

        public Vec3d PointOnOrbit(double t, double fraction) => Place(t, fraction * 2 * System.Math.PI);
    }

    /// <summary>소행성 · 왜행성: MPC 접촉 궤도 요소 (태양 중심, J2000 황도), 2체 운동으로 이어 간다.</summary>
    public sealed class HeliocentricOrbit : IOrbit
    {
        private readonly double _a, _e, _i, _node, _peri, _m0, _n, _epoch;

        public HeliocentricOrbit(double aAu, double e, double iDeg, double nodeDeg, double periDeg, double meanAnomalyDeg,
            double meanMotionDegPerDay, double epochJd)
        {
            _a = aAu * Units.AU;
            _e = e;
            _i = iDeg * Units.DegToRad;
            _node = nodeDeg * Units.DegToRad;
            _peri = periDeg * Units.DegToRad;
            _m0 = meanAnomalyDeg * Units.DegToRad;
            _n = meanMotionDegPerDay * Units.DegToRad / Units.Day;
            _epoch = (epochJd - Units.J2000Jd) * Units.Day;
            Period = 2 * System.Math.PI / _n;
            SemiMajorAxis = _a;
        }

        /// <summary>궤도 요소의 이심률 (분류용).</summary>
        public double Eccentricity => _e;
        /// <summary>같은 천체의 궤도인지: 소천체 점 목록(float)의 긴반지름 · 이심률 · 기울기와 비교한다.</summary>
        public bool Matches(float aAu, float e, float iRad)
            => System.Math.Abs(aAu * Units.AU - _a) < _a * 3e-7 && System.Math.Abs(e - _e) < 3e-7 && System.Math.Abs(iRad - _i) < 1e-6;

        /// <summary>원일점: 태양에서 가장 멀어지는 거리 (m).</summary>
        public double Aphelion => _a * (1 + _e);
        public double Period { get; }
        public double SemiMajorAxis { get; }

        private Vec3d Place(double meanAnomaly)
        {
            Kepler.OrbitalPlane(_a, _e, meanAnomaly, out var x, out var y);
            Kepler.ToReference(x, y, _i, _node, _peri, out var rx, out var ry, out var rz);
            return Frames.FromEcliptic(rx, ry, rz);
        }

        public Vec3d RelativePosition(double t) => Place(_m0 + _n * (t - _epoch));
        public double CurrentFraction(double t) => (_m0 + _n * (t - _epoch)) / (2 * System.Math.PI);
        public Vec3d PointOnOrbit(double t, double fraction) => Place(fraction * 2 * System.Math.PI);
    }

    /// <summary>태양: 원점에 고정.</summary>
    public sealed class FixedOrbit : IOrbit
    {
        public Vec3d RelativePosition(double t) => Vec3d.Zero;
        public Vec3d PointOnOrbit(double t, double fraction) => Vec3d.Zero;
        public double CurrentFraction(double t) => 0;
        public double Period => 0;
        public double SemiMajorAxis => 0;
    }
}
