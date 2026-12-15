using System;
using System.Collections.Generic;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Data.Tuning;
using SolarVoyage.Core.Math;

namespace SolarVoyage.Core.Flight
{
    /// <summary>
    /// 궤도 계산 (08 문서 1번): 지금 자리에서 목표까지 가는 길들을 실제 천체 위치로 계산한다.
    /// 먼 길은 태양, 천체의 영향권 안은 그 천체의 중력만 받는 두 물체 궤도를 이어 붙인다 (patched conics). 이은 자리의 위치 · 속도가
    /// 맞을 때까지 되풀이해 맞춘다. 계산은 천체의 현재 상태를 건드리지 않으므로 다른 스레드에서 돌릴 수 있다.
    /// </summary>
    public sealed class RoutePlanner
    {
        /// <summary>출발 상태. Origin = 영향권 안에 있는 행성(또는 태양을 도는 다른 천체), 먼 우주면 null.</summary>
        public sealed class Start
        {
            public double Now, Depart;
            public Body Origin;
            /// <summary>Origin(없으면 태양) 기준 위치 · 속도 (Now 때).</summary>
            public Vec3d Position, Velocity;
            /// <summary>Origin을 선회 중이면 그 궤도.</summary>
            public bool Orbiting;
            public Vec3d E1, E2;
            public double Radius, Angle, Rate;
            public Propulsion Propulsion;
            public double SpeedLimit;
        }

        private readonly SolarSystem _system;
        private readonly Body _sun, _target, _goal;
        private readonly Start _start;
        private readonly double _muSun;

        /// <param name="target">고른 천체. 다른 행성의 위성이면 먼저 그 행성까지 간다.</param>
        public RoutePlanner(SolarSystem system, Start start, Body target)
        {
            _system = system;
            _start = start;
            _sun = system.Sun;
            _muSun = _sun.Gm;
            _target = target;
            _goal = target.Parent != null && target.Parent != _sun && target.Parent != start.Origin ? target.Parent : target;
        }

        /// <summary>실제로 궤도를 계산해 가는 천체 (목표가 다른 행성의 위성이면 그 행성).</summary>
        public Body Goal => _goal;

        // ── 기본 값 ──

        /// <summary>중력 영향권 반지름.</summary>
        public static double Influence(Body b)
        {
            if (b.Parent == null)
                return double.PositiveInfinity;
            var soi = b.Orbit.SemiMajorAxis * System.Math.Pow(b.Gm / b.Parent.Gm, 0.4);
            return System.Math.Max(soi, ShipFlight.StopDistance(b) * 4);
        }

        /// <summary>p(태양 중심, 천체가 갱신된 시각)가 어느 천체(태양을 직접 도는 것)의 영향권 안인지.</summary>
        public static Body OriginAt(SolarSystem system, Vec3d p)
        {
            Body best = null;
            var bestK = 1.0;
            foreach (var b in system.Bodies)
            {
                if (b.Parent != system.Sun)
                    continue;
                var k = (p - b.Position).Magnitude / Influence(b);
                if (k < bestK)
                {
                    best = b;
                    bestK = k;
                }
            }
            return best;
        }

        private static Vec3d Pos(Body b, double t) => b.Orbit.RelativePosition(t);

        private static Vec3d Vel(Body b, double t)
        {
            var h = System.Math.Min(30, b.Orbit.Period / 5000);
            return (b.Orbit.RelativePosition(t + h) - b.Orbit.RelativePosition(t - h)) / (2 * h);
        }

        /// <summary>공전 방향 (게임 좌표의 각운동량 방향 = v × r).</summary>
        private static Vec3d North(Body b, double t) => Vec3d.Cross(Vel(b, t), Pos(b, t)).Normalized;

        private Vec3d StartPosition(double t)
        {
            if (!_start.Orbiting)
                return _start.Position;
            var a = _start.Angle + _start.Rate * (t - _start.Now);
            return (_start.E1 * System.Math.Cos(a) + _start.E2 * System.Math.Sin(a)) * _start.Radius;
        }

        private Vec3d StartVelocity(double t)
        {
            if (!_start.Orbiting)
                return _start.Velocity;
            var a = _start.Angle + _start.Rate * (t - _start.Now);
            return (_start.E2 * System.Math.Cos(a) - _start.E1 * System.Math.Sin(a)) * (_start.Radius * _start.Rate);
        }

        /// <summary>r에서 떠나 무한히 멀리서 속도가 vInf가 되는 처음 속도 (Battin). 천체에 부딪히는 길이면 false.</summary>
        private static bool Escape(Vec3d r, Vec3d vInf, double mu, double minRadius, out Vec3d v0)
        {
            double rm = r.Magnitude, w = vInf.Magnitude;
            Vec3d rh = r / rm, s = vInf / System.Math.Max(w, 1e-9);
            var c = 1 + Vec3d.Dot(rh, s);
            v0 = Vec3d.Zero;
            if (c < 1e-4 || w < 1)
                return false;
            var d = System.Math.Sqrt(mu / (rm * w * w * c) + 0.25);
            v0 = (s * (d + 0.5) + rh * (d - 0.5)) * w;
            if (Vec3d.Dot(v0, r) >= 0)
                return true;
            TwoBody.Shape(r, v0, mu, out var a, out var e);
            return a * (1 - e.Magnitude) > minRadius;
        }

        private static double MinRadius(Body b) => b.Radius * 1.05 + (b.Radius > 2e7 ? b.Radius * 0.05 : 1.5e5 * System.Math.Min(1, b.Radius / 6e6)) + 1000;

        /// <summary>떠날 때 가장 적게 드는 자리와 분사량. 선회 중이면 한 바퀴 안에서 가장 좋은 자리를 고른다.</summary>
        private double DepartCost(double t, Vec3d vInf, int samples, out double burnAt)
        {
            burnAt = t;
            var o = _start.Origin;
            if (o == null)
                return (vInf - _start.Velocity).Magnitude;
            var min = MinRadius(o);
            if (!_start.Orbiting)
                return Escape(_start.Position, vInf, o.Gm, min, out var v) ? (v - _start.Velocity).Magnitude : 1e9;
            var period = 2 * System.Math.PI / _start.Rate;
            var best = 1e9;
            double Cost(double at) => Escape(StartPosition(at), vInf, o.Gm, min, out var v0) ? (v0 - StartVelocity(at)).Magnitude : 1e9;
            for (var i = 0; i < samples; i++)
            {
                var at = t + period * i / samples;
                var c = Cost(at);
                if (c < best)
                {
                    best = c;
                    burnAt = at;
                }
            }
            if (samples >= 48)
                for (var h = period / samples; h > period * 1e-6; h /= 2)
                {
                    double a = Cost(burnAt - h), b = Cost(burnAt + h);
                    if (a < best && burnAt - h >= t) { best = a; burnAt -= h; }
                    else if (b < best) { best = b; burnAt += h; }
                }
            return best;
        }

