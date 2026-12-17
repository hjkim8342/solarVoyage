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
    public sealed partial class RoutePlanner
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
        private static double FlybyCost(Body b, Vec3d vIn, Vec3d vOut, out double rp, double spare = 1)
        {
            double wi = vIn.SqrMagnitude, wo = vOut.SqrMagnitude, mu = b.Gm;
            var turn = System.Math.Acos(System.Math.Clamp(Vec3d.Dot(vIn, vOut) / System.Math.Sqrt(wi * wo), -1, 1));
            double Bend(double r) => System.Math.Asin(1 / (1 + r * wi / mu)) + System.Math.Asin(1 / (1 + r * wo / mu));
            var min = MinRadius(b) * spare;
            var max = Influence(b) * 0.5;
            rp = min;
            var extra = 0.0;
            var most = Bend(min);
            if (turn > most)
                extra = 2 * System.Math.Sqrt(System.Math.Min(wi, wo)) * System.Math.Sin(System.Math.Min(turn - most, System.Math.PI) / 2) + 50; // 이만큼은 분사로 꺾어야 한다
            else
            {
                // 어림값(두 빠르기가 같을 때의 답)에서 뉴턴법으로
                double lo = min, hi = max, w2 = System.Math.Sqrt(wi * wo);
                var r = System.Math.Clamp(mu / w2 * (1 / System.Math.Max(System.Math.Sin(turn / 2), 1e-9) - 1), min, max);
                for (var i = 0; i < 40; i++)
                {
                    double a = 1 / (1 + r * wi / mu), b2 = 1 / (1 + r * wo / mu);
                    var f = System.Math.Asin(a) + System.Math.Asin(b2) - turn;
                    if (f > 0) lo = r; else hi = r;
                    var slope = -a * a * wi / mu / System.Math.Sqrt(1 - a * a) - b2 * b2 * wo / mu / System.Math.Sqrt(1 - b2 * b2);
                    var next = r - f / slope;
                    if (!(next > lo && next < hi))
                        next = System.Math.Sqrt(lo * hi);
                    var moved = System.Math.Abs(next - r);
                    r = next;
                    if (moved < 1e-10 * r)
                        break;
                }
                rp = r;
            }
            return System.Math.Abs(System.Math.Sqrt(wo + 2 * mu / rp) - System.Math.Sqrt(wi + 2 * mu / rp)) + extra;
        }

        /// <summary>스윙바이에서 하는 분사는 이만큼까지만 (그보다 크면 스윙바이라고 할 수 없다).</summary>
        private const double MaxFlybyBurn = 600;
        /// <summary>달은 중력이 약해 행성으로 갈 속도를 다 주지 못한다: 곁을 지나며 하는 분사를 이만큼까지 함께 쓴다 (화면에 분사량을 보여 준다).</summary>
        private const double MaxMoonBurn = 2500;

        /// <summary>찾을 때 쓰는 스윙바이 값: 분사가 클수록 벌점. 실제로 이으면 각이 조금 달라지므로 가장 가까운 거리에 여유를 둔다.</summary>
        private static double FlybySearch(Body b, Vec3d vIn, Vec3d vOut)
        {
            var c = FlybyCost(b, vIn, vOut, out _, 1.08);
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

        private bool Leg(Body from, Body to, double t0, double t1, out Vec3d vOut, out Vec3d vIn) => Leg(from, to, t0, t1, 0, out vOut, out vIn);

        private double TransferCost(double t0, double t1)
            => t1 - t0 > Units.Day && Leg(_start.Origin, _goal, t0, t1, out var a, out var b)
                ? DepartCost(t0, a, 12, out _) + CaptureCost(_goal, b.SqrMagnitude) + TimeCost(t1 - t0) : 1e9;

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

        /// <summary>길들을 모두 계산한다 (직선 · 바로 가는 궤도 · 달 스윙바이(지구를 도는 중일 때만) · 행성 스윙바이).</summary>
        public List<Route> Plan()
        {
            var list = new List<Route>();
            foreach (var _ in Plan(list)) { }
            return list;
        }

        /// <summary>길들을 단계로 나누어 계산해 list에 넣는다 (그만두려면 더 부르지 않으면 된다).</summary>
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
                list.Add(new Route { Kind = RouteKind.PlanetAssist, Target = _target, Problem = near });
                yield break;
            }
            var found = new Found();
            foreach (var n in Transfer(found)) yield return n;
            var direct = Guard(RouteKind.Transfer, () => found.Route);
            list.Add(direct);
            foreach (var n in PlanetAssist(found)) yield return n;
            var planet = Guard(RouteKind.PlanetAssist, () => found.Route);
            if (_start.Orbiting && _start.Origin?.Id == "earth")
            {
                foreach (var n in MoonAssist(direct, planet, found)) yield return n;
                var moon = Guard(RouteKind.MoonAssist, () => found.Route);
                if (moon.Possible || moon.Later) list.Add(moon);
            }
            // 지금도 나중에도 못 가는 스윙바이는 보여 주지 않는다 (사용자 결정 2026-12-18: 없다고만 나오면 고장 난 것 같다)
            if (_start.Origin == null && !planet.Possible)
                planet.Problem = "행성을 선회하면 스윙바이로 떠날 날을 계산합니다";
            if (planet.Possible || planet.Later || _start.Origin == null)
                list.Add(planet);
        }

        /// <summary>
        /// 화면에 보일 차례로 고른다: 갈 수 있는 길을 속도 변화량이 적은 것부터, 그다음 직선, 지금 못 가는 길.
        /// 스윙바이 없이 바로 가는 궤도는 스윙바이보다 속도 변화량이 크면 뺀다 (사용자 결정 2026-12-16).
        /// </summary>
        public static List<Route> Arrange(List<Route> routes)
        {
            var list = routes.FindAll(r => r.Possible && r.Kind != RouteKind.Straight);
            list.Sort((a, b) => a.DeltaV.CompareTo(b.DeltaV));
            if (list.Count > 0 && list[0].Kind != RouteKind.Transfer)
                list.RemoveAll(r => r.Kind == RouteKind.Transfer);
            list.AddRange(routes.FindAll(r => r.Kind == RouteKind.Straight));
            list.AddRange(routes.FindAll(r => !r.Possible));
            return list;
        }

        /// <summary>단계로 나눈 계산의 결과 자리.</summary>
        private sealed class Found
        {
            public Route Route;
            public double[] X;
            public double Cost;
            public readonly List<(double cost, double[] x)> All = new();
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

        /// <summary>미리 골라 둔 길 (더 좋은 출발일을 눌렀을 때 그 길을 다시 찾지 못하는 일이 없게).</summary>
        public List<Tour> Hints { get; } = new();

        private static Tour Direct(double[] x) => new() { X = x };

        private IEnumerable<int> Transfer(Found found)
        {
            var t0 = _start.Depart;
            // 지금(고른 날) 출발
            var at = new Found();
            foreach (var n in BestTransfer(t0, 0, at)) yield return n;
            var (now, dv) = (at.X, at.Cost);
            var r = dv < 2e5 ? Connect(Direct(now)) : new Route { Problem = "이 날짜에는 궤도를 찾지 못했습니다" };
            yield return 0;
            // 더 좋은 출발일
            var w = SearchWindow();
            if (w > 0)
            {
                foreach (var n in BestTransfer(t0, w, at)) yield return n;
                var (better, dvBetter) = (at.X, at.Cost);
                if (dvBetter < 2e5 && (!r.Possible || dvBetter + 300 < r.DeltaV + TimeCost(r.Duration)))
                {
                    Suggest(r, Connect(Direct(better)), better[0]);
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
            r.Better = other.Tour;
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
                var tour = old.Tour;
                var x = (double[])tour.X.Clone();
                if (old.Kind == RouteKind.MoonAssist)
                {
                    var at = new Found();
                    foreach (var _ in SearchMoon(old.Points.Find(p => p.Flyby).Body, t0, t0 + 2 * System.Math.PI / _start.Rate, tour, at)) { }
                    foreach (var _ in JoinMoon(old.Points.Find(p => p.Flyby).Body, tour, at)) { }
                    return at.Route ?? new Route { Problem = "달이 맞는 자리를 지나갔습니다" };
                }
                x[0] = t0;
                var steps = new double[x.Length];
                for (var i = 1; i < x.Length; i++)
                    steps[i] = (i == x.Length - 1 ? 5 : 2) * Units.Day;
                var memo = new Memo(x.Length);
                var fixedStart = Descend(y => TourCost(tour, y, memo), x, steps, 600);
                return fixedStart < 2e5 ? Connect(tour.With(x, fixedStart)) : new Route { Problem = "궤도를 찾지 못했습니다" };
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

        private readonly List<Tour> _now = new(), _later = new();

        private IEnumerable<int> PlanetAssist(Found found)
        {
            foreach (var n in SearchTours(SearchWindow(), _now, _later)) yield return n;
            foreach (var h in Hints)
                if (h.Via.Length > 0 && System.Math.Abs(h.X[0] - _start.Depart) < Units.Day)
                {
                    var x = (double[])h.X.Clone();
                    x[0] = _start.Depart;
                    var steps = new double[x.Length];
                    Array.Fill(steps, 2 * Units.Day);
                    steps[0] = 0;
                    _now.Add(Polish(h.With(x, 0), steps, 600));
                }
            yield return 0;
            Route r = null, better = null;
            foreach (var t in Sorted(_now))
            {
                yield return 0;
                r = Cheaper(r, Connect(t));
            }
            r ??= new Route { Problem = "이 날짜에는 들를 만한 행성이 맞는 자리에 없습니다" };
            foreach (var t in Sorted(_later))
            {
                yield return 0;
                var next = Connect(t);
                better = r.Possible ? Cheaper(better, next) : Sooner(better, next);
            }
            if (better != null && (!r.Possible || Value(better) + 300 < Value(r)))
                Suggest(r, better, better.Tour.X[0]);
            // 선회 중이 아니면 기다릴 수 없으므로, 곁에 있는 행성을 돌 때를 따로 계산해 떠날 날을 알려 준다
            if (!r.Possible && !_start.Orbiting && _start.Origin != null)
            {
                var wait = new RoutePlanner(_system, Circling(), _target);
                var at = new Found();
                foreach (var n in wait.PlanetAssist(at)) yield return n;
                if (at.Route.Possible) Suggest(r, at.Route, at.Route.Depart);
                else if (at.Route.Later)
                    (r.BetterDate, r.BetterDeltaV, r.BetterDuration, r.Better) = (at.Route.BetterDate, at.Route.BetterDeltaV, at.Route.BetterDuration, at.Route.Better);
                if (r.Later) r.WaitAt = _start.Origin;
            }
            found.Route = r;
        }

        /// <summary>지금 곁에 있는 행성을 선회하고 있을 때의 출발 상태.</summary>
        private Start Circling()
        {
            var radius = ShipFlight.ChooseOrbitRadius(_start.Origin);
            return new Start
            {
                Now = _start.Now, Depart = _start.Depart, Origin = _start.Origin, Orbiting = true, E1 = new Vec3d(1, 0, 0), E2 = new Vec3d(0, 0, 1), Radius = radius,
                Rate = 2 * System.Math.PI / Kepler.CircularPeriod(_start.Origin.Gm, radius), Propulsion = _start.Propulsion, SpeedLimit = _start.SpeedLimit,
            };
        }

        private static List<Tour> Sorted(List<Tour> tours)
        {
            var list = tours.FindAll(t => t.Cost < 6e4);
            list.Sort((a, b) => a.Cost.CompareTo(b.Cost));
            return list;
        }

        private static double Value(Route r) => r.DeltaV + TimeCost(r.Duration);

        private static Route Cheaper(Route a, Route b) => !b.Possible ? a : a == null || Value(b) < Value(a) ? b : a;

        private static Route Sooner(Route a, Route b) => !b.Possible ? a : a == null || b.Depart < a.Depart ? b : a;

        // ── 이어 붙이기 ──

        /// <summary>천체를 떠나거나 들어오는 쌍곡선. 영향권 경계에서의 속도가 wanted가 되게 방향을 되풀이해 맞춘다.</summary>
        private static double CrossingTime(Vec3d r, Vec3d v, double mu, double soi, double sign)
        {
            // 쌍곡선이면 바로 나온다: 최근접에서 잰 시각의 차이
            TwoBody.Shape(r, v, mu, out var a, out var ev);
            double e = ev.Magnitude, rm = r.Magnitude;
            if (a < 0 && e > 1.0001 && soi > rm && soi / -a > 0.01)
            {
                double At(double d)
                {
                    var c = System.Math.Max((1 - d / a) / e, 1);
                    var sh = System.Math.Sqrt(c * c - 1);
                    return (e * sh - System.Math.Log(c + sh)) * System.Math.Sqrt(-a * a * a / mu);
                }
                var now = At(rm) * System.Math.Sign(Vec3d.Dot(r, v));
                return sign * At(soi) - (System.Math.Abs(Vec3d.Dot(r, v)) < 1e-9 * rm * v.Magnitude ? 0 : now);
            }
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

        /// <summary>출발 쪽: 영향권 경계에서 바라는 속도 w(떠나는 천체 기준)로 나가는 궤도를 만든다.</summary>
        private abstract class Front
        {
            public Vec3d Exit, ExitV;
            public double ExitT;
            /// <summary>안 되면 이유.</summary>
            public abstract string Leave(Vec3d w, bool settle);
            public abstract void Write(Route route);
        }

        /// <summary>도는 궤도(또는 지금 자리)에서 분사해 바로 떠난다.</summary>
        private sealed class PlanetFront : Front
        {
            private readonly RoutePlanner _o;
            private readonly Body _b;
            private readonly double _t0, _soi;
            private double _burn;
            private Vec3d _s, _r, _v;
            private bool _init;

            public PlanetFront(RoutePlanner o, double t0)
            {
                _o = o;
                _b = o._start.Origin;
                _burn = _t0 = ExitT = t0;
                _soi = Influence(_b);
            }

            public override string Leave(Vec3d w, bool settle)
            {
                var speed = System.Math.Sqrt(System.Math.Max(w.SqrMagnitude - 2 * _b.Gm / _soi, 1));
                if (!_init) _s = w.Normalized;
                if (!settle)
                    _o.DepartCost(_t0, _s * speed, 48, out _burn); // 떠나는 자리는 처음 몇 번만 고치고 굳힌다 (안 그러면 왔다 갔다 한다)
                _r = _o.StartPosition(_burn);
                for (var k = 0; k < 12; k++)
                {
                    if (_init) _s = (_s + w.Normalized - ExitV.Normalized).Normalized;
                    _init = true;
                    var clear = Escape(_r, _s * speed, _b.Gm, MinRadius(_b), out _v);
                    if (!clear && _o._start.Orbiting)
                    {
                        // 굳힌 자리에서는 막히면 떠나는 자리를 다시 고른다
                        _o.DepartCost(_t0, _s * speed, 48, out _burn);
                        _r = _o.StartPosition(_burn);
                        clear = Escape(_r, _s * speed, _b.Gm, MinRadius(_b), out _v);
                    }
                    if (!clear)
                        return "지금 자리에서는 천체에 막혀 떠날 수 없습니다 — G로 선회한 뒤 계산하세요";
                    var dt = CrossingTime(_r, _v, _b.Gm, _soi, 1);
                    TwoBody.Propagate(_r, _v, _b.Gm, dt, out Exit, out ExitV);
                    ExitT = _burn + dt;
                    if ((ExitV - w).Magnitude < 0.01)
                        break;
                }
                return null;
            }

            public override void Write(Route route)
            {
                _o.Hold(route.Path, _burn);
                route.Depart = _burn;
                route.Path.AddArc(_b, _b.Gm, _r, _v, _burn, ExitT);
                route.DepartSpeed = _v.Magnitude;
                route.DeltaV = (_v - _o.StartVelocity(_burn)).Magnitude;
                route.Points.Add(new RoutePoint { Label = "출발 분사", Time = _burn, DeltaV = route.DeltaV, Body = _b });
            }
        }

        /// <summary>지구를 떠나 달을 스치고 지구 영향권을 벗어난다.</summary>
        private sealed class MoonFront : Front
        {
            private const string Gone = "이 날짜에는 달이 맞는 자리에 없습니다";
            private readonly RoutePlanner _o;
            private readonly Body _earth;
            private readonly Pass _swing;
            private readonly double _burn, _soi;
            private readonly Vec3d _from, _vFrom, _normal;
            private Vec3d _s, _v, _after, _mr;
            private bool _init;

            public MoonFront(RoutePlanner o, Body moon, double burn, double tm, Vec3d normal)
            {
                _o = o;
                _earth = o._start.Origin;
                _burn = burn;
                _soi = Influence(_earth);
                _normal = normal;
                _from = o.StartPosition(burn);
                _vFrom = o.StartVelocity(burn);
                _swing = new Pass(moon, tm);
                ExitT = tm;
            }

            public override string Leave(Vec3d w, bool settle)
            {
                var speed = System.Math.Sqrt(System.Math.Max(w.SqrMagnitude - 2 * _earth.Gm / _soi, 1));
                double share = 1, last = 1e18;
                for (var k = 0; k < 80; k++)
                {
                    _s = _init ? (_s + (w.Normalized - ExitV.Normalized) * share).Normalized : w.Normalized;
                    _mr = Pos(_swing.Body, _swing.TimeOut) + _swing.EdgeOut;
                    if (!Escape(_mr, _s * speed, _earth.Gm, MinRadius(_earth), out _after))
                        return "달에서 지구를 벗어나는 길이 막혀 있습니다";
                    var dt = CrossingTime(_mr, _after, _earth.Gm, _soi, 1);
                    TwoBody.Propagate(_mr, _after, _earth.Gm, dt, out Exit, out ExitV);
                    ExitT = _swing.TimeOut + dt;
                    if (!TwoBody.Lambert(_from, Pos(_swing.Body, _swing.TimeIn) + _swing.EdgeIn, _swing.TimeIn - _burn, _earth.Gm, _normal, out _v, out var a2))
                        return Gone;
                    Vec3d wi = a2 - Vel(_swing.Body, _swing.TimeIn), wo = _after - Vel(_swing.Body, _swing.TimeOut);
                    var slip = _init ? System.Math.Max((ExitV - w).Magnitude, System.Math.Max((wi - _swing.EdgeVIn).Magnitude, (wo - _swing.EdgeVOut).Magnitude)) : 1e18;
                    _init = true;
                    if (slip < 0.01 || k == 79 && slip < 1)
                        return null;
                    if (k > 1 && slip > last * 0.9)
                        share = System.Math.Max(share * 0.7, 0.05);
                    last = slip;
                    _swing.Gain = share;
                    if (!_swing.Swing(wi, wo) || _swing.TimeIn <= _burn)
                        return Gone;
                }
                return Gone;
            }

            public string Check()
            {
                var limit = FlybyCost(_swing.Body, _swing.SIn * _swing.EdgeVIn.Magnitude, _swing.SOut * _swing.EdgeVOut.Magnitude, out _);
                var powered = System.Math.Abs(_swing.VOut.Magnitude - _swing.VIn.Magnitude);
                return limit > powered + 45 || powered > MaxMoonBurn ? "이 날짜에는 달 중력만으로 방향을 충분히 바꿀 수 없습니다" : null;
            }

            public override void Write(Route route)
            {
                _o.Hold(route.Path, _burn);
                route.Depart = _burn;
                route.DepartSpeed = _v.Magnitude;
                route.DeltaV = (_v - _vFrom).Magnitude;
                route.Path.AddArc(_earth, _earth.Gm, _from, _v, _burn, _swing.TimeIn);
                route.Points.Add(new RoutePoint { Label = "출발 분사", Time = _burn, DeltaV = route.DeltaV, Body = _earth });
                AddSwing(route, _swing);
                route.Path.AddArc(_earth, _earth.Gm, _mr, _after, _swing.TimeOut, ExitT);
            }
        }

        /// <summary>
        /// 출발 · 스윙바이들 · 도착의 쌍곡선과 그 사이 태양을 도는 다리들. 경계마다의 속도를 미지수로 두고, 다리를 이었을 때의 속도와
        /// 같아지도록 뉴턴법으로 한꺼번에 맞춘다 (같은 행성으로 돌아오는 다리는 궤도면이 아주 예민해서 되풀이해 고치는 것만으로는 흩어진다).
        /// </summary>
        private sealed class Chain
        {
            private readonly RoutePlanner _o;
            private readonly Front _front;
            private readonly Pass[] _p;
            private readonly int[] _turns;
            private readonly Vec3d[] _r, _v1, _v2, _north;
            private readonly Vec3d _pole;
            private readonly double _orbitR;
            private readonly int _lead;
            private readonly double[] _u;

            public Chain(RoutePlanner owner, Tour tour, Front front)
            {
                _o = owner;
                _front = front;
                _turns = tour.Turns;
                var n = tour.Via.Length + 1;
                _p = new Pass[n];
                _r = new Vec3d[n];
                _v1 = new Vec3d[n];
                _v2 = new Vec3d[n];
                _north = new Vec3d[n];
                for (var i = 0; i < n; i++)
                {
                    _p[i] = new Pass(i < n - 1 ? tour.Via[i] : owner._goal, tour.X[i + 1]);
                    var from = i == 0 ? owner._start.Origin : tour.Via[i - 1];
                    _north[i] = from != null ? Prograde(North(from, tour.X[i])) : Vec3d.Up;
                }
                _orbitR = ShipFlight.ChooseOrbitRadius(owner._goal);
                _pole = Pole(owner._goal, tour.X[n]);
                _lead = front != null ? 3 : 0;
                _u = new double[_lead + 6 * n - 3];
            }

            private double Begin => _front?.ExitT ?? _o._start.Depart;

            /// <summary>i번째 다리 (경계 → 경계).</summary>
            private bool Leg(int i)
            {
                double t0 = i == 0 ? Begin : _p[i - 1].TimeOut, t1 = _p[i].TimeIn;
                _r[i] = i > 0 ? Pos(_p[i - 1].Body, t0) + _p[i - 1].EdgeOut : _front != null ? Pos(_o._start.Origin, t0) + _front.Exit : _o._start.Position;
                return TwoBody.Lambert(_r[i], Pos(_p[i].Body, t1) + _p[i].EdgeIn, t1 - t0, _o._muSun, _north[i], out _v1[i], out _v2[i], _turns[i]);
            }

            private static void Set(double[] a, int i, Vec3d v) => (a[i], a[i + 1], a[i + 2]) = (v.x, v.y, v.z);
            private static Vec3d Get(double[] a, int i) => new(a[i], a[i + 1], a[i + 2]);

            /// <summary>i번째 다리의 양 끝 속도 (천체 기준).</summary>
            private void Ends(int i, double[] into)
            {
                if (i > 0 || _front != null)
                    Set(into, i == 0 ? 0 : _lead + 6 * i - 3, _v1[i] - (i == 0 ? Vel(_o._start.Origin, Begin) : Vel(_p[i - 1].Body, _p[i - 1].TimeOut)));
                Set(into, _lead + 6 * i, _v2[i] - Vel(_p[i].Body, _p[i].TimeIn));
            }

            /// <summary>k번째 자리(−1 = 출발)의 쌍곡선을 미지수에 맞춰 만든다.</summary>
            private string Place(int k, bool settle)
            {
                if (k < 0)
                    return _front?.Leave(Get(_u, 0), settle);
                var p = _p[k];
                var wIn = Get(_u, _lead + 6 * k);
                var end = k == _p.Length - 1;
                var wOut = end ? Vec3d.Zero : Get(_u, _lead + 6 * k + 3);
                for (var i = 0; i < 12; i++)
                {
                    if (end)
                        p.Arrive(wIn, _orbitR, _pole);
                    else if (!p.Swing(wIn, wOut))
                        return "스윙바이 각도가 맞지 않습니다";
                    if ((p.EdgeVIn - wIn).Magnitude < 0.01 && (end || (p.EdgeVOut - wOut).Magnitude < 0.01))
                        break;
                }
                return null;
            }

            private string All(bool settle, double[] w, out double miss)
            {
                miss = 1e18;
                for (var k = -1; k < _p.Length; k++)
                    if (Place(k, settle) is { } bad)
                        return bad;
                for (var i = 0; i < _p.Length; i++)
                    if ((i == 0 ? Begin : _p[i - 1].TimeOut) >= _p[i].TimeIn)
                        return "너무 가까워 궤도를 나눌 수 없습니다 — 직선으로 가세요";
                for (var i = 0; i < _p.Length; i++)
                {
                    if (!Leg(i))
                        return "궤도를 잇지 못했습니다";
                    Ends(i, w);
                }
                miss = Miss(w);
                return null;
            }

            private double Miss(double[] w)
            {
                var m = 0.0;
                for (var i = 0; i < _u.Length; i++)
                    m = System.Math.Max(m, System.Math.Abs(w[i] - _u[i]));
                return m;
            }

            /// <summary>모두 맞을 때까지. 안 되면 이유.</summary>
            public string Solve()
            {
                const string failed = "궤도를 잇지 못했습니다";
                var n = _u.Length;
                for (var i = 0; i < _p.Length; i++)
                {
                    if (!Leg(i))
                        return failed;
                    Ends(i, _u);
                }
                double[] w = new double[n], near = new double[n], trial = new double[n];
                if (All(false, w, out var miss) is { } bad)
                    return bad;
                for (var pass = 0; pass < 14 && miss > 0.3; pass++)
                {
                    // 미지수를 1 m/s씩 바꿔 보아 기울기를 잰다. 한 자리를 바꾸면 양옆 다리만 달라진다.
                    var m = new double[n, n + 1];
                    for (var k = -1; k < _p.Length; k++)
                    {
                        int from = k < 0 ? 0 : _lead + 6 * k, count = k < 0 ? _lead : k == _p.Length - 1 ? 3 : 6;
                        for (var c = from; c < from + count; c++)
                        {
                            var keep = _u[c];
                            _u[c] += 1;
                            Array.Copy(w, near, n);
                            if (Place(k, true) != null || k >= 0 && !Leg(k) || k + 1 < _p.Length && !Leg(k + 1))
                                return failed;
                            if (k >= 0) Ends(k, near);
                            if (k + 1 < _p.Length) Ends(k + 1, near);
                            for (var r = 0; r < n; r++)
                                m[r, c] = near[r] - w[r];
                            m[c, c] -= 1;
                            _u[c] = keep;
                        }
                        if (count > 0 && Place(k, true) != null)
                            return failed;
                        if (k >= 0) Leg(k);
                        if (k + 1 < _p.Length) Leg(k + 1);
                    }
                    for (var r = 0; r < n; r++)
                        m[r, n] = _u[r] - w[r];
                    if (!Eliminate(m, n))
                        return failed;
                    var big = 0.0;
                    for (var r = 0; r < n; r++)
                        big = System.Math.Max(big, System.Math.Abs(m[r, n]));
                    var step = System.Math.Min(1, 800 / System.Math.Max(big, 1e-9));
                    var old = (double[])_u.Clone();
                    var ok = false;
                    for (var cut = 0; cut < 8; cut++, step /= 2)
                    {
                        for (var r = 0; r < n; r++)
                            _u[r] = old[r] + m[r, n] * step;
                        if (All(pass > 1, trial, out var now) != null || now > miss * (1 - 0.1 * step))
                            continue;
                        ok = true;
                        miss = now;
                        Array.Copy(trial, w, n);
                        break;
                    }
                    if (!ok)
                        return failed;
                }
                return miss < 1 ? Check() : failed;
            }

            private static bool Eliminate(double[,] m, int n)
            {
                for (var c = 0; c < n; c++)
                {
                    var best = c;
                    for (var r = c + 1; r < n; r++)
                        if (System.Math.Abs(m[r, c]) > System.Math.Abs(m[best, c]))
                            best = r;
                    if (System.Math.Abs(m[best, c]) < 1e-14)
                        return false;
                    for (var k = c; k <= n && best != c; k++)
                        (m[c, k], m[best, k]) = (m[best, k], m[c, k]);
                    for (var r = 0; r < n; r++)
                    {
                        var f = m[r, c] / m[c, c];
                        if (r == c || f == 0)
                            continue;
                        for (var k = c; k <= n; k++)
                            m[r, k] -= f * m[c, k];
                    }
                }
                for (var r = 0; r < n; r++)
                    m[r, n] /= m[r, r];
                return true;
            }

            /// <summary>중력만으로 꺾을 수 있는 길인지. 안 되면 이유.</summary>
            private string Check()
            {
                for (var i = 0; i < _p.Length - 1; i++)
                {
                    var s = _p[i];
                    var powered = System.Math.Abs(s.VOut.Magnitude - s.VIn.Magnitude);
                    // 꺾을 각이 모자라면 실제로는 갈 수 없는 길
                    if (s.Rp <= MinRadius(s.Body) * 1.0001 && FlybyCost(s.Body, s.SIn * s.EdgeVIn.Magnitude, s.SOut * s.EdgeVOut.Magnitude, out _) > powered + 45)
                        return $"{s.Body.Name} 중력만으로는 방향을 충분히 바꿀 수 없습니다";
                    if (powered > MaxFlybyBurn)
                        return $"{s.Body.Name} 중력만으로는 속도를 맞출 수 없습니다";
                }
                return (_front as MoonFront)?.Check();
            }

            public void Write(Route route)
            {
                if (_front != null)
                    _front.Write(route);
                else
                {
                    var v = _v1[0];
                    _o.Hold(route.Path, Begin);
                    route.Depart = Begin;
                    route.DepartSpeed = v.Magnitude;
                    route.DeltaV = (v - _o._start.Velocity).Magnitude;
                    route.Points.Add(new RoutePoint { Label = "출발 분사", Time = Begin, DeltaV = route.DeltaV });
                }
                for (var i = 0; i < _p.Length; i++)
                {
                    route.Path.AddArc(_o._sun, _o._muSun, _r[i], _v1[i], i == 0 ? Begin : _p[i - 1].TimeOut, _p[i].TimeIn);
                    if (i < _p.Length - 1)
                        AddSwing(route, _p[i]);
                }
                Finish(route, _p[^1], _orbitR);
            }
        }

        private static void AddSwing(Route route, Pass s)
        {
            route.Path.AddArc(s.Body, s.Body.Gm, s.EdgeIn, s.EdgeVIn, s.TimeIn, s.Time);
            route.Path.AddArc(s.Body, s.Body.Gm, s.P, s.VOut, s.Time, s.TimeOut);
            var dv = System.Math.Abs(s.VOut.Magnitude - s.VIn.Magnitude);
            route.Points.Add(new RoutePoint
            {
                Label = $"{s.Body.Name} 스윙바이", Time = s.Time, DeltaV = dv, Body = s.Body, Flyby = true, Altitude = s.Rp - s.Body.Radius,
                SpeedBefore = (Vel(s.Body, s.TimeIn) + s.EdgeVIn).Magnitude, SpeedAfter = (Vel(s.Body, s.TimeOut) + s.EdgeVOut).Magnitude,
                ApproachSq = s.VIn.SqrMagnitude - 2 * s.Body.Gm / s.Rp,
            });
            route.DeltaV += dv;
        }

        /// <summary>출발 → 스윙바이들 → 도착 길을 실제 위치로 이어 만든다.</summary>
        private Route Connect(Tour tour) => Join(tour, _start.Origin != null ? new PlanetFront(this, tour.X[0]) : null);

        private Route Join(Tour tour, Front front)
        {
            var chain = new Chain(this, tour, front);
            if (chain.Solve() is { } problem)
                return new Route { Problem = problem };
            var route = new Route { Tour = tour, Path = new SpacePath() };
            chain.Write(route);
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

        /// <summary>달을 먼저 스치고 나서 바로, 또는 다른 행성들을 더 거쳐 가는 길 (지구를 도는 중에만).</summary>
        private IEnumerable<int> MoonAssist(Route direct, Route planet, Found found)
        {
            var moon = _system.Find("sat_301");
            // 달을 떠난 뒤의 길은 바로 가는 길과 행성 스윙바이 가운데서 고르고, 달을 스칠 날 · 달까지 가는 시간 · 떠나는 자리를 찾는다.
            var period = 2 * System.Math.PI / _start.Rate;
            var at = new Found();
            Route r = null, other = null;
            foreach (var basis in new[] { direct, planet })
            {
                if (!basis.Possible)
                    continue;
                foreach (var n in SearchMoon(moon, _start.Depart, _start.Depart + period, basis.Tour, at)) yield return n;
                foreach (var n in JoinMoon(moon, basis.Tour, at)) yield return n;
                if (at.Route != null)
                    r = Cheaper(r, at.Route);
            }
            foreach (var h in Hints)
            {
                if (System.Math.Abs(h.X[0] - _start.Depart) > 10 * Units.Day)
                    continue;
                foreach (var n in SearchMoon(moon, _start.Depart, _start.Depart + period, h, at)) yield return n;
                foreach (var n in JoinMoon(moon, h, at)) yield return n;
                if (at.Route != null)
                    r = Cheaper(r, at.Route);
            }
            r ??= new Route { Problem = "이 날짜에는 달이 맞는 자리에 없습니다" };
            // 달은 한 달에 한 번 맞는 자리에 온다: 좋은 출발일 둘레 한 달을 찾는다
            foreach (var basis in new[] { direct, planet })
            {
                var late = basis.Better != null;
                if (!late && !basis.Possible)
                    continue;
                var tour = late ? basis.Better : basis.Tour;
                var from = late ? System.Math.Max(_start.Depart, basis.BetterDate - 14 * Units.Day) : _start.Depart;
                foreach (var n in SearchMoon(moon, from, from + 28 * Units.Day, tour, at)) yield return n;
                foreach (var n in JoinMoon(moon, tour, at)) yield return n;
                if (at.Route != null)
                    other = r.Possible ? Cheaper(other, at.Route) : Sooner(other, at.Route);
            }
            // 지금 안 되면 나중에 떠나는 다른 길들도 이른 날부터 보아 가장 가까운 날을 찾는다
            if (!r.Possible)
            {
                var tours = Sorted(_later);
                tours.Sort((a, b) => a.X[0].CompareTo(b.X[0]));
                var last = double.NegativeInfinity;
                foreach (var tour in tours)
                {
                    if (tour.X[0] < last + 10 * Units.Day)
                        continue;
                    if (other != null && tour.X[0] > other.Depart)
                        break;
                    last = tour.X[0];
                    foreach (var n in SearchMoon(moon, System.Math.Max(_start.Depart, last - 14 * Units.Day), System.Math.Max(_start.Depart, last - 14 * Units.Day) + 28 * Units.Day, tour, at)) yield return n;
                    foreach (var n in JoinMoon(moon, tour, at)) yield return n;
                    if (at.Route == null)
                        continue;
                    other = Sooner(other, at.Route);
                    break;
                }
            }
            if (other != null && (!r.Possible || Value(other) + 50 < Value(r)))
                Suggest(r, other, other.Depart);
            if (!r.Possible && double.IsNaN(r.BetterDate))
                r.Problem = "이 목표로 가는 속도에는 달의 중력이 모자랍니다";
            found.Route = r;
        }

        /// <param name="x">떠나는 시각, 달까지 걸리는 시간, 그 뒤 스윙바이들과 도착 시각</param>
        private double MoonCost(Body moon, double[] x, Tour tour, out Vec3d normal, (double cost, Vec3d leave)? tail = null, Memo memo = null)
        {
            var earth = _start.Origin;
            double t0 = x[0], tm = t0 + x[1];
            normal = Vec3d.Up;
            if (x[1] < 1.5 * Units.Day || x[1] > 8 * Units.Day)
                return 1e9;
            double rest;
            Vec3d vInf;
            if (tail is { } t)
            {
                // 그 뒤의 날짜가 그대로면 첫 다리만 다시 본다
                var to = tour.Via.Length > 0 ? tour.Via[0] : _goal;
                if (x[2] - tm < 20 * Units.Day || !Leg(earth, to, tm, x[2], tour.Turns[0], out vInf, out var vIn))
                    return 1e9;
                rest = t.cost + TimeCost(x[^1] - tm) + (tour.Via.Length > 0 ? FlybySearch(to, vIn, t.leave) : CaptureCost(_goal, vIn.SqrMagnitude));
            }
            else
            {
                var y = new double[x.Length - 1];
                y[0] = tm;
                Array.Copy(x, 2, y, 1, y.Length - 1);
                rest = TourCost(tour, y, true, out vInf, memo ?? new Memo(y.Length));
            }
            if (rest >= 1e9)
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
            return best + rest;
        }

        private IEnumerable<int> SearchMoon(Body moon, double from, double to, Tour tour, Found found)
        {
            var period = 2 * System.Math.PI / _start.Rate;
            double[] best = null;
            var cost = 1e9;
            var days = System.Math.Max(1, (int)System.Math.Ceiling((to - from) / Units.Day * 4));
            var tail = TailCost(tour);
            found.All.Clear();
            for (var d = 0; d < days; d++)
            {
                // 여섯 시간마다 가장 좋은 것을 골라 하나씩 다듬는다 (좋은 자리가 좁아서 가장 싼 칸 하나만 다듬으면 놓친다)
                var local = 1e9;
                double[] at = null;
                for (var i = 0; i < 24; i++)
                {
                    yield return d;
                    for (var k = 0; k < 13; k++)
                    {
                        var x = new double[tour.X.Length + 1];
                        Array.Copy(tour.X, 1, x, 2, x.Length - 2);
                        x[0] = from + (days > 1 ? (to - from) * d / days : 0) + period * i / 24;
                        x[1] = (1.8 + 0.4 * k) * Units.Day;
                        var c = MoonCost(moon, x, tour, out _, tail);
                        if (c >= local)
                            continue;
                        local = c;
                        at = x;
                    }
                }
                if (at == null)
                    continue;
                var steps = new double[at.Length];
                Array.Fill(steps, 2 * Units.Day);
                (steps[0], steps[1], steps[^1]) = (period / 24, 0.2 * Units.Day, 10 * Units.Day);
                var memo = new Memo(at.Length - 1);
                local = Refine(x => x[0] < _start.Depart ? 1e9 : MoonCost(moon, x, tour, out _, null, memo), at, steps, 1);
                if (local < 1e9)
                    found.All.Add((local, at));
                if (local >= cost)
                    continue;
                cost = local;
                best = at;
            }
            (found.X, found.Cost) = (best, cost);
            found.All.Sort((a, b) => a.cost.CompareTo(b.cost));
        }

        /// <summary>찾은 날들 가운데 실제로 이어지는 가장 싼 길.</summary>
        private IEnumerable<int> JoinMoon(Body moon, Tour tour, Found at)
        {
            at.Route = null;
            for (int i = 0, ok = 0; i < at.All.Count && i < 8 && ok < 2; i++)
            {
                yield return i;
                var r = ConnectMoon(moon, at.All[i].x, tour);
                if (!r.Possible)
                    continue;
                ok++;
                at.Route = Cheaper(at.Route, r);
            }
        }

        private Route ConnectMoon(Body moon, double[] x, Tour basis)
        {
            MoonCost(moon, x, basis, out var normal);
            var dates = new double[x.Length - 1];
            dates[0] = x[0] + x[1];
            Array.Copy(x, 2, dates, 1, dates.Length - 1);
            return Join(basis.With(dates, 0), new MoonFront(this, moon, x[0], dates[0], normal));
        }
    }
}
