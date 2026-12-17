using System.Collections;
using System.IO;
using NUnit.Framework;
using SolarVoyage.Client;
using SolarVoyage.Client.Audio;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Flight;
using SolarVoyage.Core.Impact;
using SolarVoyage.Core.Math;
using SolarVoyage.Core.Time;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace SolarVoyage.Tests
{
    /// <summary>
    /// 화면 확인용 캡처 (그래픽을 사람이 보기 전에 확인). 결과: SV_SHOTS 환경 변수 폴더 (기본 /Volumes/samsungSsd/dev/tools/verify/shots/solar).
    /// 배치 모드에서 -nographics 없이 돌린다.
    /// </summary>
    public class CaptureShots
    {
        private static string Dir => System.Environment.GetEnvironmentVariable("SV_SHOTS") ?? "/Volumes/samsungSsd/dev/tools/verify/shots/solar";

        private GameRoot _g;

        /// <summary>둥근 우주선 (10 문서): 앞 · 뒤 · 멈춤 · 비행 · 부스트 · 감속 · 방향 전환.</summary>
        [UnityTest]
        public IEnumerator Ship()
        {
            yield return Load();
            var earth = _g.System.Find("earth");
            _g.Ship.CancelAutopilot();
            var toSun = (_g.System.Sun.Position - earth.Position).Normalized;
            var side = Vec3d.Cross(Vec3d.Up, toSun).Normalized;
            _g.Ship.Teleport(earth.Position + (toSun * 0.6 + side * 0.8) * (earth.Radius * 3), Quaternion.LookRotation((toSun * 0.5 - side).ToVector3(), Vector3.up));
            _g.Ship.StopHere(_g.System);
            for (var i = 0; i < 30; i++) { _g.StepForCapture(default, 0.05f); yield return null; }
            var yaw = _g.Ship.Rotation.eulerAngles.y;
            _g.UiHidden = true; _g.Overlay = false; _g.Labels = false;
            _g.Rig.Zoom = 0.75f;
            foreach (var (name, pitch, turn) in new[] { ("front", 12f, 160f), ("side", 8f, 80f), ("back", 10f, 25f), ("below", -50f, 120f) })
            {
                _g.Rig.Orbit = new Vector2(pitch, yaw + turn);
                yield return Settle("50_ship_" + name);
            }
            {
                var sunDir = (_g.System.Sun.Position - _g.Ship.Position).Normalized;
                _g.Rig.Orbit = new Vector2(2, (float)(System.Math.Atan2(sunDir.x, sunDir.z) * Units.RadToDeg) + 16);
                yield return Settle("50_ship_sun");
            }
            _g.Rig.Zoom = 0.6f;
            _g.Rig.Orbit = new Vector2(4, yaw + 178);
            yield return Settle("50_ship_window");
            _g.Rig.Zoom = 1f;
            IEnumerator Run(ShipInput input, string name, float turn)
            {
                for (var i = 0; i < 40; i++) { _g.StepForCapture(input, 0.05f); yield return null; }
                _g.Rig.Orbit = new Vector2(14, _g.Ship.Rotation.eulerAngles.y + turn);
                _g.StepForCapture(input, 0.02f);
                yield return Shot(name);
            }
            yield return Run(new ShipInput { ThrottleUp = true }, "51_ship_cruise", 50);
            yield return Run(new ShipInput { Yaw = 1, Pitch = 1 }, "51b_ship_turn", 150);
            _g.Rig.Zoom = 1.6f;
            yield return Run(new ShipInput { Boost = true }, "52_ship_boost", 60);
            _g.Ship.StopHere(_g.System);
            _g.Rig.Zoom = 1f;
            for (var i = 0; i < 12; i++) { _g.StepForCapture(default, 0.05f); yield return null; }
            _g.Rig.Orbit = new Vector2(14, _g.Ship.Rotation.eulerAngles.y + 140);
            _g.StepForCapture(default, 0.02f);
            yield return Shot("53_ship_brake");
        }

        /// <summary>공격 장면 (09 문서): 천체 앞에 서서 쏘고, 장면의 여러 시각을 찍는다. zoom = 선택 시점 거리 배수.</summary>
        private IEnumerator Scene(string target, System.Action<Weapons> choose, string name, float zoom, params double[] at)
        {
            var b = _g.FindOrAdd(target);
            _g.System.Impacts.RestoreAll();
            _g.Clock.JumpTo(_t0);
            _g.System.Update(_t0);
            Selection.Select(b);
            var toSun = b.Kind == BodyKind.Star ? new Vec3d(1, 0, 0.2).Normalized : (_g.System.Sun.Position - b.Position).Normalized;
            var side = Vec3d.Cross(Vec3d.Up, toSun).Normalized;
            _g.Ship.CancelAutopilot();
            _g.Ship.Teleport(b.Position + (toSun * 0.8 + side * 0.6 + Vec3d.Up * 0.15).Normalized * System.Math.Max(b.Radius * 3, 400), Quaternion.LookRotation(side.ToVector3(), Vector3.up));
            _g.Ship.StopHere(_g.System);
            _g.Rig.SetMode(ViewMode.Selected, _g.Ship.Rotation, _g.Ship.Position, b);
            _g.Rig.PivotZoom = zoom;
            _g.Rig.Orbit += new Vector2(0, 12);
            for (var i = 0; i < 3; i++) { _g.StepForCapture(default, 0.0001f); yield return null; }
            choose(_g.Weapons);
            _g.Weapons.Fire();
            var e = _g.System.Impacts.Events[0];
            TestContext.WriteLine($"{name}: {e.Grade}등급 비율 {e.Ratio:E2} 크레이터 {e.CraterRadius:0} m, 장면 {e.Scene.Length:0} s, 흩어짐 {e.Scene.Burst:0} m/s");
            _g.Rig.Orbit += zoom < 0.5f ? new Vector2(1.2f, -1.5f) : new Vector2(14, -30); // 조금 옆에서
            foreach (var x in at)
            {
                _g.Clock.JumpTo(x < 0 ? e.Time + (e.Time - e.Launch) * x : e.Time + e.Scene.Length * x);
                yield return Settle($"{name}_{(x < 0 ? "a" : "b")}{System.Math.Abs(x) * 1000:0000}");
            }
        }

        private double _t0;

        private static System.Action<Weapons> Nuke => w => w.Kind = AttackKind.Nuke;

        private static System.Action<Weapons> Drop(string name, int speed) => w =>
        {
            w.Kind = AttackKind.Summon;
            w.Chosen = w.Catalog.Find(x => x.Name == name);
            w.SpeedIndex = speed;
        };

        private static System.Action<Weapons> Rock(double diameter, int speed) => w =>
        {
            w.Kind = AttackKind.Summon;
            w.Chosen = null;
            w.StepSize(System.Array.IndexOf(Weapons.Sizes, diameter) - w.SizeIndex);
            w.SpeedIndex = speed;
        };

        private IEnumerator StartScenes()
        {
            yield return Load();
            _t0 = _g.Clock.Seconds;
            _g.UiHidden = true; _g.Overlay = false; _g.Labels = false;
            for (var i = 0; i < 60; i++) yield return null;
        }

        [UnityTest]
        public IEnumerator AttackSmall()
        {
            yield return StartScenes();
            yield return Scene("earth", Nuke, "60_nuke_earth", 1f, 0.004, 0.1);
            yield return Scene("earth", Nuke, "61_nuke_near", 0.375f, 0.002, 0.03, 0.15, 0.5, 1.0);
            yield return Scene("sat_301", Nuke, "62_nuke_moon", 0.5001f, 0.005, 0.1, 0.4, 2.0);
            yield return Scene("mp_101955", Nuke, "63_nuke_bennu", 1f, -0.3, 0.004, 0.05, 0.15, 0.4, 1.0);
            // 레이저
            _g.System.Impacts.RestoreAll();
            var earth = _g.System.Find("earth");
            foreach (var (id, name) in new[] { ("earth", "64_laser_earth"), ("mp_101955", "65_laser_bennu") })
            {
                var b = _g.System.Find(id);
                Selection.Select(b);
                _g.Rig.SetMode(ViewMode.Free, _g.Ship.Rotation, _g.Ship.Position, null);
                var toSun = (_g.System.Sun.Position - b.Position).Normalized;
                var pos = b.Position + (toSun + Vec3d.Cross(Vec3d.Up, toSun) * 0.7).Normalized * System.Math.Max(b.Radius * 3, 900);
                _g.Ship.Teleport(pos, Quaternion.LookRotation((b.Position - pos).ToVector3().normalized, Vector3.up));
                _g.Ship.StopHere(_g.System);
                _g.Rig.Zoom = 1.2f;
                _g.LookAt(b);
                _g.Rig.Orbit += new Vector2(6, 14);
                _g.Weapons.Kind = AttackKind.Laser;
                for (var i = 0; i < 30; i++)
                {
                    _g.Weapons.Trigger(i == 0, true);
                    _g.StepForCapture(new ShipInput { Yaw = 0 }, 0.05f);
                    yield return null;
                }
                _g.Weapons.Trigger(false, true);
                yield return Settle(name);
            }
            _g.UiHidden = false; _g.Labels = true; _g.Overlay = true;
            _g.CmdAttack();
            Selection.Select(earth);
            _g.Weapons.Kind = AttackKind.Summon;
            _g.Weapons.Chosen = _g.Weapons.Catalog.Find(x => x.Name == "화성");
            _g.Weapons.SpeedIndex = 1;
            yield return Near(earth, 3, 0.8, 0, 0, 1f, "66_ui_attack");
            Assert.AreEqual(5, _g.Weapons.Predict().grade);
            _g.Weapons.Trigger(false, false);
        }

        /// <summary>충돌의 빛: 실제 빠르기로 커지고 식는다 (닿고 나서 몇 초인지).</summary>
        [UnityTest]
        public IEnumerator AttackFlash()
        {
            yield return StartScenes();
            foreach (var (target, choose, name, zoom, at) in new (string, System.Action<Weapons>, string, float, double[])[]
            {
                ("earth", Rock(1e4, 0), "90_flash_rock", 1f, new[] { 0.1, 1, 3, 8, 20, 60 }),
                ("earth", Nuke, "91_flash_nuke", 0.375f, new[] { 0.1, 1, 2.5, 5, 12, 40 }),
                ("earth", Drop("화성", 0), "92_flash_mars", 1.3f, new[] { 1.0, 60, 200, 600, 1500, 4000 }),
                ("sat_301", Rock(1e4, 0), "93_flash_moon", 1f, new[] { 0.1, 1, 5, 15, 40, 100 }),
            })
            {
                yield return Scene(target, choose, name, zoom);
                var e = _g.System.Impacts.Events[0];
                for (var i = 0; i < at.Length; i++)
                {
                    _g.Clock.JumpTo(e.Time + at[i]);
                    yield return Settle($"{name}_{i}_{at[i]:0.0}s");
                }
            }
        }

        [UnityTest]
        public IEnumerator AttackGas()
        {
            yield return StartScenes();
            yield return Scene("jupiter", Rock(1e5, 0), "80_jup_100km", 0.8f, 0.03, 0.3, 1.5);
            yield return Scene("jupiter", Drop("지구", 0), "81_jup_earth", 1f, 0.03, 0.15, 0.6);
            yield return Scene("jupiter", Drop("토성", 0), "82_jup_saturn", 1.2f, 0.03, 0.15, 0.6);
            yield return Scene("jupiter", Drop("토성", 1), "83_jup_boom", 1.6f, 0.02, 0.08, 0.2, 0.5, 1.0);
            yield return Scene("sun", Drop("지구", 0), "84_sun_earth", 1f, 0.05, 0.3);
            yield return Scene("sun", Drop("목성", 0), "85_sun_jup", 1f, 0.05, 0.3);
            yield return Scene("sun", Drop("적색왜성", 0), "86_sun_dwarf", 1.2f, -0.1, 0.05, 0.3);
            yield return Scene("sun", Drop("적색왜성", 1), "87_nova", 1.6f, 0.0002);
            foreach (var (d, zoom) in new[] { (0.00045, 1.6f), (0.0008, 1.6f), (0.00095, 1.6f), (0.002, 2.5f), (0.005, 4f), (0.02, 14f), (0.08, 45f), (0.25, 130f), (0.6, 300f), (1.0, 480f) })
            {
                var e = _g.System.Impacts.Events[0];
                _g.Clock.JumpTo(e.Time + e.Scene.Length * d);
                _g.Rig.PivotZoom = zoom;
                yield return Settle($"88_nova_{d * 100000:000000}");
            }
            // 지구에서 본 모습
            var earth = _g.System.Find("earth");
            var nova = _g.System.Impacts.Nova;
            foreach (var day in new[] { 0.01, 0.3, 6.0 })
            {
                _g.Clock.JumpTo(nova.Time + nova.Scene.Swell + day * Units.Day);
                _g.System.Update(_g.Clock.Seconds);
                yield return Near(earth, 3, 0.2, 0, 0, 1f, $"89_nova_from_earth_{day * 100:0000}");
                // 우주선은 성운보다 앞에 보여야 한다
                var sun = _g.System.Sun;
                _g.Rig.SetMode(ViewMode.Free, _g.Ship.Rotation, _g.Ship.Position, null);
                _g.Rig.Zoom = 1;
                _g.LookAt(sun);
                yield return Settle($"89_nova_ship_{day * 100:0000}");
            }
        }

        /// <summary>발사부터 장면 끝까지 배속을 정해 흘려 본다: 배속은 그대로인지, 카메라, 되돌리기.</summary>
        [UnityTest]
        public IEnumerator AttackFlow()
        {
            yield return StartScenes();
            foreach (var (target, choose, warp) in new (string, System.Action<Weapons>, int)[]
                { ("sat_301", Nuke, 3), ("earth", Drop("화성", 1), 4), ("sun", Drop("적색왜성", 1), 5) })
            {
                _g.Clock.WarpReset();
                yield return Scene(target, choose, "flow_" + target, 1.2f);
                Assert.AreEqual(1, _g.Clock.Warp, "쏴도 배속은 그대로");
                // 1배속 그대로 10초 남짓이면 닿는다
                for (var i = 0; i < 12 * 30 && _g.Clock.Seconds < _g.System.Impacts.Events[0].Time; i++)
                {
                    _g.StepForCapture(default, 1 / 30f);
                    if (i == 150) yield return Shot("flow_come_" + target);
                }
                Assert.GreaterOrEqual(_g.Clock.Seconds, _g.System.Impacts.Events[0].Time);
                _g.Clock.SetWarp(warp);
                var e = _g.System.Impacts.Events[0];
                double hit = -1, end = -1;
                for (var i = 0; i < 4000 && end < 0; i++)
                {
                    _g.StepForCapture(default, 1 / 30f);
                    if (hit < 0 && _g.Clock.Seconds >= e.Time) hit = i / 30.0;
                    if (end < 0 && _g.Clock.Seconds >= e.Time + e.Scene.Length) end = i / 30.0;
                    if (i % 300 == 0)
                        TestContext.WriteLine($"FLOW {target} {i / 30} s: 닿은 뒤 {_g.Clock.Seconds - e.Time:0} s, 배속 {_g.Clock.Warp:0}, 거리 {_g.Rig.PivotZoom:0.0}");
                    if (i % 4 == 0) yield return null;
                }
                TestContext.WriteLine($"FLOW {target}: 닿기까지 {hit:0.0} s, 장면 끝 {end:0.0} s");
                Assert.AreEqual(warp, _g.Clock.WarpIndex);
                Assert.GreaterOrEqual(hit, 0);
                Assert.GreaterOrEqual(end, hit);
                _g.System.Impacts.RestoreAll();
                _g.StepForCapture(default, 1 / 30f);
                Assert.IsFalse(_g.System.Find(target).Destroyed);
            }
        }

        /// <summary>전체 복구: 다 바꿔 놓은 뒤에도 게임을 처음 켠 상태와 같아진다.</summary>
        [UnityTest]
        public IEnumerator ResetAll()
        {
            yield return StartScenes();
            yield return Scene("earth", Drop("화성", 1), "reset_0", 1.2f);
            var e = _g.System.Impacts.Events[0];
            _g.Clock.JumpTo(e.Time + 400 * Units.Day);
            _g.StepForCapture(default, 1 / 30f);
            Assert.IsTrue(_g.System.Find("earth").Destroyed);
            _g.Ship.SetPropulsion(Propulsion.PresentDay);
            _g.Ship.SetGravity(true, _g.System);
            _g.Overlay = _g.Labels = false;
            _g.Clock.SetWarp(4);
            _g.StartReplay(_g.Probes.Probes[0]);
            _g.StepForCapture(default, 1 / 30f);
            _g.MenuOpen = true;
            _g.UiHidden = false;
            yield return Shot("reset_menu");

            _g.ResetAll();
            for (var i = 0; i < 10; i++)
            {
                _g.StepForCapture(default, 1 / 30f);
                yield return null;
            }
            var earth = _g.System.Find("earth");
            Assert.IsFalse(_g.System.Impacts.Any);
            Assert.IsFalse(earth.Destroyed);
            Assert.IsNull(_g.Replay);
            Assert.Less(System.Math.Abs(_g.Clock.Seconds - GameClock.FromDateTime(System.DateTime.UtcNow)), 60);
            Assert.AreEqual(1, _g.Clock.Warp);
            Assert.IsTrue(_g.Ship.Orbiting);
            Assert.AreEqual(earth, _g.Ship.FollowBody ?? earth);
            Assert.Less((_g.Ship.Position - earth.Position).Magnitude, earth.Radius * 4);
            Assert.AreEqual(Propulsion.Interstellar, _g.Ship.Propulsion);
            Assert.IsFalse(_g.Ship.Gravity);
            Assert.AreEqual(ViewMode.Free, _g.Rig.Mode);
            Assert.AreEqual(1f, _g.Rig.Zoom);
            Assert.IsTrue(_g.Overlay && _g.Labels && !_g.MenuOpen && !_g.AttackOpen && !_g.ProbesOpen);
            Assert.AreEqual(earth, Selection.Body);
            yield return Shot("reset_after");
        }

        /// <summary>무거운 공격 장면의 그리기 시간 (1920×1080, GPU가 끝날 때까지). 60프레임 = 16.7 ms.</summary>
        [UnityTest]
        public IEnumerator AttackPerf()
        {
            yield return StartScenes();
            foreach (var (target, choose, zoom, at) in new (string, System.Action<Weapons>, float, double[])[]
            {
                ("earth", Drop("화성", 0), 1.3f, new[] { -0.5, 0.06, 0.5, 1.2 }),
                ("earth", Drop("화성", 1), 1.5f, new[] { 0.025, 0.08, 0.25, 1.0 }),
                ("jupiter", Drop("토성", 1), 1.6f, new[] { 0.08, 0.5 }),
                ("sun", Drop("적색왜성", 0), 1.2f, new[] { 0.05, 0.3 }),
                ("sat_301", Rock(1e4, 0), 0.7f, new[] { 0.02, 0.5 }),
                ("sun", Drop("적색왜성", 1), 1.6f, new[] { 0.0005, 0.002, 0.02, 0.6 }),
            })
            {
                yield return Scene(target, choose, "perf", zoom);
                var e = _g.System.Impacts.Events[0];
                foreach (var x in at)
                {
                    _g.Clock.JumpTo(x < 0 ? e.Time + (e.Time - e.Launch) * x : e.Time + e.Scene.Length * x);
                    for (var i = 0; i < 4; i++) { _g.StepForCapture(default, 0.0001f); yield return null; }
                    var rt = new RenderTexture(1920, 1080, 24);
                    var tex = new Texture2D(1, 1, TextureFormat.RGB24, false);
                    _g.Cam.targetTexture = rt;
                    RenderTexture.active = rt;
                    double cpu = 0, all = 0;
                    const int n = 12;
                    for (var i = -3; i < n; i++)
                    {
                        var w = System.Diagnostics.Stopwatch.StartNew();
                        _g.StepForCapture(default, 0.0001f);
                        var c = w.Elapsed.TotalMilliseconds;
                        _g.Cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
                        if (i >= 0) { cpu += c; all += w.Elapsed.TotalMilliseconds; }
                        yield return null;
                    }
                    RenderTexture.active = null;
                    _g.Cam.targetTexture = null;
                    rt.Release();
                    TestContext.WriteLine($"PERF {target} {e.Grade}등급 {x}: 계산 {cpu / n:0.0} ms, 전체 {all / n:0.0} ms");
                }
            }
        }

        [UnityTest]
        public IEnumerator AttackBig()
        {
            yield return StartScenes();
            yield return Scene("earth", Rock(1e4, 0), "70_rock10km", 0.6f, -0.1, 0.005, 0.08, 0.3, 1.0);
            yield return Scene("sat_301", Rock(1e4, 0), "71_moon10km", 0.7f, 0.02, 0.15, 0.5, 2.0);
            yield return Scene("earth", Rock(5e5, 0), "72_rock500km", 1f, -0.08, 0.01, 0.08, 0.3, 1.0);
            yield return Scene("earth", Drop("화성", 0), "73_mars_fall", 1.3f, -0.1, 0.01, 0.06, 0.2, 0.5, 1.2);
            yield return Scene("earth", Drop("화성", 1), "74_mars_3x", 1.5f, 0.01, 0.025, 0.045, 0.08, 0.14, 0.25, 0.5, 1.0);
        }

        /// <summary>달에 1 km 소행성 100개, 지구에 화성을 부서질 때까지.</summary>
        [UnityTest]
        public IEnumerator AttackStack()
        {
            yield return StartScenes();
            yield return Scene("sat_301", Rock(1e3, 0), "79_stack_moon", 0.5f, 0.1);
            var moon = _g.FindOrAdd("sat_301");
            var sys = _g.System.Impacts;
            var first = sys.Events[0];
            for (var i = 1; i < 100; i++)
            {
                var off = new Vec3d(System.Math.Sin(i * 12.9) * 0.4, System.Math.Sin(i * 78.2) * 0.4, System.Math.Sin(i * 37.7) * 0.4);
                sys.Summon(moon, first.Impactor, first.Speed, (first.LocalHit + off).Normalized, new Vec3d(0, 0.1, 1), first.Time - 60 + i);
            }
            var last = sys.Events[99].Time;
            _g.Clock.JumpTo(last + 30);
            yield return Settle("79_stack_moon_100");
            var start = Time.realtimeSinceStartup;
            for (var i = 0; i < 30; i++) { _g.StepForCapture(default, 0.016f); yield return null; }
            TestContext.WriteLine($"100발 장면: 한 장에 {(Time.realtimeSinceStartup - start) / 30 * 1000:0} ms");
            _g.Clock.JumpTo(last + first.Scene.Length * 2);
            yield return Settle("79_stack_moon_after");
            Assert.AreEqual(100, sys.Events.Count);
            yield return Scene("earth", Drop("화성", 0), "79b_stack_mars", 1.4f, 0.2);
            for (var i = 0; i < 60 && sys.Ending(_g.System.Find("earth")) == null; i++)
            {
                _g.Weapons.Fire();
                _g.Clock.JumpTo(_g.Clock.Seconds + 12);
                _g.StepForCapture(default, 0.0001f);
                yield return null;
            }
            var end = sys.Ending(_g.System.Find("earth"));
            Assert.IsNotNull(end);
            TestContext.WriteLine($"화성 {sys.Events.Count}번에 부서짐");
            _g.Clock.JumpTo(end.Time + end.Scene.Length * 0.1);
            yield return Settle("79b_stack_mars_broken");
        }

        /// <summary>지구 같은 곳에 500 km 소행성 여러 번: 가장자리에서 봐도 땅이 솟지 않는다.</summary>
        [UnityTest]
        public IEnumerator AttackRelief()
        {
            yield return StartScenes();
            yield return Scene("earth", Rock(5e5, 0), "75_relief_1", 1f, 0.3);
            var earth = _g.FindOrAdd("earth");
            var sys = _g.System.Impacts;
            var first = sys.Events[0];
            for (var i = 1; i < 10; i++)
                sys.Summon(earth, first.Impactor, first.Speed, first.LocalHit, new Vec3d(0, 0.1, 1), first.Time + i * 30);
            var last = sys.Events[^1];
            Assert.Greater(last.CraterRadius, first.CraterRadius * 2);
            _g.Clock.JumpTo(last.Time + 4 * Units.Year);
            // 맞은 곳이 가장자리에 오게
            var t = _g.Clock.Seconds;
            var eye = (_g.Rig.Position - earth.Position).Normalized;
            double best = 2, at = t;
            for (var j = 0; j < 300; j++)
            {
                var d = System.Math.Abs(Vec3d.Dot(Vec3d.Rotate(earth.Rotation.Orientation(earth, t + j * 300), first.LocalHit), eye));
                if (d < best) (best, at) = (d, t + j * 300);
            }
            _g.Clock.JumpTo(at);
            yield return Settle("75_relief_10_limb");
            // 땅에 맞은 자국: 그을음이 아니라 드러난 흙 · 암석
            yield return Scene("mars", Rock(1e5, 0), "75b_mars100km", 0.45f, 1.0, 30.0);
            yield return Scene("mars", Rock(1e4, 0), "75c_mars10km", 0.35f, 30.0);
            yield return Scene("mars", Nuke, "75d_mars_nuke", 0.3f, 3.0);
        }

        /// <summary>식는 모습: 붉은빛이 사라질 때까지의 시간에 견준 때.</summary>
        [UnityTest]
        public IEnumerator AttackCool()
        {
            yield return StartScenes();
            foreach (var (target, choose, name, zoom) in new (string, System.Action<Weapons>, string, float)[]
            {
                ("earth", Rock(5e5, 0), "76_cool_rock500km", 1f), ("jupiter", Drop("지구", 0), "77_cool_jup_earth", 1f),
                ("jupiter", Drop("토성", 0), "78_cool_jup_saturn", 1.2f),
            })
            {
                yield return Scene(target, choose, name, zoom, 1.0);
                var e = _g.System.Impacts.Events[0];
                foreach (var k in new[] { 0.02, 0.2, 0.6, 1.0 })
                {
                    // 맞은 곳이 카메라 쪽으로 돌아온 때를 고른다
                    var t = e.Time + e.Cooling.DarkAfter * k + (k >= 1 ? 3 * Units.Year : 0);
                    var eye = (_g.Rig.Position - e.Target.Position).Normalized;
                    double best = -2, at = t;
                    for (var j = 0; j < 200; j++)
                    {
                        var d = Vec3d.Dot(Vec3d.Rotate(e.Target.Rotation.Orientation(e.Target, t + j * 500), e.LocalHit), eye);
                        if (d > best) (best, at) = (d, t + j * 500);
                    }
                    _g.Clock.JumpTo(at);
                    yield return Settle($"{name}_c{k * 100:000}");
                }
            }
        }

        /// <summary>태양 원반: 가까이 · 수성 거리 · 지구 거리 · 목성 거리 · 해왕성 거리.</summary>
        [UnityTest]
        public IEnumerator Sun()
        {
            yield return Load();
            _g.UiHidden = true; _g.Overlay = false; _g.Labels = false;
            var sun = _g.System.Sun;
            foreach (var (name, k) in new[] { ("near", 4.0), ("mercury", 83.0), ("earth", 215.0), ("jupiter", 1118.0), ("neptune", 6460.0) })
            {
                _g.Ship.CancelAutopilot();
                var dir = new Vec3d(1, 0.05, 0.3).Normalized;
                _g.Ship.Teleport(sun.Position + dir * (sun.Radius * k), Quaternion.LookRotation((dir * -1).ToVector3(), Vector3.up));
                _g.Ship.StopHere(_g.System);
                _g.Rig.Zoom = 1f;
                _g.Rig.Orbit = new Vector2(2, (float)(System.Math.Atan2(-dir.x, -dir.z) * Units.RadToDeg) + 14);
                yield return Settle("54_sun_" + name);
            }
        }

        [UnityTest]
        public IEnumerator Capture()
        {
            Directory.CreateDirectory(Dir);
            SceneManager.LoadScene("Main");
            yield return null;
            for (var i = 0; i < 300 && (GameRoot.Instance == null || !GameRoot.Instance.Ready); i++)
                yield return null;
            _g = GameRoot.Instance;
            Assert.IsNotNull(_g);
            _g.InputDisabled = true;
            for (var i = 0; i < 10; i++)
                yield return null;

            // 1. 시작 화면: 지구 선회
            yield return Shot("01_start_earth_orbit");
            // 1b. 선회 경로 (멀리서)
            _g.Rig.Zoom = 4e5f;
            _g.Rig.Orbit = new Vector2(35, _g.Rig.Orbit.y);
            yield return Settle("01b_orbit_path");
            _g.Rig.Zoom = 2e7f; // 지구 · 달 궤도가 한 화면에 (점 · 이름표 겹침 확인)
            yield return Settle("01c_earth_moon_far");
            _g.Rig.Zoom = 1f;

            var s = _g.System;
            var earth = s.Find("earth");
            var moon = s.Bodies.Find(b => b.English == "Moon");

            // 2. 지구 가까이 (우주선이 크게)
            yield return Near(earth, 2.2, 0.85, 40, -60, 1.2f, "02_earth_close");
            // 2b. 조종석 시점 (Y): 기수를 지구 위쪽으로 두고 기수 끝에서 본다 (우주선은 숨김)
            {
                _g.Ship.CancelAutopilot();
                var toEarth = (earth.Position - _g.Ship.Position).Normalized.ToVector3();
                _g.Ship.Teleport(_g.Ship.Position, Quaternion.LookRotation(toEarth, Vector3.up) * Quaternion.Euler(-22, 0, 0));
                _g.CmdCockpit();
                Assert.IsTrue(_g.Rig.Cockpit);
                yield return Settle("02b_cockpit_earth");
                Assert.IsFalse(_g.ShipVisible, "조종석에서는 우주선을 숨긴다");
                _g.Rig.Orbit = new Vector2(-5, 60);
                yield return Settle("02c_cockpit_look_right");
                _g.CmdCockpit();
                Assert.IsFalse(_g.Rig.Cockpit, "Y를 다시 누르면 하던 시점으로");
                yield return null;
                yield return null;
                Assert.IsTrue(_g.ShipVisible, "조종석에서 나오면 우주선이 다시 보인다");
                // 조종석에서 다른 시점 버튼으로 바로 바꿔도 다시 보인다
                _g.CmdCockpit();
                yield return null;
                yield return null;
                Assert.IsFalse(_g.ShipVisible);
                _g.CmdSetView(ViewMode.Chase);
                yield return null;
                yield return null;
                Assert.IsFalse(_g.Rig.Cockpit);
                Assert.IsTrue(_g.ShipVisible, "조종석에서 고정 시점으로 바꾸면 우주선이 다시 보인다");
                _g.CmdSetView(ViewMode.Free); // 다음 장면들은 자유 시점 기준
            }
            // 3. 지구 밤 쪽 (도시 불빛 · 해질녘)
            yield return Near(earth, 2.0, -0.6, 10, 180, 1f, "03_earth_night");
            // 4. 달
            yield return Near(moon, 3, 0.7, 15, 30, 1f, "04_moon");
            // 5. 화성
            yield return Near(s.Find("mars"), 3, 0.8, 15, 30, 1f, "05_mars");
            // 6. 목성과 위성
            yield return Near(s.Find("jupiter"), 5, 0.7, 10, 40, 1f, "06_jupiter");
            // 7. 토성 고리
            yield return Near(s.Find("saturn"), 5, 0.6, 22, 40, 1f, "07_saturn");
            yield return Near(s.Find("saturn"), 6, -0.5, -12, 160, 1f, "08_saturn_backlit");
            // 9. 천왕성 · 해왕성
            yield return Near(s.Find("uranus"), 4, 0.7, 10, 20, 1f, "09_uranus");
            yield return Near(s.Find("neptune"), 4, 0.7, 10, 20, 1f, "10_neptune");
            // 11. 금성
            yield return Near(s.Find("venus"), 3, 0.8, 10, 20, 1f, "11_venus");
            // 12. 수성 근처에서 본 태양
            yield return Near(s.Find("mercury"), 3, 0.95, 40, 250, 1f, "12_sun_from_mercury", lookAtSun: true);
            // 13. 소행성대 안
            _g.Ship.CancelAutopilot();
            _g.Ship.Teleport(new Vec3d(2.75 * Units.AU, 0.02 * Units.AU, 0), Quaternion.LookRotation(Vector3.forward, Vector3.up));
            _g.Rig.Zoom = 1;
            _g.Rig.Orbit = new Vector2(8, -30);
            yield return Settle("13_main_belt_inside");
            // 14. 태양계를 내려다봄 (궤도선)
            _g.Ship.Teleport(earth.Position + new Vec3d(0, 0, 1e9), Quaternion.identity);
            _g.Rig.Zoom = 2.0e9f;
            _g.Rig.Orbit = new Vector2(60, 0);
            yield return Settle("14_inner_system_overview");
            _g.Overlay = false;
            yield return Settle("14b_inner_system_true_scale");
            _g.Overlay = true;
            _g.ListOpen = true;
            yield return Settle("14c_list_open");
            _g.ListOpen = false;
            _g.Rig.Zoom = 1.6e10f;
            yield return Settle("15_outer_system_overview");
            _g.Rig.Zoom = 1.2e11f; // 약 60 AU 밖: 수 · 금 · 지 · 화가 한 점에 모여도 태양 · 행성 이름은 다 나와야 한다
            yield return Settle("15b_far_planet_labels");
            _g.Labels = false;
            yield return Settle("15c_labels_off");
            _g.Labels = true;
            _g.UiHidden = true;
            yield return Settle("15d_ui_hidden");
            _g.UiHidden = false;
            // 16. 지구에서 하늘 (은하수 방향 — 궁수자리 쪽)
            _g.Ship.Teleport(earth.Position + new Vec3d(0, 0, 3e7), Quaternion.identity);
            _g.Rig.Zoom = 1;
            var gc = Frames.FromRaDec(266.4 * Units.DegToRad, -28.9 * Units.DegToRad);
            _g.Rig.Orbit = new Vector2(-(float)(System.Math.Asin(gc.y) * Units.RadToDeg), (float)(System.Math.Atan2(gc.x, gc.z) * Units.RadToDeg));
            yield return Settle("16_sky_galactic_center");
            // 17 ~ 19. 화면: 목록 · 조작법 · 메뉴
            yield return Near(s.Find("jupiter"), 6, 0.7, 10, 40, 1f, "17_ui_jupiter");
            _g.ListOpen = true;
            yield return Settle("18_ui_list");
            _g.ListOpen = false;
            _g.HelpOpen = true;
            yield return Settle("19_ui_help");
            _g.HelpOpen = false;
            _g.MenuOpen = true;
            yield return Settle("19b_ui_menu");
            _g.SettingsOpen = true;
            yield return Settle("19c_ui_settings");
            {
                // 막대 가운데를 누르면 50
                var before = SoundSettings.Get(SoundGroup.Music);
                var root = Object.FindFirstObjectByType<UnityEngine.UIElements.UIDocument>().rootVisualElement;
                var bar = UnityEngine.UIElements.UQueryExtensions.Q(root, null, "vol-hit");
                var at = bar.worldBound.center;
                using (var e = UnityEngine.UIElements.PointerDownEvent.GetPooled(new Event { type = EventType.MouseDown, button = 0, mousePosition = at }))
                {
                    e.target = bar;
                    bar.SendEvent(e);
                }
                using (var e = UnityEngine.UIElements.PointerUpEvent.GetPooled(new Event { type = EventType.MouseUp, button = 0, mousePosition = at }))
                {
                    e.target = bar;
                    bar.SendEvent(e);
                }
                yield return null;
                var after = SoundSettings.Get(SoundGroup.Music);
                SoundSettings.Set(SoundGroup.Music, before);
                SoundSettings.Save();
                Assert.AreEqual(0.5f, after, 0.02f, "소리 막대를 누르면 그 자리 값으로");
            }
            _g.MenuOpen = false;
            yield return null;
            Assert.IsFalse(_g.SettingsOpen, "메뉴를 닫으면 설정도 닫힌다");
            // 소리: 목성 곁이면 목성 소리, 멀리 있는 천체도 선택 시점으로 가까이 보면 그 소리 (우주선 소리는 안 들린다)
            var jup = s.Find("jupiter");
            var saturn = s.Find("saturn");
            for (var i = 0; i < 40; i++) { _g.StepForCapture(default, 0.1f); yield return null; }
            Assert.Greater(_g.Sound.LevelOf(jup), 0.5f, "가까운 천체 소리");
            Assert.Greater(_g.Sound.ShipLevel, 0.9f);
            Selection.Select(saturn);
            _g.CmdSetView(ViewMode.Selected);
            _g.Rig.PivotZoom = 1f;
            for (var i = 0; i < 60; i++) { _g.StepForCapture(default, 0.1f); yield return null; }
            Assert.Greater(_g.Sound.LevelOf(saturn), 0.9f, "선택 시점으로 가까이 본 천체 소리");
            Assert.AreEqual(0, _g.Sound.LevelOf(jup), 1e-4);
            Assert.AreEqual(0, _g.Sound.ShipLevel, 1e-4);
            var playing = 0;
            foreach (var src in Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None))
                if (src.isPlaying && src.clip != null) playing++;
            Debug.Log($"[Capture] audio sources playing: {playing}");
            Assert.GreaterOrEqual(playing, 5);
            _g.CmdSetView(ViewMode.Free);
            // 20. 진행 방향 선 (스로틀로 날아가는 중)
            _g.Ship.CancelAutopilot();
            if (_g.Ship.FollowBody != null)
                _g.Ship.ToggleFollow(null);
            _g.Ship.Teleport(earth.Position + new Vec3d(0, 0, 5e8), Quaternion.LookRotation(Vector3.right, Vector3.up));
            _g.Rig.Zoom = 3f;
            _g.Rig.Orbit = new Vector2(25, 30);
            for (var i = 0; i < 30; i++)
            {
                _g.StepForCapture(new ShipInput { ThrottleUp = true }, 0.05f);
                yield return null;
            }
            yield return Shot("20_heading_line");
            // 21~23. 우주선: 멈춤 (불꽃 꺼짐) · 순항 · 부스트 (레이저 줄기)
            _g.Ship.StopHere(_g.System);
            for (var i = 0; i < 40; i++)
            {
                _g.StepForCapture(default, 0.05f);
                yield return null;
            }
            _g.Rig.Zoom = 1.1f;
            _g.Rig.Orbit = new Vector2(22, 140);
            yield return Shot("21_ship_idle");
            _g.Rig.Orbit = new Vector2(22, -40);
            yield return Shot("21b_ship_idle_lit");
            for (var i = 0; i < 40; i++)
            {
                _g.StepForCapture(new ShipInput { ThrottleUp = true }, 0.05f);
                yield return null;
            }
            _g.Rig.Orbit = new Vector2(12, 150);
            yield return Shot("22_ship_cruise");
            for (var i = 0; i < 40; i++)
            {
                _g.StepForCapture(new ShipInput { Boost = true }, 0.05f);
                yield return null;
            }
            _g.Rig.Zoom = 3.5f;
            _g.Rig.Orbit = new Vector2(14, 135);
            yield return Shot("23_ship_boost");

            // 선택 시점: 고른 천체 둘레를 돈다
            var jupiter = _g.System.Find("jupiter");
            Selection.Select(jupiter);
            _g.Rig.SetMode(ViewMode.Selected, _g.Ship.Rotation, _g.Ship.Position, jupiter);
            yield return Settle("24_view_selected_jupiter");
            // 런처 배경: UI · 궤도선 · 이름표 없이 목성만 (태양 쪽에서 비스듬히)
            {
                _g.UiHidden = true; _g.Overlay = false; _g.Labels = false;
                var o0 = _g.Rig.Orbit;
                _g.Rig.PivotZoom = 0.95f;
                _g.Rig.Orbit = new Vector2(6, o0.y + 40);
                yield return Settle("90_launcher_bg_a");
                _g.Rig.Orbit = new Vector2(6, o0.y - 40);
                yield return Settle("90_launcher_bg_b");
                _g.Rig.Orbit = new Vector2(10, o0.y + 20);
                yield return Settle("90_launcher_bg_c");
                _g.Rig.Orbit = o0; _g.Rig.PivotZoom = 1f;
                _g.UiHidden = false; _g.Overlay = true; _g.Labels = true;
            }
            _g.Rig.Orbit = new Vector2(20, _g.Rig.Orbit.y + 120);
            _g.Rig.PivotZoom = 0.6f;
            yield return Settle("24b_view_selected_jupiter_turned");
            var ceres = _g.System.Find("mp_1");
            Selection.Select(ceres);
            _g.Rig.SetMode(ViewMode.Selected, _g.Ship.Rotation, _g.Ship.Position, ceres);
            yield return Settle("25_card_ceres");
            var luna = _g.System.Find("sat_301");
            Selection.Select(luna);
            yield return Settle("25b_card_moon");
            _g.Rig.SetMode(ViewMode.Chase, _g.Ship.Rotation, _g.Ship.Position, luna);

            // 소행성대: 이름 있는 소천체를 화면에서 클릭해 고른다
            var cat = _g.Catalog;
            var vestaIdx = -1;
            for (var i = 0; i < cat.Count; i++) if (cat.Number(i) == 4) vestaIdx = i;
            var vesta = _g.SelectCatalog(vestaIdx);
            _g.Rig.SetMode(ViewMode.Selected, _g.Ship.Rotation, _g.Ship.Position, vesta);
            _g.Rig.PivotZoom = 2e4f; // 베스타에서 약 0.1 AU 밖
            _g.Rig.Orbit = new Vector2(30, _g.Rig.Orbit.y + 90); // 소행성대를 따라 비스듬히
            yield return Settle("26_belt_view");
            // 화면에 보이는 이름 있는 소천체 하나를 골라 그 화면 위치를 클릭
            var pick = typeof(GameRoot).GetMethod("PickAt", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var camPos = _g.Rig.Position;
            string target = null;
            for (var i = 0; i < cat.Count && target == null; i++)
            {
                if (cat.Number(i) == 4) continue;
                var rel = (_g.System.Sun.Position + cat.HeliocentricPosition(i, _g.Clock.Seconds) - camPos).ToVector3();
                var sp = _g.Cam.WorldToScreenPoint(rel);
                if (sp.z > 0 && sp.x > 300 && sp.x < _g.Cam.pixelWidth * 0.7f && sp.y > 150 && sp.y < _g.Cam.pixelHeight - 150)
                {
                    target = cat.Name(i);
                    pick.Invoke(_g, new object[] { new Vector2(sp.x, sp.y) });
                }
            }
            Debug.Log($"[Capture] clicked near {target}, selected {Selection.Name}");
            var beforeDist = CameraRig.PivotBaseDistance(vesta) * 2e4;
            var beforeOrbit = _g.Rig.Orbit;
            yield return Settle("26b_belt_picked");
            // 선택 시점에서 다른 천체를 골라도 줌(카메라 ~ 중심 거리)은 그대로
            var afterDist = CameraRig.PivotBaseDistance(_g.Rig.Pivot) * _g.Rig.PivotZoom;
            Debug.Log($"[Capture] pivot distance before {beforeDist:E3} m, after {afterDist:E3} m ({_g.Rig.Pivot?.Name})");
            Assert.AreNotEqual(vesta, _g.Rig.Pivot);
            Assert.AreEqual(1.0, afterDist / beforeDist, 1e-3);
            Assert.AreEqual(beforeOrbit.x, _g.Rig.Orbit.x, 1e-3); // 보는 각도도 그대로
            Assert.AreEqual(beforeOrbit.y, _g.Rig.Orbit.y, 1e-3);

            // 26c. 작은 소행성을 선택 시점으로 (점이 두 번 찍히지 않는지): 목록의 소행성은 점 목록에서 빠진다
            Debug.Log($"[Capture] hidden dots before {_g.Asteroids.HiddenCount}");
            var tested = 0;
            var egerIdx = -1;
            for (var i = 0; i < cat.Count; i++)
            {
                if (cat.Number(i) == 3103) egerIdx = i;
                if (i % 2600 != 7 || _g.System.Find(cat.Id(i)) != null) continue;
                var n0 = _g.Asteroids.HiddenCount;
                _g.SelectCatalog(i);
                Assert.AreEqual(n0 + 1, _g.Asteroids.HiddenCount, cat.Name(i));
                tested++;
            }
            Assert.Greater(tested, 5);
            var eger = _g.SelectCatalog(egerIdx);
            _g.Rig.SetMode(ViewMode.Selected, _g.Ship.Rotation, _g.Ship.Position, eger);
            _g.Rig.PivotZoom = (float)(1.218e6 / CameraRig.PivotBaseDistance(eger));
            yield return Settle("26c_small_asteroid");

            // 27. 목록 묶음: 접힌 상태 → 카이퍼 벨트(명왕성 위성까지) → 혜성 (핼리 고름)
            var ui = SolarVoyage.Client.Ui.UiRoot.Instance;
            var groups = (System.Collections.Generic.HashSet<string>)typeof(SolarVoyage.Client.Ui.UiRoot)
                .GetField("_expandedGroups", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(ui);
            var moonsOpen = (System.Collections.Generic.HashSet<Body>)typeof(SolarVoyage.Client.Ui.UiRoot)
                .GetField("_expanded", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(ui);
            var rebuild = typeof(SolarVoyage.Client.Ui.UiRoot).GetMethod("RebuildTree", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            _g.ListOpen = true;
            groups.Clear();
            rebuild.Invoke(ui, null);
            yield return Settle("27_list_groups");
            groups.Add("minor:KuiperBelt");
            moonsOpen.Add(_g.System.Find("mp_134340"));
            Selection.Select(_g.System.Find("mp_134340"));
            rebuild.Invoke(ui, null);
            yield return Settle("27b_list_kuiper");
            groups.Clear();
            groups.Add("comets");
            _g.SelectComet(0);
            rebuild.Invoke(ui, null);
            var tree = (UnityEngine.UIElements.ListView)typeof(SolarVoyage.Client.Ui.UiRoot)
                .GetField("_tree", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(ui);
            tree.ScrollToItem(tree.itemsSource.Count - 1);
            yield return Settle("27c_list_comets_halley");
            _g.ListOpen = false;
        }

        private IEnumerator Open()
        {
            Directory.CreateDirectory(Dir);
            SceneManager.LoadScene("Main");
            yield return null;
            for (var i = 0; i < 300 && (GameRoot.Instance == null || !GameRoot.Instance.Ready); i++)
                yield return null;
            _g = GameRoot.Instance;
            _g.InputDisabled = true;
            for (var i = 0; i < 10; i++)
                yield return null;
        }

        private static double Date(int y, int m, int d, int h = 0, int mi = 0)
            => SolarVoyage.Core.Time.GameClock.FromDateTime(new System.DateTime(y, m, d, h, mi, 0, System.DateTimeKind.Utc));

        /// <summary>조종석에서 스윙바이를 지난다: 영향권을 드나들 때 화면이 확 돌지 않는다.</summary>
        [UnityTest]
        public IEnumerator Swingby()
        {
            yield return Open();
            _g.Clock.JumpTo(Date(2026, 11, 1));
            _g.System.Update(_g.Clock.Seconds);
            _g.Ship.Step(default, 0, 0, _g.System);
            Selection.Select(_g.System.Find("mars"));
            _g.CmdPlan();
            for (var i = 0; i < 1500 && _g.Plan.Routes == null; i++)
                yield return null;
            var tour = _g.Plan.Routes.Find(r => r.Kind == RouteKind.PlanetAssist);
            Assert.IsTrue(tour.Possible, tour.Problem);
            _g.Plan.Choose(tour);
            _g.Plan.Go();
            var route = _g.Ship.Route;
            var flyby = route.Points.Find(p => p.Flyby);
            var i0 = route.Path.Segments.FindIndex(s => s.Center == flyby.Body && System.Math.Abs(s.End - flyby.Time) < 1);
            double enter = route.Path.Segments[i0].Start, leave = route.Path.Segments[i0 + 1].End;
            _g.CmdCockpit();
            foreach (var (name, at) in new[] { ("34a_swingby_enter", enter), ("34c_swingby_leave", leave) })
            {
                _g.Clock.JumpTo(at - 3600);
                _g.Clock.SetWarp(4); // 1초 = 1시간
                for (var k = 0; k < 60; k++) _g.StepForCapture(default, 0.005f);
                _g.Clock.SetWarp(0);
                yield return Settle(name + "_before");
                _g.Clock.SetWarp(4);
                var last = _g.Rig.Rotation;
                var worst = 0f;
                for (var k = 0; k < 120; k++)
                {
                    _g.StepForCapture(default, 1 / 60f);
                    worst = Mathf.Max(worst, Quaternion.Angle(last, _g.Rig.Rotation));
                    last = _g.Rig.Rotation;
                }
                Assert.Greater(_g.Clock.Seconds, at);
                Debug.Log($"[SWINGBY] {name} {worst:0.00} deg/frame");
                Assert.Less(worst, 3f);
                _g.Clock.SetWarp(0);
                yield return Settle(name + "_after");
            }
        }

        /// <summary>궤도 계산 · 자동 비행 · 중력 비행.</summary>
        [UnityTest]
        public IEnumerator Flight()
        {
            yield return Open();
            _g.Clock.JumpTo(Date(2026, 11, 1));
            _g.System.Update(_g.Clock.Seconds);
            _g.Ship.Step(default, 0, 0, _g.System);
            var mars = _g.System.Find("mars");
            Selection.Select(mars);
            _g.CmdPlan();
            Assert.IsTrue(_g.PlanOpen);
            for (var i = 0; i < 1500 && _g.Plan.Routes == null; i++)
                yield return null;
            Assert.IsNotNull(_g.Plan.Routes, "계산이 끝난다");
            Assert.IsNotNull(_g.Plan.Chosen);
            _g.Rig.Zoom = 1.6e10f;
            _g.Rig.Orbit = new Vector2(70, 0);
            yield return Settle("30_plan_mars");
            var moonRoute = _g.Plan.Routes.Find(r => r.Kind == RouteKind.MoonAssist);
            if (moonRoute is { Possible: true })
            {
                _g.Plan.Choose(moonRoute);
                _g.Rig.Zoom = 3e7f;
                yield return Settle("30b_plan_moon_assist");
            }
            var tour = _g.Plan.Routes.Find(r => r.Kind == RouteKind.PlanetAssist);
            if (tour is { Possible: true })
            {
                _g.Plan.Choose(tour);
                _g.Rig.Zoom = 1.6e10f;
                yield return null;
                yield return null;
                UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.ScrollView>(UnityEngine.UIElements.UQueryExtensions.Q(
                    Object.FindFirstObjectByType<UnityEngine.UIElements.UIDocument>().rootVisualElement, null, "plan-panel"), null, (string)null).scrollOffset = new Vector2(0, 330);
                yield return Settle("30b2_plan_swingby_purpose");
            }
            // 달이 맞는 자리에 없는 날: 가장 가까운 출발일을 알려 준다
            _g.Plan.SetDate(Date(2026, 12, 18));
            for (var i = 0; i < 3000 && _g.Plan.Routes == null; i++)
                yield return null;
            Assert.IsTrue(_g.Plan.Routes.Exists(r => r.Later), "나중에 떠나는 길이 있다");
            _g.Plan.Choose(_g.Plan.Routes.Find(r => r.Kind == RouteKind.Straight)); // 자세한 값이 짧은 길을 골라 아래 카드가 보이게
            for (var i = 0; i < 10; i++)
                yield return null;
            UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.ScrollView>(UnityEngine.UIElements.UQueryExtensions.Q(
                Object.FindFirstObjectByType<UnityEngine.UIElements.UIDocument>().rootVisualElement, null, "plan-panel"), null, (string)null).scrollOffset = new Vector2(0, 2000);
            yield return Settle("30b3_plan_swingby_later");
            _g.Plan.Choose(_g.Plan.Routes[0]);
            _g.Plan.SetDate(0);
            for (var i = 0; i < 3000 && _g.Plan.Routes == null; i++)
                yield return null;
            Assert.AreNotEqual(RouteKind.Straight, _g.Plan.Chosen.Kind);
            _g.Plan.Choose(_g.Plan.Routes[0]);
            _g.Rig.Zoom = 4e5f;
            yield return Settle("30c_plan_departure");
            // 출발: 자리가 튀지 않고, 가장 빠른 배속에서도 화성에 닿는다
            var before = _g.Ship.Position;
            _g.Plan.Go();
            Assert.AreEqual(AutopilotMode.Route, _g.Ship.Autopilot);
            Assert.IsTrue(_g.PlanOpen, "출발해도 길 정보가 남는다");
            _g.StepForCapture(default, 0.0001f);
            Assert.Less((_g.Ship.Position - before).Magnitude, 2e4);
            var route = _g.Ship.Route;
            _g.Clock.SetWarp(99);
            for (var i = 0; i < 4000 && _g.Clock.Seconds < route.Depart + 2 * Units.Day; i++)
                _g.StepForCapture(default, 0.02f);
            _g.Clock.SetWarp(0);
            _g.Rig.Zoom = 4e6f;
            yield return Settle("31_route_leaving_earth");
            _g.Clock.SetWarp(99);
            for (var i = 0; i < 20000 && _g.Clock.Seconds < (route.Depart + route.Arrive) / 2; i++)
                _g.StepForCapture(default, 0.05f);
            _g.Clock.SetWarp(0);
            _g.Rig.Zoom = 1.6e10f;
            yield return Settle("31b_route_midway");
            Assert.IsTrue(_g.PlanOpen);
            _g.CmdPlan();
            Assert.IsFalse(_g.PlanOpen);
            yield return Settle("31b2_route_midway_closed");
            _g.CmdPlan();
            _g.Clock.SetWarp(99);
            for (var i = 0; i < 20000 && _g.Clock.Seconds < route.Arrive - 0.1 * Units.Day; i++)
                _g.StepForCapture(default, 0.05f);
            _g.Clock.SetWarp(0);
            _g.Rig.Zoom = 3e6f;
            yield return Settle("31c_route_mars_arrival");
            _g.Clock.SetWarp(99);
            for (var i = 0; i < 20000 && _g.Ship.Autopilot == AutopilotMode.Route; i++)
                _g.StepForCapture(default, 0.05f);
            _g.Clock.SetWarp(0);
            Assert.IsTrue(_g.Ship.Orbiting);
            Assert.AreEqual(mars, _g.Ship.Target);
            _g.Rig.Zoom = 1.5e5f;
            yield return Settle("31d_mars_orbit");
            Assert.IsFalse(_g.PlanOpen, "도착하면 닫힌다");

            // 중력 비행: 선회를 풀면 궤도가 이어진다
            _g.CmdGravity();
            _g.Ship.CancelAutopilot();
            _g.StepForCapture(default, 0.01f);
            Assert.IsTrue(_g.Ship.InGravity);
            _g.Plan.PredictNow();
            yield return Settle("32_gravity_orbit");
            for (var i = 0; i < 60; i++)
                _g.StepForCapture(new ShipInput { ThrottleUp = true, Yaw = 0.4f }, 0.05f);
            _g.Plan.PredictNow();
            yield return Settle("32b_gravity_thrust");
            _g.CmdStop();
            for (var i = 0; i < 3000; i++)
                _g.StepForCapture(default, 0.1f);
            _g.Plan.PredictNow();
            _g.Rig.Zoom = 4e5f;
            yield return Settle("32c_gravity_falling");
            _g.Rig.Zoom = 1.2f;
            _g.Rig.Orbit = new Vector2(15, 60);
            yield return Settle("32d_gravity_ship");
            _g.CmdGravity();
            Assert.IsFalse(_g.Ship.InGravity);
        }

        /// <summary>실제 탐사선 재현: 목록, 탐사선마다 모델, 이름난 장면, 끝내면 원래대로.</summary>
        [UnityTest]
        public IEnumerator Probes()
        {
            yield return Open();
            _g.CmdProbes();
            yield return Settle("40_probe_list");
            var t0 = _g.Clock.Seconds;
            var p0 = _g.Ship.Position;
            var rig0 = (_g.Rig.Zoom, _g.Rig.Orbit);
            foreach (var p in _g.Probes.Probes)
            {
                _g.StartReplay(p);
                Assert.IsNotNull(_g.Replay, p.name);
                yield return Settle("41_" + p.id + "_start");
                _g.ProbesOpen = false;
                _g.Rig.Zoom = 0.9f;
                _g.Replay.Seek((p.Path.Start + p.Path.End) / 2);
                var toSun = (-_g.Replay.Position).Normalized;
                _g.Rig.Orbit = new Vector2(18, (float)(System.Math.Atan2(-toSun.x, -toSun.z) * Units.RadToDeg) + 50);
                yield return Settle("42_" + p.id + "_model");
                // 사건마다 건너뛰기가 된다
                for (var i = 0; i < p.events.Length; i++)
                {
                    _g.Replay.GoToEvent(i);
                    _g.StepForCapture(default, 0.0001f);
                    Assert.IsFalse(double.IsNaN(_g.Replay.Position.x), p.name + i);
                }
            }
            IEnumerator Scene(string id, double t, float zoom, Vector2 orbit, string name, bool list = false)
            {
                if (_g.Replay?.Probe.id != id) _g.StartReplay(_g.Probes.Find(id));
                _g.ProbesOpen = list;
                _g.Replay.Seek(t);
                _g.Rig.Zoom = zoom;
                _g.Rig.Orbit = orbit;
                yield return Settle(name);
            }
            yield return Scene("voyager1", Date(1979, 3, 5, 9), 3e7f, new Vector2(25, 30), "43_voyager1_jupiter", true);
            yield return Scene("voyager1", Date(1980, 11, 12, 20), 3e7f, new Vector2(30, 60), "43b_voyager1_saturn");
            yield return Scene("voyager2", Date(1989, 8, 25, 4), 2e10f, new Vector2(60, 0), "43c_voyager2_grand_tour");
            yield return Scene("cassini", Date(2008, 6, 1), 3e8f, new Vector2(40, 0), "43d_cassini_orbits");
            yield return Scene("parker", Date(2024, 12, 24, 11), 5e9f, new Vector2(60, 0), "43e_parker");
            yield return Scene("danuri", Date(2022, 10, 1), 3e8f, new Vector2(70, 0), "43f_danuri");
            yield return Scene("apollo11", Date(1969, 7, 18), 1e8f, new Vector2(70, 0), "43g_apollo_path");
            _g.ExitReplay();
            yield return null;
            Assert.IsNull(_g.Replay);
            Assert.AreEqual(t0, _g.Clock.Seconds, 60, "원래 시각으로");
            Assert.AreEqual(rig0.Zoom, _g.Rig.Zoom, 1e-3f);
            Assert.IsTrue(_g.Ship.Orbiting);
            Assert.Less((_g.Ship.Position - p0).Magnitude, 5e6);
            yield return Settle("44_back_home");
        }

        /// <summary>천체 근처 (반지름 × k), 태양 쪽에서 sunSide 비율, 카메라 기울기 · 방위 오프셋.</summary>
        private IEnumerator Near(Body b, double radiiAway, double sunSide, float pitch, float yawOffset, float zoom, string name, bool lookAtSun = false)
        {
            var toSun = (_g.System.Sun.Position - b.Position).Normalized;
            var side = Vec3d.Cross(Vec3d.Up, toSun).Normalized;
            var dir = (toSun * sunSide + side * System.Math.Sqrt(System.Math.Max(0, 1 - sunSide * sunSide))).Normalized;
            var pos = b.Position + dir * (b.Radius * radiiAway);
            _g.Ship.CancelAutopilot();
            if (_g.Ship.FollowBody != null)
                _g.Ship.ToggleFollow(null);
            var look = lookAtSun ? (_g.System.Sun.Position - pos).Normalized : (b.Position - pos).Normalized;
            _g.Ship.Teleport(pos, Quaternion.LookRotation(Vec3d.Cross(look, Vec3d.Up).ToVector3(), Vector3.up));
            _g.Ship.ToggleFollow(b);
            Selection.Select(b);
            _g.Rig.Zoom = zoom;
            var yaw = (float)(System.Math.Atan2(look.x, look.z) * Units.RadToDeg) + yawOffset * 0.1f;
            var p = -(float)(System.Math.Asin(look.y) * Units.RadToDeg) + pitch * 0.3f;
            _g.Rig.Orbit = new Vector2(p, yaw);
            yield return Settle(name);
        }

        private IEnumerator Load()
        {
            Directory.CreateDirectory(Dir);
            SceneManager.LoadScene("Main");
            yield return null;
            for (var i = 0; i < 300 && (GameRoot.Instance == null || !GameRoot.Instance.Ready); i++)
                yield return null;
            _g = GameRoot.Instance;
            Assert.IsNotNull(_g);
            _g.InputDisabled = true;
            for (var i = 0; i < 10; i++)
                yield return null;
        }

        private IEnumerator Settle(string name)
        {
            for (var i = 0; i < 4; i++)
            {
                _g.StepForCapture(default, 0.0001f);
                yield return null;
            }
            yield return Shot(name);
        }

        private IEnumerator Shot(string name)
        {
            yield return null;
            var cam = _g.Cam;
            // 화면(UI)도 같은 크기 텍스처에 그려서 합친다.
            var ui = Object.FindFirstObjectByType<SolarVoyage.Client.Ui.UiRoot>();
            var uiRt = new RenderTexture(1600, 900, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            if (ui != null)
            {
                ui.Panel.targetTexture = uiRt;
                ui.Panel.clearColor = true;
                ui.Panel.colorClearValue = new Color(0, 0, 0, 0);
                cam.targetTexture = new RenderTexture(1600, 900, 24);
                _g.StepForCapture(default, 0.0001f);
                yield return null;
                yield return null;
                var old = cam.targetTexture;
                cam.targetTexture = null;
                old.Release();
            }
            var desc = new RenderTextureDescriptor(1600, 900, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB,
                UnityEngine.Experimental.Rendering.GraphicsFormat.D32_SFloat_S8_UInt) { msaaSamples = 1 };
            var rt = new RenderTexture(desc);
            cam.targetTexture = rt;
            _g.StepForCapture(default, 0.0001f);
            cam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            if (ui != null)
            {
                RenderTexture.active = uiRt;
                var u = new Texture2D(uiRt.width, uiRt.height, TextureFormat.RGBA32, false);
                u.ReadPixels(new Rect(0, 0, uiRt.width, uiRt.height), 0, 0);
                u.Apply();
                var a = tex.GetPixels();
                var b = u.GetPixels();
                for (var i = 0; i < a.Length; i++)
                    a[i] = new Color(b[i].r + a[i].r * (1 - b[i].a), b[i].g + a[i].g * (1 - b[i].a), b[i].b + a[i].b * (1 - b[i].a));
                tex.SetPixels(a);
                tex.Apply();
                Object.Destroy(u);
                ui.Panel.targetTexture = null;
                ui.Panel.clearColor = false;
            }
            RenderTexture.active = prev;
            cam.targetTexture = null;
            File.WriteAllBytes(Path.Combine(Dir, name + ".png"), tex.EncodeToPNG());
            Object.Destroy(tex);
            rt.Release();
            uiRt.Release();
            Debug.Log("[Capture] " + name);
        }
    }
}