        private static double CaptureCost(Body b, double vInf2)
        {
            var r = ShipFlight.ChooseOrbitRadius(b);
            return System.Math.Sqrt(vInf2 + 2 * b.Gm / r) - System.Math.Sqrt(b.Gm / r);
        }

        /// <summary>스윙바이: 들어오고 나가는 속도(천체 기준)로 최근접 거리와 최근접에서 더할 분사량을 구한다. 못 꺾으면 벌점을 준다.</summary>
        private static double FlybyCost(Body b, Vec3d vIn, Vec3d vOut, out double rp)
        {
            double wi = vIn.SqrMagnitude, wo = vOut.SqrMagnitude, mu = b.Gm;
            var turn = System.Math.Acos(System.Math.Clamp(Vec3d.Dot(vIn, vOut) / System.Math.Sqrt(wi * wo), -1, 1));
            double Bend(double r) => System.Math.Asin(1 / (1 + r * wi / mu)) + System.Math.Asin(1 / (1 + r * wo / mu));
            var min = MinRadius(b);
            var max = Influence(b) * 0.5;
            rp = min;
            var extra = 0.0;
            var most = Bend(min);
            if (turn > most)
                extra = 2 * System.Math.Sqrt(System.Math.Min(wi, wo)) * System.Math.Sin(System.Math.Min(turn - most, System.Math.PI) / 2) + 50; // 이만큼은 분사로 꺾어야 한다
            else
            {
                double lo = min, hi = max;
                for (var i = 0; i < 40; i++)
                {
                    var m = System.Math.Sqrt(lo * hi);
                    if (Bend(m) > turn) lo = m; else hi = m;
                }
                rp = lo;
            }
            return System.Math.Abs(System.Math.Sqrt(wo + 2 * mu / rp) - System.Math.Sqrt(wi + 2 * mu / rp)) + extra;
        }

        /// <summary>스윙바이에서 하는 분사는 이만큼까지만 (그보다 크면 스윙바이라고 할 수 없다).</summary>
        private const double MaxFlybyBurn = 600;
        /// <summary>달은 중력이 약해 행성으로 갈 속도를 다 주지 못한다: 곁을 지나며 하는 분사를 이만큼까지 함께 쓴다 (화면에 분사량을 보여 준다).</summary>
        private const double MaxMoonBurn = 2500;

        /// <summary>찾을 때 쓰는 스윙바이 값: 분사가 클수록 벌점.</summary>
        private static double FlybySearch(Body b, Vec3d vIn, Vec3d vOut)
        {
            var c = FlybyCost(b, vIn, vOut, out _);
            return c + 3 * System.Math.Max(0, c - 300);
        }

        /// <summary>긴 여행을 조금 덜 좋게 본다 (하루에 0.2 m/s).</summary>
        private static double TimeCost(double seconds) => seconds / Units.Day * 0.2;

        private static double Size(Body b, double t) => b.Kind == BodyKind.Comet ? Pos(b, t).Magnitude : b.Orbit.SemiMajorAxis;

        private double TransferTime(Body from, Body to, double t)
        {
            var a = ((from != null ? Pos(from, t).Magnitude : _start.Position.Magnitude) + Size(to, t)) / 2;
            return System.Math.PI * System.Math.Sqrt(a * a * a / _muSun);
        }

        // ── 태양을 도는 길 찾기 (행성을 점으로 보고 날짜만 정한다) ──

        private bool Leg(Body from, Body to, double t0, double t1, out Vec3d vOut, out Vec3d vIn)
        {
            vOut = vIn = Vec3d.Zero;
            var r1 = from != null ? Pos(from, t0) : _start.Position;
            var north = from != null ? North(from, t0) : Vec3d.Cross(_start.Velocity, _start.Position);
            if (north.y < 0 || north.SqrMagnitude < 0.5)
                north = Vec3d.Up;
            if (!TwoBody.Lambert(r1, Pos(to, t1), t1 - t0, _muSun, north, out var v1, out var v2))
                return false;
            vOut = from != null ? v1 - Vel(from, t0) : v1;
            vIn = v2 - Vel(to, t1);
            return true;
        }

        private double TransferCost(double t0, double t1)
            => t1 - t0 > Units.Day && Leg(_start.Origin, _goal, t0, t1, out var a, out var b)
                ? DepartCost(t0, a, 12, out _) + CaptureCost(_goal, b.SqrMagnitude) + TimeCost(t1 - t0) : 1e9;

        private double AssistCost(Body f, double t0, double tf, double t1)
            => tf - t0 > 20 * Units.Day && t1 - tf > 20 * Units.Day && Leg(_start.Origin, f, t0, tf, out var a, out var b) && Leg(f, _goal, tf, t1, out var c, out var d)
                ? DepartCost(t0, a, 12, out _) + FlybySearch(f, b, c) + CaptureCost(_goal, d.SqrMagnitude) + TimeCost(t1 - t0) : 1e9;

        /// <summary>좌표를 하나씩 조금 움직여 가며 가장 싼 곳을 찾는다.</summary>
        private static double Refine(Func<double[], double> cost, double[] x, double[] step, double tolerance)
        {
            var best = cost(x);
            for (var pass = 0; pass < 400; pass++)
            {
                var moved = false;
                for (var i = 0; i < x.Length; i++)
                    foreach (var s in new[] { step[i], -step[i] })
                    {
                        if (s == 0)
                            continue;
                        var y = (double[])x.Clone();
                        y[i] += s;
                        var c = cost(y);
                        if (c >= best)
                            continue;
                        best = c;
                        x[i] = y[i];
                        moved = true;
                        break;
                    }
                if (moved)
                    continue;
                var max = 0.0;
                for (var i = 0; i < step.Length; i++)
                    max = System.Math.Max(max, step[i] /= 2);
                if (max < tolerance)
                    break;
            }
            return best;
        }

        /// <summary>좋은 출발일을 찾는 기간: 두 행성의 위치가 되풀이되는 주기 한 번 (최대 5년).</summary>
        private double SearchWindow()
        {
            if (_start.Origin == null || !_start.Orbiting)
                return 0;
            var s = 1 / System.Math.Abs(1 / _start.Origin.Orbit.Period - 1 / _goal.Orbit.Period);
            return System.Math.Clamp(s * 1.05, Units.Year, 5 * Units.Year);
        }

        private static bool Broken(Body b) => b != null && (b.Destroyed || b.Drifting);

        // ── 계산 ──

        /// <summary>네 가지 길을 모두 계산한다.</summary>
        public List<Route> Plan()
        {
            var list = new List<Route>();
            foreach (var _ in Plan(list)) { }
            return list;
        }

