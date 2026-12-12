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
                ship.Step(input, (float)dt, dt, system);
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
            ship.Step(new ShipInput { Stop = true }, 0.02f, 0.02, null);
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
        public void Throttle_IsThrust_NoSpeedCap_ZeroCoasts()
        {
            var ship = NewShip(new Vec3d(30 * Units.AU, 0, 0));
            Run(ship, new ShipInput { ThrottleUp = true }, FlightTuning.ThrottleChangeSeconds + 0.1);
            // 100% 추력으로 게임 2시간: 3g × 7200초 ≈ 212 km/s (예전 상한 192 km/s를 넘는다)
            Run(ship, default, 7200, null, 10);
            Assert.Greater(ship.Speed, 200_000);
            // 스로틀 0: 엔진을 끄면 그 속도로 관성 비행
            Run(ship, new ShipInput { ThrottleDown = true }, FlightTuning.ThrottleChangeSeconds + 1);
            Assert.AreEqual(0f, ship.Throttle, "0에서 멈춘다 (계속 눌러도 후진으로 넘어가지 않음)");
            ship.Step(default, 0.02f, 0.02, null);
            var v = ship.Speed;
            Run(ship, default, 3600, null, 10);
            Assert.AreEqual(v, ship.Speed, 1e-6);
            // 떼고 다시 누르면 후진 추력
            Run(ship, new ShipInput { ThrottleDown = true }, 1.0);
            Assert.Less(ship.Throttle, 0f);
        }

        [Test]
        public void PresentDay_CapsAt192kms_NoBoost_StopsAt3g()
        {
            var ship = NewShip(new Vec3d(30 * Units.AU, 0, 0));
            ship.SetPropulsion(Propulsion.PresentDay);
            // 부스트가 없다
            Run(ship, new ShipInput { Boost = true }, 5);
            Assert.AreEqual(0, ship.Speed, 1e-9);
            Assert.IsFalse(ship.Boosting);
            // 스로틀 100%로 오래 밀어도 192 km/s
            Run(ship, new ShipInput { ThrottleUp = true }, FlightTuning.ThrottleChangeSeconds + 0.1);
            Run(ship, default, 20000, null, 10);
            Assert.AreEqual(FlightTuning.PresentDayMaxSpeed, ship.Speed, 1);
            // X: 3g로 선다 (192 km/s → 약 6,500초)
            ship.Step(new ShipInput { Stop = true }, 0.02f, 0.02, null);
            Run(ship, default, 3000, null, 10);
            Assert.Greater(ship.Speed, 0);
            Run(ship, default, 4000, null, 10);
            Assert.AreEqual(0, ship.Speed, 1e-6);
        }

        [Test]
        public void PresentDay_SwitchWhileFaster_SlowsToLimit_ApproachCapped()
        {
            var ship = NewShip(new Vec3d(30 * Units.AU, 0, 0));
            Run(ship, new ShipInput { Boost = true }, 10);
            Assert.AreEqual(FlightTuning.MaxSpeed, ship.Speed, 1);
            ship.SetPropulsion(Propulsion.PresentDay);
            Run(ship, default, 11);
            Assert.AreEqual(FlightTuning.PresentDayMaxSpeed, ship.Speed, 1, "성간 추진으로 192 km/s까지 줄인다");

            var s = TestData.System;
            s.Update(0);
            var ship2 = NewShip();
            ship2.SetPropulsion(Propulsion.PresentDay);
            ship2.ToggleApproach(s.Find("neptune"), null);
            var peak = 0.0;
            for (var i = 0; i < 5000; i++)
            {
                ship2.Step(new ShipInput { Boost = true }, 0.02f, 600, s);
                peak = System.Math.Max(peak, ship2.Speed);
            }
            Assert.AreEqual(AutopilotMode.Approach, ship2.Autopilot, "Shift를 눌러도 자동 이동이 풀리지 않는다");
            Assert.AreEqual(FlightTuning.PresentDayMaxSpeed, peak, 1, "자동 이동도 192 km/s까지");
        }

        [Test]
        public void Propulsion_BackToInterstellar_DuringApproach_CruisesAboveLimitAgain()
        {
            var s = TestData.System;
            s.Update(0);
            var ship = NewShip();
            ship.ToggleApproach(s.Find("neptune"), null);
            const double maxWarp = 365.25 * 86400 / 60;
            ship.Step(default, 1f / 60, maxWarp / 60, s);
            ship.SetPropulsion(Propulsion.PresentDay);
            ship.Step(default, 1f / 60, maxWarp / 60, s);
            Assert.AreEqual(FlightTuning.PresentDayMaxSpeed, ship.Speed, 1);
            ship.SetPropulsion(Propulsion.Interstellar);
            for (var i = 0; i < 10; i++)
                ship.Step(default, 1f / 60, maxWarp / 60, s);
            Assert.AreEqual(AutopilotMode.Approach, ship.Autopilot);
            Assert.Greater(ship.Speed, 10 * FlightTuning.PresentDayMaxSpeed, "B를 두 번 눌러 돌아오면 다시 3g로 가속한다 (192 km/s에 묶이지 않음)");
        }

        [Test]
        public void Approach_LongTrip_AcceleratesHalfwayThenBrakes()
        {
            var s = TestData.System;
            s.Update(0);
            var neptune = s.Find("neptune");
            var ship = NewShip();
            ship.ToggleApproach(neptune, null);
            var d = (neptune.Position - ship.Position).Magnitude;
            var t = 0.0;
            var peak = 0.0;
            float throttleUp = 0, throttleDown = 0;
            for (var i = 0; i < 200000 && ship.Autopilot != AutopilotMode.None; i++)
            {
                t += 60;
                s.Update(t);
                var before = ship.Speed;
                ship.Step(default, 0.02f, 60, s);
                peak = System.Math.Max(peak, ship.Speed);
                if (ship.Autopilot != AutopilotMode.None && i == 10) throttleUp = ship.Throttle;
                if (ship.Autopilot != AutopilotMode.None && ship.Speed < before && ship.Speed > peak * 0.5) throttleDown = ship.Throttle;
            }
            Assert.AreEqual(AutopilotMode.None, ship.Autopilot, "도착");
            Assert.AreEqual(1f, throttleUp, 1e-3, "가속하는 동안 스로틀 100%");
            Assert.AreEqual(-1f, throttleDown, 1e-3, "감속하는 동안 스로틀 −100%");
            Assert.AreEqual(0f, ship.Throttle, "도착하면 0");
            // 3g로 절반 가속 · 절반 감속: 시간 ≈ 2√(d/a), 최고 속도 ≈ √(a·d)
            var a = FlightTuning.ThrottleAccel;
            Assert.AreEqual(2 * System.Math.Sqrt(d / a), t, 0.1 * t);
            Assert.AreEqual(System.Math.Sqrt(a * d), peak, 0.1 * peak);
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
                ship.Step(default, 0.02f, 1.0, s);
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
                ship.Step(default, 0.02f, 0.02, s);
            Assert.AreEqual(3 * Units.G0 * 10, ship.Speed, 2.0);
            // 속도 상한은 없다: 가는 길 절반까지 3g로 계속 빨라진다 (2만 초면 약 590 km/s)
            for (var i = 0; i < 2000; i++)
                ship.Step(default, 0.02f, 10, s);
            Assert.AreEqual(AutopilotMode.Approach, ship.Autopilot);
            Assert.AreEqual(3 * Units.G0 * 20010, ship.Speed, 3 * Units.G0 * 200);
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
                ship.Step(new ShipInput { Boost = true }, 0.02f, 0.02, s);
            Assert.AreEqual(AutopilotMode.Approach, ship.Autopilot, "Shift는 자동 이동을 풀지 않는다");
            Assert.AreEqual(FlightTuning.MaxSpeed / 2, ship.Speed, FlightTuning.MaxSpeed * 0.01);
            // 떼면 그 속도로 순항하다가 도착 전에 멈춘다
            var held = ship.Speed;
            ship.Step(default, 0.02f, 0.02, s);
            Assert.AreEqual(held, ship.Speed, held * 1e-3);
            for (var i = 0; i < 200000 && ship.Autopilot != AutopilotMode.None; i++)
                ship.Step(default, 0.02f, 1.0, s);
            Assert.AreEqual(AutopilotMode.None, ship.Autopilot);
            Assert.AreEqual(0, ship.Speed);
            Assert.AreEqual(ShipFlight.StopDistance(jupiter), (ship.Position - jupiter.Position).Magnitude, 1e5);
        }

        [Test]
        public void Approach_ShortTrip_TakesAtLeastThreeGameSeconds()
        {
            var s = TestData.System;
            s.Update(0);
            var moon = s.Bodies.Find(b => b.English == "Moon");
            var ship = NewShip(moon.Position + new Vec3d(0, 0, ShipFlight.StopDistance(moon) + 1_000_000));
            ship.ToggleApproach(moon, null);
            // 아주 짧은 거리도 게임 시간으로 최소 3초 (배속 ×1이면 현실 3초). 배속을 올리면 그만큼 빨리 끝난다.
            var t = 0.0;
            while (ship.Autopilot != AutopilotMode.None && t < 2000)
            {
                ship.Step(default, 0.02f, 0.02, s);
                t += 0.02;
            }
            Assert.AreEqual(AutopilotMode.None, ship.Autopilot, "도착");
            Assert.GreaterOrEqual(t, NavigationTuning.MinTripSeconds - 0.05);
            // 1000 km를 3g로 가속 · 감속: 2√(d/a) ≈ 369초
            Assert.AreEqual(ShipFlight.TripTime(1_000_000, FlightTuning.ThrottleAccel, FlightTuning.MaxSpeed), t, 15);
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
                ship.Step(default, 0.02f, 1, s);
            }
            Assert.IsTrue(ship.Orbiting);
            for (var i = 0; i < 200; i++)
            {
                t += 60;
                s.Update(t);
                ship.Step(default, 0.02f, 60, s);
                Assert.AreEqual(ship.OrbitRadius, (ship.Position - mars.Position).Magnitude, 1.0);
            }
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
                ship.Step(new ShipInput { Boost = i < 500 }, 0.02f, 0.02, s);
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
                ship.Step(default, 0.02f, 1.0, s);
                minDist = System.Math.Min(minDist, (ship.Position - jupiter.Position).Magnitude);
            }
            Assert.AreEqual(AutopilotMode.None, ship.Autopilot, "도착");
            Assert.AreEqual(ShipFlight.StopDistance(io), (ship.Position - io.Position).Magnitude, 10);
            Assert.Greater(minDist, 2.9 * jupiter.Radius, "목성 선회 거리 바깥으로 돌아감");
        }

        /// <summary>GameRoot처럼: 게임 시간 = 현실 시간 × 배속 (상한 없음).</summary>
        private static double RunWarp(ShipFlight ship, ShipInput input, double realSeconds, double warp, SolarSystem s, double t0)
        {
            const double dt = 1.0 / 60;
            var t = t0;
            for (double r = 0; r < realSeconds - 1e-9; r += dt)
            {
                var gameDt = dt * warp;
                t += gameDt;
                s.Update(t);
                ship.Step(input, (float)dt, gameDt, s);
            }
            return t;
        }

        [Test]
        public void BoostFromOrbit_AtMaxWarp_FollowsWarp_StaysInsideBoundary()
        {
            // 배속을 그대로 따른다: 최고 배속이면 첫 프레임(게임 2시간 반)에 이미 광속의 99%. 그래도 100 AU 밖으로는 못 나간다.
            var s = TestData.System;
            s.Update(0);
            var earth = s.Find("earth");
            var ship = NewShip(earth.Position + new Vec3d(4 * earth.Radius, 0, 0));
            ship.StartOrbitAt(earth);
            const double maxWarp = 365.25 * 86400 / 60; // 현실 1분 = 게임 1년
            var t = RunWarp(ship, default, 1, maxWarp, s, 0);
            Assert.IsTrue(ship.Orbiting);
            t = RunWarp(ship, new ShipInput { Boost = true }, 1.0 / 60, maxWarp, s, t);
            Assert.IsFalse(ship.Orbiting);
            Assert.AreEqual(FlightTuning.MaxSpeed, ship.Speed, 1, "한 프레임(게임 2시간 반)이면 10초 가속은 이미 끝");
            RunWarp(ship, new ShipInput { Boost = true }, 1, maxWarp, s, t);
            Assert.LessOrEqual(ship.Position.Magnitude, WorldTuning.BoundaryRadius * 1.0001, "100 AU 밖으로는 못 나간다");
        }

        [Test]
        public void Boost_TakesTenGameSeconds_AtAnyWarp()
        {
            var s = TestData.System;
            s.Update(0);
            var a = NewShip(new Vec3d(30 * Units.AU, 0, 0));
            RunWarp(a, new ShipInput { Boost = true }, 5, 1, s, 0);
            Assert.AreEqual(FlightTuning.MaxSpeed / 2, a.Speed, FlightTuning.MaxSpeed * 0.02, "×1: 현실 5초 = 게임 5초 → 절반");
            var b = NewShip(new Vec3d(30 * Units.AU, 0, 0));
            RunWarp(b, new ShipInput { Boost = true }, 0.5, 10, s, 0);
            Assert.AreEqual(FlightTuning.MaxSpeed / 2, b.Speed, FlightTuning.MaxSpeed * 0.02, "×10: 현실 0.5초 = 게임 5초 → 절반");
        }

        [Test]
        public void Stop_TakesTenGameSeconds()
        {
            var s = TestData.System;
            s.Update(0);
            var ship = NewShip(new Vec3d(30 * Units.AU, 0, 0));
            var t = RunWarp(ship, new ShipInput { Boost = true }, 11, 1, s, 0);
            Assert.AreEqual(FlightTuning.MaxSpeed, ship.Speed, 1);
            ship.Step(new ShipInput { Stop = true }, 0, 0, s);
            RunWarp(ship, default, 0.5, 10, s, t);
            Assert.AreEqual(FlightTuning.MaxSpeed / 2, ship.Speed, FlightTuning.MaxSpeed * 0.02);
        }

        [Test]
        public void MovingBody_PushesShipOutToOrbitDistance()
        {
            var s = TestData.System;
            s.Update(0);
            var moon = s.Find("sat_301");
            // 달이 덮쳐서 반지름 2배 거리에 들어온 상황
            var ship = NewShip(moon.Position + new Vec3d(2 * moon.Radius, 0, 0));
            ship.Step(default, 0.02f, 0, s);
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
                ship.Step(default, 0.02f, 1, s);
            Assert.AreEqual(AutopilotMode.None, ship.Autopilot);
            var dm = (ship.Position - mars.Position).Magnitude;
            Assert.Less(dm, ShipFlight.AvoidRadius(mars), "포보스 곁은 화성 3R 안");
            s.Update(100);
            ship.Step(default, 0.02f, 100, s);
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
            ship.Step(default, 0.02f, 60, s);
            Assert.IsTrue(ship.Orbiting);
            ship.Step(new ShipInput { Stop = true }, 0.02f, 0.02, s);
            Assert.IsFalse(ship.Orbiting);
            Assert.AreEqual(AutopilotMode.None, ship.Autopilot);
            Assert.AreEqual(0, ship.Speed);
            Assert.IsNull(ship.FollowBody, "따라가지 않는다");
            Assert.IsNull(ship.Frame);
            var p = ship.Position;
            s.Update(3600);
            ship.Step(default, 0.02f, 0, s);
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
            ship.Step(new ShipInput { Stop = true }, 0.02f, 0.02, s);
            Assert.IsNull(ship.FollowBody);
            var p = ship.Position;
            s.Update(3600);
            ship.Step(default, 0.02f, 0, s);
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
                ship.Step(default, 0.02f, 1, s);
            Assert.Greater(ship.Speed, 0);
            ship.Step(new ShipInput { Stop = true }, 0.02f, 0.02, s);
            for (var i = 0; i < 10; i++)
                ship.Step(default, 0.02f, 0.02, s);
            Assert.AreEqual(AutopilotMode.None, ship.Autopilot);
            Assert.AreEqual(0, ship.Speed);
            Assert.IsNull(ship.FollowBody);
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
        public void SwitchingApproachAndOrbit_KeepsSpeed()
        {
            var s = TestData.System;
            s.Update(0);
            var ship = NewShip();
            var mars = s.Find("mars");
            var jupiter = s.Find("jupiter");
            void Boost()
            {
                for (var i = 0; i < 50; i++)
                    ship.Step(new ShipInput { Boost = true }, 0.02f, 0.02, s);
            }
            void AssertKeeps(System.Action command, string what)
            {
                Boost();
                var v = ship.Speed;
                Assert.Greater(v, 1e6);
                command();
                Assert.AreEqual(v, ship.Speed, v * 1e-9, what);
                ship.Step(default, 0.02f, 0.02, s);
                Assert.Greater(ship.Speed, v * 0.9, what + " (다음 단계)");
            }
            ship.ToggleApproach(jupiter, null);
            AssertKeeps(() => ship.ToggleOrbit(jupiter), "F → G");
            AssertKeeps(() => ship.ToggleApproach(jupiter, null), "G → F");
            AssertKeeps(() => ship.ToggleOrbit(mars), "F → 다른 천체 G");
            AssertKeeps(() => ship.ToggleOrbit(jupiter), "G → 다른 천체 G");
            AssertKeeps(() => ship.ToggleApproach(mars, null), "G → 다른 천체 F");

            // 가는 중에 같은 키를 다시 누르면 꺼지고 속도는 그대로
            AssertKeeps(() => ship.ToggleApproach(mars, null), "F 끄기");
            Assert.AreEqual(AutopilotMode.None, ship.Autopilot);
            ship.ToggleOrbit(jupiter);
            AssertKeeps(() => ship.ToggleOrbit(jupiter), "G 끄기");
            Assert.AreEqual(AutopilotMode.None, ship.Autopilot);

            // 선회 중에 G 끄기: 선회 속도 그대로 나아간다
            var leaver = NewShip();
            leaver.StartOrbitAt(jupiter);
            leaver.Step(default, 0.02f, 0.02, s);
            var v0 = leaver.Speed;
            leaver.ToggleOrbit(jupiter);
            Assert.IsFalse(leaver.Orbiting);
            leaver.Step(default, 0.02f, 0.02, s);
            Assert.AreEqual(v0, leaver.Speed, 1e-6);

            // 선회하던 중에 F: 선회 속도에서 이어서 가속한다
            var orbiter = NewShip();
            orbiter.StartOrbitAt(jupiter);
            orbiter.Step(default, 0.02f, 0.02, s);
            var vOrbit = orbiter.Speed;
            Assert.Greater(vOrbit, 1000);
            orbiter.ToggleApproach(mars, null);
            Assert.AreEqual(vOrbit, orbiter.Speed, 1e-6);
            orbiter.Step(default, 0.02f, 0.02, s);
            Assert.GreaterOrEqual(orbiter.Speed, vOrbit);
        }

        [Test]
        public void Sounds_EveryBodyHasAClip_AndFadesWithDistance()
        {
            var s = TestData.System;
            s.Update(0);
            foreach (var b in s.Bodies)
                Assert.IsNotNull(Resources.Load<AudioClip>("Audio/" + SoundTuning.ClipFor(b)), $"{b.Name}: {SoundTuning.ClipFor(b)}");
            var mars = s.Find("mars");
            Assert.AreEqual(1, SoundTuning.Nearness(mars, mars.Radius * 3), 1e-9);
            Assert.AreEqual(0, SoundTuning.Nearness(mars, mars.Radius * 50), 1e-9);
            Assert.Greater(SoundTuning.Nearness(mars, mars.Radius * 8), SoundTuning.Nearness(mars, mars.Radius * 20));
            Assert.AreEqual("body_rocky", SoundTuning.ClipFor(s.Find("sat_301")));
            Assert.AreEqual("body_rocky", SoundTuning.ClipFor(s.Find("mp_1")));
            Assert.AreEqual("body_ice", SoundTuning.ClipFor(s.Find("mp_134340")));
            Assert.AreEqual("body_ice", SoundTuning.ClipFor(s.Bodies.Find(b => b.English == "Europa")));
        }

        [Test]
        public void ManualKey_CancelsAutopilot()
        {
            var s = TestData.System;
            s.Update(0);
            var ship = NewShip();
            ship.ToggleApproach(s.Find("jupiter"), null);
            ship.Step(new ShipInput { Yaw = 1 }, 0.02f, 0.02, s);
            Assert.AreEqual(AutopilotMode.None, ship.Autopilot);
        }

        [Test]
        public void Roll_DuringApproachAndOrbit_KeepsAutopilot()
        {
            var s = TestData.System;
            s.Update(0);
            var ship = NewShip();
            var jupiter = s.Find("jupiter");
            ship.ToggleApproach(jupiter, null);
            var up0 = ship.Rotation * UnityEngine.Vector3.up;
            for (var i = 0; i < 100; i++)
                ship.Step(new ShipInput { Roll = 1 }, 0.02f, 0.02, s);
            Assert.AreEqual(AutopilotMode.Approach, ship.Autopilot, "Z/C 롤은 F를 풀지 않는다");
            Assert.Greater(UnityEngine.Vector3.Angle(up0, ship.Rotation * UnityEngine.Vector3.up), 10f, "롤은 된다");

            ship.StartOrbitAt(jupiter);
            ship.Step(default, 0.02f, 0.02, s);
            var fwd0 = ship.Rotation * UnityEngine.Vector3.forward;
            var orbitUp0 = ship.Rotation * UnityEngine.Vector3.up;
            for (var i = 0; i < 100; i++)
                ship.Step(new ShipInput { Roll = -1 }, 0.02f, 0.02, s);
            Assert.IsTrue(ship.Orbiting, "Z/C 롤은 선회를 풀지 않는다");
            Assert.Less(UnityEngine.Vector3.Angle(fwd0, ship.Rotation * UnityEngine.Vector3.forward), 1f, "기수는 그대로");
            Assert.Greater(UnityEngine.Vector3.Angle(orbitUp0, ship.Rotation * UnityEngine.Vector3.up), 10f, "선회 중에도 롤은 된다");
        }

        [Test]
        public void Boundary_CoversFarthestAphelion()
        {
            Assert.AreEqual(WorldTuning.BoundaryRadius, WorldTuning.BoundaryFor(50 * Units.AU));
            Assert.AreEqual(342_783 * Units.AU * 1.05, WorldTuning.BoundaryFor(342_783 * Units.AU), 1);
            var ship = NewShip(new Vec3d(150 * Units.AU, 0, 0));
            ship.BoundaryRadius = WorldTuning.BoundaryFor(1000 * Units.AU);
            ship.Step(default, 0.02f, 0.02, TestData.System);
            Assert.AreEqual(150 * Units.AU, ship.Position.Magnitude, 1, "100 AU 밖 천체도 갈 수 있다");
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
            ship.Step(default, 0.02f, 0, s);
            Assert.AreEqual(3 * earth.Radius, (ship.Position - earth.Position).Magnitude, 1);
        }
    }
}
