using NUnit.Framework;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Data.Tuning;
using SolarVoyage.Core.Flight;
using SolarVoyage.Core.Math;
using UnityEngine;

namespace SolarVoyage.Tests
{
    /// <summary>06 문서의 조작이 정한 대로 움직이는지.</summary>
    public class FlightTests
    {
        private static ShipFlight NewShip(Vec3d? at = null)
            => new(at ?? new Vec3d(2 * Units.AU, 0, 0), Quaternion.LookRotation(Vector3.forward, Vector3.up));

        private static void Run(ShipFlight ship, ShipInput input, double seconds, SolarSystem system = null, double dt = 0.02)
        {
            for (double t = 0; t < seconds - 1e-9; t += dt)
                ship.Step(input, (float)dt, dt, 1, system);
        }

        [Test]
        public void Boost_ReachesMaxSpeedWithin10s_AndHoldsAfterRelease()
        {
            var ship = NewShip();
            Run(ship, new ShipInput { Boost = true }, 10.0);
            Assert.AreEqual(FlightTuning.MaxSpeed, ship.Speed, 1);
            Assert.AreEqual(0.99 * Units.C, ship.Speed, 1);
            Run(ship, default, 5.0);
            Assert.AreEqual(FlightTuning.MaxSpeed, ship.Speed, 1, "떼면 속도 유지");
        }

        [Test]
        public void Boost_ReleasedEarly_HoldsPartialSpeed()
        {
            var ship = NewShip();
            Run(ship, new ShipInput { Boost = true }, 5.0);
            var held = ship.Speed;
            Assert.AreEqual(FlightTuning.MaxSpeed / 2, held, FlightTuning.MaxSpeed * 0.01);
            Run(ship, default, 3.0);
            Assert.AreEqual(held, ship.Speed, 1);
        }

        [Test]
        public void Stop_FromMaxSpeed_Within10s()
        {
            var ship = NewShip();
            Run(ship, new ShipInput { Boost = true }, 10.0);
            ship.Step(new ShipInput { Stop = true }, 0.02f, 0.02, 1, null);
            Run(ship, default, 10.0);
            Assert.AreEqual(0, ship.Speed, 1e-6);
        }

        [Test]
        public void Throttle_UsesCurrentTechAcceleration()
        {
            var ship = NewShip();
            // 스로틀을 100%로
            Run(ship, new ShipInput { ThrottleUp = true }, FlightTuning.ThrottleChangeSeconds + 0.1);
            var v0 = ship.Speed;
            Run(ship, default, 10.0);
            // 10초에 3g × 10초 ≈ 294 m/s 늘어난다
            Assert.AreEqual(3 * Units.G0 * 10, ship.Speed - v0, 1.0);
            Assert.AreEqual(1f, ship.Throttle, 1e-4);
        }

        [Test]
        public void Approach_StopsAtThreeRadii()
        {
            var s = TestData.System;
            s.Update(0);
            var earth = s.Find("earth");
            var ship = NewShip(earth.Position + new Vec3d(0, 0, 5e8));
            ship.ToggleApproach(earth, null);
            for (var i = 0; i < 20000 && ship.Autopilot != AutopilotMode.None; i++)
                ship.Step(default, 0.02f, 1.0, 50, s);
            Assert.AreEqual(AutopilotMode.None, ship.Autopilot);
            Assert.AreEqual(3 * earth.Radius, (ship.Position - earth.Position).Magnitude, 10);
            Assert.AreEqual(0, ship.Speed);
        }

        [Test]
        public void Approach_Default_IsCurrentTech()
        {
            var s = TestData.System;
            s.Update(0);
            var ship = NewShip();
            ship.ToggleApproach(s.Find("jupiter"), null);
            // 10초: 3g로만 가속 (약 294 m/s)
            for (var i = 0; i < 500; i++)
                ship.Step(default, 0.02f, 0.02, 1, s);
            Assert.AreEqual(3 * Units.G0 * 10, ship.Speed, 2.0);
            // 오래 가도 192 km/s를 넘지 않는다
            for (var i = 0; i < 2000; i++)
                ship.Step(default, 0.02f, 10, 500, s);
            Assert.AreEqual(AutopilotMode.Approach, ship.Autopilot);
            Assert.AreEqual(FlightTuning.ThrottleMaxSpeed, ship.Speed, 1.0);
        }