        /// <summary>네 가지 길을 단계로 나누어 계산해 list에 넣는다 (그만두려면 더 부르지 않으면 된다).</summary>
        public IEnumerable<int> Plan(List<Route> list)
        {
            list.Add(Straight());
            if (_sun.Destroyed || Broken(_target) || Broken(_goal) || Broken(_start.Origin))
            {
                list.Add(new Route { Kind = RouteKind.Transfer, Target = _target, Problem = "부서졌거나 궤도를 벗어난 천체가 있어 계산할 수 없습니다" });
                yield break;
            }
            if (_goal == _sun || _goal == _start.Origin)
            {
                var why = _goal == _sun ? "태양은 직선으로만 갈 수 있습니다" : "이미 이 천체 곁에 있습니다 — G로 선회하세요";
                list.Add(new Route { Kind = RouteKind.Transfer, Target = _target, Problem = why });
                yield break;
            }
            if (_goal.Parent == _start.Origin && _start.Origin != null)
            {
                list.Add(Guard(RouteKind.Transfer, LocalTransfer));
                const string near = "같은 행성 둘레라 스윙바이가 필요 없습니다";
                list.Add(new Route { Kind = RouteKind.MoonAssist, Target = _target, Problem = near });
                list.Add(new Route { Kind = RouteKind.PlanetAssist, Target = _target, Problem = near });
                yield break;
            }
            var found = new Found();
            foreach (var n in Transfer(found)) yield return n;
            list.Add(Guard(RouteKind.Transfer, () => found.Route));
            foreach (var n in MoonAssist(list[1], found)) yield return n;
            list.Add(Guard(RouteKind.MoonAssist, () => found.Route));
            foreach (var n in PlanetAssist(found)) yield return n;
            list.Add(Guard(RouteKind.PlanetAssist, () => found.Route));
        }

        /// <summary>단계로 나눈 계산의 결과 자리.</summary>
        private sealed class Found
        {
            public Route Route;
            public double[] X;
            public double Cost;
        }

        private Route Guard(RouteKind kind, Func<Route> make)
        {
            var r = make();
            r.Kind = kind;
            r.Target = _target;
            return r;
        }

        private Route Straight()
        {
            var t = _start.Depart;
            var from = _start.Origin != null ? Pos(_start.Origin, t) + StartPosition(t) : _start.Position;
            var limit = _start.SpeedLimit;
            const double a = FlightTuning.ThrottleAccel;
            var time = 0.0;
            for (var i = 0; i < 8; i++)
                time = ShipFlight.TripTime(System.Math.Max((SolarSystem.AbsolutePosition(_target, t + time) - from).Magnitude - ShipFlight.StopDistance(_target), 0), a, limit);
            var peak = System.Math.Min(limit, a * time / 2);
            return new Route
            {
                Kind = RouteKind.Straight, Target = _target, Depart = t, Arrive = t + time, DeltaV = 2 * peak, MaxSpeed = peak,
                Points = { new RoutePoint { Label = "가속", Time = t, DeltaV = peak }, new RoutePoint { Label = "감속", Time = t + time / 2, DeltaV = peak } },
            };
        }

        private IEnumerable<int> Transfer(Found found)
        {
            var t0 = _start.Depart;
            // 지금(고른 날) 출발
            var at = new Found();
            foreach (var n in BestTransfer(t0, 0, at)) yield return n;
            var (now, dv) = (at.X, at.Cost);
            var r = dv < 2e5 ? Connect(now[0], null, 0, now[1]) : new Route { Problem = "이 날짜에는 궤도를 찾지 못했습니다" };
            yield return 0;
            // 더 좋은 출발일
            var w = SearchWindow();
            if (w > 0)
            {
                foreach (var n in BestTransfer(t0, w, at)) yield return n;
                var (better, dvBetter) = (at.X, at.Cost);
                if (dvBetter < 2e5 && (!r.Possible || dvBetter + 300 < r.DeltaV + TimeCost(r.Duration)))
                {
                    Suggest(r, Connect(better[0], null, 0, better[1]), better[0]);
                }
            }
            found.Route = r;
        }

        /// <summary>실제로 이어지는 길일 때만 더 좋은 출발일로 알린다.</summary>
        private static void Suggest(Route r, Route other, double date)
        {
            if (!other.Possible)
                return;
            r.BetterDate = date;
            r.BetterDuration = other.Duration;
            r.BetterDeltaV = other.DeltaV;
        }

        /// <summary>
        /// 이미 고른 길을 지금 상태에서 다시 잇는다 (계산한 뒤 시간이 흘러 출발 때를 놓쳤을 때). 처음부터 찾지 않고 도착일을 조금씩만 고치므로 빠르다.
        /// </summary>
        public Route Replan(Route old)
        {
            if (old.Kind == RouteKind.Straight)
                return Straight();
            return Guard(old.Kind, () =>
            {
                var t0 = _start.Depart;
                if (_goal.Parent == _start.Origin && _start.Origin != null)
                    return LocalTransfer();
                var flyby = old.Points.Find(p => p.Flyby);
                if (old.Kind == RouteKind.MoonAssist)
                {
                    var at = new Found();
                    foreach (var _ in SearchMoon(flyby.Body, t0, t0 + 2 * System.Math.PI / _start.Rate, old.Arrive, at)) { }
                    var x = at.X;
                    return x != null ? ConnectMoon(flyby.Body, x) : new Route { Problem = "달이 맞는 자리를 지나갔습니다" };
                }
                var day = Units.Day;
                if (flyby == null)
                {
                    var x = new[] { t0, old.Arrive };
                    return Refine(y => TransferCost(t0, y[1]), x, new[] { 0, 5 * day }, 600) < 2e5 ? Connect(t0, null, 0, x[1]) : new Route { Problem = "궤도를 찾지 못했습니다" };
                }
                var z = new[] { t0, flyby.Time, old.Arrive };
                return Refine(y => AssistCost(flyby.Body, t0, y[1], y[2]), z, new[] { 0, 2 * day, 5 * day }, 600) < 2e5
                    ? Connect(t0, flyby.Body, z[1], z[2]) : new Route { Problem = "궤도를 찾지 못했습니다" };
            });
        }

        private IEnumerable<int> BestTransfer(double t0, double window, Found found)
        {
            var hohmann = TransferTime(_start.Origin, _goal, t0);
            int nd = window > 0 ? 90 : 1, nt = window > 0 ? 60 : 240;
            var best = new[] { t0, t0 + hohmann };
            var cost = 1e9;
            for (var i = 0; i < nd; i++)
            {
                yield return i;
                var d = t0 + window * i / nd;
                for (var k = 0; k < nt; k++)
                {
                    var tof = hohmann * (0.2 + 1.5 * k / nt);
                    var c = TransferCost(d, d + tof);
                    if (c >= cost)
                        continue;
                    cost = c;
                    best = new[] { d, d + tof };
                }
            }
            cost = Refine(x => x[0] < t0 || x[1] - x[0] > hohmann * 1.8 ? 1e9 : TransferCost(x[0], x[1]), best, new[] { window / nd, hohmann * 1.5 / nt }, 600);
            (found.X, found.Cost) = (best, cost);
        }

