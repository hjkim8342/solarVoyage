using NUnit.Framework;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Math;
using SolarVoyage.Core.Time;

namespace SolarVoyage.Tests
{
    /// <summary>궤도 계산이 알려진 값과 맞는지.</summary>
    public class EphemerisTests
    {
        private static double EclipticLongitudeDeg(Vec3d p)
        {
            var l = System.Math.Atan2(p.z, p.x) * Units.RadToDeg;
            return l < 0 ? l + 360 : l;
        }

        [Test]
        public void Kepler_SolvesHighEccentricity()
        {
            foreach (var e in new[] { 0.0, 0.2, 0.9, 0.99 })
            foreach (var m in new[] { -3.0, -1.0, 0.1, 2.5 })
            {
                var E = Kepler.SolveEccentricAnomaly(m, e);
                Assert.AreEqual(Kepler.WrapPi(m), E - e * System.Math.Sin(E), 1e-10, $"e={e} M={m}");
            }
        }

        [Test]
        public void Earth_AtJ2000_LongitudeAndDistance()
        {
            var s = TestData.System;
            s.Update(0);
            var earth = s.Find("earth");
            // 2000-01-01 12:00 TT: 지구 일심 황경 약 100.4°, 거리 약 0.9833 AU
            Assert.AreEqual(100.4, EclipticLongitudeDeg(earth.Position), 0.5);
            Assert.AreEqual(0.9833, earth.Position.Magnitude / Units.AU, 0.002);
            Assert.Less(System.Math.Abs(earth.Position.y), 0.001 * Units.AU, "지구는 황도면 위");
        }

        [Test]
        public void Planets_SemiMajorAxesAndPeriods()
        {
            var s = TestData.System;
            Assert.AreEqual(5.2, s.Find("jupiter").Orbit.SemiMajorAxis / Units.AU, 0.01);
            Assert.AreEqual(11.86, s.Find("jupiter").Orbit.Period / Units.Year, 0.02);
            Assert.AreEqual(164.8, s.Find("neptune").Orbit.Period / Units.Year, 0.5);
        }

        [Test]
        public void Moon_DistanceFromEarth_InRange()
        {
            var s = TestData.System;
            var moon = s.Bodies.Find(b => b.English == "Moon");
            Assert.IsNotNull(moon);
            for (var day = 0; day < 60; day += 3)
            {
                s.Update(day * Units.Day);
                var d = (moon.Position - s.Find("earth").Position).Magnitude / 1000;
                Assert.That(d, Is.InRange(355_000, 408_000), $"day {day}");
            }
        }

        [Test]
        public void GalileanMoons_OrbitJupiter_NearEquator()
        {
            var s = TestData.System;
            s.Update(0);
            var jup = s.Find("jupiter");
            var pole = Vec3d.From(jup.Orientation * UnityEngine.Vector3.up);
            foreach (var name in new[] { "Io", "Europa", "Ganymede", "Callisto" })
            {
                var m = s.Bodies.Find(b => b.English == name);
                var rel = m.Position - jup.Position;
                var lat = System.Math.Asin(Vec3d.Dot(rel.Normalized, pole)) * Units.RadToDeg;
                Assert.Less(System.Math.Abs(lat), 1.0, name + " 적도면에서 벗어남");
                Assert.AreEqual(m.Orbit.SemiMajorAxis, rel.Magnitude, m.Orbit.SemiMajorAxis * 0.02, name);
            }
        }

        [Test]
        public void SaturnRingPlane_TiltedAbout27Degrees()
        {
            var s = TestData.System;
            s.Update(0);
            var pole = Vec3d.From(s.Find("saturn").Orientation * UnityEngine.Vector3.up);
            // 토성 자전축은 공전면에 대해 26.7°, 황도에 대해서는 약 28°
            var tilt = System.Math.Acos(pole.y) * Units.RadToDeg;
            Assert.AreEqual(28, tilt, 1.5);
        }

