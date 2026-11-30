using System.Collections;
using System.IO;
using NUnit.Framework;
using SolarVoyage.Client;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Flight;
using SolarVoyage.Core.Math;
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

        [UnityTest]
        public IEnumerator Capture()
        {
            Directory.CreateDirectory(Dir);
            SceneManager.LoadScene("Main");
            for (var i = 0; i < 300 && (GameRoot.Instance == null || !GameRoot.Instance.Ready); i++)
                yield return null;
            _g = GameRoot.Instance;
            Assert.IsNotNull(_g);
            _g.InputDisabled = true;
            for (var i = 0; i < 10; i++)
                yield return null;

            // 1. 시작 화면: 지구 선회
            yield return Shot("01_start_earth_orbit");

            var s = _g.System;
            var earth = s.Find("earth");
            var moon = s.Bodies.Find(b => b.English == "Moon");

            // 2. 지구 가까이 (우주선이 크게)
            yield return Near(earth, 2.2, 0.85, 40, -60, 1.2f, "02_earth_close");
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
            _g.Rig.Zoom = 1.6e10f;
            yield return Settle("15_outer_system_overview");
            // 16. 지구에서 하늘 (은하수 방향 — 궁수자리 쪽)
            _g.Ship.Teleport(earth.Position + new Vec3d(0, 0, 3e7), Quaternion.identity);
            _g.Rig.Zoom = 1;
            var gc = Frames.FromRaDec(266.4 * Units.DegToRad, -28.9 * Units.DegToRad);
            _g.Rig.Orbit = new Vector2(-(float)(System.Math.Asin(gc.y) * Units.RadToDeg), (float)(System.Math.Atan2(gc.x, gc.z) * Units.RadToDeg));
            yield return Settle("16_sky_galactic_center");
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
            RenderTexture.active = prev;
            cam.targetTexture = null;
            File.WriteAllBytes(Path.Combine(Dir, name + ".png"), tex.EncodeToPNG());
            Object.Destroy(tex);
            rt.Release();
            Debug.Log("[Capture] " + name);
        }
    }
}
