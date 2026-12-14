using NUnit.Framework;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Impact;
using SolarVoyage.Core.Math;
using SolarVoyage.Core.Time;

namespace SolarVoyage.Tests
{
    /// <summary>공격 · 충돌 계산 (09 문서).</summary>
    public class ImpactTests
    {
        private const double T0 = 8.5e8;
        private static readonly Vec3d Hit = new Vec3d(1, 0.4, 0.2).Normalized, View = new(0, 0.1, 1);

        private static SolarSystem NewSystem()
        {
            var s = TestData.LoadSystem();
            s.Update(T0);
            return s;
        }

        private static Impactor Make(SolarSystem s, string what) => what switch
        {
            "10km" => Impactor.Asteroid(10_000, RockKind.Rock),
            "500km" => Impactor.Asteroid(500_000, RockKind.Rock),
            "dwarf" => Impactor.RedDwarf(s.Sun),
            _ => Impactor.Copy(s.Find(what)),
        };

        // 09 문서 3번 표
        [TestCase("earth", "10km", 2, 2, 2)]
        [TestCase("earth", "500km", 3, 3, 3)]
        [TestCase("earth", "sat_301", 3, 4, 5)]
        [TestCase("earth", "mars", 4, 5, 5)]
        [TestCase("earth", "earth", 4, 5, 5)]
        [TestCase("sat_301", "10km", 2, 2, 2)]
        [TestCase("sat_301", "mp_1", 3, 4, 5)]
        [TestCase("jupiter", "10km", 1, 1, 2)]
        [TestCase("jupiter", "earth", 3, 3, 4)]
        [TestCase("jupiter", "saturn", 4, 5, 5)]
        [TestCase("jupiter", "jupiter", 4, 5, 5)]
        [TestCase("sun", "earth", 2, 3, 3)]
        [TestCase("sun", "jupiter", 3, 3, 4)]
        [TestCase("sun", "dwarf", 4, 5, 5)]
        [TestCase("sun", "sun", 4, 5, 5)]
        public void Grades_MatchPlan(string target, string what, int fall, int three, int ten)
        {
            var s = NewSystem();
            var b = s.Find(target);
            var w = Make(s, what);
            var v = ImpactMath.FallSpeed(b, w.Gm, w.Radius);
            var i = 0;
            foreach (var want in new[] { fall, three, ten })
            {
                var e = s.Impacts.Summon(b, w, v * new[] { 1, 3, 10 }[i++], Hit, View, T0);
                Assert.AreEqual(want, e.Grade, $"{v:0} m/s × {i}: {e.Ratio:E2}");
                s.Impacts.RestoreAll();
            }
        }

        [Test]
        public void Nuke_ScarsEarth_ButBreaksSmallAsteroids()
        {
            var s = NewSystem();
            var e = s.Impacts.Nuke(s.Find("earth"), Hit, new Vec3d(2e7, 0, 0), T0, 10);
            Assert.AreEqual(1, e.Grade);
            Assert.Less(e.CraterRadius, 2000);
            foreach (var id in new[] { "mp_101955", "mp_162173", "mp_25143" }) // 베누 · 류구 · 이토카와
                Assert.AreEqual(5, s.Impacts.Nuke(s.Find(id), Hit, new Vec3d(5000, 0, 0), T0, 10).Grade, id);
            Assert.Less(s.Impacts.Nuke(s.Find("mp_433"), Hit, new Vec3d(5e4, 0, 0), T0, 10).Grade, 5, "에로스 (17 km)는 부서지지 않는다");
        }

        [Test]
        public void Impactor_CannotBeBiggerThanTarget()
        {
            var s = NewSystem();
            Assert.IsFalse(Impactor.Copy(s.Find("earth")).Allowed(s.Find("mars")));
            Assert.IsTrue(Impactor.Copy(s.Find("earth")).Allowed(s.Find("earth")));
            Assert.IsFalse(Impactor.RedDwarf(s.Sun).Allowed(s.Find("jupiter")));
            Assert.Throws<System.ArgumentException>(() => s.Impacts.Summon(s.Find("mars"), Impactor.Copy(s.Find("earth")), 1e4, Hit, View, T0));
        }

        [Test]
        public void Paths_EndAtTheHitPoint_WithoutCrossingTheBody()
        {
            var s = NewSystem();
            var earth = s.Find("earth");
            foreach (var from in new[] { new Vec3d(2e7, 0, 0), new Vec3d(-2e7, 1e6, 0), new Vec3d(0, 0, 5e8) })
            {
                var e = s.Impacts.Nuke(earth, Hit, from, T0, 30);
                Assert.Less((e.MissileOffset(T0) - from).Magnitude, 1);
                Assert.Less((e.MissileOffset(e.Time) - e.Normal * earth.Radius).Magnitude, 1);
                for (var i = 0; i < 100; i++)
                    Assert.GreaterOrEqual(e.MissileOffset(T0 + 30 * i / 100.0).Magnitude, earth.Radius - 1);
            }
            var m = s.Impacts.Summon(earth, Impactor.Copy(s.Find("mars")), 3e4, Hit, View, T0);
            Assert.AreEqual(earth.Radius + m.Impactor.Radius, m.ImpactorOffset(m.Time).Magnitude, 1);
            Assert.AreEqual(ImpactSystem.SummonFlight * m.Speed, (m.ImpactorOffset(T0) - m.ImpactorOffset(m.Time)).Magnitude, 10);
            Assert.AreEqual(System.Math.Cos(40 * Units.DegToRad), -Vec3d.Dot(m.Incoming, m.Normal), 1e-6);
        }