        [Test]
        public void Tree_Counts()
        {
            var s = TestData.System;
            Assert.AreEqual(8, s.Planets.Count);
            Assert.Greater(s.Bodies.FindAll(b => b.Kind == BodyKind.Moon).Count, 400);
            Assert.AreEqual("Pluto", s.Bodies.Find(b => b.English == "Charon")?.Parent?.English, "카론은 명왕성 위성");
            Assert.IsTrue(s.KuiperBelt.Notable.Exists(b => b.English == "Pluto"));
            Assert.IsTrue(s.MainBelt.Notable.Exists(b => b.English == "Ceres"));
        }

        [Test]
        public void Calendar_RoundTrip()
        {
            GameClock.ToCalendar(Units.J2000Jd, out var y, out var m, out var d, out var h, out _, out _);
            Assert.AreEqual((2000L, 1, 1, 12), (y, m, d, h));
            GameClock.ToCalendar(2461374.5, out y, out m, out d, out _, out _, out _); // 2026-11-30
            Assert.AreEqual((2026L, 11, 30), (y, m, d));
            var c = new GameClock(0);
            Assert.AreEqual("2000년 1월 1일 12:00", c.Format());
        }

        [Test]
        public void BodyFacts_MatchReferenceValues()
        {
            var s = TestData.System;
            var t = 0.0;
            s.Update(t);
            // 자전축 기울기 (NASA 팩트 시트, 도)
            Assert.AreEqual(23.44, BodyFacts.AxialTilt(s.Find("earth"), t).Value, 0.3);
            Assert.AreEqual(3.13, BodyFacts.AxialTilt(s.Find("jupiter"), t).Value, 0.3);
            Assert.AreEqual(25.19, BodyFacts.AxialTilt(s.Find("mars"), t).Value, 0.5);
            Assert.AreEqual(177.4, BodyFacts.AxialTilt(s.Find("venus"), t).Value, 0.5);
            Assert.AreEqual(97.8, BodyFacts.AxialTilt(s.Find("uranus"), t).Value, 0.5);
            Assert.AreEqual(6.7, BodyFacts.AxialTilt(s.Find("sat_301"), t).Value, 0.5, "달: 공전면 기준");
            Assert.AreEqual(7.25, BodyFacts.AxialTilt(s.Find("sun"), t).Value, 0.3, "태양: 황도면 기준");
            // 이심률
            Assert.AreEqual(0.0167, BodyFacts.Eccentricity(s.Find("earth"), t).Value, 0.003);
            Assert.AreEqual(0.0934, BodyFacts.Eccentricity(s.Find("mars"), t).Value, 0.003);
            // 질량 · 밀도 · 중력 · 탈출 속도 (지구)
            var e = s.Find("earth");
            Assert.AreEqual(5.97e24, BodyFacts.Mass(e), 0.01e24);
            Assert.AreEqual(5.51, BodyFacts.Density(e), 0.03);
            Assert.AreEqual(9.8, BodyFacts.SurfaceGravity(e), 0.05);
            Assert.AreEqual(11.19e3, BodyFacts.EscapeSpeed(e), 30);
            Assert.AreEqual("1.90×10²⁷", BodyFacts.Sci(1.898e27));
        }