        private IEnumerable<int> PlanetAssist(Found found)
        {
            var at = new Found();
            var t0 = _start.Depart;
            double nowCost = 1e9, betterCost = 1e9;
            double[] now = null, better = null;
            Body nowBody = null, betterBody = null;
            var window = SearchWindow();
            foreach (var f in _system.Planets)
            {
                if (f == _start.Origin || f == _goal)
                    continue;
                // 목표보다 훨씬 바깥 행성은 돌아가는 길이라 뺀다
                var far = System.Math.Max(Size(_goal, t0), _start.Origin?.Orbit.SemiMajorAxis ?? _start.Position.Magnitude);
                if (f.Orbit.SemiMajorAxis > far * 1.2)
                    continue;
                foreach (var n in SearchAssist(f, t0, 0, at)) yield return n;
                var (a, c) = (at.X, at.Cost);
                if (c < nowCost) { nowCost = c; now = a; nowBody = f; }
                if (window <= 0)
                    continue;
                foreach (var n in SearchAssist(f, t0, window, at)) yield return n;
                (a, c) = (at.X, at.Cost);
                if (c < betterCost) { betterCost = c; better = a; betterBody = f; }
            }
            Route r = null;
            if (now != null && nowCost < 6e4)
                r = Connect(now[0], nowBody, now[1], now[2]);
            if (r == null || !r.Possible)
                r = new Route { Problem = "이 날짜에는 들를 만한 행성이 맞는 자리에 없습니다" };
            if (better != null && betterCost < 6e4 && (!r.Possible || betterCost + 300 < r.DeltaV + TimeCost(r.Duration)))
            {
                Suggest(r, Connect(better[0], betterBody, better[1], better[2]), better[0]);
                if (!r.Possible && !double.IsNaN(r.BetterDate))
                    r.Problem = $"이 날짜에는 들를 만한 행성이 맞는 자리에 없습니다 ({betterBody.Name} 스윙바이가 되는 날이 있습니다)";
            }
            found.Route = r;
        }

        /// <summary>한 행성을 거치는 길: 두 다리를 따로 표로 만들어 두고 같은 스윙바이 날짜끼리 잇는다.</summary>
        private IEnumerable<int> SearchAssist(Body f, double t0, double window, Found found)
        {
            double h1 = TransferTime(_start.Origin, f, t0), h2 = System.Math.PI * System.Math.Sqrt(System.Math.Pow((f.Orbit.SemiMajorAxis + Size(_goal, t0)) / 2, 3) / _muSun);
            int nd = window > 0 ? 60 : 1, nf = 90, na = 70;
            double f0 = t0 + h1 * 0.25, f1 = t0 + window + h1 * 1.6, g0 = h2 * 0.2, g1 = h2 * 1.5;
            var leg1 = new (bool ok, double cost, Vec3d vIn)[nd, nf];
            for (var i = 0; i < nd; i++)
            {
                yield return i;
                for (var k = 0; k < nf; k++)
                {
                    double d = t0 + window * i / nd, tf = f0 + (f1 - f0) * k / nf;
                    if (tf - d < h1 * 0.2 || tf - d > h1 * 1.7 || !Leg(_start.Origin, f, d, tf, out var vo, out var vi))
                        continue;
                    leg1[i, k] = (true, DepartCost(d, vo, 12, out _), vi);
                }
            }
            var cost = 1e9;
            double[] best = null;
            for (var k = 0; k < nf; k++)
            {
                yield return k;
                var tf = f0 + (f1 - f0) * k / nf;
                for (var j = 0; j < na; j++)
                {
                    var ta = tf + g0 + (g1 - g0) * j / na;
                    if (!Leg(f, _goal, tf, ta, out var vo, out var vi))
                        continue;
                    var tail = CaptureCost(_goal, vi.SqrMagnitude);
                    if (tail > cost)
                        continue;
                    for (var i = 0; i < nd; i++)
                    {
                        var l = leg1[i, k];
                        if (!l.ok || l.cost + tail > cost)
                            continue;
                        var d = t0 + window * i / nd;
                        var c = l.cost + tail + FlybySearch(f, l.vIn, vo) + TimeCost(ta - d);
                        if (c >= cost)
                            continue;
                        cost = c;
                        best = new[] { d, tf, ta };
                    }
                }
            }
            (found.X, found.Cost) = (null, cost);
            if (best == null)
                yield break;
            cost = Refine(x => x[0] < t0 || x[1] - x[0] > h1 * 1.8 || x[2] - x[1] > h2 * 1.6 ? 1e9 : AssistCost(f, x[0], x[1], x[2]), best, new[] { window / nd, (f1 - f0) / nf, (g1 - g0) / na }, 600);
            (found.X, found.Cost) = (best, cost);
        }

        // ── 이어 붙이기 ──

        /// <summary>천체를 떠나거나 들어오는 쌍곡선. 영향권 경계에서의 속도가 wanted가 되게 방향을 되풀이해 맞춘다.</summary>
        private static double CrossingTime(Vec3d r, Vec3d v, double mu, double soi, double sign)
        {
            double lo = 0, hi = 600;
            for (var i = 0; i < 60; i++)
            {
                TwoBody.Propagate(r, v, mu, sign * hi, out var p, out _);
                if (p.Magnitude > soi)
                    break;
                lo = hi;
                hi *= 2;
            }
            for (var i = 0; i < 60; i++)
            {
                var m = (lo + hi) / 2;
                TwoBody.Propagate(r, v, mu, sign * m, out var p, out _);
                if (p.Magnitude < soi) lo = m; else hi = m;
            }
            return sign * hi;
        }

        /// <summary>한 천체 곁의 쌍곡선: 최근접 상태(들어올 때 · 나갈 때)와 영향권 경계 상태.</summary>
        private sealed class Pass
        {
            public Body Body;
            public double Time, Soi, Rp;
            public Vec3d P, VIn, VOut;          // 최근접 위치 · 속도 (들어오는 / 나가는 궤도)
            public Vec3d SIn, SOut;             // 먼 곳에서의 방향 (맞춰 가는 값)
            public bool Init;
            public double TimeIn, TimeOut;
            public Vec3d EdgeIn, EdgeVIn, EdgeOut, EdgeVOut;

            public Pass(Body b, double t)
            {
                Body = b;
                Time = TimeIn = TimeOut = t;
                Soi = Influence(b);
            }

            public void Inward()
            {
                TimeIn = Time + CrossingTime(P, VIn, Body.Gm, Soi, -1);
                TwoBody.Propagate(P, VIn, Body.Gm, TimeIn - Time, out EdgeIn, out EdgeVIn);
            }

            public void Outward()
            {
                TimeOut = Time + CrossingTime(P, VOut, Body.Gm, Soi, 1);
                TwoBody.Propagate(P, VOut, Body.Gm, TimeOut - Time, out EdgeOut, out EdgeVOut);
            }

            /// <summary>한 번에 고치는 비율. 출발과 도착이 태양 반대편이면 궤도면이 예민해서, 어긋남이 커지면 줄인다.</summary>
            public double Gain = 1;

            private Vec3d Aim(Vec3d s, Vec3d wanted, Vec3d got) => Init ? (s + (wanted.Normalized - got.Normalized) * Gain).Normalized : wanted.Normalized;