        [Test]
        public void Approach_ShiftBoosts_WithoutCancelling()
        {
            var s = TestData.System;
            s.Update(0);
            var ship = NewShip();
            var jupiter = s.Find("jupiter");
            ship.ToggleApproach(jupiter, null);
            for (var i = 0; i < 250; i++)
                ship.Step(new ShipInput { Boost = true }, 0.02f, 0.02, 1, s);
            Assert.AreEqual(AutopilotMode.Approach, ship.Autopilot, "Shift는 자동 이동을 풀지 않는다");
            Assert.AreEqual(FlightTuning.MaxSpeed / 2, ship.Speed, FlightTuning.MaxSpeed * 0.01);
            // 떼면 그 속도로 순항하다가 도착 전에 멈춘다
            var held = ship.Speed;
            ship.Step(default, 0.02f, 0.02, 1, s);
            Assert.AreEqual(held, ship.Speed, held * 1e-3);
            for (var i = 0; i < 200000 && ship.Autopilot != AutopilotMode.None; i++)
                ship.Step(default, 0.02f, 1.0, 50, s);
            Assert.AreEqual(AutopilotMode.None, ship.Autopilot);
            Assert.AreEqual(0, ship.Speed);
            Assert.AreEqual(ShipFlight.StopDistance(jupiter), (ship.Position - jupiter.Position).Magnitude, 1e5);
        }

        [Test]
        public void Approach_ShortTrip_TakesAtLeastThreeSeconds()
        {
            var s = TestData.System;
            s.Update(0);
            var moon = s.Bodies.Find(b => b.English == "Moon");
            var ship = NewShip(moon.Position + new Vec3d(0, 0, ShipFlight.StopDistance(moon) + 1_000_000));
            ship.Step(default, 0.02f, 0, 1e6, s); // 게임에서처럼 지금 배속을 먼저 알린다
            ship.ToggleApproach(moon, null);
            // 배속을 아무리 올려도 (자동 상한까지만 적용) 현실 시간으로 최소 3초는 걸린다.
            var t = 0.0;
            while (ship.Autopilot != AutopilotMode.None && t < 60)
            {
                var warp = System.Math.Min(1e6, ship.WarpCap);
                ship.Step(default, 0.02f, 0.02 * warp, 1e6, s);
                t += 0.02;
            }
            Assert.GreaterOrEqual(t, NavigationTuning.MinTripSeconds - 0.05);
            Assert.Less(t, 10);
        }

        [Test]
        public void Orbit_EarthRadiusAndPeriod()
        {
            var s = TestData.System;
            var earth = s.Find("earth");
            Assert.AreEqual(3 * earth.Radius, ShipFlight.ChooseOrbitRadius(earth), 1);
            var period = Kepler.CircularPeriod(earth.Gm, 3 * earth.Radius) / 3600;
            Assert.AreEqual(7.3, period, 0.1);
        }

        [Test]
        public void Orbit_StaysAtRadius_FollowsPlanet()
        {
            var s = TestData.System;
            var t = 0.0;
            s.Update(t);
            var mars = s.Find("mars");
            var ship = NewShip(mars.Position + new Vec3d(5e7, 0, 0));
            ship.ToggleOrbit(mars);
            for (var i = 0; i < 20000 && !ship.Orbiting; i++)
            {
                t += 1;
                s.Update(t);
                ship.Step(default, 0.02f, 1, 50, s);
            }
            Assert.IsTrue(ship.Orbiting);
            for (var i = 0; i < 200; i++)
            {
                t += 60;
                s.Update(t);
                ship.Step(default, 0.02f, 60, 3600, s);
                Assert.AreEqual(ship.OrbitRadius, (ship.Position - mars.Position).Magnitude, 1.0);
            }
            Assert.AreEqual(System.Math.Min(NavigationTuning.OrbitWarpCap(ship.OrbitPeriod), NavigationTuning.SpinWarpCap(mars.Rotation.Period)), ship.WarpCap);
            Assert.Greater(ship.WarpCap, 3600, "선회 중에도 1초 = 1시간보다 빠르게 (자전이 보이게)");
        }

        [Test]
        public void Boundary_StopsAt100Au()
        {
            var ship = NewShip(new Vec3d(99.9999 * Units.AU, 0, 0));
            ship.Teleport(new Vec3d(99.9999 * Units.AU, 0, 0), Quaternion.LookRotation(Vector3.right, Vector3.up));
            Run(ship, new ShipInput { Boost = true }, 10.0);
            Assert.LessOrEqual(ship.Position.Magnitude, WorldTuning.BoundaryRadius + 1);
            Assert.AreEqual(0, ship.Speed);
        }