        [Test]
        public void MinorCatalog_NamedOnly_Materializes()
        {
            var dir = System.IO.Path.Combine(UnityEngine.Application.streamingAssetsPath, "data");
            var cat = MinorCatalog.Load(System.IO.Path.Combine(dir, "minor_catalog.bin"));
            Assert.Greater(cat.Count, 20000, "이름 있는 소천체 2만 개 이상");
            var sys = SolarSystem.Build(System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "satellites.json")),
                System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "minor_named.json")));
            sys.Update(0);
            int ceres = -1, nysa = -1;
            for (var i = 0; i < cat.Count; i++)
            {
                if (cat.Number(i) == 1) ceres = i;
                if (cat.Number(i) == 44) nysa = i;
            }
            Assert.AreEqual("Ceres", cat.Name(ceres));
            // 이미 있는 천체(세레스)는 그대로 돌려준다
            Assert.AreSame(sys.Find("mp_1"), sys.Materialize(cat, ceres));
            // 새 천체: 이름, 궤도, 크기 추정
            var n = sys.Materialize(cat, nysa);
            Assert.AreEqual("Nysa", n.Name);
            Assert.IsTrue(n.SizeEstimated && n.MassEstimated);
            Assert.AreEqual(2.42, n.Orbit.SemiMajorAxis / Units.AU, 0.02);
            Assert.AreEqual(n.Orbit.SemiMajorAxis, (n.Position - sys.Sun.Position).Magnitude, n.Orbit.SemiMajorAxis * 0.3);
            Assert.AreSame(n, sys.Materialize(cat, nysa), "두 번 넣지 않는다");
            // H로 지름 추정: 세레스(H 3.3)면 수백 km
            Assert.That(MinorCatalog.DiameterFromH(cat.H(ceres)), Is.InRange(600, 1200));
        }
        [Test]
        public void MinorClasses_FollowJplOrbitClasses()
        {
            var dir = System.IO.Path.Combine(UnityEngine.Application.streamingAssetsPath, "data");
            var cat = MinorCatalog.Load(System.IO.Path.Combine(dir, "minor_catalog.bin"));
            var byName = new System.Collections.Generic.Dictionary<string, int>();
            for (var i = 0; i < cat.Count; i++)
                byName[cat.Name(i)] = i;
            void Is(string name, MinorClass c) => Assert.AreEqual(c, cat.Class(byName[name]), name);
            Is("Eros", MinorClass.NearEarth);
            Is("Bennu", MinorClass.NearEarth);
            Is("Ceres", MinorClass.MainBelt);
            Is("Vesta", MinorClass.MainBelt);
            Is("Hungaria", MinorClass.MainBelt); // 소행성대 안쪽 (JPL IMB)
            Is("Cybele", MinorClass.MainBelt);   // 소행성대 바깥 (JPL OMB)
            Is("Hektor", MinorClass.JupiterTrojan);
            Is("Chiron", MinorClass.Centaur);
            Is("Pluto", MinorClass.KuiperBelt);
            Is("Arrokoth", MinorClass.KuiperBelt);
            Is("Sedna", MinorClass.ScatteredDisk);
            Is("Eris", MinorClass.ScatteredDisk);
        }

        [Test]
        public void CometCatalog_Halley_AtAphelionIn2023()
        {
            var dir = System.IO.Path.Combine(UnityEngine.Application.streamingAssetsPath, "data");
            var com = CometCatalog.Load(System.IO.Path.Combine(dir, "comet_catalog.bin"));
            Assert.Greater(com.Count, 1500);
            Assert.AreEqual(1, com.Number(0));
            Assert.AreEqual("핼리 혜성", com.Name(0));
            Assert.AreEqual("1P/Halley", com.Designation(0));
            var sys = SolarSystem.Build(System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "satellites.json")),
                System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "minor_named.json")));
            // 2023-12-09 원일점: 태양에서 약 35 AU
            var t = (2460288.5 - Units.J2000Jd) * Units.Day;
            sys.Update(t);
            var h = sys.MaterializeComet(com, 0);
            Assert.AreEqual(BodyKind.Comet, h.Kind);
            Assert.AreEqual(5500, h.Radius, 100, "핼리 핵 지름 11 km (측정값)");
            Assert.IsFalse(h.SizeEstimated);
            Assert.That((h.Position - sys.Sun.Position).Magnitude / Units.AU, Is.InRange(34.0, 35.5));
            Assert.AreEqual(75.9, h.Orbit.Period / (365.25 * Units.Day), 0.5);
            Assert.AreSame(h, sys.MaterializeComet(com, 0));
            for (var i = 0; i < com.Count; i++)
                Assert.Less(com.Eccentricity(i), 1, "닫힌 궤도만");
        }
    }
}
