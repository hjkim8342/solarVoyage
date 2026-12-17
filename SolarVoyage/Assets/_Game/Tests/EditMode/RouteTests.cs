using System.Collections.Generic;
using System;
using System.Linq;
using NUnit.Framework;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Flight;
using SolarVoyage.Core.Math;

namespace SolarVoyage.Tests
{
    public class RouteTests
    {
        private static double Date(int y, int m, int d) => (new DateTime(y, m, d, 12, 0, 0) - new DateTime(2000, 1, 1, 12, 0, 0)).TotalSeconds;

        /// <summary>천체를 3R로 도는 상태에서 출발.</summary>
        private static RoutePlanner Planner(SolarSystem system, double t, string origin, string target)
        {
            var o = system.Find(origin);
            var r = ShipFlight.ChooseOrbitRadius(o);
            return new RoutePlanner(system, new RoutePlanner.Start
            {
                Now = t, Depart = t, Origin = o, Orbiting = true, Radius = r, Rate = 2 * System.Math.PI / Kepler.CircularPeriod(o.Gm, r),
                E1 = new Vec3d(1, 0, 0), E2 = new Vec3d(0, 0.3, 0.954).Normalized, SpeedLimit = 1.92e5,
            }, system.Find(target));
        }

        private static string Text(Route r) => r.Possible
            ? $"{r.Kind}: dv {r.DeltaV / 1000:0.00} km/s, {r.Duration / Units.Day:0} d, dep {r.DepartSpeed / 1000:0.00} max {r.MaxSpeed / 1000:0.00} arr {r.ArriveSpeed / 1000:0.00} better {(r.BetterDate - 0) / Units.Day:0} ({r.BetterDeltaV / 1000:0.00}, {r.BetterDuration / Units.Day:0} d) | "
              + string.Join(", ", r.Points.Select(p => $"{p.Label} {p.DeltaV:0} m/s alt {p.Altitude / 1000:0} gain {p.Gain:0}"))
            : $"{r.Kind}: 불가 — {r.Problem} better {r.BetterDate / Units.Day:0} ({r.BetterDeltaV / 1000:0.00})";

        /// <summary>길이 끊기지 않는지: 구간이 바뀌는 곳에서 위치와 속도가 이어진다 (분사 지점의 속도는 빼고).</summary>
        private static void CheckContinuous(Route r)
        {
            var s = r.Path.Segments;
            for (var i = 1; i < s.Count; i++)
            {
                var t = s[i].Start;
                Assert.AreEqual(s[i - 1].End, t, 1e-3);
                var a = SolarSystem.AbsolutePosition(s[i - 1].Center, t) + s[i - 1].R[^1];
                var b = SolarSystem.AbsolutePosition(s[i].Center, t) + s[i].R[0];
                Assert.Less((a - b).Magnitude, 3e5, $"{r.Kind} 구간 {i} 위치");
            }
        }

        [Test]
        public void EarthToMars_MatchesKnownWindow()
        {
            var system = TestData.System;
            var t = Date(2026, 10, 1);
            var w = System.Diagnostics.Stopwatch.StartNew();
            var routes = Planner(system, t, "earth", "mars").Plan();
            TestContext.WriteLine($"{w.Elapsed.TotalSeconds:0.0} s");
            foreach (var r in routes)
                TestContext.WriteLine(Text(r));
            var direct = routes[1];
            Assert.IsTrue(direct.Possible, direct.Problem);
            CheckContinuous(direct);
            // 2026년 화성 창: 2026-10~12 출발, C3 약 9~11 km²/s², 약 300일
            var best = double.IsNaN(direct.BetterDate) ? direct.Depart : direct.BetterDate;
            Assert.That(best, Is.InRange(Date(2026, 10, 1), Date(2026, 12, 20)));
            foreach (var r in routes.Where(r => r.Path != null))
                CheckContinuous(r);
        }

