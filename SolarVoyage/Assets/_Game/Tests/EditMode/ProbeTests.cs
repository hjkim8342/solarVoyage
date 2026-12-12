using System;
using NUnit.Framework;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Math;
using SolarVoyage.Core.Time;

namespace SolarVoyage.Tests
{
    /// <summary>천체 정밀 위치와 실제 탐사선 항로가 알려진 기록과 맞는지.</summary>
    public class ProbeTests
    {
        private static double T(int y, int mo, int d, int h = 0, int mi = 0)
            => GameClock.FromDateTime(new DateTime(y, mo, d, h, mi, 0, DateTimeKind.Utc));

        /// <summary>기간 안에서 가장 가까운 시각과 중심 거리 (km).</summary>
        private static (double t, double km) Closest(Probe p, Body b, double from, double to)
        {
            double best = double.MaxValue, at = 0;
            for (var pass = 0; pass < 4; pass++)
            {
                var step = (to - from) / 400;
                for (var t = from; t <= to; t += step)
                {
                    var d = (p.Path.HeliocentricPosition(t) - SolarSystem.AbsolutePosition(b, t)).Magnitude / 1000;
                    if (d < best) { best = d; at = t; }
                }
                from = at - step * 2;
                to = at + step * 2;
            }
            return (at, best);
        }

        [Test]
        public void PreciseOrbits_MatchHorizons()
        {
            // JPL Horizons 벡터 (태양 중심, J2000 황도, km), 1979-03-05 12:00 TDB
            var t = T(1979, 3, 5, 12);
            foreach (var (id, x, y, z) in Truth)
            {
                var p = SolarSystem.AbsolutePosition(TestData.System.Find(id), t) / 1000;
                var err = Math.Sqrt((p.x - x) * (p.x - x) + (p.z - y) * (p.z - y) + (p.y - z) * (p.y - z));
                Assert.Less(err, 400, id); // 행성 중심과 행성계 질량 중심 차이(최대 수백 km)까지
            }
        }

        private static readonly (string, double, double, double)[] Truth =
        {
            ("mercury", 4766684.3, 45691048.5, 3293412.0),
            ("venus", -61595551.2, -89142189.8, 2343281.2),
            ("earth", -143064603.1, 39364876.5, 1532.8),
            ("mars", 174723801.2, -110450015.2, -6614836.1),
            ("jupiter", -482174486.7, 627484324.9, 8221173.0),
            ("saturn", -1318717474.6, 454936210.7, 44444445.8),
            ("uranus", -1852646472.0, -2091132757.5, 16284730.8),
            ("neptune", -876940022.6, -4443177611.4, 111706133.5),
            ("sat_301", -142946878.9, 39738235.8, -34600.0),
            ("sat_501", -482085176.3, 627897954.8, 8237047.2),
            ("mp_134340", -4118702955.2, -1330722200.3, 1333518225.4),
        };

        [Test]
        public void PreciseOrbit_JoinsBasicOrbitSmoothly()
        {
            // 정밀 기간의 끝에서 위치가 튀지 않는다
            foreach (var id in new[] { "earth", "jupiter", "sat_301", "sat_501", "sat_606" })
            {
                var b = TestData.System.Find(id);
                foreach (var edge in new[] { T(2051, 1, 1), T(1968, 1, 1), T(2017, 10, 1), T(2028, 9, 15) })
                for (var h = -60.0; h <= 60; h += 1)
                {
                    var t = edge + h * 3600 * 12;
                    var v0 = b.Orbit.RelativePosition(t + 60) - b.Orbit.RelativePosition(t);
                    var v1 = b.Orbit.RelativePosition(t + 120) - b.Orbit.RelativePosition(t + 60);
                    Assert.Less((v1 - v0).Magnitude, 40_000, $"{id} {h}"); // 1분 사이 속도 변화가 갑자기 커지지 않음
                }
            }
        }

