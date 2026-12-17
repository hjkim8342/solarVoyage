using System.Collections.Generic;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Math;

namespace SolarVoyage.Core.Flight
{
    /// <summary>중력을 받으며 나는 물체의 상태: 가장 크게 끌어당기는 천체(Center) 기준 위치 · 속도, 시각.</summary>
    public struct GravityState
    {
        public Body Center;
        public Vec3d R, V;
        public double T;
    }

    /// <summary>
    /// 태양 · 행성 · 큰 위성의 중력 (08 문서 4번). 가장 크게 끌어당기는 천체의 궤도는 정확한 식으로 옮기고,
    /// 나머지 천체의 힘과 엔진 추력은 그 사이사이 속도에 더한다 (Wisdom–Holman 방식). 배속이 높아 한 번에 오래 가도 궤도가 틀어지지 않는다.
    /// 천체의 현재 상태를 건드리지 않고 시각으로만 계산하므로 다른 스레드에서 돌릴 수 있다.
    /// </summary>
    public sealed class GravityField
    {
        /// <summary>이보다 무거운 천체만 끌어당긴다 (엔셀라두스 · 미마스 정도부터).</summary>
        private const double MinGm = 2e9;

        private readonly Body _sun;
        private readonly Dictionary<Body, Body[]> _pullers = new();
        private readonly Dictionary<Body, double> _influence = new();

        public GravityField(SolarSystem system)
        {
            _sun = system.Sun;
            var heavy = new List<Body>();
            foreach (var b in system.Bodies)
                if (b == _sun || b.Gm >= MinGm && !b.MassEstimated && b.Orbit != null)
                    heavy.Add(b);
            foreach (var c in heavy)
            {
                _influence[c] = c == _sun ? double.PositiveInfinity : c.Orbit.SemiMajorAxis * System.Math.Pow(c.Gm / c.Parent.Gm, 0.4);
                var list = new List<Body>();
                foreach (var p in heavy)
                    if (p != c && (p.Parent == c || p == c.Parent || p == _sun || (c != _sun && c.Parent != _sun && p.Parent == c.Parent)))
                        list.Add(p);
                _pullers[c] = list.ToArray();
            }
        }

        /// <summary>끌어당기는 세기. 부서져 흩어진 천체는 거의 끌지 않는다.</summary>
        private static double Pull(Body b, double t) => t >= b.DestroyedAt ? b.Gm * 1e-6 : b.Gm;

        public double Influence(Body b) => _influence[b];

        private static Vec3d Pos(Body b, double t) => SolarSystem.AbsolutePosition(b, t);

        private static Vec3d Vel(Body b, double t)
        {
            var v = Vec3d.Zero;
            for (; b.Parent != null; b = b.Parent)
            {
                if (b.FreeAt(t) is { } free)
                {
                    free.At(t, out _, out var fv);
                    return v + fv;
                }
                var h = System.Math.Min(30, b.Orbit.Period / 5000);
                v += (b.Orbit.RelativePosition(t + h) - b.Orbit.RelativePosition(t - h)) / (2 * h);
            }
            return v;
        }

        private static void Rebase(ref GravityState s, Body to)
        {
            s.R += Pos(s.Center, s.T) - Pos(to, s.T);
            s.V += Vel(s.Center, s.T) - Vel(to, s.T);
            s.Center = to;
        }

        /// <summary>상태의 중심을 실제로 가장 크게 끌어당기는 천체로 맞춘다.</summary>
        public void Settle(ref GravityState s)
        {
            while (!_pullers.ContainsKey(s.Center))
                Rebase(ref s, s.Center.Parent);
            for (var i = 0; i < 6; i++)
            {
                if (s.Center != _sun && s.R.Magnitude > _influence[s.Center] * 1.02)
                {
                    Rebase(ref s, s.Center.Parent);
                    continue;
                }
                var at = Pos(s.Center, s.T);
                Body inside = null;
                foreach (var p in _pullers[s.Center])
                    if (p.Parent == s.Center && (at + s.R - Pos(p, s.T)).Magnitude < _influence[p] * 0.98)
                        inside = p;
                if (inside == null)
                    return;
                Rebase(ref s, inside);
            }
        }