            /// <summary>경계 속도 wIn으로 들어와 원궤도 반지름 rp에서 멈춘다. pole 쪽에서 보아 반시계로.</summary>
            public void Arrive(Vec3d wIn, double rp, Vec3d pole)
            {
                SIn = Aim(SIn, wIn, EdgeVIn);
                Init = true;
                var w2 = System.Math.Max(wIn.SqrMagnitude - 2 * Body.Gm / Soi, 1);
                Rp = rp;
                var n = pole - SIn * Vec3d.Dot(pole, SIn);
                n = n.SqrMagnitude > 1e-6 ? n.Normalized : Vec3d.Cross(SIn, new Vec3d(1, 0, 0)).Normalized;
                var w = Vec3d.Cross(SIn, n);
                var sin = 1 / (1 + rp * w2 / Body.Gm);
                var cos = System.Math.Sqrt(1 - sin * sin);
                P = (SIn * sin - w * cos) * rp;
                VIn = (SIn * cos + w * sin) * System.Math.Sqrt(w2 + 2 * Body.Gm / rp);
                Inward();
            }

            /// <summary>경계 속도 wIn으로 들어와 wOut으로 나간다. 최근접에서 빠르기 차이만큼 분사한다.</summary>
            public bool Swing(Vec3d wIn, Vec3d wOut)
            {
                SIn = Aim(SIn, wIn, EdgeVIn);
                SOut = Aim(SOut, wOut, EdgeVOut);
                Init = true;
                double i2 = System.Math.Max(wIn.SqrMagnitude - 2 * Body.Gm / Soi, 1), o2 = System.Math.Max(wOut.SqrMagnitude - 2 * Body.Gm / Soi, 1);
                var turnable = FlybyCost(Body, SIn * System.Math.Sqrt(i2), SOut * System.Math.Sqrt(o2), out Rp);
                var w = SOut - SIn * Vec3d.Dot(SIn, SOut);
                if (w.SqrMagnitude < 1e-14)
                    return false;
                w = w.Normalized;
                var sin = 1 / (1 + Rp * i2 / Body.Gm);
                var cos = System.Math.Sqrt(1 - sin * sin);
                var q = SIn * cos + w * sin;
                P = (SIn * sin - w * cos) * Rp;
                VIn = q * System.Math.Sqrt(i2 + 2 * Body.Gm / Rp);
                VOut = q * System.Math.Sqrt(o2 + 2 * Body.Gm / Rp);
                Inward();
                Outward();
                return turnable < 1e8;
            }
        }

        private static Vec3d Pole(Body b, double t)
        {
            // 도착 궤도는 되도록 그 천체의 공전 북쪽에서 보아 반시계로 (자전 자세는 다른 스레드에서 읽지 않는다)
            var n = North(b, t);
            return n.y < 0 ? -n : n;
        }

        /// <summary>출발(t0) → (스윙바이 f, tf) → 도착(t1) 길을 실제 위치로 이어 만든다.</summary>
        private Route Connect(double t0, Body f, double tf, double t1)
        {
            var o = _start.Origin;
            var route = new Route { Depart = t0 };
            var arrive = new Pass(_goal, t1);
            var swing = f != null ? new Pass(f, tf) : null;
            var orbitR = ShipFlight.ChooseOrbitRadius(_goal);
            var pole = Pole(_goal, t1);
            double soi = o != null ? Influence(o) : 0, burn = t0, exitT = t0, gap = 1e18, slip = 1e18;
            Vec3d exit = o != null ? Vec3d.Zero : _start.Position, exitV = Vec3d.Zero, v0 = Vec3d.Zero, sOut = Vec3d.Zero, start = _start.Position;
            Vec3d legA = Vec3d.Zero, legB = Vec3d.Zero, legAr = Vec3d.Zero, legBr = Vec3d.Zero;
            double share = 1, last = 1e18;
            var still = 0;
            for (var pass = 0; pass < 120; pass++)
            {
                // 다리 1: 출발 영향권 경계 → 다음 천체 영향권 경계
                var next = swing ?? arrive;
                var r1 = (o != null ? Pos(o, exitT) : Vec3d.Zero) + exit;
                var r2 = Pos(next.Body, next.TimeIn) + next.EdgeIn;
                var north = o != null ? North(o, t0) : Vec3d.Up;
                if (!TwoBody.Lambert(r1, r2, next.TimeIn - exitT, _muSun, north, out var a1, out var a2))
                    return new Route { Problem = "궤도를 잇지 못했습니다" };
                Vec3d b1 = Vec3d.Zero, b2 = a2;
                if (swing != null)
                {
                    legBr = Pos(swing.Body, swing.TimeOut) + swing.EdgeOut;
                    if (!TwoBody.Lambert(legBr, Pos(_goal, arrive.TimeIn) + arrive.EdgeIn, arrive.TimeIn - swing.TimeOut, _muSun, North(swing.Body, tf), out b1, out b2))
                        return new Route { Problem = "궤도를 잇지 못했습니다" };
                }
                // 맞지 않는 만큼을 잰다 (천체 쪽 궤도의 경계 속도 ↔ 먼 길의 끝 속도)
                if (pass > 0)
                {
                    slip = (b2 - Vel(_goal, arrive.TimeIn) - arrive.EdgeVIn).Magnitude;
                    if (o != null) slip = System.Math.Max(slip, (a1 - Vel(o, exitT) - exitV).Magnitude);
                    if (swing != null)
                        slip = System.Math.Max(slip, System.Math.Max((a2 - Vel(f, swing.TimeIn) - swing.EdgeVIn).Magnitude, (b1 - Vel(f, swing.TimeOut) - swing.EdgeVOut).Magnitude));
                }
                legA = a1;
                legAr = r1;
                legB = b1;
                gap = slip;
                if (slip < (pass < 60 ? 0.5 : 5))
                    break;
                gap = 1e18;
                if (pass > 0)
                {
                    if (slip > last * 0.9)
                        share = System.Math.Max(share * 0.6, 0.02);
                    still = System.Math.Abs(slip - last) < 1e-3 * last ? still + 1 : 0;
                    if (still > 4)
                        break; // 더 다가가지 않는다 (중력으로 꺾을 수 있는 각을 넘는 길 등)
                    last = slip;
                    arrive.Gain = share;
                    if (swing != null) swing.Gain = share;
                }

                if (o != null)
                {
                    var w = a1 - Vel(o, exitT);
                    sOut = pass > 0 ? (sOut + (w.Normalized - exitV.Normalized) * share).Normalized : w.Normalized;
                    var vInf = sOut * System.Math.Sqrt(System.Math.Max(w.SqrMagnitude - 2 * o.Gm / soi, 1));
                    if (pass < 12 && share == 1)
                        DepartCost(t0, vInf, 48, out burn); // 떠나는 자리는 처음 몇 번만 고치고 굳힌다 (안 그러면 왔다 갔다 한다)
                    start = StartPosition(burn);
                    if (!Escape(start, vInf, o.Gm, MinRadius(o), out v0))
                        return new Route { Problem = "지금 자리에서는 천체에 막혀 떠날 수 없습니다 — G로 선회한 뒤 계산하세요" };
                    var dt = CrossingTime(start, v0, o.Gm, soi, 1);
                    TwoBody.Propagate(start, v0, o.Gm, dt, out exit, out exitV);
                    exitT = burn + dt;
                }
                if (swing != null && !swing.Swing(a2 - Vel(f, swing.TimeIn), b1 - Vel(f, swing.TimeOut)))
                    return new Route { Problem = "스윙바이 각도가 맞지 않습니다" };
                arrive.Arrive(b2 - Vel(_goal, arrive.TimeIn), orbitR, pole);
                if (exitT >= (swing ?? arrive).TimeIn || swing != null && swing.TimeOut >= arrive.TimeIn)
                    return new Route { Problem = "너무 가까워 궤도를 나눌 수 없습니다 — 직선으로 가세요" };
            }
            if (gap > 60)
                return new Route { Problem = "궤도를 잇지 못했습니다" };
            if (swing != null && swing.Rp <= MinRadius(f) * 1.0001)
            {
                // 꺾을 각이 모자라면 실제로는 갈 수 없는 길
                var cost = FlybyCost(f, swing.SIn * swing.EdgeVIn.Magnitude, swing.SOut * swing.EdgeVOut.Magnitude, out _);
                if (cost > System.Math.Abs(swing.VOut.Magnitude - swing.VIn.Magnitude) + 45)
                    return new Route { Problem = $"{f.Name} 중력만으로는 방향을 충분히 바꿀 수 없습니다" };
            }

            if (swing != null && System.Math.Abs(swing.VOut.Magnitude - swing.VIn.Magnitude) > MaxFlybyBurn)
                return new Route { Problem = $"{f.Name} 중력만으로는 속도를 맞출 수 없습니다" };

            // 길 만들기
            var path = route.Path = new SpacePath();
            Hold(path, burn);
            route.Depart = burn;
            if (o != null)
            {
                path.AddArc(o, o.Gm, start, v0, burn, exitT);
                var dv = (v0 - StartVelocity(burn)).Magnitude;
                route.Points.Add(new RoutePoint { Label = "출발 분사", Time = burn, DeltaV = dv, Body = o });
                route.DepartSpeed = v0.Magnitude;
                route.DeltaV += dv;
            }
            else
            {
                var dv = (legA - _start.Velocity).Magnitude;
                route.Points.Add(new RoutePoint { Label = "출발 분사", Time = burn, DeltaV = dv });
                route.DepartSpeed = legA.Magnitude;
                route.DeltaV += dv;
            }
            path.AddArc(_sun, _muSun, legAr, legA, exitT, (swing ?? arrive).TimeIn);
            if (swing != null)
            {
                path.AddArc(f, f.Gm, swing.EdgeIn, swing.EdgeVIn, swing.TimeIn, swing.Time);
                path.AddArc(f, f.Gm, swing.P, swing.VOut, swing.Time, swing.TimeOut);
                path.AddArc(_sun, _muSun, legBr, legB, swing.TimeOut, arrive.TimeIn);
                var dv = System.Math.Abs(swing.VOut.Magnitude - swing.VIn.Magnitude);
                var gain = (Vel(f, swing.TimeOut) + swing.EdgeVOut).Magnitude - (Vel(f, swing.TimeIn) + swing.EdgeVIn).Magnitude;
                route.Points.Add(new RoutePoint { Label = $"{f.Name} 스윙바이", Time = swing.Time, DeltaV = dv, Body = f, Flyby = true, Altitude = swing.Rp - f.Radius, Gain = gain });
                route.DeltaV += dv;
            }
            Finish(route, arrive, orbitR);
            return route;
        }

