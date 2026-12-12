using System.Collections.Generic;
using System.IO;
using SolarVoyage.Core.Math;

namespace SolarVoyage.Core.Bodies
{
    /// <summary>
    /// JPL Horizons에서 만든 정밀 위치 (ephemeris.bin, tools/build_ephemeris.py). 체비쇼프 다항식, 오차 수 km 이하.
    /// 탐사선이 날아간 기간만 있다. 밖에서는 예전 근사 궤도를 쓰고 경계에서는 서서히 섞는다 (PreciseOrbit).
    /// </summary>
    public sealed class PreciseEphemeris
    {
        public sealed class Window
        {
            public double Start, Segment;
            public int Segments, Coefs;
            public double[] Wide;
            public float[] Narrow;
            public double End => Start + Segment * Segments;

            public Vec3d Position(double t)
            {
                var s = System.Math.Clamp((int)((t - Start) / Segment), 0, Segments - 1);
                var x = 2 * (t - Start - s * Segment) / Segment - 1;
                var at = s * 3 * Coefs;
                // 좌표: 황도 (x, y, z) km → 게임 (x, z, y) m
                return new Vec3d(Sum(at, x), Sum(at + 2 * Coefs, x), Sum(at + Coefs, x)) * 1000.0;
            }

            /// <summary>클렌쇼 방법으로 체비쇼프 합.</summary>
            private double Sum(int at, double x)
            {
                double b1 = 0, b2 = 0;
                for (var k = Coefs - 1; k > 0; k--)
                {
                    var b = 2 * x * b1 - b2 + (Wide != null ? Wide[at + k] : Narrow[at + k]);
                    b2 = b1;
                    b1 = b;
                }
                return x * b1 - b2 + (Wide != null ? Wide[at] : Narrow[at]);
            }
        }

        private readonly Dictionary<string, Window[]> _bodies = new();

        public int Count => _bodies.Count;
        public Window[] For(string id) => _bodies.TryGetValue(id, out var w) ? w : null;

        public static PreciseEphemeris Load(string path)
        {
            var e = new PreciseEphemeris();
            if (!File.Exists(path))
                return e;
            using var r = new BinaryReader(File.OpenRead(path));
            if (new string(r.ReadChars(4)) != "SVEP")
                return e;
            var n = r.ReadInt32();
            for (var i = 0; i < n; i++)
            {
                var id = System.Text.Encoding.UTF8.GetString(r.ReadBytes(r.ReadByte()));
                var windows = new Window[r.ReadInt32()];
                for (var k = 0; k < windows.Length; k++)
                {
                    var w = windows[k] = new Window { Start = r.ReadDouble(), Segment = r.ReadDouble(), Segments = r.ReadInt32(), Coefs = r.ReadInt32() };
                    var wide = r.ReadByte() == 1;
                    var count = w.Segments * 3 * w.Coefs;
                    var bytes = r.ReadBytes(count * (wide ? 8 : 4));
                    if (wide) System.Buffer.BlockCopy(bytes, 0, w.Wide = new double[count], 0, bytes.Length);
                    else System.Buffer.BlockCopy(bytes, 0, w.Narrow = new float[count], 0, bytes.Length);
                }
                e._bodies[id] = windows;
            }
            return e;
        }

        /// <summary>정밀 위치가 있으면 그것을 쓰는 궤도, 없으면 그대로.</summary>
        public IOrbit Wrap(string id, IOrbit basic, double mu) => For(id) is { } w ? new PreciseOrbit(basic, w, mu) : basic;
    }

    /// <summary>
    /// 정밀 위치가 있는 기간은 그것을, 밖은 근사 궤도를 쓴다. 기간 경계에서는 한 바퀴의 절반(최소 5일, 최대 2년) 동안 서서히 섞는다.
    /// 궤도선은 그 시각의 위치 · 속도에서 구한 타원이라 늘 천체를 지나간다.
    /// </summary>
    public sealed class PreciseOrbit : IOrbit
    {
        public IOrbit Basic { get; }
        private readonly PreciseEphemeris.Window[] _windows;
        private readonly double _mu, _fade;