        [Test]
        public void DestroyedPlanet_ReleasesMoons_AndRestoreBringsItBack()
        {
            var s = NewSystem();
            var earth = s.Find("earth");
            var moon = s.Find("sat_301");
            var e = s.Impacts.Summon(earth, Impactor.Copy(s.Find("mars")), 3e4, Hit, View, T0);
            var before = SolarSystem.AbsolutePosition(moon, e.Time - 1);
            var speed = SolarSystem.VelocityAt(moon, e.Time - 1);
            Assert.IsFalse(earth.Destroyed, "날아오는 중");
            s.Update(e.Time + 0.5);
            Assert.IsTrue(earth.Destroyed);
            Assert.Less((moon.Position - before - speed * 1.5).Magnitude, 10, "달은 끊김 없이 이어진다");
            s.Update(e.Time + 200 * Units.Day);
            var sunDistance = moon.Position.Magnitude / Units.AU;
            Assert.That(sunDistance, Is.InRange(0.9, 1.1), "태양 둘레를 돈다");
            Assert.Greater((moon.Position - earth.Position).Magnitude, 2e9, "지구 자리에서 멀어진다");
            s.Impacts.SetSuspended(true);
            Assert.IsFalse(earth.Destroyed, "재현 중에는 멀쩡하다");
            s.Impacts.SetSuspended(false);
            Assert.IsTrue(earth.Destroyed);
            s.Impacts.Restore(earth);
            Assert.IsFalse(earth.Destroyed);
            Assert.Less((moon.Position - earth.Position).Magnitude, 4.1e8);
        }

        [Test]
        public void Supernova_SendsPlanetsStraight_AndHurtsNearOnesMore()
        {
            var s = NewSystem();
            var w = Impactor.RedDwarf(s.Sun);
            var e = s.Impacts.Summon(s.Sun, w, ImpactMath.FallSpeed(s.Sun, w.Gm, w.Radius) * 3, Hit, View, T0);
            Assert.AreSame(e, s.Impacts.Nova);
            var v = ImpactSystem.ShellSpeed(e);
            TestContext.WriteLine($"껍질 {v / 1000:0} km/s, 지구까지 {Units.AU / v / Units.Day:0.0}일");
            ImpactEvent Shell(string id)
            {
                foreach (var x in s.Impacts.Events)
                    if (x.Cause == e && x.Target.Id == id)
                        return x;
                return null;
            }
            foreach (var id in new[] { "mercury", "venus", "earth", "jupiter", "neptune" })
                TestContext.WriteLine($"{id}: {Shell(id).Grade}등급 ({Shell(id).Ratio:E1})");
            Assert.Greater(Shell("mercury").Ratio, Shell("earth").Ratio);
            Assert.Greater(Shell("earth").Ratio, Shell("neptune").Ratio);
            var earth = s.Find("earth");
            var pass = Shell("earth").Time;
            Assert.AreEqual(SolarSystem.AbsolutePosition(earth, pass).Magnitude / v, pass - e.Time, 60);
            s.Update(pass);
            var p = earth.Position;
            var u = earth.Velocity;
            s.Update(pass + 100 * Units.Day);
            Assert.Less((earth.Position - p - u * (100 * Units.Day)).Magnitude, 1e6, "곧게 날아간다");
            Assert.Less((s.Find("sat_301").Position - earth.Position).Magnitude, 4.1e8, "달은 지구 둘레에 남는다");
            s.Impacts.RestoreAll();
            Assert.AreEqual(1, earth.Position.Magnitude / Units.AU, 0.02);
        }

        [Test]
        public void Flash_GrowsAtRealSpeed_ThenFades()
        {
            var s = NewSystem();
            var earth = s.Find("earth");
            var rock = Impactor.Asteroid(1e4, RockKind.Rock);
            foreach (var e in new[]
            {
                s.Impacts.Summon(earth, rock, 11_200, new Vec3d(1, 0, 0), new Vec3d(0, 0, 1), T0),
                s.Impacts.Nuke(earth, new Vec3d(1, 0, 0), new Vec3d(2e7, 0, 0), T0, 4),
                s.Impacts.Summon(earth, Impactor.Copy(s.Find("mars")), 11_000, new Vec3d(1, 0, 0), new Vec3d(0, 0, 1), T0),
            })
            {
                var f = e.Flash;
                TestContext.WriteLine($"{e.Kind} {e.Energy:E1} J: 반지름 {f.Radius / 1000:0.0} km, 가장 밝은 때 {f.Peak:0.0} s, 식는 시간 {f.Fade:0.0} s");
                Assert.AreEqual(0, f.PowerAt(0));
                Assert.Less(f.PowerAt(f.Peak * 0.1), 0.05, "한순간에 밝아지지 않는다");
                Assert.AreEqual(1, f.PowerAt(f.Peak), 1e-6);
                Assert.Less(f.PowerAt(f.Peak + f.Fade * 6), 0.05);
                Assert.Greater(f.Peak, 1);
                Assert.LessOrEqual(f.Radius, earth.Radius);
            }
        }
    }
}
