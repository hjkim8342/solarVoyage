using System;
using System.Collections.Generic;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Math;

namespace SolarVoyage.Core.Flight
{
    /// <summary>태양을 도는 길의 뼈대: 거치는 행성들과 날짜 (행성을 점으로 본다).</summary>
    public sealed class Tour
    {
        /// <summary>차례로 스쳐 가는 행성 (같은 행성이 여러 번 나올 수 있다). 바로 가면 비어 있다.</summary>
        public Body[] Via = Array.Empty<Body>();
        /// <summary>다리마다 태양을 온전히 도는 바퀴 수 (TwoBody.Lambert의 turns).</summary>
        public int[] Turns = { 0 };
        /// <summary>출발, 스윙바이마다, 도착 시각.</summary>
        public double[] X;
        public double Cost = 1e9;

        public Tour With(double[] x, double cost) => new() { Via = Via, Turns = Turns, X = x, Cost = cost };
    }

    /// <summary>
    /// 스윙바이를 여러 번 하는 길 찾기. 행성마다 날짜를 촘촘히 나누고 이른 날짜부터 차례로, 거기까지 가장 싸게 온 길들을
    /// 다음 행성의 모든 날짜로 이어 간다. 몇 번 거칠지 정해 두지 않고 0.2 m/s·일의 시간 값까지 더해 가장 싼 길을 고른다.
    /// </summary>
    public sealed partial class RoutePlanner
    {
        /// <summary>한 길에서 스윙바이는 이만큼까지 찾는다.</summary>
        private const int MaxFlybys = 6;
        /// <summary>스치는 빠르기를 이만큼씩 나누어 칸마다 가장 싼 길을 남긴다 (빠르기가 다르면 다음에 갈 수 있는 곳도 다르다).</summary>
        private const double SpeedBin = 600;
        private const int SpeedBins = 36;

        /// <summary>한 행성의 날짜 칸들.</summary>
        private sealed class Stop
        {
            public Body Body;
            public bool Flyby, Inner;
            public double T0, Step, Period, Size, Min;
            public Vec3d[] P, V;
            /// <summary>칸 × (지금 출발 / 나중 출발) × 빠르기 → Labels의 번호 (없으면 −1).</summary>
            public int[] Best;
            public double Time(int i) => T0 + Step * i;
        }

        /// <summary>어느 행성에 어느 날 닿은 길.</summary>
        private struct Label
        {
            public double Cost, Depart;
            public Vec3d In;
            public int Parent, Stop, Index, Turns, Count;
            public bool Later;
        }

        private struct Arc
        {
            public int Stop, Index, Turns;
            public Vec3d Out, In;
            public double Tail;
        }

        private static Vec3d Prograde(Vec3d n) => n.y < 0 || n.SqrMagnitude < 0.5 ? Vec3d.Up : n;

        /// <summary>스윙바이 값의 어림 (표를 훑을 때): 삼각 함수 없이 꺾는 각과 분사량을 잰다.</summary>
        private static double FlybyGuess(double mu, double min, Vec3d vIn, double wi, Vec3d vOut, double wo)
        {
            double w2 = System.Math.Sqrt(wi * wo), cos = Vec3d.Dot(vIn, vOut) / w2;
            double half = System.Math.Sqrt(System.Math.Max(0, (1 - cos) / 2)), most = 1 / (1 + min * w2 / mu), rp = min, extra = 0.0;
            if (half > most)
                extra = 2 * System.Math.Sqrt(w2) * (half * System.Math.Sqrt(1 - most * most) - most * System.Math.Sqrt(System.Math.Max(0, 1 - half * half)));
            else
                rp = System.Math.Min(mu / w2 * (1 / System.Math.Max(half, 1e-4) - 1), min * 300);
            return System.Math.Abs(System.Math.Sqrt(wo + 2 * mu / rp) - System.Math.Sqrt(wi + 2 * mu / rp)) + extra;
        }

