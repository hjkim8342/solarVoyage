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
            ship.ToggleApproach(moon, null);
            // 배속을 아무리 올려도 (자동 상한까지만 적용) 현실 시간으로 최소 3초는 걸린다.
            var t = 0.0;
            while (ship.Autopilot != AutopilotMode.None && t < 60)
            {
                var warp = System.Math.Min(1e6, ship.WarpCap);
                ship.Step(default, 0.02f, 0.02 * warp, warp, s);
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
            Assert.AreEqual(NavigationTuning.OrbitWarpCap, ship.WarpCap);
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

        [Test]
        public void Stop_InOrbit_HoldsPlaceWithBody()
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
            Assert.AreEqual(earth, ship.FollowBody);
            var rel = ship.Position - earth.Position;
            s.Update(86400);
            ship.Step(default, 0.02f, 0, 1, s);
            Assert.AreEqual(rel.Magnitude, (ship.Position - earth.Position).Magnitude, 1, "지구와 같이 움직인다");
        }

        [Test]
        public void Stop_DuringApproach_StopsNearNearestBody()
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
            Assert.AreEqual(earth, ship.FollowBody, "가장 가까운 천체(지구) 기준으로 선다");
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