        /// <summary>출발할 때까지 기다리는 구간: 선회 중이면 그 궤도를 계속 돌고, 아니면 그 자리에 있는다.</summary>
        private void Hold(SpacePath path, double until)
        {
            var t = _start.Now;
            if (until - t < 1)
                return;
            var c = _start.Origin ?? _sun;
            var mu = _start.Orbiting ? c.Gm : 0;
            path.Segments.Add(new SpacePath.Segment
            {
                CenterId = c.Id, Center = c, Mu = mu, Hidden = true, T = new[] { t, until }, R = new[] { StartPosition(t), StartPosition(until) },
                V = _start.Orbiting ? new[] { StartVelocity(t), StartVelocity(until) } : new[] { Vec3d.Zero, Vec3d.Zero },
            });
        }

        private static void Finish(Route route, Pass arrive, double orbitR)
        {
            var b = arrive.Body;
            route.Path.AddArc(b, b.Gm, arrive.EdgeIn, arrive.EdgeVIn, arrive.TimeIn, arrive.Time);
            var last = route.Path.Segments[^1]; // 끝점은 정확히 최근접 상태로
            last.R[^1] = arrive.P;
            last.V[^1] = arrive.VIn;
            var dv = arrive.VIn.Magnitude - System.Math.Sqrt(b.Gm / orbitR);
            route.Points.Add(new RoutePoint { Label = $"{b.Name} 도착 분사", Time = arrive.Time, DeltaV = dv, Body = b, Altitude = orbitR - b.Radius });
            route.DeltaV += dv;
            route.Arrive = arrive.Time;
            route.ArriveSpeed = arrive.VIn.Magnitude;
            route.OrbitRadius = orbitR;
            route.OrbitE1 = arrive.P.Normalized;
            route.OrbitE2 = arrive.VIn.Normalized;
            // 최고 속도 (태양 기준)
            foreach (var s in route.Path.Segments)
                if (!s.Hidden)
                    for (var i = 0; i < s.T.Length; i++)
                    {
                        var v = s.V[i];
                        for (var c = s.Center; c.Parent != null; c = c.Parent)
                            v += Vel(c, s.T[i]);
                        route.MaxSpeed = System.Math.Max(route.MaxSpeed, v.Magnitude);
                    }
        }

        // ── 같은 행성 둘레 (지구 → 달) ──

