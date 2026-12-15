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
        public void Cooling_GlowFades_LongerForBiggerHits()
        {
            var s = NewSystem();
            double last = 0;
            foreach (var (target, what) in new[] { ("jupiter", "10km"), ("earth", "500km"), ("earth", "sat_301"), ("earth", "mars"), ("jupiter", "earth"), ("jupiter", "saturn"), ("sun", "dwarf") })
            {
                var b = s.Find(target);
                var w = Make(s, what);
                var c = s.Impacts.Summon(b, w, ImpactMath.FallSpeed(b, w.Gm, w.Radius), Hit, View, T0).Cooling;
                TestContext.WriteLine($"{target} ← {what}: τ {c.Tau / Units.Year:G3}년, 붉은빛이 사라질 때까지 {c.DarkAfter / Units.Year:G3}년");
                Assert.AreEqual(1, c.GlowAt(0), 1e-9);
                Assert.GreaterOrEqual(c.DarkAfter, last, "에너지가 클수록 오래 걸린다");
                last = c.DarkAfter;
                if (c.Tau > 0)
                {
                    Assert.Greater(c.GlowAt(c.DarkAfter * 0.5), 0);
                    Assert.Less(c.GlowAt(c.DarkAfter * 0.5), c.GlowAt(c.DarkAfter * 0.1));
                    Assert.AreEqual(0, c.GlowAt(c.DarkAfter), 1e-6);
                }
                Assert.Less(c.SootAt(c.DarkAfter + 3 * Units.Year), 0.001);
                s.Impacts.RestoreAll();
            }
        }

        [Test]
        public void Planets_StayOnOrbit_ForAMillionYears()
        {
            var s = NewSystem();
            foreach (var p in s.Planets)
                foreach (var y in new[] { 1e3, 1e4, 1e5, 3.76e5, 9.99e5 })
                {
                    var r = p.Orbit.RelativePosition(y * Units.Year).Magnitude;
                    Assert.AreEqual(1, r / p.Orbit.SemiMajorAxis, 0.3, $"{p.Name} {y:0}년 뒤");
                }
        }

        [Test]
        public void Craters_GrowWhenHitAgain_ReliefStaysBelowLimit()
        {
            var s = NewSystem();
            var earth = s.Find("earth");
            var rock = Impactor.Asteroid(5e5, RockKind.Rock);
            var first = s.Impacts.Summon(earth, rock, 11_200, Hit, View, T0);
            ImpactEvent e = first;
            for (var i = 1; i < 8; i++)
                e = s.Impacts.Summon(earth, rock, 11_200, Hit, View, T0 + i * 100);
            Assert.AreEqual(first.OwnCrater * System.Math.Cbrt(8), e.CraterRadius, first.OwnCrater * 1e-6, "판 부피가 더해진다");
            var far = s.Impacts.Summon(earth, rock, 11_200, new Vec3d(-1, 0.2, 0).Normalized, View, T0 + 900);
            Assert.AreEqual(far.OwnCrater, far.CraterRadius, "떨어진 곳은 따로");
            TestContext.WriteLine($"크레이터 {first.OwnCrater / 1000:0} km → 8번 {e.CraterRadius / 1000:0} km");
            Assert.AreEqual(1e5 / 9.8, ImpactMath.MaxRelief(earth), 300, "지구: 약 10 km");
            Assert.AreEqual(1e5 / 3.71, ImpactMath.MaxRelief(s.Find("mars")), 1000, "화성: 약 27 km");
            Assert.AreEqual(0, ImpactMath.MaxRelief(s.Find("jupiter")));
            // 깊이: 작은 크레이터는 지름의 0.15배, 헬라스 분지(지름 2,300 km)는 몇 km
            var mars = s.Find("mars");
            Assert.AreEqual(300, ImpactMath.CraterDepth(mars, 1000), 1);
            var hellas = ImpactMath.CraterDepth(mars, 1.15e6);
            TestContext.WriteLine($"헬라스 크기 깊이 {hellas / 1000:0.0} km (실제 약 7 km), 지구 지름 100 km {ImpactMath.CraterDepth(earth, 5e4) / 1000:0.0} km");
            Assert.That(hellas, Is.InRange(3e3, 9e3));
            s.Impacts.RestoreAll();
        }

        [Test]
        public void Hits_StackUp_AndCoolAway()
        {
            var s = NewSystem();
            var earth = s.Find("earth");
            var mars = Make(s, "mars");
            var v = ImpactMath.FallSpeed(earth, mars.Gm, mars.Radius);
            // 화성을 거듭 떨어뜨리면: 하나로는 4등급, 쌓이면 부서진다
            ImpactEvent e = null;
            var n = 0;
            for (; n < 50 && e is not { Destroys: true }; n++)
                e = s.Impacts.Summon(earth, mars, v, Hit, View, T0 + n * 60);
            TestContext.WriteLine($"지구 ← 화성 {n}번: {e.Ratio:G3}배");
            Assert.AreEqual((int)System.Math.Ceiling(1 / e.OwnRatio), n, 1);
            Assert.AreEqual(4, s.Impacts.Events[0].Grade);
            Assert.AreEqual(e.Time, earth.DestroyedAt);
            s.Impacts.RestoreAll();
            Assert.AreEqual(0, s.Impacts.StackedRatio(earth, T0 + 100));

            // 오래 기다리면 식은 만큼 준다
            e = s.Impacts.Summon(earth, mars, v, Hit, View, T0);
            Assert.AreEqual(e.OwnRatio, s.Impacts.StackedRatio(earth, e.Time + 60), e.OwnRatio * 1e-3);
            Assert.Less(s.Impacts.StackedRatio(earth, e.Time + 1e6 * Units.Year), e.OwnRatio * 0.1);
            // 크게 다친 천체에 작은 것을 떨어뜨려도 큰 장면이 되풀이되지 않는다
            Assert.AreEqual(2, s.Impacts.Summon(earth, Make(s, "10km"), 11_200, Hit, View, T0 + 600).Grade);
            s.Impacts.RestoreAll();

            // 1 km 소행성 100개: 더한 만큼
            var rock = Impactor.Asteroid(1000, RockKind.Rock);
            for (var i = 0; i < 100; i++)
                e = s.Impacts.Summon(earth, rock, 11_200, Hit, View, T0 + i);
            var sum = s.Impacts.StackedRatio(earth, e.Time);
            TestContext.WriteLine($"지구 ← 1 km × 100: {sum:E2}배 (하나 {e.OwnRatio:E2}), {e.Grade}등급");
            Assert.AreEqual(100, sum / e.OwnRatio, 1);
            s.Impacts.RestoreAll();

            // 작은 소행성은 금이 간 만큼 남아서 거듭 맞으면 부서진다
            var small = s.Find("mp_1");
            var one = s.Impacts.Summon(small, Impactor.Asteroid(1e5, RockKind.Rock), 3000, Hit, View, T0);
            Assert.Less(one.Grade, 5);
            for (n = 1; n < 2000 && !one.Destroys; n++)
                one = s.Impacts.Summon(small, Impactor.Asteroid(1e5, RockKind.Rock), 3000, Hit, View, T0 + n);
            TestContext.WriteLine($"세레스 ← 100 km × {n}");
            Assert.IsTrue(one.Destroys);
            s.Impacts.RestoreAll();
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