        [TestCase("earth", "venus")]
        [TestCase("earth", "jupiter")]
        [TestCase("earth", "saturn")]
        [TestCase("earth", "mercury")]
        [TestCase("earth", "neptune")]
        [TestCase("earth", "sat_301")]
        [TestCase("mars", "earth")]
        [TestCase("jupiter", "saturn")]
        public void Routes_AreContinuous(string from, string to)
        {
            var system = TestData.System;
            var w = System.Diagnostics.Stopwatch.StartNew();
            var routes = Planner(system, Date(2026, 12, 13), from, to).Plan();
            TestContext.WriteLine($"{w.Elapsed.TotalSeconds:0.0} s");
            foreach (var r in routes)
            {
                TestContext.WriteLine(Text(r));
                if (r.Path != null)
                    CheckContinuous(r);
            }
            Assert.IsTrue(routes[1].Possible, routes[1].Problem);
        }

        /// <summary>스윙바이를 여러 번 하는 길도 찾는다: 카시니처럼 1997년에 토성으로, 그리고 지금 수성 · 목성으로.</summary>
        [TestCase(1997, 10, 6, "saturn", 14000)]
        [TestCase(2026, 12, 16, "mercury", 11000)]
        [TestCase(2026, 12, 16, "jupiter", 17000)]
        public void Swingbys_InARow_SaveFuel(int y, int m, int d, string to, double most)
        {
            var system = TestData.System;
            var routes = Planner(system, Date(y, m, d), "earth", to).Plan();
            foreach (var r in routes) TestContext.WriteLine(Text(r));
            var assist = routes.Last();
            Assert.AreEqual(RouteKind.PlanetAssist, assist.Kind);
            Assert.IsTrue(assist.Possible, assist.Problem);
            Assert.Greater(assist.Points.Count(p => p.Flyby), 1);
            Assert.Less(assist.DeltaV, most);
            foreach (var p in assist.Points.Where(p => p.Flyby))
            {
                Assert.Greater(p.Altitude, 0);
                Assert.Less(p.DeltaV, 600);
            }
            CheckContinuous(assist);
            // 스윙바이가 속도 변화량이 적으므로 맨 위에 오고, 바로 가는 궤도는 빠진다
            var shown = RoutePlanner.Arrange(routes);
            Assert.AreNotEqual(RouteKind.Transfer, shown[0].Kind);
            Assert.IsFalse(shown.Any(r => r.Kind == RouteKind.Transfer));
        }

        /// <summary>더 좋은 출발일을 고르면 그때 알려 준 길만큼 좋은 길이 나온다.</summary>
        [Test]
        public void BetterDate_GivesPromisedRoute()
        {
            var system = TestData.System;
            var r = Planner(system, Date(2026, 12, 16), "earth", "jupiter").Plan().Last();
            Assert.IsNotNull(r.Better);
            var planner = Planner(system, r.BetterDate, "earth", "jupiter");
            planner.Hints.Add(r.Better);
            var then = planner.Plan().Last();
            TestContext.WriteLine(Text(r) + "\n  → " + Text(then));
            Assert.IsTrue(then.Possible, then.Problem);
            Assert.Less(then.DeltaV + then.Duration / Units.Day * 0.2, r.BetterDeltaV + r.BetterDuration / Units.Day * 0.2 + 300);
        }

        /// <summary>달 스윙바이는 지구를 도는 중일 때만 나온다.</summary>
        [Test]
        public void MoonSwingby_OnlyAroundEarth()
        {
            var system = TestData.System;
            Assert.IsTrue(Planner(system, Date(2026, 12, 16), "earth", "mars").Plan().Any(r => r.Kind == RouteKind.MoonAssist));
            Assert.IsFalse(Planner(system, Date(2026, 12, 16), "mars", "earth").Plan().Any(r => r.Kind == RouteKind.MoonAssist));
        }