        /// <summary>중심 천체를 뺀 나머지가 주는 가속도. near = 다음 걸음의 최대 길이(초), closest = 들어와 있는 영향권.</summary>
        private Vec3d Others(in GravityState s, out double near, out Body entered)
        {
            var a = Vec3d.Zero;
            var at = Pos(s.Center, s.T);
            near = double.MaxValue;
            entered = null;
            var speed = s.V.Magnitude;
            foreach (var p in _pullers[s.Center])
            {
                var rp = Pos(p, s.T) - at;
                var d = rp - s.R;
                double dm = d.Magnitude, pm = rp.Magnitude, gm = Pull(p, s.T);
                a += d * (gm / (dm * dm * dm)) - rp * (gm / (pm * pm * pm));
                if (p.Parent != s.Center)
                    continue;
                var fastest = speed + 1.5 * System.Math.Sqrt(s.Center.Gm / pm);
                near = System.Math.Min(near, System.Math.Max(dm - _influence[p] * 0.9, _influence[p] * 0.05) / fastest * 0.5 + 1);
                if (dm < _influence[p] * 0.98)
                    entered = p;
            }
            return a;
        }

        /// <summary>표면으로 치는 높이.</summary>
        public static double Surface(Body b) => b.Radius + Data.Tuning.NavigationTuning.SurfaceClearance;

        /// <summary>한 걸음에 도는 각도 (라디안): 날 때 · 예상 경로(선이 매끈하게).</summary>
        private const double FlyStep = 0.15, PathStep = 0.06;

        /// <summary>dt초 동안 옮긴다. thrust = 엔진 가속도. 표면에 닿으면 멈추고 그 천체를 돌려준다.</summary>
        public Body Advance(ref GravityState s, double dt, Vec3d thrust, int maxSteps = 600)
        {
            var end = s.T + dt;
            for (var n = 0; s.T < end; n++)
            {
                var hit = Step(ref s, end, thrust, FlyStep, (end - s.T) / System.Math.Max(1, maxSteps - n));
                if (hit == null)
                    continue;
                s.T = end;
                return hit;
            }
            return null;
        }

        private Body Step(ref GravityState s, double end, Vec3d thrust, double angle, double atLeast)
        {
            var mu = Pull(s.Center, s.T);
            double rm = s.R.Magnitude, surface = Surface(s.Center);
            if (rm <= surface * (1 + 1e-9) + 0.5 && Vec3d.Dot(s.V, s.R) <= 0 && Vec3d.Dot(thrust, s.R) / rm < mu / (rm * rm))
            {
                // 표면에 서 있다
                s.R *= surface / rm;
                s.V = Vec3d.Zero;
                return s.Center;
            }
            var a = Others(s, out var near, out _) + thrust;
            var own = angle * rm / System.Math.Max(s.V.Magnitude, System.Math.Sqrt(mu / rm) * 0.5);
            var h = System.Math.Max(System.Math.Min(own, near), atLeast);
            if (h > own * 2)
            {
                // 배속 때문에 크게 걸을 때도 표면은 건너뛰지 않는다
                TwoBody.Shape(s.R, s.V, mu, out var semi, out var e);
                if (semi * (1 - e.Magnitude) < surface)
                    h = own;
            }
            h = System.Math.Min(h, end - s.T);
            if (h < 1e-6)
            {
                s.T = end;
                return null;
            }
            var v = s.V + a * (h / 2);
            TwoBody.Propagate(s.R, v, mu, h, out var r1, out var v1);
            if (r1.Magnitude < surface)
            {
                double lo = 0, hi = h;
                for (var i = 0; i < 50; i++)
                {
                    var m = (lo + hi) / 2;
                    TwoBody.Propagate(s.R, v, mu, m, out var q, out _);
                    if (q.Magnitude < surface) hi = m; else lo = m;
                }
                TwoBody.Propagate(s.R, v, mu, hi, out r1, out _);
                s.R = r1.Normalized * surface;
                s.V = Vec3d.Zero;
                s.T += hi;
                return s.Center;
            }
            s.R = r1;
            s.V = v1;
            s.T += h;
            var b = Others(s, out _, out var entered) + thrust;
            s.V += b * (h / 2);
            if (entered != null)
                Rebase(ref s, entered);
            else if (s.Center != _sun && s.R.Magnitude > _influence[s.Center] * 1.02)
                Rebase(ref s, s.Center.Parent);
            return null;
        }

        /// <summary>엔진을 끄고 이대로 날면 가는 길.</summary>
        public sealed class Prediction
        {
            public Body Center;
            public List<PathTrace> Lines = new();
            /// <summary>지금 도는 천체에서 가장 가까운 · 먼 거리 (표면에서, m). 먼 쪽이 없으면 무한.</summary>
            public double Low = double.MaxValue, High;
            public double LowTime;
            /// <summary>다른 천체에 가장 가까이 가는 곳 (표면에서, m). 없으면 null.</summary>
            public Body Near;
            public double NearDistance = double.MaxValue, NearTime;
            public Body Hit;
            public double HitTime;
            public double End;
        }

