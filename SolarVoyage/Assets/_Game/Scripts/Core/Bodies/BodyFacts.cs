using SolarVoyage.Core.Math;
using UnityEngine;

namespace SolarVoyage.Core.Bodies
{
    /// <summary>
    /// 고른 천체 카드의 과학 수치. 모두 게임 데이터(GM, 반지름, 궤도, 자전축)에서 계산한다.
    /// - 질량 = GM / G, 밀도 = 질량 / 부피, 표면 중력 = GM / R², 탈출 속도 = √(2GM / R)
    /// - 이심률: 지금 위치 · 속도로 구한 순간 궤도 (부모 천체 기준)
    /// - 자전축 기울기: 자전축과 공전면 수직 방향 사이 각 (역자전이면 180°에서 뺀 값, 금성 177° 같은 관례)
    /// </summary>
    public static class BodyFacts
    {
        private const double EarthMass = 5.9722e24;

        public static double Mass(Body b) => b.Gm / Units.GravConst;

        /// <summary>평균 밀도 (g/cm³).</summary>
        public static double Density(Body b)
        {
            var r = b.Radius;
            return r > 0 ? Mass(b) / (4.0 / 3.0 * System.Math.PI * r * r * r) / 1000.0 : 0;
        }

        public static double SurfaceGravity(Body b) => b.Radius > 0 ? b.Gm / (b.Radius * b.Radius) : 0;
        public static double EscapeSpeed(Body b) => b.Radius > 0 ? System.Math.Sqrt(2 * b.Gm / b.Radius) : 0;

        /// <summary>부모 기준 순간 궤도의 각운동량 방향 (공전면 수직). 궤도가 없으면 false.</summary>
        private static bool OrbitState(Body b, double t, out Vec3d r, out Vec3d v)
        {
            r = v = Vec3d.Zero;
            if (b.Parent == null || b.Orbit == null || b.Orbit.Period <= 0)
                return false;
            // 속도는 궤도 공식에서 직접 (배속이 커도 프레임 차분 오차가 없다).
            var dt = System.Math.Min(60.0, b.Orbit.Period / 1000);
            r = b.Orbit.RelativePosition(t);
            v = (b.Orbit.RelativePosition(t + dt) - b.Orbit.RelativePosition(t - dt)) * (0.5 / dt);
            return r.SqrMagnitude > 0 && v.SqrMagnitude > 0;
        }

        public static double? Eccentricity(Body b, double t)
        {
            if (!OrbitState(b, t, out var r, out var v))
                return null;
            var mu = b.Parent.Gm + b.Gm;
            var h = Vec3d.Cross(r, v);
            var e = Vec3d.Cross(v, h) * (1 / mu) - r.Normalized;
            return e.Magnitude;
        }

        /// <summary>자전축 기울기 (도). 태양은 황도면 기준.</summary>
        public static double? AxialTilt(Body b, double t)
        {
            if (b.Rotation == null || b.Rotation.Period == 0)
                return null;
            var pole = Vec3d.From(b.Orientation * Vector3.up).Normalized;
            Vec3d normal;
            if (OrbitState(b, t, out var r, out var v))
                normal = Vec3d.Cross(v, r).Normalized; // 게임 좌표는 왼손 좌표계라 공전 북쪽 = v × r
            else if (b.Parent == null)
                normal = Vec3d.Up; // 태양: 황도면
            else
                return null;
            var angle = System.Math.Acos(System.Math.Clamp(Vec3d.Dot(pole, normal), -1, 1)) * Units.RadToDeg;
            // IAU 북극은 황도 북쪽을 향하게 잡는다. 역자전이면 자전 방향 기준 기울기는 180° - 각.
            return b.Rotation.Period < 0 ? 180 - angle : angle;
        }

        public static double EarthMasses(Body b) => Mass(b) / EarthMass;

        // ── 글자 ──

        private const string Sup = "⁰¹²³⁴⁵⁶⁷⁸⁹";

        /// <summary>1.90×10²⁷ 꼴.</summary>
        public static string Sci(double x, int digits = 3)
        {
            if (x <= 0 || double.IsNaN(x) || double.IsInfinity(x))
                return "0";
            var exp = (int)System.Math.Floor(System.Math.Log10(x));
            var mant = x / System.Math.Pow(10, exp);
            if (mant >= 9.995) { mant /= 10; exp++; }
            var s = mant.ToString("0." + new string('0', digits - 1));
            if (exp == 0) return s;
            var e = exp.ToString();
            var sb = new System.Text.StringBuilder(s + "×10");
            foreach (var c in e)
                sb.Append(c == '-' ? '⁻' : Sup[c - '0']);
            return sb.ToString();
        }

        /// <summary>유효 숫자 3자리 정도 (천 단위 쉼표).</summary>
        public static string Sig(double x)
        {
            var a = System.Math.Abs(x);
            if (a >= 1000) return x.ToString("#,0");
            if (a >= 100) return x.ToString("0");
            if (a >= 10) return x.ToString("0.#");
            if (a >= 1) return x.ToString("0.##");
            if (a >= 0.01) return x.ToString("0.###");
            return Sci(a);
        }

        public static string Speed(double ms) => ms >= 1000 ? $"{Sig(ms / 1000)} km/s" : $"{Sig(ms)} m/s";
    }
}