        private static ShipFlight ShipAt(SolarSystem system, string body, double t)
        {
            system.Update(t);
            var b = system.Find(body);
            var ship = new ShipFlight(b.Position + new Vec3d(b.Radius * 3, 0, 0), UnityEngine.Quaternion.identity) { BoundaryRadius = 1e16 };
            ship.StartOrbitAt(b);
            ship.Step(default, 0f, 0, system);
            return ship;
        }

        private static void Run(ShipFlight ship, SolarSystem system, double until, double step)
        {
            while (system.Time < until - 1e-6)
            {
                var dt = System.Math.Min(step, until - system.Time);
                system.Update(system.Time + dt);
                ship.Step(default, 0.016f, dt, system);
            }
        }

        [TestCase(3600.0)]
        [TestCase(86400.0 * 3)]
        public void RouteFlight_ArrivesAtAnyWarp(double step)
        {
            var system = TestData.System;
            var t = Date(2026, 11, 1);
            var ship = ShipAt(system, "earth", t);
            var start = ship.Position;
            var route = new RoutePlanner(system, ship.RouteStart(system, t), system.Find("mars")).Plan()[1];
            Assert.IsTrue(route.Possible, route.Problem);
            ship.StartRoute(route);
            ship.Step(default, 0.016f, 0, system);
            Assert.Less((ship.Position - start).Magnitude, 100, "출발할 때 자리가 튀지 않는다");
            // 기다리는 동안에도 같은 궤도 위
            Run(ship, system, (t + route.Depart) / 2, step);
            if (system.Time < route.Depart)
                Assert.AreEqual(ShipFlight.ChooseOrbitRadius(system.Find("earth")), (ship.Position - system.Find("earth").Position).Magnitude, 1000);
            Run(ship, system, (route.Depart + route.Arrive) / 2, step);
            Assert.AreEqual(AutopilotMode.Route, ship.Autopilot);
            Assert.Less((ship.Position - route.Path.HeliocentricPosition(system.Time)).Magnitude, 1000);
            Run(ship, system, route.Arrive + 3600, step);
            Assert.IsTrue(ship.Orbiting);
            Assert.AreEqual("mars", ship.Target.Id);
            Assert.AreEqual(ship.OrbitRadius, (ship.Position - ship.Target.Position).Magnitude, 10);
        }

        /// <summary>같은 행성을 여러 번 스치는 길: 선이 끊기거나 태양을 가로질러 튀지 않는다.</summary>
        [Test]
        public void PathTrace_RepeatedFlybys_HaveNoJumps()
        {
            var system = TestData.System;
            var t = Date(2026, 11, 1);
            var ship = ShipAt(system, "earth", t);
            var route = new RoutePlanner(system, ship.RouteStart(system, t), system.Find("mars")).Plan().Find(r => r.Kind == RouteKind.PlanetAssist);
            Assert.IsTrue(route.Possible, route.Problem);
            Assert.GreaterOrEqual(route.Points.FindAll(p => p.Flyby && p.Body.Id == "earth").Count, 2);
            foreach (var at in new[] { t, (route.Depart + route.Arrive) / 2 })
            {
                system.Update(at);
                foreach (var tr in PathTrace.From(route.Path, route.Path.SegmentAt(at)))
                    for (var i = 1; i < tr.Line.Count; i++)
                        Assert.Less((tr.At(i, tr.OuterNow) - tr.At(i - 1, tr.OuterNow)).Magnitude, 0.15 * Units.AU, $"{tr.Frame.Name} {i}");
            }
        }