        private Stop MakeStop(Body b, double t0, double end, double step, bool flyby)
        {
            var n = System.Math.Max(2, (int)((end - t0) / step) + 1);
            if (n > 3000)
            {
                n = 3000;
                step = (end - t0) / n;
            }
            var s = new Stop
            {
                Body = b, Flyby = flyby, T0 = t0, Step = step, Period = b.Orbit.Period, Size = Size(b, t0), Min = MinRadius(b), P = new Vec3d[n], V = new Vec3d[n],
                Inner = b.Orbit.SemiMajorAxis < 2 * Units.AU, Best = new int[n * 2 * SpeedBins],
            };
            Array.Fill(s.Best, -1);
            for (var i = 0; i < n; i++)
            {
                s.P[i] = Pos(b, s.Time(i));
                s.V[i] = Vel(b, s.Time(i));
            }
            return s;
        }

        /// <summary>태양을 도는 한 다리에 걸릴 만한 시간.</summary>
        private void Reach(double from, Stop to, bool same, bool inner, out double min, out double max, out int turns)
        {
            var a = (from + to.Size) / 2;
            var half = System.Math.PI * System.Math.Sqrt(a * a * a / _muSun);
            turns = 0;
            if (same)
            {
                min = to.Period * 0.5;
                max = to.Period * (to.Inner ? 3.2 : 0.4);
                turns = to.Inner ? 2 : 0;
                return;
            }
            min = half * 0.2;
            max = half * 1.7;
            if (!inner || !to.Inner)
                return;
            max = System.Math.Max(max, half * 5);
            turns = 2;
        }