        [Test]
        public void Collision_GoesAroundAtOrbitDistance()
        {
            var s = TestData.System;
            s.Update(0);
            var earth = s.Find("earth");
            var ship = NewShip(earth.Position + new Vec3d(0, 0, -1e9)); // 지구 정면으로
            var minDist = double.MaxValue;
            for (var i = 0; i < 1000; i++)
            {
                ship.Step(new ShipInput { Boost = i < 500 }, 0.02f, 0.02, 1, s);
                minDist = System.Math.Min(minDist, (ship.Position - earth.Position).Magnitude);
            }
            Assert.GreaterOrEqual(minDist, 3 * earth.Radius * 0.999, "선회 거리 안으로 못 들어간다");
            Assert.AreEqual(FlightTuning.MaxSpeed, ship.Speed, 1, "멈추지 않고 비켜 간다");
            Assert.Greater((ship.Position - earth.Position).Magnitude, 10 * earth.Radius, "지나쳐 간다");
        }

        [Test]
        public void Approach_GoesAroundBodyInTheWay()
        {
            var s = TestData.System;
            s.Update(0);
            var jupiter = s.Find("jupiter");
            var io = s.Bodies.Find(b => b.English == "Io");
            // 목성 반대편 (이오 → 목성 → 우주선 일직선), 목성 반지름 4배.
            var away = (jupiter.Position - io.Position).Normalized;
            var ship = NewShip(jupiter.Position + away * (4 * jupiter.Radius));
            ship.ToggleApproach(io, null);
            var minDist = double.MaxValue;
            for (var i = 0; i < 200000 && ship.Autopilot != AutopilotMode.None; i++)
            {
                ship.Step(default, 0.02f, 1.0, 50, s);
                minDist = System.Math.Min(minDist, (ship.Position - jupiter.Position).Magnitude);
            }
            Assert.AreEqual(AutopilotMode.None, ship.Autopilot, "도착");
            Assert.AreEqual(ShipFlight.StopDistance(io), (ship.Position - io.Position).Magnitude, 10);
            Assert.Greater(minDist, 2.9 * jupiter.Radius, "목성 선회 거리 바깥으로 돌아감");
        }

        /// <summary>GameRoot처럼: 배속 상한을 반영해 게임 시간을 진행한다.</summary>
        private static double RunWarp(ShipFlight ship, ShipInput input, double realSeconds, double warp, SolarSystem s, double t0)
        {
            const double dt = 1.0 / 60;
            var t = t0;
            for (double r = 0; r < realSeconds - 1e-9; r += dt)
            {
                var eff = System.Math.Min(warp, ship.WarpCap);
                var gameDt = dt * eff;
                t += gameDt;
                s.Update(t);
                ship.Step(input, (float)dt, gameDt, warp, s);
            }
            return t;
        }

        [Test]
        public void BoostFromOrbit_AtMaxWarp_DoesNotJumpToEdge()
        {
            var s = TestData.System;
            s.Update(0);
            var earth = s.Find("earth");
            var ship = NewShip(earth.Position + new Vec3d(4 * earth.Radius, 0, 0));
            ship.StartOrbitAt(earth);
            const double maxWarp = 365.25 * 86400 / 60; // 현실 1분 = 게임 1년
            var t = RunWarp(ship, default, 1, maxWarp, s, 0);
            Assert.IsTrue(ship.Orbiting);
            var start = ship.Position;
            t = RunWarp(ship, new ShipInput { Boost = true }, 1, maxWarp, s, t);
            Assert.IsFalse(ship.Orbiting);
            Assert.Less(ship.Speed, FlightTuning.MaxSpeed * 0.2, "현실 1초면 광속 99%의 10%쯤");
            Assert.Less((ship.Position - start).Magnitude, 1 * Units.AU, "순간이동하지 않는다");
            Assert.Less(ship.Position.Magnitude, 10 * Units.AU);
            // 계속 부스트해도 화면에서 1초에 1 AU 정도
            var p0 = ship.Position;
            RunWarp(ship, new ShipInput { Boost = true }, 10, maxWarp, s, t);
            Assert.AreEqual(FlightTuning.MaxSpeed, ship.Speed, 1);
            Assert.Less((ship.Position - p0).Magnitude, 10.5 * Units.AU);
        }