        /// <summary>출발부터 도착 뒤 선회까지 기수가 한 프레임에 확 돌아가지 않는다 (스윙바이로 드나들 때, 분사할 때, 선회를 시작할 때).</summary>
        [TestCase("earth", "mars", 600.0)]
        [TestCase("earth", "mars", 3600.0)]
        [TestCase("neptune", "earth", 3600.0)]
        public void RouteFlight_NoseNeverSnaps(string from, string to, double warp)
        {
            var system = TestData.System;
            var t = Date(2026, 11, 1);
            var ship = ShipAt(system, from, t);
            var route = new RoutePlanner(system, ship.RouteStart(system, t), system.Find(to)).Plan().Find(r => r.Kind == RouteKind.PlanetAssist);
            Assert.IsTrue(route.Possible, route.Problem);
            ship.StartRoute(route);
            const float real = 1 / 60f;
            double worst = 0, at = 0;
            var last = ship.Rotation;
            void Step(double dt, bool check)
            {
                system.Update(system.Time + dt);
                ship.Step(default, real, dt, system);
                var turn = UnityEngine.Quaternion.Angle(last, ship.Rotation);
                if (check && turn > worst) { worst = turn; at = system.Time; }
                last = ship.Rotation;
            }
            // 구간이 바뀌는 곳(영향권 경계 · 분사 · 최근접)마다 앞뒤를 60 fps로 난다
            var times = route.Path.Segments.ConvertAll(s => s.End);
            foreach (var edge in times)
            {
                var begin = edge - warp * real * 120;
                if (begin > system.Time)
                {
                    Step(begin - system.Time, false);
                    for (var i = 0; i < 120; i++) Step(0, false);
                }
                while (system.Time < edge + warp * real * 120) Step(warp * real, true);
            }
            TestContext.WriteLine($"{from} → {to} ×{warp}: 한 프레임에 가장 크게 {worst:0.0}° ({(at - route.Depart) / Units.Day:0}일째)");
            Assert.IsTrue(ship.Orbiting);
            Assert.Less(worst, 8);
        }

        /// <summary>G로 가서 선회를 시작할 때도 기수가 확 돌지 않고, 그 사이에 풀어도 선회하던 속도 그대로다.</summary>
        [Test]
        public void StartOrbit_NoseTurnsSmoothly_VelocityIsTrue()
        {
            var system = TestData.System;
            var ship = ShipAt(system, "earth", Date(2026, 11, 1));
            ship.ToggleOrbit(system.Find("moon") ?? system.Find("earth").Children[0]);
            var last = ship.Rotation;
            var started = 0;
            for (var i = 0; i < 2000000 && started < 5; i++)
            {
                system.Update(system.Time + 1);
                ship.Step(default, 1 / 60f, 1, system);
                if (ship.Orbiting)
                {
                    started++;
                    Assert.Less(UnityEngine.Quaternion.Angle(last, ship.Rotation), 12);
                }
                last = ship.Rotation;
            }
            Assert.AreEqual(5, started);
            var r = ship.Position - ship.Target.Position;
            Assert.AreEqual(0, Vec3d.Dot(ship.RelativeVelocity.Normalized, r.Normalized), 1e-3, "접선 방향");
            var v = ship.RelativeVelocity;
            ship.CancelAutopilot();
            Assert.Less((ship.RelativeVelocity - v).Magnitude, 1);
        }

        /// <summary>영향권 경계를 넘는 순간에도 그려 둔 길이 다른 자리로 건너뛰지 않는다.</summary>
        [Test]
        public void PathTrace_StaysPut_WhenCrossingInfluence()
        {
            var system = TestData.System;
            var t = Date(2026, 11, 1);
            var ship = ShipAt(system, "earth", t);
            var path = new RoutePlanner(system, ship.RouteStart(system, t), system.Find("mars")).Plan().Find(r => r.Kind == RouteKind.PlanetAssist).Path;
            var checkedEdges = 0;
            for (var i = 0; i + 1 < path.Segments.Count; i++)
            {
                if (path.Segments[i].Center == path.Segments[i + 1].Center)
                    continue;
                var at = path.Segments[i].End;
                system.Update(at);
                var pos = path.HeliocentricPosition(at);
                List<PathTrace> Traces(int k)
                {
                    var list = PathTrace.From(path, path.Segments[k]);
                    foreach (var tr in list)
                        tr.Edge = tr.Frame.Parent != null ? PathTrace.EdgeAt(tr.Frame, pos) : 0;
                    return list;
                }
                List<PathTrace> a = Traces(i), b = Traces(i + 1);
                for (var k = 0; k < a.Count; k++)
                    for (var j = 0; j < a[k].Line.Count; j += 7)
                        Assert.Less((a[k].Frame.Position + a[k].At(j, a[k].OuterNow) - b[k].Frame.Position - b[k].At(j, b[k].OuterNow)).Magnitude, 1e6, $"경계 {i}, 선 {k}");
                checkedEdges++;
            }
            Assert.GreaterOrEqual(checkedEdges, 6);
        }