        /// <summary>목표까지 가는 길들을 찾는다. now = 고른 날 출발, later = 나중에 출발 (싼 것부터, 다듬은 것).</summary>
        private IEnumerable<int> SearchTours(double window, List<Tour> now, List<Tour> later)
        {
            var t0 = _start.Depart;
            var o = _start.Origin;
            var home = o?.Orbit.SemiMajorAxis ?? _start.Position.Magnitude;
            double far = System.Math.Max(Size(_goal, t0), home), near = System.Math.Min(_goal.Orbit.SemiMajorAxis, home);
            var stops = new List<Stop>();
            Stop goal = null;
            foreach (var f in _system.Planets)
            {
                // 목표보다 훨씬 바깥은 돌아가는 길이고, 훨씬 안쪽 행성은 태양으로 떨어지는 데 더 든다
                if (f.Orbit.SemiMajorAxis > far * 1.2 || f.Orbit.SemiMajorAxis < near * 0.5 || Broken(f))
                    continue;
                var a = f.Orbit.SemiMajorAxis;
                var first = TransferTime(o, f, t0);
                var outer = a > 2 * Units.AU || home > 2 * Units.AU;
                var end = t0 + window + 8 * Units.Year + (outer ? first * 1.5 : 0);
                var step = System.Math.Max(f.Orbit.Period / 36, 4 * Units.Day) * (a > 2 * Units.AU ? 0.4 : 1);
                var s = MakeStop(f, t0, end, step, true);
                stops.Add(s);
                if (f == _goal)
                    goal = s;
                yield return 0;
            }
            // 도착은 먼 행성에서 떠나도 닿을 수 있게 넉넉히
            var reach = 0.0;
            foreach (var s in stops)
                reach = System.Math.Max(reach, TransferTime(s.Body, _goal, t0));
            var goalEnd = t0 + window + 8 * Units.Year + TransferTime(o, _goal, t0) + reach * 1.5;
            var goalStep = System.Math.Min(_goal.Orbit.Period / 60, TransferTime(o, _goal, t0) / 25);
            goal = MakeStop(_goal, t0, goalEnd, goalStep, false);
            stops.Add(goal);
            var labels = new List<Label>();
            var ends = new Dictionary<string, (double cost, int label, double arrive, int turns)>();
            var bound = new[] { 6e4, 6e4 };

            void Put(int stop, int index, Vec3d vIn, double cost, int parent, int turns, int count, bool isLater, double depart)
            {
                var s = stops[stop];
                var bin = (int)(vIn.Magnitude / SpeedBin);
                if (bin >= SpeedBins)
                    return;
                var slot = (index * 2 + (isLater ? 1 : 0)) * SpeedBins + bin;
                var old = s.Best[slot];
                if (old >= 0 && labels[old].Cost <= cost)
                    return;
                var l = new Label { Cost = cost, In = vIn, Parent = parent, Stop = stop, Index = index, Turns = turns, Count = count, Later = isLater, Depart = depart };
                if (old >= 0)
                    labels[old] = l; // 이른 날짜부터 하므로 아직 아무도 이 길을 잇지 않았다
                else
                {
                    s.Best[slot] = labels.Count;
                    labels.Add(l);
                }
            }

            // 출발: 떠나는 날마다 첫 행성까지
            var nd = window > 0 ? (int)System.Math.Clamp(window / System.Math.Max(o.Orbit.Period / 45, 4 * Units.Day), 30, 240) : 1;
            for (var d = 0; d < nd; d++)
            {
                yield return d;
                var t = t0 + window * d / nd;
                var r = o != null ? Pos(o, t) : _start.Position;
                var v = o != null ? Vel(o, t) : Vec3d.Zero;
                var north = Prograde(o != null ? North(o, t) : Vec3d.Cross(_start.Velocity, _start.Position));
                for (var k = 0; k < stops.Count; k++)
                {
                    var s = stops[k];
                    if (!s.Flyby)
                        continue;
                    Reach(r.Magnitude, s, s.Body == o, home < 2 * Units.AU, out var min, out var max, out var turns);
                    if (s.Body != o) turns = System.Math.Min(turns, 1);
                    var i1 = System.Math.Min(s.P.Length - 1, (int)((t + max - s.T0) / s.Step));
                    for (var i = System.Math.Max(0, (int)((t + min - s.T0) / s.Step) + 1); i <= i1; i++)
                        for (var m = -turns; m <= turns; m++)
                        {
                            if (!TwoBody.Lambert(r, s.P[i], s.Time(i) - t, _muSun, north, out var v1, out var v2, m))
                                continue;
                            var vo = v1 - v;
                            if (o != null && vo.SqrMagnitude > 4e8)
                                continue;
                            var cost = DepartCost(t, vo, 12, out _);
                            if (cost > 3e4)
                                continue;
                            if (d == 0)
                                Put(k, i, v2 - s.V[i], cost, -1, m, 1, false, t);
                            if (window > 0)
                                Put(k, i, v2 - s.V[i], cost, -1, m, 1, true, t);
                        }
                }
            }

            // 날짜 순서로: 각 칸에 닿은 길들을 다음 행성으로 잇는다
            var order = new List<(double t, int stop, int index)>();
            for (var k = 0; k < stops.Count; k++)
                if (stops[k].Flyby)
                    for (var i = 0; i < stops[k].P.Length; i++)
                        order.Add((stops[k].Time(i), k, i));
            order.Sort((a, b) => a.t.CompareTo(b.t));
            var arcs = new List<Arc>();
            var here = new List<int>();
            foreach (var (t, at, index) in order)
            {
                var s = stops[at];
                here.Clear();
                for (var i = 0; i < 2 * SpeedBins; i++)
                {
                    var l = s.Best[index * 2 * SpeedBins + i];
                    if (l >= 0 && labels[l].Cost < bound[labels[l].Later ? 1 : 0] + 1500)
                        here.Add(l);
                }
                if (here.Count == 0)
                    continue;
                yield return index;
                arcs.Clear();
                Vec3d r = s.P[index], v = s.V[index], north = Prograde(Vec3d.Cross(v, r).Normalized);
                for (var k = 0; k < stops.Count; k++)
                {
                    var to = stops[k];
                    if (to == goal && s.Body == _goal)
                        continue;
                    Reach(s.Size, to, to.Body == s.Body, s.Inner, out var min, out var max, out var turns);
                    var i1 = System.Math.Min(to.P.Length - 1, (int)((t + max - to.T0) / to.Step));
                    for (var i = System.Math.Max(0, (int)((t + min - to.T0) / to.Step) + 1); i <= i1; i++)
                        for (var m = -turns; m <= turns; m++)
                            if (TwoBody.Lambert(r, to.P[i], to.Time(i) - t, _muSun, north, out var v1, out var v2, m))
                            {
                                var vIn = v2 - to.V[i];
                                if (to == goal || vIn.SqrMagnitude < SpeedBin * SpeedBin * SpeedBins * SpeedBins)
                                    arcs.Add(new Arc { Stop = k, Index = i, Turns = m, Out = v1 - v, In = vIn, Tail = to == goal ? CaptureCost(_goal, vIn.SqrMagnitude) : 0 });
                            }
                }
                var mu = s.Body.Gm;
                foreach (var li in here)
                {
                    var l = labels[li];
                    var wi = l.In.SqrMagnitude;
                    var flag = l.Later ? 1 : 0;
                    foreach (var a in arcs)
                    {
                        var isGoal = stops[a.Stop] == goal;
                        if (!isGoal && l.Count >= MaxFlybys)
                            continue;
                        var wo = a.Out.SqrMagnitude;
                        // 속도 차이가 너무 크면 볼 것도 없다
                        if (wo > wi * 2.2 + 4e6 || wi > wo * 2.2 + 4e6)
                            continue;
                        var swing = FlybyGuess(mu, s.Min, l.In, wi, a.Out, wo);
                        if (swing > 2500)
                            continue;
                        var arrive = stops[a.Stop].Time(a.Index);
                        var cost = l.Cost + swing;
                        if (!isGoal)
                        {
                            Put(a.Stop, a.Index, a.In, cost, li, a.Turns, l.Count + 1, l.Later, l.Depart);
                            continue;
                        }
                        cost += a.Tail + TimeCost(arrive - l.Depart);
                        if (cost > bound[flag] + 4000)
                            continue;
                        bound[flag] = System.Math.Min(bound[flag], cost);
                        var key = Key(li, a.Turns);
                        if (!ends.TryGetValue(key, out var e) || cost < e.cost)
                            ends[key] = (cost, li, arrive, a.Turns);
                    }
                }
            }

            string Key(int li, int turns)
            {
                var b = new System.Text.StringBuilder(labels[li].Later ? "+" : "=").Append((int)((labels[li].Depart - t0) / (150 * Units.Day))).Append('|').Append(turns);
                for (var i = li; i >= 0; i = labels[i].Parent)
                    b.Append((char)('A' + labels[i].Stop)).Append(labels[i].Turns);
                return b.ToString();
            }

            // 칸 사이를 다듬는다: 먼저 거칠게 많이, 그다음 좋은 것만 정확히
            foreach (var isLater in new[] { false, true })
            {
                var list = new List<Tour>();
                var raw = new List<(double cost, int label, double arrive, int turns)>();
                foreach (var e in ends.Values)
                    if (labels[e.label].Later == isLater)
                        raw.Add(e);
                raw.Sort((a, b) => a.cost.CompareTo(b.cost));
                for (var i = 0; i < raw.Count && i < RoughCount; i++)
                {
                    yield return i;
                    var tour = Trace(raw[i].label, raw[i].arrive, raw[i].turns);
                    var steps = new double[tour.X.Length];
                    for (var k = 0; k < steps.Length; k++)
                        steps[k] = k == steps.Length - 1 ? goal.Step / 2 : k == 0 ? window / nd / 2 : stops.Find(s => s.Body == tour.Via[k - 1]).Step / 2;
                    if (!isLater) steps[0] = 0;
                    list.Add(Polish(tour, steps, Units.Day));
                }
                list.Sort((a, b) => a.Cost.CompareTo(b.Cost));
                // 가장 싼 길들이 먼 날짜에 몰려 있어도 가까운 날을 알려 줄 수 있게, 이른 길 몇 개를 앞으로 옮긴다
                if (isLater && list.Count > FineCount)
                {
                    var early = list.FindAll(x => x.Cost < list[0].Cost + 3000);
                    early.Sort((a, b) => a.X[0].CompareTo(b.X[0]));
                    for (var i = 0; i < early.Count && i < EarlyCount; i++)
                    {
                        list.Remove(early[i]);
                        list.Insert(i, early[i]);
                    }
                }
                var output = isLater ? later : now;
                for (var i = 0; i < list.Count && i < FineCount; i++)
                {
                    yield return i;
                    var steps = new double[list[i].X.Length];
                    Array.Fill(steps, 2 * Units.Day);
                    if (!isLater) steps[0] = 0;
                    output.Add(Polish(list[i], steps, 600));
                }
                output.Sort((a, b) => a.Cost.CompareTo(b.Cost));
            }

            Tour Trace(int li, double arrive, int turns)
            {
                var n = labels[li].Count;
                var tour = new Tour { Via = new Body[n], Turns = new int[n + 1], X = new double[n + 2] };
                tour.X[0] = labels[li].Depart;
                tour.X[n + 1] = arrive;
                tour.Turns[n] = turns;
                for (int i = li, k = n - 1; i >= 0; i = labels[i].Parent, k--)
                {
                    tour.Via[k] = stops[labels[i].Stop].Body;
                    tour.X[k + 1] = stops[labels[i].Stop].Time(labels[i].Index);
                    tour.Turns[k] = labels[i].Turns;
                }
                return tour;
            }
        }