        public Prediction Predict(GravityState s, int maxSteps = 1400)
        {
            var p = new Prediction();
            foreach (var _ in Predict(s, p, maxSteps)) { }
            return p;
        }

        /// <summary>단계로 나눈 계산. 다 끝나면 p가 채워진다.</summary>
        public IEnumerable<int> Predict(GravityState s, Prediction p, int maxSteps = 1400)
        {
            Settle(ref s);
            var first = s.Center;
            p.Center = first;
            PathTrace line = null;
            var turned = 0.0;
            var center = (Body)null;
            var limit = s.T + 60 * Units.Year;
            for (var n = 0; n < maxSteps && s.T < limit; n++)
            {
                if (n % 40 == 39)
                    yield return n;
                if (s.Center != center)
                {
                    center = s.Center;
                    turned = 0;
                    if (line != null)
                        line.Add(s.T, center, s.R);
                    var frame = PathTrace.FrameFor(center, first);
                    line = new PathTrace(frame);
                    p.Lines.Add(line);
                }
                line.Add(s.T, center, s.R);
                var gap = s.R.Magnitude - center.Radius;
                if (center == first)
                {
                    if (gap < p.Low) { p.Low = gap; p.LowTime = s.T; }
                    p.High = System.Math.Max(p.High, gap);
                }
                else if (center.Parent != null && gap < p.NearDistance && !PathTrace.IsAncestor(center, first))
                {
                    p.Near = center;
                    p.NearDistance = gap;
                    p.NearTime = s.T;
                }
                if (turned > 2 * System.Math.PI)
                    break;
                var before = s.R;
                var hit = Step(ref s, limit, Vec3d.Zero, PathStep, 0);
                if (hit != null)
                {
                    line.Add(s.T, hit, s.R);
                    p.Hit = hit;
                    p.HitTime = s.T;
                    if (hit == first) p.Low = 0;
                    break;
                }
                if (s.Center == center)
                    turned += System.Math.Acos(System.Math.Clamp(Vec3d.Dot(before, s.R) / (before.Magnitude * s.R.Magnitude), -1, 1));
                else if (center == first)
                    p.High = double.PositiveInfinity;
            }
            p.End = s.T;
        }
    }

    /// <summary>
    /// 길을 그리는 선: 지금 있는 천체(와 그 위 천체) 기준 구간은 그 천체와 함께 움직이게, 나중에 만날 천체 곁의 구간은
    /// 그때 그 천체가 있을 자리에 그린다.
    /// </summary>
    public sealed class PathTrace
    {
        public Body Frame { get; }
        public List<(double t, Vec3d r)> Line { get; } = new();

        public PathTrace(Body frame) => Frame = frame;

        // 이 천체와 함께 움직이게 그린 길은 바깥 길(태양 기준 등)과 시각이 달라 끝이 벌어진다.
        // 영향권 가장자리로 갈수록 "그때 이 천체가 있던 자리"로 옮겨 그려 두 길을 잇는다.
        private Body _outer;
        private double[] _shift;
        private Vec3d[] _then;

        /// <summary>바깥 천체에서 본 이 천체의 지금 위치 (이을 바깥 길이 없으면 0).</summary>
        public Vec3d OuterNow => _outer == null ? Vec3d.Zero : Frame.Position - _outer.Position;

        /// <summary>i번째 점을 그릴 자리 (Frame 기준). outerNow는 OuterNow.</summary>
        public Vec3d At(int i, Vec3d outerNow)
        {
            if (_shift == null)
                return Line[i].r;
            var k = _shift[i] + (1 - _shift[i]) * Edge;
            return k <= 0 ? Line[i].r : Line[i].r + (_then[i] - outerNow) * k;
        }

        /// <summary>
        /// 1 = 모두 "그때 이 천체가 있을 자리"(바깥 길과 같은 기준)에, 0 = 이 천체와 함께 움직이게 그린다.
        /// 영향권 경계를 넘는 순간 선과 표시가 다른 자리로 건너뛰지 않게, 안으로 들어가는 만큼 1에서 0으로 옮긴다 (EdgeAt).
        /// </summary>
        public double Edge { get; set; }

        /// <summary>position에 있는 물체가 태양을 도는 천체 planet의 영향권 가장자리에 얼마나 가까운지 (안쪽 절반 0 → 경계 1).</summary>
        public static double EdgeAt(Body planet, Vec3d position)
        {
            var x = System.Math.Clamp(((position - planet.Position).Magnitude / RoutePlanner.Influence(planet) - 0.5) / 0.48, 0, 1);
            return x * x * (3 - 2 * x);
        }