        /// <summary>목표 기준 속도는 스윙바이가 다 끝난 뒤에만 나온다.</summary>
        [Test]
        public void RouteFlight_DestinationAfterLastFlyby()
        {
            var system = TestData.System;
            var t = Date(2026, 12, 16);
            var ship = ShipAt(system, "earth", t);
            var route = new RoutePlanner(system, ship.RouteStart(system, t), system.Find("mars")).Plan().Find(r => r.Kind == RouteKind.PlanetAssist);
            Assert.IsTrue(route.Possible, route.Problem);
            var last = route.Points.FindLast(p => p.Flyby).Time;
            ship.StartRoute(route);
            Run(ship, system, last - Units.Day, Units.Day);
            Assert.IsNull(ship.Destination);
            Run(ship, system, last + Units.Day, Units.Day);
            Assert.AreEqual("mars", ship.Destination.Id);
            Run(ship, system, route.Arrive - 60, Units.Day);
            Assert.AreEqual(route.ArriveSpeed, (ship.Velocity - ship.Destination.Velocity).Magnitude, route.ArriveSpeed * 0.02);
            Run(ship, system, route.Arrive + 60, 60);
            Assert.IsTrue(ship.Orbiting);
            Assert.IsNull(ship.Destination);
        }

        /// <summary>스윙바이 설명: 전 · 후 속도는 실제로 날아가는 길의 속도와 같고, 목적은 정해 둔 문구로 나온다.</summary>
        [TestCase("neptune", "earth", 2026)]
        [TestCase("earth", "mars", 2026)]
        [TestCase("earth", "jupiter", 2026)]
        public void Swingby_SpeedsAndPurpose(string from, string to, int year)
        {
            var system = TestData.System;
            var r = Planner(system, Date(year, 12, 16), from, to).Plan().Find(x => x.Kind == RouteKind.PlanetAssist);
            Assert.IsTrue(r.Possible, r.Problem);
            var goal = system.Find(to);
            foreach (var p in r.Points.Where(p => p.Flyby))
            {
                var i = r.Path.Segments.FindIndex(s => s.Center == p.Body && System.Math.Abs(s.End - p.Time) < 1);
                // 영향권에 들어가기 바로 전과 나온 바로 뒤, 태양을 도는 구간에서 잰 속도
                Assert.AreEqual(r.Path.Segments[i - 1].V[^1].Magnitude, p.SpeedBefore, 60, p.Label);
                Assert.AreEqual(r.Path.Segments[i + 2].V[0].Magnitude, p.SpeedAfter, 60, p.Label);
                TestContext.WriteLine($"{p.Label}: {Route.Change(p.SpeedBefore, p.SpeedAfter)} | {r.Purpose(p)}");
                StringAssert.IsMatch("^(.+ 선회 속도에 맞추기|.+(으로|로) 가기|.+(을|를) 다시 지나기) 위한 (가속|감속|방향 변경)$", r.Purpose(p));
            }
            TestContext.WriteLine($"도착 {r.ArriveSpeedBefore:0} → {r.ArriveSpeed:0} → {r.OrbitSpeed:0}");
            Assert.AreEqual(r.Points.Any(p => p.Flyby && p.Body == goal), !double.IsNaN(r.ArriveSpeedBefore));
            if (!double.IsNaN(r.ArriveSpeedBefore))
                Assert.Greater(r.ArriveSpeedBefore, r.ArriveSpeed);
            Assert.AreEqual(r.Points[^1].DeltaV, r.ArriveSpeed - r.OrbitSpeed, 1);
        }

