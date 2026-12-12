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
        /// 람베르트 문제: r1에서 tof초 뒤 r2에 닿는 궤도의 처음 · 끝 속도 (한 바퀴 안).
        /// normal 쪽에서 보아 반시계로 도는 길을 쓴다 (normal = 공전 방향 각운동량 방향, 게임 좌표의 Cross(v, r)).
        /// </summary>
        public static bool Lambert(Vec3d r1, Vec3d r2, double tof, double mu, Vec3d normal, out Vec3d v1, out Vec3d v2)
        {
            v1 = v2 = Vec3d.Zero;
            double a = r1.Magnitude, b = r2.Magnitude;
            if (tof <= 0 || a <= 0 || b <= 0)
                return false;
            var cos = System.Math.Clamp(Vec3d.Dot(r1, r2) / (a * b), -1, 1);
            // 게임 좌표(왼손)에서 r1 → r2로 짧게 도는 각운동량 방향은 Cross(r2, r1).
            var shortWay = Vec3d.Dot(Vec3d.Cross(r2, r1), normal) >= 0;
            var sin = System.Math.Sqrt(1 - cos * cos) * (shortWay ? 1 : -1);
            if (1 - cos < 1e-12 || System.Math.Abs(sin) < 1e-9)
                return false; // 같은 방향 · 정반대 방향은 궤도면을 정할 수 없다
            var A = sin * System.Math.Sqrt(a * b / (1 - cos));
            var sqMu = System.Math.Sqrt(mu);
            double Y(double z, out double c, out double s)
            {
                Stumpff(z, out c, out s);
                return a + b + A * (z * s - 1) / System.Math.Sqrt(c);
            }
            double Time(double z)
            {
                var y = Y(z, out var c, out var s);
                if (y < 0)
                    return -1;
                var x = System.Math.Sqrt(y / c);
                return (x * x * x * s + A * System.Math.Sqrt(y)) / sqMu;
            }
            // t(z)는 단조 증가. z의 위 끝은 한 바퀴(4π²), 아래는 쌍곡선.
            double lo = -4, hi = 4 * System.Math.PI * System.Math.PI - 1e-9;
            for (var i = 0; i < 60 && Time(lo) > tof; i++)
                lo *= 2;
            for (var i = 0; i < 90; i++)
            {
                var m = (lo + hi) / 2;
                if (Time(m) < tof) lo = m; else hi = m;
            }
            var zz = (lo + hi) / 2;
            var yy = Y(zz, out _, out _);
            if (!(yy > 0) || System.Math.Abs(Time(zz) - tof) > tof * 1e-5 + 1e-3)
                return false;
            var f = 1 - yy / a;
            var g = A * System.Math.Sqrt(yy / mu);
            var gd = 1 - yy / b;
            v1 = (r2 - r1 * f) / g;
            v2 = (r2 * gd - r1) / g;
            return true;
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