        public PreciseOrbit(IOrbit basic, PreciseEphemeris.Window[] windows, double mu)
        {
            Basic = basic;
            _windows = windows;
            _mu = mu;
            _fade = System.Math.Clamp(basic.Period / 2, 5 * Units.Day, 2 * Units.Year);
        }

        public double Period => Basic.Period;
        public double SemiMajorAxis => Basic.SemiMajorAxis;

        /// <summary>이 시각에 정밀 위치를 쓰는지.</summary>
        public bool IsPrecise(double t)
        {
            foreach (var w in _windows)
                if (t >= w.Start && t <= w.End)
                    return true;
            return false;
        }

        public Vec3d RelativePosition(double t)
        {
            var sum = Vec3d.Zero;
            var weight = 0.0;
            foreach (var w in _windows)
            {
                if (t >= w.Start && t <= w.End)
                    return w.Position(t);
                var outside = t < w.Start ? w.Start - t : t - w.End;
                if (outside >= _fade)
                    continue;
                // 경계 바깥: 경계에서의 차이(정밀 − 근사)를 서서히 0으로
                var edge = t < w.Start ? w.Start : w.End;
                var x = 1 - outside / _fade;
                var k = x * x * (3 - 2 * x);
                sum += (w.Position(edge) - Basic.RelativePosition(edge)) * k;
                weight += k;
            }
            return Basic.RelativePosition(t) + (weight > 1 ? sum / weight : sum);
        }

        private bool Ellipse(double t, out Vec3d p, out Vec3d q, out double a, out double e, out double m)
        {
            var dt = System.Math.Min(60, Period / 2000);
            var r = RelativePosition(t);
            var v = (RelativePosition(t + dt) - RelativePosition(t - dt)) / (2 * dt);
            TwoBody.Shape(r, v, _mu, out a, out var ev);
            e = ev.Magnitude;
            p = q = Vec3d.Zero;
            m = 0;
            if (!(a > 0) || e >= 0.999)
                return false;
            p = e > 1e-9 ? ev / e : r.Normalized;
            // 진행 방향 90° (궤도면 안)
            q = v - p * Vec3d.Dot(v, p);
            var h = Vec3d.Cross(r, v);
            q = Vec3d.Cross(h, p).Normalized;
            if (Vec3d.Dot(q * Vec3d.Dot(r, p) - p * Vec3d.Dot(r, q), v) < 0)
                q = -q;
            var x = Vec3d.Dot(r, p) / a + e;
            var y = Vec3d.Dot(r, q) / (a * System.Math.Sqrt(1 - e * e));
            var E = System.Math.Atan2(y, x);
            m = E - e * System.Math.Sin(E);
            return true;
        }

        // 궤도선은 한 시각에 수백 점을 묻는다: 마지막 시각의 타원을 기억한다 (궤도선 그리기 = 주 스레드에서만 부른다).
        private double _at = double.NaN, _a, _e, _m;
        private bool _ok;
        private Vec3d _p, _q;

        private bool Cached(double t)
        {
            if (t != _at)
            {
                _ok = Ellipse(t, out _p, out _q, out _a, out _e, out _m);
                _at = t;
            }
            return _ok;
        }

        public Vec3d PointOnOrbit(double t, double fraction)
        {
            if (!Cached(t))
                return Basic.PointOnOrbit(t, fraction);
            Kepler.OrbitalPlane(_a, _e, fraction * 2 * System.Math.PI, out var x, out var y);
            return _p * x + _q * y;
        }

        public double CurrentFraction(double t)
            => Cached(t) ? _m / (2 * System.Math.PI) : Basic.CurrentFraction(t);
    }
}