        [Test]
        public void RouteFlight_CancelKeepsVelocity()
        {
            var system = TestData.System;
            var t = Date(2026, 11, 1);
            var ship = ShipAt(system, "earth", t);
            var route = new RoutePlanner(system, ship.RouteStart(system, t), system.Find("mars")).Plan()[1];
            ship.StartRoute(route);
            Run(ship, system, t + 100 * Units.Day, 3600);
            var v = ship.Velocity;
            system.Update(system.Time + 1);
            ship.Step(new ShipInput { Pitch = 1 }, 0.016f, 1, system);
            Assert.AreEqual(AutopilotMode.None, ship.Autopilot);
            Assert.Less((ship.Velocity - v).Magnitude, v.Magnitude * 0.01);
        }

        [TestCase(1.0)]
        [TestCase(60.0)]
        [TestCase(8760.0)]
        public void Gravity_OrbitStaysClosed(double step)
        {
            var system = TestData.System;
            var ship = ShipAt(system, "earth", Date(2026, 12, 13));
            var earth = system.Find("earth");
            ship.SetGravity(true, system);
            ship.CancelAutopilot(); // G를 풀면 그 속도 그대로 중력 비행
            Run(ship, system, system.Time + ship.OrbitPeriod * (step < 10 ? 1 : 30), step);
            Assert.IsTrue(ship.InGravity);
            Assert.AreEqual("earth", ship.Frame.Id);
            Assert.AreEqual(ship.OrbitRadius, (ship.Position - earth.Position).Magnitude, ship.OrbitRadius * 0.005);
            Assert.AreEqual(Kepler.CircularSpeed(earth.Gm, ship.OrbitRadius), ship.Speed, 30);
        }

        [Test]
        public void Gravity_FallsToSurface_WhenStopped()
        {
            var system = TestData.System;
            var ship = ShipAt(system, "earth", Date(2026, 12, 13));
            var earth = system.Find("earth");
            ship.SetGravity(true, system);
            ship.StopHere(system);
            Run(ship, system, system.Time + 600, 1);
            Assert.Less((ship.Position - earth.Position).Magnitude, ship.OrbitRadius);
            var p = ship.Field.Predict(ship.GravityState);
            Assert.AreEqual(earth, p.Hit);
            var at = p.HitTime;
            Run(ship, system, at - 30, 10);
            Assert.IsFalse(ship.Landed);
            Run(ship, system, at + 30, 10);
            Assert.IsTrue(ship.Landed);
            Assert.AreEqual(0, ship.Speed, 1e-6);
            // 배속을 크게 걸어도 표면 위에 그대로
            Run(ship, system, at + 86400, 8760);
            Assert.AreEqual(GravityField.Surface(earth), (ship.Position - earth.Position).Magnitude, 1);
        }

        /// <summary>계산한 화성 전이 궤도의 출발 속도를 중력 비행에 넣으면 (다른 천체의 끌림까지 받아도) 화성 근처에 간다.</summary>
        [TestCase(600.0)]
        [TestCase(8760.0)]
        public void Gravity_FollowsPlannedTransfer(double step)
        {
            var system = TestData.System;
            var t = Date(2026, 11, 1);
            var ship = ShipAt(system, "earth", t);
            var route = new RoutePlanner(system, ship.RouteStart(system, t), system.Find("mars")).Plan()[1];
            ship.StartRoute(route);
            Run(ship, system, route.Depart + 6 * Units.Day, 600);
            ship.SetGravity(true, system);
            ship.CancelAutopilot();
            var best = double.MaxValue;
            while (system.Time < route.Arrive + 5 * Units.Day)
            {
                Run(ship, system, system.Time + step, step);
                best = System.Math.Min(best, (ship.Position - system.Find("mars").Position).Magnitude);
            }
            TestContext.WriteLine($"화성 최근접 {best / 1000:#,0} km");
            // 계산은 한 번에 한 천체의 중력만 보고, 중력 비행은 달 · 목성까지 모두 받아서 이만큼은 벌어진다 (길이 수억 km 가운데)
            Assert.Less(best, 8e9);
        }