        private const int RoughCount = 120, FineCount = 18, EarlyCount = 6;

        private bool Leg(Body from, Body to, double t0, double t1, int turns, out Vec3d vOut, out Vec3d vIn)
        {
            vOut = vIn = Vec3d.Zero;
            var r1 = from != null ? Pos(from, t0) : _start.Position;
            var north = Prograde(from != null ? North(from, t0) : Vec3d.Cross(_start.Velocity, _start.Position));
            if (!TwoBody.Lambert(r1, Pos(to, t1), t1 - t0, _muSun, north, out var v1, out var v2, turns))
                return false;
            vOut = from != null ? v1 - Vel(from, t0) : v1;
            vIn = v2 - Vel(to, t1);
            return true;
        }

        /// <summary>
        /// 다듬을 때는 날짜를 하나씩만 바꿔 보므로, 바뀌지 않은 날짜의 행성 위치와 다리는 다시 쓴다 (자리마다 최근 둘).
        /// </summary>
        private sealed class Memo
        {
            public struct Place { public double T; public Vec3d P, V; }
            public struct Way { public double A, B; public bool Ok; public Vec3d Out, In; }
            public struct Cost { public double A, B, C, Value; }

            public readonly Place[,] Places;
            public readonly Way[,] Ways;
            public readonly Cost[,] Costs;
            private readonly int[] _place, _way, _cost;

