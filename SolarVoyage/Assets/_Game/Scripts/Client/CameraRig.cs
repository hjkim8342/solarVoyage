using SolarVoyage.Core.Data.Tuning;
using SolarVoyage.Core.Math;
using UnityEngine;

namespace SolarVoyage.Client
{
    /// <summary>
    /// 3인칭 카메라: 우주선 둘레. spaceGame과 같은 조작.
    /// - 자유 시점(기본): 태양계(황도면) 기준으로 고정, 드래그로만 바뀐다.
    /// - 고정 시점(V): 우주선 뒤에 붙어 회전을 따라간다.
    /// - 휠: 거리. 멀리 빼면 태양계 전체를 내려다볼 수 있다.
    /// </summary>
    public sealed class CameraRig
    {
        public const float OrbitSensitivity = 0.4f;
        public const float MinZoom = 0.6f;
        public const float MaxZoom = 2e11f;
        public const float DefaultPitch = 12f;

        public float Zoom { get; set; } = 1f;
        /// <summary>(아래로 기울기, 방위) 도.</summary>
        public Vector2 Orbit { get; set; } = new(DefaultPitch, 0);
        public bool ChaseView { get; private set; }
        public Vec3d Position { get; private set; }
        public Quaternion Rotation { get; private set; } = Quaternion.identity;
        public double DistanceToShip { get; private set; }

        private float _smoothZoom = 1f;
        private Quaternion _follow = Quaternion.identity;

        public static float BaseDistance => FlightTuning.ShipLength * 1.7f;

        public void ToggleChase(Quaternion shipRotation)
        {
            ChaseView = !ChaseView;
            Reset(shipRotation);
        }

        public void Reset(Quaternion shipRotation)
        {
            _follow = shipRotation;
            if (ChaseView)
            {
                Orbit = new Vector2(DefaultPitch, 0);
            }
            else
            {
                var fwd = shipRotation * Vector3.forward;
                Orbit = new Vector2(DefaultPitch, Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg);
            }
        }

        public void Rotate(Vector2 deltaPixels)
        {
            if (ChaseView)
                return;
            var d = deltaPixels * OrbitSensitivity;
            Orbit = new Vector2(Mathf.Clamp(Orbit.x - d.y, -89f, 89f), Mathf.Repeat(Orbit.y + d.x + 180f, 360f) - 180f);
        }

        public void Scroll(float notches)
        {
            if (Mathf.Abs(notches) < 0.01f)
                return;
            // 휠 한 칸에: 우주선 가까이 7.5%, 그보다 멀면 20% (행성 · 태양계 크기에서도 세밀하게).
            // 예전에는 입력이 들어온 프레임마다 한 단계씩 바꿔서, 트랙패드로 한 번 쓸면 최대까지 튀었다.
            var step = Zoom < 40f ? 1.075f : 1.2f;
            Zoom = Mathf.Clamp(Zoom * Mathf.Pow(step, -notches), MinZoom, MaxZoom);
        }

        public void Update(Vec3d shipPos, Quaternion shipRot, float dt)
        {
            _follow = Quaternion.Slerp(_follow, shipRot, 1f - Mathf.Exp(-10f * dt));
            _smoothZoom = Mathf.Exp(Mathf.Lerp(Mathf.Log(_smoothZoom), Mathf.Log(Zoom), 1f - Mathf.Exp(-12f * dt)));
            var orbit = Quaternion.Euler(Orbit.x, Orbit.y, 0);
            Rotation = ChaseView ? _follow * orbit : orbit;
            DistanceToShip = BaseDistance * (double)_smoothZoom;
            Position = shipPos - Vec3d.Rotate(Rotation, new Vec3d(0, 0, 1)) * DistanceToShip;
        }

        /// <summary>카메라 그리기 범위: 가까이 있는 표면과 우주선을 자르지 않게.</summary>
        public static void SetClipPlanes(Camera cam, double distanceToShip, double nearestSurface)
        {
            var near = System.Math.Min(distanceToShip * 0.05, System.Math.Max(nearestSurface * 0.2, 0.05));
            cam.nearClipPlane = (float)System.Math.Clamp(near, 0.05, 1e7);
            cam.farClipPlane = 1e14f;
        }
    }
}