        private Route LocalTransfer()
        {
            var o = _start.Origin;
            var orbitR = ShipFlight.ChooseOrbitRadius(_goal);
            var soi = Influence(_goal);
            var period = _start.Orbiting ? 2 * System.Math.PI / _start.Rate : 0;
            double far = _goal.Orbit.SemiMajorAxis, near = StartPosition(_start.Depart).Magnitude;
            var hohmann = System.Math.PI * System.Math.Sqrt(System.Math.Pow((far + near) / 2, 3) / o.Gm);
            double Cost(double[] x)
            {
                double t0 = x[0], tof = x[1];
                if (t0 < _start.Depart || tof < hohmann * 0.1 || tof > hohmann * 2)
                    return 1e9;
                Vec3d r = StartPosition(t0), v = StartVelocity(t0);
                var m = Pos(_goal, t0 + tof);
                var best = 1e9;
                foreach (var n in new[] { North(_goal, t0), -North(_goal, t0) })
                    if (TwoBody.Lambert(r, m, tof, o.Gm, n, out var v1, out var v2) && Clears(r, v1, o, tof))
                        best = System.Math.Min(best, (v1 - v).Magnitude + CaptureCost(_goal, (v2 - Vel(_goal, t0 + tof)).SqrMagnitude));
                return best;
            }
            var bestX = new[] { _start.Depart, hohmann };
            var cost = 1e9;
            var ns = _start.Orbiting ? 72 : 1;
            for (var i = 0; i < ns; i++)
                for (var k = 0; k < 80; k++)
                {
                    var x = new[] { _start.Depart + period * i / ns, hohmann * (0.15 + 1.3 * k / 80) };
                    var c = Cost(x);
                    if (c < cost)
                    {
                        cost = c;
                        bestX = x;
                    }
                }
            cost = Refine(Cost, bestX, new[] { period / ns, hohmann * 0.016 }, 1);
            if (cost > 1e6)
                return new Route { Problem = "지금 자리에서는 궤도를 찾지 못했습니다" };
            double burn = bestX[0], t1 = burn + bestX[1];
            Vec3d from = StartPosition(burn), vFrom = StartVelocity(burn);
            var arrive = new Pass(_goal, t1);
            Vec3d normal = North(_goal, burn), a1 = Vec3d.Zero;
            TwoBody.Lambert(from, Pos(_goal, t1), bestX[1], o.Gm, normal, out var plus, out _);
            TwoBody.Lambert(from, Pos(_goal, t1), bestX[1], o.Gm, -normal, out var minus, out _);
            if ((minus - vFrom).Magnitude < (plus - vFrom).Magnitude)
                normal = -normal;
            for (var pass = 0; pass < 60; pass++)
            {
                if (!TwoBody.Lambert(from, Pos(_goal, arrive.TimeIn) + arrive.EdgeIn, arrive.TimeIn - burn, o.Gm, normal, out a1, out var a2))
                    return new Route { Problem = "궤도를 잇지 못했습니다" };
                var w = a2 - Vel(_goal, arrive.TimeIn);
                if (pass > 0 && (w - arrive.EdgeVIn).Magnitude < 0.3)
                    break;
                arrive.Arrive(w, orbitR, Pole(_goal, t1));
                if (arrive.TimeIn <= burn)
                    return new Route { Problem = "너무 가까워 궤도를 나눌 수 없습니다 — 직선으로 가세요" };
            }
            var route = new Route { Depart = burn, Path = new SpacePath(), DepartSpeed = a1.Magnitude };
            Hold(route.Path, burn);
            route.Path.AddArc(o, o.Gm, from, a1, burn, arrive.TimeIn);
            route.DeltaV = (a1 - vFrom).Magnitude;
            route.Points.Add(new RoutePoint { Label = "출발 분사", Time = burn, DeltaV = route.DeltaV, Body = o });
            Finish(route, arrive, orbitR);
            return route;
        }

        /// <summary>가는 동안 천체에 부딪히지 않는지 (최근접이 표면 위).</summary>
        private static bool Clears(Vec3d r, Vec3d v, Body b, double tof)
        {
            if (Vec3d.Dot(r, v) >= 0)
                return true;
            TwoBody.Shape(r, v, b.Gm, out var a, out var e);
            return a * (1 - e.Magnitude) > MinRadius(b);
        }

        // ── 달 스윙바이 ──

        private IEnumerable<int> MoonAssist(Route direct, Found found)
        {
            var earth = _start.Origin;
            var moon = earth?.Id == "earth" ? _system.Find("sat_301") : null;
            if (moon == null)
            {
                found.Route = new Route { Problem = "지구에서 떠날 때만 쓸 수 있습니다" };
                yield break;
            }
            if (!_start.Orbiting)
            {
                found.Route = new Route { Problem = "지구를 선회(G)하다가 떠나야 합니다" };
                yield break;
            }
            // 먼저 먼 길의 도착일을 정하고 (직접 가는 길과 같게), 달을 스칠 날 · 달까지 가는 시간 · 떠나는 자리를 찾는다.
            if (direct == null || !direct.Possible)
            {
                found.Route = new Route { Problem = "먼 길의 궤도를 먼저 찾지 못했습니다" };
                yield break;
            }
            var period = 2 * System.Math.PI / _start.Rate;
            var at = new Found();
            foreach (var n in SearchMoon(moon, _start.Depart, _start.Depart + period, direct.Arrive, at)) yield return n;
            var best = at.X;
            var r = best != null ? ConnectMoon(moon, best) : null;
            if (r == null || !r.Possible)
                r = new Route { Problem = "이 날짜에는 달이 맞는 자리에 없습니다" };
            // 달은 한 달에 한 번 맞는 자리에 온다: 좋은 출발일 둘레 한 달을 찾는다
            var late = !double.IsNaN(direct.BetterDate);
            var from = late ? System.Math.Max(_start.Depart, direct.BetterDate - 14 * Units.Day) : _start.Depart;
            foreach (var n in SearchMoon(moon, from, from + 28 * Units.Day, late ? direct.BetterDate + direct.BetterDuration : direct.Arrive, at)) yield return n;
            var b = at.X;
            if (b != null)
            {
                var other = ConnectMoon(moon, b);
                if (other.Possible && (!r.Possible || other.DeltaV + 50 < r.DeltaV))
                    Suggest(r, other, b[0]);
            }
            if (!r.Possible && double.IsNaN(r.BetterDate))
                r.Problem = "이 목표로 가는 속도에는 달의 중력이 모자랍니다";
            found.Route = r;
        }

        /// <param name="x">떠나는 시각, 달까지 걸리는 시간, 도착 시각</param>
        private double MoonCost(Body moon, double[] x, out Vec3d normal)
        {
            var arriveAt = x[2];
            var earth = _start.Origin;
            double t0 = x[0], tm = t0 + x[1];
            normal = Vec3d.Up;
            if (x[1] < 1.5 * Units.Day || x[1] > 8 * Units.Day || arriveAt - tm < 20 * Units.Day || !Leg(earth, _goal, tm, arriveAt, out var vInf, out var vIn))
                return 1e9;
            Vec3d rm = Pos(moon, tm), vm = Vel(moon, tm), r0 = StartPosition(t0), v0 = StartVelocity(t0);
            if (!Escape(rm, vInf, earth.Gm, MinRadius(earth), out var after))
                return 1e9;
            var best = 1e9;
            var north = North(moon, tm);
            foreach (var n in new[] { north, -north })
            {
                if (!TwoBody.Lambert(r0, rm, x[1], earth.Gm, n, out var a1, out var a2) || !Clears(r0, a1, earth, x[1]))
                    continue;
                var c = (a1 - v0).Magnitude + FlybyCost(moon, a2 - vm, after - vm, out _);
                if (c >= best)
                    continue;
                best = c;
                normal = n;
            }
            return best + CaptureCost(_goal, vIn.SqrMagnitude);
        }