            public Memo(int dates)
            {
                Places = new Place[dates, 2];
                Ways = new Way[dates, 2];
                Costs = new Cost[dates, 2];
                _place = new int[dates];
                _way = new int[dates];
                _cost = new int[dates];
                for (var i = 0; i < dates; i++)
                    for (var k = 0; k < 2; k++)
                        Places[i, k].T = Ways[i, k].A = Costs[i, k].A = double.NaN;
            }

            public int NextPlace(int i) => _place[i] ^= 1;
            public int NextWay(int i) => _way[i] ^= 1;
            public int NextCost(int i) => _cost[i] ^= 1;
        }

        private Memo.Place PlaceAt(Memo m, int i, Body b, double t)
        {
            for (var k = 0; k < 2; k++)
                if (m.Places[i, k].T == t)
                    return m.Places[i, k];
            return m.Places[i, m.NextPlace(i)] = new Memo.Place { T = t, P = b != null ? Pos(b, t) : _start.Position, V = b != null ? Vel(b, t) : Vec3d.Zero };
        }

        private Memo.Way WayAt(Memo m, Tour tour, int i, double a, double b)
        {
            for (var k = 0; k < 2; k++)
                if (m.Ways[i, k].A == a && m.Ways[i, k].B == b)
                    return m.Ways[i, k];
            var from = i == 0 ? _start.Origin : tour.Via[i - 1];
            Memo.Place p = PlaceAt(m, i, from, a), q = PlaceAt(m, i + 1, i == tour.Via.Length ? _goal : tour.Via[i], b);
            var north = Prograde(Vec3d.Cross(from != null ? p.V : _start.Velocity, p.P).Normalized);
            var w = new Memo.Way { A = a, B = b, Ok = TwoBody.Lambert(p.P, q.P, b - a, _muSun, north, out var v1, out var v2, tour.Turns[i]) };
            w.Out = v1 - p.V;
            w.In = v2 - q.V;
            return m.Ways[i, m.NextWay(i)] = w;
        }