        [Test]
        public void Boost_AtHighWarp_StillTakes10RealSeconds()
        {
            var s = TestData.System;
            s.Update(0);
            var ship = NewShip(new Vec3d(30 * Units.AU, 0, 0));
            RunWarp(ship, new ShipInput { Boost = true }, 5, 1e5, s, 0);
            Assert.AreEqual(FlightTuning.MaxSpeed / 2, ship.Speed, FlightTuning.MaxSpeed * 0.02);
        }

        [Test]
        public void Stop_AtMaxWarp_DoesNotSlideFar()
        {
            var s = TestData.System;
            s.Update(0);
            var ship = NewShip(new Vec3d(30 * Units.AU, 0, 0));
            const double maxWarp = 365.25 * 86400 / 60;
            var t = RunWarp(ship, new ShipInput { Boost = true }, 12, maxWarp, s, 0);
            Assert.AreEqual(FlightTuning.MaxSpeed, ship.Speed, 1);
            var p0 = ship.Position;
            ship.Step(new ShipInput { Stop = true }, 1f / 60, 0, maxWarp, s);
            RunWarp(ship, default, 11, maxWarp, s, t);
            Assert.AreEqual(0, ship.Speed, 1e-6);
            Assert.Less((ship.Position - p0).Magnitude, 0.02 * Units.AU, "서는 동안 멀리 미끄러지지 않는다 (약 0.01 AU)");
        }

        [Test]
        public void MovingBody_PushesShipOutToOrbitDistance()
        {
            var s = TestData.System;
            s.Update(0);
            var moon = s.Find("sat_301");
            // 달이 덮쳐서 반지름 2배 거리에 들어온 상황
            var ship = NewShip(moon.Position + new Vec3d(2 * moon.Radius, 0, 0));
            ship.Step(default, 0.02f, 0, 1, s);
            Assert.AreEqual(ShipFlight.AvoidRadius(moon), (ship.Position - moon.Position).Magnitude, 1);
        }

        [Test]
        public void FollowingPhobos_InsideMarsOrbitDistance_IsAllowed()
        {
            var s = TestData.System;
            s.Update(0);
            var mars = s.Find("mars");
            var phobos = s.Find("sat_401");
            var ship = NewShip(phobos.Position + new Vec3d(0, 1e5, 0));
            ship.ToggleApproach(phobos, null);
            for (var i = 0; i < 2000 && ship.Autopilot != AutopilotMode.None; i++)
                ship.Step(default, 0.02f, 1, 1, s);
            Assert.AreEqual(AutopilotMode.None, ship.Autopilot);
            var dm = (ship.Position - mars.Position).Magnitude;
            Assert.Less(dm, ShipFlight.AvoidRadius(mars), "포보스 곁은 화성 3R 안");
            s.Update(100);
            ship.Step(default, 0.02f, 100, 100, s);
            Assert.AreEqual(ShipFlight.StopDistance(phobos), (ship.Position - phobos.Position).Magnitude, 10, "포보스를 계속 따라간다");
        }

        [Test]
        public void Stop_InOrbit_StaysInPlace_NoFollow()
        {
            var s = TestData.System;
            s.Update(0);
            var earth = s.Find("earth");
            var ship = NewShip(earth.Position + new Vec3d(4 * earth.Radius, 0, 0));
            ship.StartOrbitAt(earth);
            ship.Step(default, 0.02f, 60, 60, s);
            Assert.IsTrue(ship.Orbiting);
            ship.Step(new ShipInput { Stop = true }, 0.02f, 0.02, 1, s);
            Assert.IsFalse(ship.Orbiting);
            Assert.AreEqual(AutopilotMode.None, ship.Autopilot);
            Assert.AreEqual(0, ship.Speed);
            Assert.IsNull(ship.FollowBody, "따라가지 않는다");
            Assert.IsNull(ship.Frame);
            var p = ship.Position;
            s.Update(3600);
            ship.Step(default, 0.02f, 0, 1, s);
            Assert.AreEqual(0, (ship.Position - p).Magnitude, 1, "제자리");
        }

        [Test]
        public void Stop_WhileFollowing_StopsFollowing()
        {
            var s = TestData.System;
            s.Update(0);
            var earth = s.Find("earth");
            var ship = NewShip(earth.Position + new Vec3d(3 * earth.Radius, 0, 0));
            ship.ToggleFollow(earth);
            ship.Step(new ShipInput { Stop = true }, 0.02f, 0.02, 1, s);
            Assert.IsNull(ship.FollowBody);
            var p = ship.Position;
            s.Update(3600);
            ship.Step(default, 0.02f, 0, 1, s);
            Assert.AreEqual(0, (ship.Position - p).Magnitude, 1);
        }