        private IEnumerable<int> SearchMoon(Body moon, double from, double to, double arriveAt, Found found)
        {
            var period = 2 * System.Math.PI / _start.Rate;
            double[] best = null;
            var cost = 1e9;
            var days = System.Math.Max(1, (int)System.Math.Ceiling((to - from) / Units.Day * 4));
            for (var d = 0; d < days; d++)
            {
                // 여섯 시간마다 가장 좋은 것을 골라 하나씩 다듬는다 (좋은 자리가 좁아서 가장 싼 칸 하나만 다듬으면 놓친다)
                yield return d;
                var local = 1e9;
                double[] at = null;
                for (var i = 0; i < 24; i++)
                    for (var k = 0; k < 13; k++)
                    {
                        var x = new[] { from + (days > 1 ? (to - from) * d / days : 0) + period * i / 24, (1.8 + 0.4 * k) * Units.Day, arriveAt };
                        var c = MoonCost(moon, x, out _);
                        if (c >= local)
                            continue;
                        local = c;
                        at = x;
                    }
                if (at == null)
                    continue;
                local = Refine(x => x[0] < _start.Depart ? 1e9 : MoonCost(moon, x, out _), at, new[] { period / 24, 0.2 * Units.Day, 10 * Units.Day }, 1);
                if (local >= cost)
                    continue;
                cost = local;
                best = at;
            }
            (found.X, found.Cost) = (best, cost);
        }

        private Route ConnectMoon(Body moon, double[] x)
        {
            var earth = _start.Origin;
            MoonCost(moon, x, out var normal);
            var t1 = x[2];
            double burn = x[0], tm = burn + x[1], soi = Influence(earth);
            Vec3d from = StartPosition(burn), vFrom = StartVelocity(burn);
            var swing = new Pass(moon, tm);
            var arrive = new Pass(_goal, t1);
            var orbitR = ShipFlight.ChooseOrbitRadius(_goal);
            var pole = Pole(_goal, t1);
            Vec3d exit = Vec3d.Zero, exitV = Vec3d.Zero, s = Vec3d.Zero, a1 = Vec3d.Zero, h1 = Vec3d.Zero, hr = Vec3d.Zero, after = Vec3d.Zero, mr = Vec3d.Zero;
            double exitT = tm, slip = 1e18;
            double share = 1, last = 1e18;
            for (var pass = 0; pass < 120; pass++)
            {
                hr = Pos(earth, exitT) + exit;
                if (!TwoBody.Lambert(hr, Pos(_goal, arrive.TimeIn) + arrive.EdgeIn, arrive.TimeIn - exitT, _muSun, North(earth, tm), out h1, out var h2))
                    return new Route { Problem = "궤도를 잇지 못했습니다" };
                var w = h1 - Vel(earth, exitT);
                s = pass > 0 ? (s + (w.Normalized - exitV.Normalized) * share).Normalized : w.Normalized;
                var slipOut = pass > 0 ? (w - exitV).Magnitude : 1e18;
                // 달을 떠난 자리에서 지구를 벗어나는 궤도
                mr = Pos(moon, swing.TimeOut) + swing.EdgeOut;
                if (!Escape(mr, s * System.Math.Sqrt(System.Math.Max(w.SqrMagnitude - 2 * earth.Gm / soi, 1)), earth.Gm, MinRadius(earth), out after))
                    return new Route { Problem = "달에서 지구를 벗어나는 길이 막혀 있습니다" };
                var dt = CrossingTime(mr, after, earth.Gm, soi, 1);
                TwoBody.Propagate(mr, after, earth.Gm, dt, out exit, out exitV);
                exitT = swing.TimeOut + dt;
                // 지구 → 달
                if (!TwoBody.Lambert(from, Pos(moon, swing.TimeIn) + swing.EdgeIn, swing.TimeIn - burn, earth.Gm, normal, out a1, out var a2))
                    return new Route { Problem = "궤도를 잇지 못했습니다" };
                Vec3d wi = a2 - Vel(moon, swing.TimeIn), wo = after - Vel(moon, swing.TimeOut);
                slip = pass > 0 ? System.Math.Max(slipOut, System.Math.Max(System.Math.Max((wi - swing.EdgeVIn).Magnitude, (wo - swing.EdgeVOut).Magnitude),
                    (h2 - Vel(_goal, arrive.TimeIn) - arrive.EdgeVIn).Magnitude)) : 1e18;
                if (slip < (pass < 60 ? 1 : 3))
                    break;
                if (pass > 0 && slip > last * 0.9)
                    share = System.Math.Max(share * 0.6, 0.02);
                last = pass > 0 ? slip : last;
                swing.Gain = arrive.Gain = share;
                slip = 1e18;
                if (!swing.Swing(wi, wo))
                    return new Route { Problem = "이 날짜에는 달이 맞는 자리에 없습니다" };
                arrive.Arrive(h2 - Vel(_goal, arrive.TimeIn), orbitR, pole);
                if (swing.TimeIn <= burn)
                    return new Route { Problem = "이 날짜에는 달이 맞는 자리에 없습니다" };
            }
            // 마지막에 조금 옮겨진 경계에서 먼 길을 다시 이어 자리가 정확히 맞게 한다
            hr = Pos(earth, exitT) + exit;
            if (slip > 60 || !TwoBody.Lambert(hr, Pos(_goal, arrive.TimeIn) + arrive.EdgeIn, arrive.TimeIn - exitT, _muSun, North(earth, tm), out h1, out _))
                return new Route { Problem = "이 날짜에는 달이 맞는 자리에 없습니다" };
            var limit = FlybyCost(moon, swing.SIn * swing.EdgeVIn.Magnitude, swing.SOut * swing.EdgeVOut.Magnitude, out _);
            var powered = System.Math.Abs(swing.VOut.Magnitude - swing.VIn.Magnitude);
            if (limit > powered + 45 || powered > MaxMoonBurn)
                return new Route { Problem = "이 날짜에는 달 중력만으로 방향을 충분히 바꿀 수 없습니다" };

            var route = new Route { Depart = burn, Path = new SpacePath(), DepartSpeed = a1.Magnitude };
            Hold(route.Path, burn);
            route.Path.AddArc(earth, earth.Gm, from, a1, burn, swing.TimeIn);
            route.Path.AddArc(moon, moon.Gm, swing.EdgeIn, swing.EdgeVIn, swing.TimeIn, swing.Time);
            route.Path.AddArc(moon, moon.Gm, swing.P, swing.VOut, swing.Time, swing.TimeOut);
            route.Path.AddArc(earth, earth.Gm, mr, after, swing.TimeOut, exitT);
            route.Path.AddArc(_sun, _muSun, hr, h1, exitT, arrive.TimeIn);
            var dv = (a1 - vFrom).Magnitude;
            route.Points.Add(new RoutePoint { Label = "출발 분사", Time = burn, DeltaV = dv, Body = earth });
            var gain = (Vel(moon, swing.TimeOut) + swing.EdgeVOut).Magnitude - (Vel(moon, swing.TimeIn) + swing.EdgeVIn).Magnitude;
            route.Points.Add(new RoutePoint { Label = "달 스윙바이", Time = swing.Time, DeltaV = powered, Body = moon, Flyby = true, Altitude = swing.Rp - moon.Radius, Gain = gain });
            route.DeltaV = dv + powered;
            Finish(route, arrive, orbitR);
            return route;
        }
    }
}