        /// <summary>태양을 도는 천체와 함께 그리는 선이면 바깥 기준의 자리도 모두 구해 둔다.</summary>
        private void Anchor()
        {
            if (Frame.Parent == null || Frame.Parent.Parent != null || _outer != null && _outer != Frame.Parent)
                return;
            _outer = Frame.Parent;
            _shift ??= new double[Line.Count];
            _then ??= new Vec3d[Line.Count];
            for (var i = 0; i < Line.Count; i++)
                _then[i] = SolarSystem.AbsolutePosition(Frame, Line[i].t) - SolarSystem.AbsolutePosition(_outer, Line[i].t);
        }

        /// <summary>이어지는 선들의 끝을 맞춘다.</summary>
        public static void Join(List<PathTrace> traces)
        {
            for (var i = 1; i < traces.Count; i++)
            {
                PathTrace a = traces[i - 1], b = traces[i];
                if (a.Frame == b.Frame || a.Line.Count < 2 || b.Line.Count < 2 || System.Math.Abs(a.Line[^1].t - b.Line[0].t) > 1)
                    continue;
                if (IsAncestor(a.Frame, b.Frame)) b.JoinEnd(a.Frame, 0, 1);
                else if (IsAncestor(b.Frame, a.Frame)) a.JoinEnd(b.Frame, a.Line.Count - 1, -1);
            }
        }

        private void JoinEnd(Body outer, int from, int step)
        {
            if (_outer != null && _outer != outer)
                return;
            _outer = outer;
            _shift ??= new double[Line.Count];
            _then ??= new Vec3d[Line.Count];
            var edge = Line[from].r.Magnitude;
            for (var i = from; i >= 0 && i < Line.Count; i += step)
            {
                var x = (Line[i].r.Magnitude / edge - 0.3) / 0.7;
                if (x <= 0)
                    break;
                x = System.Math.Min(x, 1);
                _shift[i] = x * x * (3 - 2 * x);
                _then[i] = SolarSystem.AbsolutePosition(Frame, Line[i].t) - SolarSystem.AbsolutePosition(outer, Line[i].t);
            }
        }

        public static bool IsAncestor(Body a, Body b)
        {
            for (var p = b; p != null; p = p.Parent)
                if (p == a)
                    return true;
            return false;
        }

        /// <summary>center 곁의 구간을 그릴 기준: 지금 천체이거나 그 위면 그대로, 아니면 둘을 함께 품는 천체.</summary>
        public static Body FrameFor(Body center, Body current)
        {
            var f = center;
            while (f.Parent != null && !IsAncestor(f, current))
                f = f.Parent;
            return f;
        }

        public void Add(double t, Body center, Vec3d r)
        {
            if (Frame != center)
                r += SolarSystem.AbsolutePosition(center, t) - SolarSystem.AbsolutePosition(Frame, t);
            Line.Add((t, r));
        }

        /// <summary>
        /// 길의 i번째 구간을 그릴 기준 (current = 지금 구간). 같은 천체를 나중에 다시 만나는 구간은 지금 자리가 아니라
        /// 그때 있을 자리에 그려야 하므로, 사이에 그 천체를 떠나 있었으면 바깥 천체를 기준으로 한다.
        /// </summary>
        public static Body FrameIn(SpacePath path, int i, int current)
        {
            var f = FrameFor(path.Segments[i].Center, path.Segments[current].Center);
            for (int k = System.Math.Min(i, current); k <= System.Math.Max(i, current); k++)
                while (f.Parent != null && !IsAncestor(f, path.Segments[k].Center))
                    f = f.Parent;
            return f;
        }

        /// <summary>계산한 길을 선들로 (기다리는 구간은 뺀다). now = 지금 있는 구간.</summary>
        public static List<PathTrace> From(SpacePath path, SpacePath.Segment now)
        {
            var list = new List<PathTrace>();
            var current = path.Segments.IndexOf(now);
            for (var i = 0; i < path.Segments.Count; i++)
            {
                var s = path.Segments[i];
                if (s.Hidden)
                    continue;
                var line = new PathTrace(FrameIn(path, i, current));
                foreach (var (t, r) in s.Line)
                    line.Add(t, s.Center, r);
                list.Add(line);
            }
            Join(list);
            foreach (var line in list)
                line.Anchor();
            return list;
        }
    }
}