        /// <summary>이 날짜들로 갈 때의 값 (m/s, 시간 값 포함). 이어지지 않으면 1e9.</summary>
        /// <param name="first">첫 다리를 떠나는 속도까지만 구하고 출발 분사는 빼고 싶으면 true (달을 거쳐 떠날 때).</param>
        private double TourCost(Tour tour, double[] x, bool first, out Vec3d leave, Memo memo)
        {
            leave = Vec3d.Zero;
            for (var i = 0; i + 1 < x.Length; i++)
                if (x[i + 1] - x[i] < 20 * Units.Day)
                    return 1e9;
            var cost = 0.0;
            var vIn = Vec3d.Zero;
            for (var i = 0; i + 1 < x.Length; i++)
            {
                var w = WayAt(memo, tour, i, x[i], x[i + 1]);
                if (!w.Ok)
                    return 1e9;
                if (i == 0 && first)
                    leave = w.Out;
                else
                {
                    // 출발 분사 또는 스윙바이: 앞뒤 날짜가 같으면 값도 같다
                    double a = i > 0 ? x[i - 1] : 0, b = x[i], c = x[i + 1], value = double.NaN;
                    for (var k = 0; k < 2; k++)
                        if (memo.Costs[i, k].A == a && memo.Costs[i, k].B == b && memo.Costs[i, k].C == c)
                            value = memo.Costs[i, k].Value;
                    if (double.IsNaN(value))
                    {
                        value = i > 0 ? FlybySearch(tour.Via[i - 1], vIn, w.Out) : DepartCost(b, w.Out, 12, out _);
                        memo.Costs[i, memo.NextCost(i)] = new Memo.Cost { A = a, B = b, C = c, Value = value };
                    }
                    cost += value;
                }
                vIn = w.In;
            }
            return cost + CaptureCost(_goal, vIn.SqrMagnitude) + TimeCost(x[^1] - x[0]);
        }

        /// <summary>첫 스윙바이에서 떠난 뒤의 값 (그 스윙바이 자체와 시간 값은 빼고)과 떠나는 속도.</summary>
        private (double cost, Vec3d leave) TailCost(Tour tour)
        {
            var cost = 0.0;
            Vec3d leave = Vec3d.Zero, vIn = Vec3d.Zero;
            for (var i = 0; i < tour.Via.Length; i++)
            {
                if (!Leg(tour.Via[i], i + 1 < tour.Via.Length ? tour.Via[i + 1] : _goal, tour.X[i + 1], tour.X[i + 2], tour.Turns[i + 1], out var vo, out var vi))
                    return (1e9, leave);
                if (i == 0)
                    leave = vo;
                else
                    cost += FlybySearch(tour.Via[i], vIn, vo);
                vIn = vi;
            }
            return (tour.Via.Length > 0 ? cost + CaptureCost(_goal, vIn.SqrMagnitude) : 0, leave);
        }

        private double TourCost(Tour tour, double[] x, Memo memo) => x[0] < _start.Depart ? 1e9 : TourCost(tour, x, false, out _, memo);

        private Tour Polish(Tour tour, double[] steps, double tolerance)
        {
            var x = (double[])tour.X.Clone();
            var memo = new Memo(x.Length);
            return tour.With(x, Descend(y => TourCost(tour, y, memo), x, steps, tolerance));
        }

        /// <summary>
        /// 날짜 여러 개를 함께 다듬는다. 하나씩, 그리고 어느 날짜부터 뒤를 통째로 옮겨 보고, 좋아진 쪽으로는 한 번 더 나아간다
        /// (스윙바이가 여럿이면 좋은 곳이 좁고 비스듬한 골짜기라 하나씩만 옮기면 막힌다).
        /// </summary>
        private static double Descend(Func<double[], double> cost, double[] x, double[] steps, double tolerance)
        {
            var best = cost(x);
            var n = x.Length;
            var most = 0.0;
            foreach (var s in steps) most = System.Math.Max(most, s);
            for (var scale = 1.0; scale * most > tolerance; scale /= 2)
                for (var pass = 0; pass < 30; pass++)
                {
                    var from = (double[])x.Clone();
                    var before = best;
                    for (var d = 0; d < 2 * n - 1; d++)
                        for (var sign = 1; sign >= -1; sign -= 2)
                        {
                            var y = (double[])x.Clone();
                            if (d < n)
                                y[d] += steps[d] * scale * sign;
                            else
                                for (var k = d - n; k < n; k++)
                                    y[k] += steps[k] > 0 ? steps[d - n] * scale * sign : 0;
                            var c = cost(y);
                            if (c >= best)
                                continue;
                            best = c;
                            Array.Copy(y, x, n);
                            break;
                        }
                    if (best >= before - 0.01)
                        break;
                    for (var k = 1.0; k < 64; k *= 2)
                    {
                        var y = new double[n];
                        for (var i = 0; i < n; i++)
                            y[i] = x[i] + (x[i] - from[i]) * k;
                        var c = cost(y);
                        if (c >= best)
                            break;
                        best = c;
                        Array.Copy(y, x, n);
                    }
                }
            return best;
        }
    }
}