        [Test]
        public void Stop_DuringApproach_StopsInPlace()
        {
            var s = TestData.System;
            s.Update(0);
            var earth = s.Find("earth");
            var ship = NewShip(earth.Position + new Vec3d(0, 0, 3e8));
            ship.ToggleApproach(s.Find("mars"), null);
            for (var i = 0; i < 100; i++)
                ship.Step(default, 0.02f, 1, 50, s);
            Assert.Greater(ship.Speed, 0);
            ship.Step(new ShipInput { Stop = true }, 0.02f, 0.02, 1, s);
            for (var i = 0; i < 10; i++)
                ship.Step(default, 0.02f, 0.02, 1, s);
            Assert.AreEqual(AutopilotMode.None, ship.Autopilot);
            Assert.AreEqual(0, ship.Speed);
            Assert.IsNull(ship.FollowBody);
        }

        [Test]
        public void Follow_AtMaxWarp_SpinRateStaysSteady_WhileApproachingAndAfter()
        {
            // 최고 배속에서 T: 가는 동안 배속이 지구 자전 상한 아래로 떨어지지 않고 (자전이 멈춘 듯 보이지 않게),
            // 붙은 뒤에도 그 상한을 넘지 않는다 (1초에 수백 바퀴 돌지 않게).
            var s = TestData.System;
            s.Update(0);
            var earth = s.Find("earth");
            var spinCap = NavigationTuning.SpinWarpCap(earth.Rotation.Period);
            Assert.Greater(spinCap, 15000);
            Assert.Less(spinCap, 30000);
            var ship = NewShip(earth.Position + new Vec3d(0.02 * Units.AU, 0, 0));
            const double maxWarp = 365.25 * 86400 / 60;
            const double dt = 1.0 / 60;
            double t = 0;
            ship.Step(default, (float)dt, 0, maxWarp, s);
            Assert.IsTrue(ship.Follow(earth));
            var realSeconds = 0.0;
            for (var i = 0; i < 60 * 60 && ship.Autopilot != AutopilotMode.None; i++)
            {
                var eff = System.Math.Min(maxWarp, ship.WarpCap);
                Assert.GreaterOrEqual(eff, spinCap * 0.999, "가는 동안 배속이 자전 상한 아래로 떨어지지 않는다");
                t += dt * eff;
                s.Update(t);
                ship.Step(default, (float)dt, dt * eff, maxWarp, s);
                realSeconds += dt;
            }
            Assert.AreEqual(AutopilotMode.None, ship.Autopilot, "도착");
            Assert.Less(realSeconds, 30);
            Assert.AreEqual(earth, ship.Frame);
            t = RunWarp(ship, default, 2, maxWarp, s, t);
            Assert.AreEqual(spinCap, ship.WarpCap, 1e-6, "붙은 뒤 배속 = 자전 상한 (×52만이 아니다)");
            Assert.AreEqual(earth, ship.Frame);
        }

        [Test]
        public void Follow_FromNearby_AtMaxWarp_StillTakesAboutThreeSeconds()
        {
            var s = TestData.System;
            s.Update(0);
            var earth = s.Find("earth");
            var ship = NewShip(earth.Position + new Vec3d(5 * earth.Radius, 0, 0));
            const double maxWarp = 365.25 * 86400 / 60;
            const double dt = 1.0 / 60;
            ship.Step(default, (float)dt, 0, maxWarp, s);
            Assert.IsTrue(ship.Follow(earth));
            double t = 0, real = 0;
            for (var i = 0; i < 60 * 20 && ship.Autopilot != AutopilotMode.None; i++)
            {
                var eff = System.Math.Min(maxWarp, ship.WarpCap);
                t += dt * eff;
                s.Update(t);
                ship.Step(default, (float)dt, dt * eff, maxWarp, s);
                real += dt;
            }
            Assert.AreEqual(AutopilotMode.None, ship.Autopilot);
            Assert.Greater(real, 2.0, "가까워도 순간이동하지 않고 몇 초 걸려 간다");
            Assert.Less(real, 6.0);
        }