        /// <summary>목성 스윙바이: 중력 비행으로 얻는 속도가 두 물체 계산과 같다.</summary>
        [Test]
        public void Gravity_FlybyGainMatchesTheory()
        {
            var system = TestData.System;
            var t = Date(2026, 12, 13);
            var jup = system.Find("jupiter");
            var field = new GravityField(system);
            // 최근접 10 R, v∞ = 10 km/s: 최근접 상태에서 앞뒤로 날려 먼 곳의 방향을 비교
            double rp = jup.Radius * 10, vInf = 10000, vp = System.Math.Sqrt(vInf * vInf + 2 * jup.Gm / rp);
            var turn = 2 * System.Math.Asin(1 / (1 + rp * vInf * vInf / jup.Gm));
            var s = new GravityState { Center = jup, R = new Vec3d(rp, 0, 0), V = new Vec3d(0, vp, 0), T = t };
            Assert.IsNull(field.Advance(ref s, 30 * Units.Day, Vec3d.Zero, 20000));
            var outAngle = System.Math.Atan2(-s.V.x, s.V.y);
            TestContext.WriteLine($"{s.Center.Name} {outAngle * 57.3:0.00}° / 이론 {turn / 2 * 57.3:0.00}°, 속도 {s.V.Magnitude:0}");
            Assert.AreEqual("jupiter", s.Center.Id);
            Assert.AreEqual(turn / 2, outAngle, 0.05);
        }

        [Test]
        public void Predict_MatchesFlight_AndIsFast()
        {
            var system = TestData.System;
            var ship = ShipAt(system, "earth", Date(2026, 12, 13));
            ship.SetGravity(true, system);
            ship.CancelAutopilot();
            Run(ship, system, system.Time + 60, 1);
            var w = System.Diagnostics.Stopwatch.StartNew();
            var p = ship.Field.Predict(ship.GravityState);
            TestContext.WriteLine($"{w.Elapsed.TotalMilliseconds:0.0} ms, {p.Lines.Sum(l => l.Line.Count)}점, 낮은 곳 {p.Low / 1000:0} km 높은 곳 {p.High / 1000:0} km");
            Assert.IsNull(p.Hit);
            Assert.AreEqual(ship.OrbitRadius, p.Low + system.Find("earth").Radius, ship.OrbitRadius * 0.01);
            var (t, r) = p.Lines[0].Line[60];
            Run(ship, system, t, 5);
            Assert.Less((ship.Position - ship.Frame.Position - r).Magnitude, 5000);
        }

        [Test]
        public void ReplannedRoute_StartsFromNow()
        {
            var system = TestData.System;
            var t = Date(2026, 11, 1);
            var ship = ShipAt(system, "earth", t);
            var target = system.Find("mars");
            foreach (var r in new RoutePlanner(system, ship.RouteStart(system, t), target).Plan().Where(r => r.Possible && r.Path != null))
            {
                var again = new RoutePlanner(system, ship.RouteStart(system, t + Units.Day), target).Replan(r);
                TestContext.WriteLine(Text(r) + "\n  → " + Text(again));
                Assert.IsTrue(again.Possible, again.Problem);
                Assert.Less(again.DeltaV, r.DeltaV + 800);
                CheckContinuous(again);
            }
        }