        [Test]
        public void Flybys_MatchPublishedRecords()
        {
            var s = TestData.System;
            var c = TestData.Probes;
            void Check(string probe, string body, double when, double km, double tolKm, double tolMin)
            {
                var (t, d) = Closest(c.Find(probe), s.Find(body), when - 86400, when + 86400);
                Assert.AreEqual(km, d, tolKm, $"{probe} {body} 거리");
                Assert.AreEqual(0, (t - when) / 60, tolMin, $"{probe} {body} 시각(분)");
            }
            // 공개된 최근접 기록 (중심까지 거리)
            Check("voyager1", "jupiter", T(1979, 3, 5, 12, 5), 348_890, 1500, 6);
            Check("voyager1", "saturn", T(1980, 11, 12, 23, 46), 184_300, 1500, 6);
            Check("voyager2", "uranus", T(1986, 1, 24, 17, 59), 107_000, 1500, 6);
            Check("voyager2", "neptune", T(1989, 8, 25, 3, 56), 29_240, 400, 6);
            Check("newhorizons", "mp_134340", T(2015, 7, 14, 11, 50), 13_690, 300, 6);
            Check("pioneer10", "jupiter", T(1973, 12, 4, 2, 26), 203_250, 1500, 8);
        }

        [Test]
        public void Paths_AreContinuous()
        {
            foreach (var p in TestData.Probes.Probes)
            {
                var segs = p.Path.Segments;
                for (var i = 1; i < segs.Count; i++)
                {
                    var t = segs[i].Start;
                    Assert.AreEqual(segs[i - 1].End, t, 1, p.name + " 구간 사이 빈 시간");
                    segs[i - 1].At(t, out var a, out _);
                    segs[i].At(t, out var b, out _);
                    var gap = (SolarSystem.AbsolutePosition(segs[i - 1].Center, t) + a - SolarSystem.AbsolutePosition(segs[i].Center, t) - b).Magnitude / 1000;
                    Assert.Less(gap, 1500, $"{p.name} {segs[i - 1].CenterId} → {segs[i].CenterId}");
                }
                for (var i = 1; i < p.events.Length; i++)
                    Assert.LessOrEqual(p.events[i - 1].t, p.events[i].t, p.name + " 사건 순서");
            }
        }

        [Test]
        public void Danuri_StaysAboveMoon_AndParkerIsFastest()
        {
            var c = TestData.Probes;
            var d = c.Find("danuri");
            for (var t = T(2023, 1, 1); t < T(2023, 2, 1); t += 4321)
            {
                var seg = d.Path.State(t, out var r, out _);
                Assert.AreEqual("sat_301", seg.CenterId);
                Assert.That(r.Magnitude / 1000 - 1737.4, Is.InRange(60, 160), "달 위 약 100 km");
            }
            var p = c.Find("parker");
            var max = 0.0;
            for (var t = T(2024, 12, 23); t < T(2024, 12, 26); t += 600)
            {
                p.Path.State(t, out _, out var v);
                max = Math.Max(max, v.Magnitude / 1000);
            }
            Assert.AreEqual(191.7, max, 1.0, "파커 최고 속도 (km/s)");
        }

        [Test]
        public void TwoBody_PropagateAndLambert_Agree()
        {
            const double mu = 1.32712440041e20;
            var r = new Vec3d(1.5e11, 2e9, 1e10);
            foreach (var speed in new[] { 20_000.0, 30_000, 41_000, 55_000 })
            {
                var v = new Vec3d(-0.2, 0.05, 1).Normalized * speed;
                foreach (var dt in new[] { 1000.0, 5e6, 1.2e7 })
                {
                    TwoBody.Propagate(r, v, mu, dt, out var r2, out var v2);
                    TwoBody.Propagate(r2, v2, mu, -dt, out var r3, out _);
                    Assert.Less((r3 - r).Magnitude, 10, "갔다가 돌아오면 제자리");
                    Assert.IsTrue(TwoBody.Lambert(r, r2, dt, mu, Vec3d.Cross(v, r), out var v1, out var vEnd));
                    if (dt < 1.1e7 || speed > 35_000) // 한 바퀴 안
                    {
                        Assert.Less((v1 - v).Magnitude, 0.5, $"처음 속도 {speed} {dt}");
                        Assert.Less((vEnd - v2).Magnitude, 0.5, $"끝 속도 {speed} {dt}");
                    }
                }
            }
        }
    }
}