        [Test]
        public void Follow_DuringOrbit_SwitchesImmediately()
        {
            var s = TestData.System;
            s.Update(0);
            var earth = s.Find("earth");
            var moon = s.Find("sat_301");
            var ship = NewShip(earth.Position + new Vec3d(4 * earth.Radius, 0, 0));
            ship.StartOrbitAt(earth);
            ship.Step(default, 0.02f, 60, 60, s);
            // 선회 중 같은 천체에 T: 선회를 멈추고 그 자리에서 따라간다
            Assert.IsFalse(ship.Follow(earth));
            Assert.IsFalse(ship.Orbiting);
            Assert.AreEqual(AutopilotMode.None, ship.Autopilot);
            Assert.AreEqual(earth, ship.FollowBody);
            Assert.AreEqual(earth, ship.Frame);
            // 다시 선회 → 다른 천체(달)에 T: 바로 달로 간다
            ship.ToggleOrbit(earth);
            Assert.IsTrue(ship.Follow(moon));
            Assert.AreEqual(AutopilotMode.Approach, ship.Autopilot);
            Assert.AreEqual(moon, ship.Target);
            Assert.AreEqual(moon, ship.FollowBody);
            for (var i = 0; i < 20000 && ship.Autopilot != AutopilotMode.None; i++)
                ship.Step(default, 0.02f, 50, 50, s);
            Assert.AreEqual(AutopilotMode.None, ship.Autopilot);
            Assert.AreEqual(moon, ship.FollowBody, "도착 뒤 계속 따라간다");
        }

        [Test]
        public void Follow_DuringApproachElsewhere_SwitchesImmediately()
        {
            var s = TestData.System;
            s.Update(0);
            var earth = s.Find("earth");
            var ship = NewShip(earth.Position + new Vec3d(0, 0, 3e8));
            ship.ToggleApproach(s.Find("mars"), null);
            ship.Step(default, 0.02f, 1, 1, s);
            ship.Follow(earth);
            Assert.AreEqual(AutopilotMode.Approach, ship.Autopilot);
            Assert.AreEqual(earth, ship.Target);
            Assert.AreEqual(earth, ship.FollowBody);
            // T를 다시: 끄고, 가던 것도 멈춘다
            ship.Unfollow();
            Assert.IsNull(ship.FollowBody);
            Assert.AreEqual(AutopilotMode.None, ship.Autopilot);
        }

        [Test]
        public void ApproachAndOrbit_NewTarget_Retargets_SameTarget_Cancels()
        {
            var s = TestData.System;
            s.Update(0);
            var mars = s.Find("mars");
            var jupiter = s.Find("jupiter");
            var ship = NewShip();
            ship.ToggleApproach(mars, null);
            ship.ToggleApproach(jupiter, null);
            Assert.AreEqual(AutopilotMode.Approach, ship.Autopilot);
            Assert.AreEqual(jupiter, ship.Target);
            ship.ToggleApproach(jupiter, null);
            Assert.AreEqual(AutopilotMode.None, ship.Autopilot);
            ship.ToggleOrbit(mars);
            ship.ToggleOrbit(jupiter);
            Assert.AreEqual(AutopilotMode.Orbit, ship.Autopilot);
            Assert.AreEqual(jupiter, ship.Target);
            ship.ToggleApproach(mars, null);
            Assert.AreEqual(AutopilotMode.Approach, ship.Autopilot, "G 중 F는 바로 바뀐다");
            ship.ToggleOrbit(jupiter);
            Assert.AreEqual(AutopilotMode.Orbit, ship.Autopilot, "F 중 G는 바로 바뀐다");
            ship.ToggleOrbit(jupiter);
            Assert.AreEqual(AutopilotMode.None, ship.Autopilot);
        }

        [Test]
        public void ManualKey_CancelsAutopilot()
        {
            var s = TestData.System;
            s.Update(0);
            var ship = NewShip();
            ship.ToggleApproach(s.Find("jupiter"), null);
            ship.Step(new ShipInput { Yaw = 1 }, 0.02f, 0.02, 1, s);
            Assert.AreEqual(AutopilotMode.None, ship.Autopilot);
        }

        [Test]
        public void Follow_MovesWithBody()
        {
            var s = TestData.System;
            s.Update(0);
            var earth = s.Find("earth");
            var ship = NewShip(earth.Position + new Vec3d(3 * earth.Radius, 0, 0));
            ship.ToggleFollow(earth);
            s.Update(3600);
            ship.Step(default, 0.02f, 0, 1, s);
            Assert.AreEqual(3 * earth.Radius, (ship.Position - earth.Position).Magnitude, 1);
        }
    }
}