        /// <summary>지금 못 가는 스윙바이는 없다고만 하지 않고 가장 가까운 날을 알려 주며, 그 날로 맞추면 정말 갈 수 있다.</summary>
        [TestCase("earth", "mars", 2026, 12, 18)]
        [TestCase("earth", "jupiter", 2026, 12, 18)]
        [TestCase("earth", "neptune", 2031, 5, 1)]
        [TestCase("earth", "mercury", 2029, 1, 18)]
        [TestCase("mercury", "mars", 2026, 12, 18)]
        public void Swingby_NotNow_GivesNearestDate(string from, string to, int y, int m, int d)
        {
            var system = TestData.System;
            var t = Date(y, m, d);
            var ship = ShipAt(system, from, t);
            var target = system.Find(to);
            var later = 0;
            foreach (var r in new RoutePlanner(system, ship.RouteStart(system, t), target).Plan())
            {
                TestContext.WriteLine(Text(r));
                Assert.IsTrue(r.Possible || r.Later, $"{r.Kind}: {r.Problem}");
                if (!r.Later)
                    continue;
                later++;
                Assert.Greater(r.BetterDate, t);
                var planner = new RoutePlanner(system, ship.RouteStart(system, r.BetterDate), target);
                planner.Hints.Add(r.Better);
                var then = planner.Plan().Find(x => x.Kind == r.Kind);
                Assert.IsTrue(then is { Possible: true }, $"{r.Kind} {r.BetterDate / Units.Day:0}: {then?.Problem}");
            }
            TestContext.WriteLine($"나중에 떠나는 길: {later}");
        }

        /// <summary>선회 중이 아니어도, 곁에 있는 행성을 돌며 기다리면 떠날 수 있는 날을 알려 준다.</summary>
        [Test]
        public void Swingby_FreeFlight_GivesDateFromOrbit()
        {
            var system = TestData.System;
            var t = Date(2026, 12, 18);
            system.Update(t);
            var b = system.Find("mercury");
            var ship = new ShipFlight(b.Position + new Vec3d(b.Radius * 4, 0, 0), UnityEngine.Quaternion.identity) { BoundaryRadius = 1e16 };
            var r = new RoutePlanner(system, ship.RouteStart(system, t), system.Find("mars")).Plan().Find(x => x.Kind == RouteKind.PlanetAssist);
            TestContext.WriteLine(r == null ? "없음" : Text(r));
            Assert.IsTrue(r is { Possible: true } || (r is { Later: true } && r.WaitAt == b));
        }

        /// <summary>출발일을 두 달마다 바꿔도 (행성이 태양 반대편일 때도) 늘 길이 이어진다.</summary>
        [TestCase("mars", 13)]
        [TestCase("venus", 10)]
        [TestCase("mp_1", 9)]
        [TestCase("jupiter", 7)]
        public void Transfer_FoundForEveryMonth(string to, int months)
        {
            var system = TestData.System;
            int bad = 0, moon = 0;
            for (var m = 0; m < months; m++)
            {
                var t = Date(2026, 11, 1) + m * 60 * Units.Day;
                var ship = ShipAt(system, "earth", t);
                var w = System.Diagnostics.Stopwatch.StartNew();
                var routes = new RoutePlanner(system, ship.RouteStart(system, t), system.Find(to)).Plan();
                TestContext.WriteLine($"{m}: " + string.Join(" / ", routes.Skip(1).Select(r => r.Possible ? $"{r.DeltaV / 1000:0.00} {r.Duration / Units.Day:0}d" : $"X({(double.IsNaN(r.BetterDate) ? "—" : $"{r.BetterDeltaV / 1000:0.00}")})")) + $"  {w.Elapsed.TotalSeconds:0.0}s");
                if (to == "mars" && routes[2].Possible) moon++;
                if (!routes[1].Possible) { bad++; TestContext.WriteLine("   " + routes[1].Problem); }
                foreach (var r in routes.Where(r => r.Path != null)) CheckContinuous(r);
            }
            Assert.AreEqual(0, bad);
            if (to == "mars") TestContext.WriteLine($"달 스윙바이 바로 되는 달: {moon}");
        }
    }
}
