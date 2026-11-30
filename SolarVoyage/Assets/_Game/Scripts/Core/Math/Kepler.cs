namespace SolarVoyage.Core.Math
{
    /// <summary>케플러 궤도: 궤도 요소 → 위치.</summary>
    public static class Kepler
    {
        /// <summary>케플러 방정식 M = E − e sin E 을 푼다 (라디안). 타원 궤도만.</summary>
        public static double SolveEccentricAnomaly(double meanAnomaly, double e)
        {
            var m = WrapPi(meanAnomaly);
            var E = e < 0.8 ? m : (m >= 0 ? System.Math.PI : -System.Math.PI);
            for (var i = 0; i < 30; i++)
            {
                var f = E - e * System.Math.Sin(E) - m;
                var d = f / (1 - e * System.Math.Cos(E));
                E -= d;
                if (System.Math.Abs(d) < 1e-14)
                    break;
            }
            return E;
        }

        /// <summary>-π ~ π 로 맞춘다.</summary>
        public static double WrapPi(double a)
        {
            a %= 2 * System.Math.PI;
            if (a > System.Math.PI) a -= 2 * System.Math.PI;
            else if (a < -System.Math.PI) a += 2 * System.Math.PI;
            return a;
        }

        /// <summary>
        /// 궤도면 안의 위치 (x' = 근점 방향, y' = 진행 방향 90°).
        /// </summary>
        public static void OrbitalPlane(double a, double e, double meanAnomaly, out double x, out double y)
        {
            var E = SolveEccentricAnomaly(meanAnomaly, e);
            x = a * (System.Math.Cos(E) - e);
            y = a * System.Math.Sqrt(1 - e * e) * System.Math.Sin(E);
        }

        /// <summary>
        /// 궤도면 위치를 기준면 좌표(오른손)로 돌린다: Rz(Ω) Rx(i) Rz(ω).
        /// </summary>
        public static void ToReference(double x, double y, double i, double node, double peri,
            out double rx, out double ry, out double rz)
        {
            double cw = System.Math.Cos(peri), sw = System.Math.Sin(peri);
            double cn = System.Math.Cos(node), sn = System.Math.Sin(node);
            double ci = System.Math.Cos(i), si = System.Math.Sin(i);
            rx = (cw * cn - sw * sn * ci) * x + (-sw * cn - cw * sn * ci) * y;
            ry = (cw * sn + sw * cn * ci) * x + (-sw * sn + cw * cn * ci) * y;
            rz = (sw * si) * x + (cw * si) * y;
        }

        /// <summary>원궤도 속도 √(GM/r).</summary>
        public static double CircularSpeed(double gm, double r) => System.Math.Sqrt(gm / r);

        /// <summary>원궤도 한 바퀴 시간 2π√(r³/GM).</summary>
        public static double CircularPeriod(double gm, double r) => 2 * System.Math.PI * System.Math.Sqrt(r * r * r / gm);
    }
}
