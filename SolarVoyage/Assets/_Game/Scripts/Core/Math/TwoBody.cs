namespace SolarVoyage.Core.Math
{
    /// <summary>두 물체 운동 (타원 · 포물선 · 쌍곡선 모두): 상태(위치 · 속도)를 시간만큼 옮기고, 두 점을 잇는 궤도를 찾는다.</summary>
    public static class TwoBody
    {
        /// <summary>스텀프 함수 C(z), S(z).</summary>
        public static void Stumpff(double z, out double c, out double s)
        {
            if (z > 1e-3)
            {
                var q = System.Math.Sqrt(z);
                c = (1 - System.Math.Cos(q)) / z;
                s = (q - System.Math.Sin(q)) / (q * z);
            }
            else if (z < -1e-3)
            {
                var q = System.Math.Sqrt(-z);
                c = (System.Math.Cosh(q) - 1) / -z;
                s = (System.Math.Sinh(q) - q) / (q * -z);
            }
            else
            {
                c = 0.5 - z / 24 + z * z / 720 - z * z * z / 40320;
                s = 1.0 / 6 - z / 120 + z * z / 5040 - z * z * z / 362880;
            }
        }

        /// <summary>중력원(mu) 기준 상태 (r, v)를 dt초 뒤로 옮긴다 (dt가 음수면 앞으로).</summary>
        public static void Propagate(Vec3d r0, Vec3d v0, double mu, double dt, out Vec3d r, out Vec3d v)
        {
            var r0m = r0.Magnitude;
            if (dt == 0 || r0m <= 0 || mu <= 0)
            {
                r = r0 + v0 * dt;
                v = v0;
                return;
            }
            var sqMu = System.Math.Sqrt(mu);
            var vr0 = Vec3d.Dot(r0, v0) / r0m;
            var alpha = 2 / r0m - v0.SqrMagnitude / mu; // 1/a
            if (alpha > 1e-20)
            {
                // 타원: 한 바퀴 단위는 뺀다 (먼 시각도 정확하고 빠르게).
                var period = 2 * System.Math.PI / (sqMu * alpha * System.Math.Sqrt(alpha));
                dt -= System.Math.Round(dt / period) * period;
            }
            // 보편 변수 χ를 구한다: F(χ)는 단조 증가라 구간을 좁혀 가며 뉴턴법을 쓰면 늘 수렴한다.
            double Kepler(double x, out double rr)
            {
                var z = alpha * x * x;
                Stumpff(z, out var c, out var s);
                var k = r0m * vr0 / sqMu;
                rr = k * x * (1 - z * s) + (1 - alpha * r0m) * x * x * c + r0m;
                return k * x * x * c + (1 - alpha * r0m) * x * x * x * s + r0m * x - sqMu * dt;
            }
            var sign = dt < 0 ? -1.0 : 1.0;
            double lo = 0, hi = sign * sqMu * System.Math.Abs(dt) / r0m;
            if (alpha > 1e-20)
                hi = sign * System.Math.Min(System.Math.Abs(hi), System.Math.PI * 1.01 / System.Math.Sqrt(alpha));
            else
                hi = sign * System.Math.Min(System.Math.Abs(hi), System.Math.Sqrt(r0m) + 1e-3 * System.Math.Sqrt(System.Math.Abs(dt) * sqMu));
            for (var i = 0; i < 200 && sign * Kepler(hi, out _) < 0; i++)
            {
                lo = hi;
                hi *= 1.6;
            }
            var chi = hi;
            for (var i = 0; i < 100; i++)
            {
                var f = Kepler(chi, out var rr);
                if (sign * f > 0) hi = chi; else lo = chi;
                var next = chi - f / rr;
                if (!(sign * next > sign * lo && sign * next < sign * hi))
                    next = (lo + hi) / 2;
                var d = System.Math.Abs(next - chi);
                chi = next;
                if (d <= 1e-14 * System.Math.Abs(chi))
                    break;
            }
            {
                var z = alpha * chi * chi;
                Stumpff(z, out var c, out var s);
                var f = 1 - chi * chi / r0m * c;
                var g = dt - chi * chi * chi / sqMu * s;
                r = r0 * f + v0 * g;
                var rm = r.Magnitude;
                var fd = sqMu / (rm * r0m) * (z * s - 1) * chi;
                var gd = 1 - chi * chi / rm * c;
                v = r0 * fd + v0 * gd;
            }
        }

        /// <summary>
        /// 람베르트 문제: r1에서 tof초 뒤 r2에 닿는 궤도의 처음 · 끝 속도 (Izzo 2015).
        /// normal 쪽에서 보아 반시계로 도는 길을 쓴다 (normal = 공전 방향 각운동량 방향, 게임 좌표의 Cross(v, r)).
        /// </summary>
        /// <param name="turns">그 사이 온전히 도는 바퀴 수. 한 바퀴 이상이면 길이 둘이라 양수 = 짧은 궤도 쪽, 음수 = 긴 궤도 쪽.</param>
        public static bool Lambert(Vec3d r1, Vec3d r2, double tof, double mu, Vec3d normal, out Vec3d v1, out Vec3d v2, int turns = 0)
        {
            v1 = v2 = Vec3d.Zero;
            double a = r1.Magnitude, b = r2.Magnitude;
            if (!(tof > 0) || a <= 0 || b <= 0)
                return false;
            Vec3d u1 = r1 / a, u2 = r2 / b;
            var cos = System.Math.Clamp(Vec3d.Dot(u1, u2), -1, 1);
            var sin = System.Math.Sqrt(1 - cos * cos);
            if (1 - cos < 1e-12 || sin < 1e-9)
                return false; // 같은 방향 · 정반대 방향은 궤도면을 정할 수 없다
            // 게임 좌표(왼손)에서 r1 → r2로 짧게 도는 각운동량 방향은 Cross(r2, r1).
            var way = Vec3d.Dot(Vec3d.Cross(r2, r1), normal) >= 0 ? 1.0 : -1.0;
            double chord = (r2 - r1).Magnitude, s = (a + b + chord) / 2;
            var lam2 = System.Math.Max(0, 1 - chord / s);
            var lam = System.Math.Sqrt(lam2) * way;
            var T = System.Math.Sqrt(2 * mu / (s * s * s)) * tof;
            var m = System.Math.Abs(turns);
            if (T < m * System.Math.PI)
                return false;
            double t00 = System.Math.Acos(lam) + lam * System.Math.Sqrt(1 - lam2), t1 = 2.0 / 3 * (1 - lam2 * lam);
            double x;
            if (m == 0)
                x = T >= t00 ? System.Math.Pow(t00 / T, 2.0 / 3) - 1
                    : T <= t1 ? 2.5 * t1 * (t1 - T) / (T * (1 - lam2 * lam2 * lam)) + 1
                    : System.Math.Pow(2, System.Math.Log(T / t00) / System.Math.Log(t1 / t00)) - 1;
            else
            {
                var t0m = t00 + m * System.Math.PI;
                if (T < t0m)
                {
                    // 이 바퀴 수로 갈 수 있는 가장 짧은 시간보다 짧으면 길이 없다
                    double xm = 0, tm = t0m;
                    for (var i = 0; i < 12; i++)
                    {
                        Slopes(xm, tm, lam, out var d1, out var d2, out var d3);
                        var next = xm - d1 * d2 / (d2 * d2 - d1 * d3 / 2);
                        var moved = System.Math.Abs(next - xm);
                        xm = System.Math.Clamp(next, -0.999, 0.999);
                        tm = FlightTime(xm, lam, m);
                        if (moved < 1e-9)
                            break;
                    }
                    if (tm > T)
                        return false;
                }
                var k = turns > 0 ? System.Math.Pow(8 * T / (m * System.Math.PI), 2.0 / 3) : System.Math.Pow((m + 1) * System.Math.PI / (8 * T), 2.0 / 3);
                x = (k - 1) / (k + 1);
            }
            var ok = false;
            for (var i = 0; i < 25; i++)
            {
                var t = FlightTime(x, lam, m);
                Slopes(x, t, lam, out var d1, out var d2, out var d3);
                var f = t - T;
                var dd = d1 * d1;
                var next = x - f * (dd - f * d2 / 2) / (d1 * (dd - f * d2) + d3 * f * f / 6);
                if (!(next > -1))
                    next = (x - 1) / 2; // x = −1은 시간이 끝없이 긴 곳
                var moved = System.Math.Abs(next - x);
                x = next;
                if (moved > 1e-12 * (1 + System.Math.Abs(x)))
                    continue;
                ok = true;
                break;
            }
            if ((!ok || double.IsNaN(x)) && !(System.Math.Abs(FlightTime(x, lam, m) - T) < T * 1e-5))
                return false;
            double g = System.Math.Sqrt(mu * s / 2), rho = (a - b) / chord, sigma = System.Math.Sqrt(System.Math.Max(0, 1 - rho * rho));
            double y = System.Math.Sqrt(1 - lam2 + lam2 * x * x), ly = lam * y;
            double vr1 = g * (ly - x - rho * (ly + x)) / a, vr2 = -g * (ly - x + rho * (ly + x)) / b, vt = g * sigma * (y + lam * x);
            v1 = u1 * vr1 + (u2 - u1 * cos) * (way / sin * vt / a);
            v2 = u2 * vr2 + (u2 * cos - u1) * (way / sin * vt / b);
            return true;
        }

        /// <summary>람베르트: 변수 x일 때 걸리는 시간 (단위 없는 값).</summary>
        private static double FlightTime(double x, double lam, int m)
        {
            var d = System.Math.Abs(x - 1);
            double e = x * x - 1, k = lam * lam, z = System.Math.Sqrt(1 + k * e);
            if (d < 0.01)
            {
                // 포물선 근처: 급수 (Battin)
                double eta = z - lam * x, s1 = 0.5 * (1 - lam - x * eta), sum = 1, term = 1;
                for (var i = 0; i < 60; i++)
                {
                    term *= (3.0 + i) * (1.0 + i) / (2.5 + i) * s1 / (i + 1);
                    sum += term;
                    if (System.Math.Abs(term) < 1e-13)
                        break;
                }
                return (eta * eta * eta * (4.0 / 3 * sum) + 4 * lam * eta) / 2 + m * System.Math.PI / System.Math.Pow(System.Math.Abs(e), 1.5);
            }
            double y = System.Math.Sqrt(System.Math.Abs(e)), g = x * z - lam * e;
            var turn = e < 0 ? m * System.Math.PI + System.Math.Acos(System.Math.Clamp(g, -1, 1)) : System.Math.Log(y * (z - lam * x) + g);
            return (x - lam * z - turn / y) / e;
        }

        private static void Slopes(double x, double t, double lam, out double d1, out double d2, out double d3)
        {
            double l2 = lam * lam, l3 = l2 * lam, u = 1 - x * x, y = System.Math.Sqrt(1 - l2 * u), y2 = y * y, y3 = y2 * y;
            if (System.Math.Abs(u) < 1e-9)
                u = u < 0 ? -1e-9 : 1e-9;
            d1 = (3 * t * x - 2 + 2 * l3 * x / y) / u;
            d2 = (3 * t + 5 * x * d1 + 2 * (1 - l2) * l3 / y3) / u;
            d3 = (7 * x * d2 + 8 * d1 - 6 * (1 - l2) * l2 * l3 * x / (y3 * y2)) / u;
        }

        /// <summary>상태에서 궤도의 긴반지름(음수 = 쌍곡선) · 이심률 벡터.</summary>
        public static void Shape(Vec3d r, Vec3d v, double mu, out double a, out Vec3d e)
        {
            var rm = r.Magnitude;
            a = 1 / (2 / rm - v.SqrMagnitude / mu);
            e = (r * (v.SqrMagnitude - mu / rm) - v * Vec3d.Dot(r, v)) / mu;
        }
    }
}
