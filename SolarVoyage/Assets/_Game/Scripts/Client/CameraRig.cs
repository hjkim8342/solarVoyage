using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Data.Tuning;
using SolarVoyage.Core.Math;
using UnityEngine;

namespace SolarVoyage.Client
{
    public enum ViewMode { Chase, Free, Selected, Cockpit }

    /// <summary>
    /// 3인칭 카메라. V로 고정 → 자유 → 선택 → 고정 … 차례로 바꾼다.
    /// - 고정 시점: 우주선 뒤에 붙어 회전을 따라간다.
    /// - 자유 시점(기본): 우주선 둘레, 태양계(황도면) 기준으로 고정, 드래그로만 바뀐다.
    /// - 선택 시점: 고른 천체 둘레를 자유 시점처럼 돈다 (드래그 회전, 휠 거리). 고른 천체가 없으면 건너뛴다.
    /// - 조종석 시점(Y): 우주선 기수 끝에서 정면을 본다. 우주선은 그리지 않아 화면 전체가 바깥이다 (2026-12-06). 드래그로 고개를 돌린다. Y를 다시 누르면 하던 시점으로.
    /// - 휠: 거리. 멀리 빼면 태양계 전체를 내려다볼 수 있다 (조종석에서는 쓰지 않는다).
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
        public ViewMode Mode { get; private set; } = ViewMode.Free;
        public bool ChaseView => Mode == ViewMode.Chase;
        public bool Cockpit => Mode == ViewMode.Cockpit;
        public string ModeName => Mode switch
        {
            ViewMode.Chase => "고정 시점", ViewMode.Selected => "선택 시점", ViewMode.Cockpit => "조종석 시점", _ => "자유 시점",
        };

        /// <summary>조종석 눈 위치 (우주선 기준, m): 기수 끝 (ShipMeshes.Fuselage 앞끝 z 21) 조금 앞. 우주선은 숨긴다.</summary>
        public static readonly Vec3d CockpitEye = new(0, 0, 21.5);
        /// <summary>선택 시점의 중심 천체.</summary>
        public Body Pivot { get; private set; }
        /// <summary>선택 시점 거리 배수 (1 = 천체 반지름의 3배).</summary>
        public float PivotZoom { get; set; } = 1f;
        public Vec3d Position { get; private set; }
        public Quaternion Rotation { get; private set; } = Quaternion.identity;
        public double DistanceToShip { get; private set; }

        private float _smoothZoom = 1f;
        private float _smoothPivotZoom = 1f;
        private Vector2 _shipOrbit = new(DefaultPitch, 0); // 선택 시점에 들어가기 전 우주선 둘레 각도
        private Quaternion _follow = Quaternion.identity;
        // 조종석에 들어가기 전 시점 (Y로 나오면 되돌린다)
        private ViewMode _beforeCockpit = ViewMode.Free;
        private Vector2 _orbitBeforeCockpit;
        private Body _pivotBeforeCockpit;

        /// <summary>따라가는 것의 크기 (m): 내 우주선, 재현 중에는 탐사선.</summary>
        public float SubjectLength { get; set; } = FlightTuning.ShipLength;
        public float BaseDistance => SubjectLength * 1.7f;
        /// <summary>가장 멀리 뺄 수 있는 배수 (따라가는 것의 크기와 상관없이 같은 거리까지).</summary>
        private float ZoomLimit => MaxZoom * (FlightTuning.ShipLength / SubjectLength);

        /// <summary>시점 상태 (재현에 들어가기 전 시점을 기억했다가 되돌린다).</summary>
        public readonly struct Saved
        {
            public readonly ViewMode Mode;
            public readonly Vector2 Orbit, ShipOrbit;
            public readonly float Zoom, PivotZoom;
            public readonly Body Pivot;
            public Saved(CameraRig r)
            {
                Mode = r.Mode; Orbit = r.Orbit; ShipOrbit = r._shipOrbit; Zoom = r.Zoom; PivotZoom = r.PivotZoom; Pivot = r.Pivot;
            }
        }

        public Saved Save() => new(this);

        public void Restore(Saved s)
        {
            Mode = s.Mode; Orbit = s.Orbit; _shipOrbit = s.ShipOrbit; Zoom = s.Zoom; PivotZoom = s.PivotZoom; Pivot = s.Pivot;
            Snap();
        }

        /// <summary>부드럽게 따라가던 거리를 바로 맞춘다.</summary>
        public void Snap()
        {
            _smoothZoom = Zoom;
            _smoothPivotZoom = PivotZoom;
        }

        /// <summary>다음 시점으로: 고정 → 자유 → 선택 → 고정. 고른 천체가 없으면 선택 시점은 건너뛴다.</summary>
        public void NextMode(Quaternion shipRotation, Vec3d shipPos, Body selected)
        {
            var next = Mode switch { ViewMode.Chase => ViewMode.Free, ViewMode.Free => ViewMode.Selected, _ => ViewMode.Chase };
            if (next == ViewMode.Selected && selected == null)
                next = ViewMode.Chase;
            SetMode(next, shipRotation, shipPos, selected);
        }

        /// <summary>Y: 조종석 시점 ↔ 들어가기 전 시점.</summary>
        public void ToggleCockpit(Quaternion shipRotation, Vec3d shipPos, Body selected)
        {
            if (Cockpit)
            {
                Mode = _beforeCockpit;
                Orbit = _orbitBeforeCockpit;
                Pivot = Mode == ViewMode.Selected ? _pivotBeforeCockpit : null;
                if (Mode == ViewMode.Selected && Pivot == null)
                    SetMode(ViewMode.Free, shipRotation, shipPos, selected);
                _follow = shipRotation;
                return;
            }
            SetMode(ViewMode.Cockpit, shipRotation, shipPos, selected);
        }

        public void SetMode(ViewMode mode, Quaternion shipRotation, Vec3d shipPos, Body selected)
        {
            if (mode == ViewMode.Cockpit && !Cockpit)
            {
                _beforeCockpit = Mode;
                _orbitBeforeCockpit = Orbit;
                _pivotBeforeCockpit = Pivot;
            }
            if (Mode == ViewMode.Free && mode == ViewMode.Selected)
                _shipOrbit = Orbit;
            Mode = mode;
            if (mode == ViewMode.Selected)
                SetPivot(selected, shipPos);
            else
            {
                Pivot = null;
                Reset(shipRotation);
            }
        }

        /// <summary>선택 시점의 중심을 이 천체로. 우주선 쪽에서 천체를 바라보는 방향으로 시작한다.</summary>
        /// <param name="keepDistance">선택 시점에서 다른 천체로 옮길 때: 카메라와 중심 사이 거리(m)와 보는 각도를 그대로 둔다
        /// (거리는 새 천체 표면 아래로 들어가거나 최대 거리를 넘으면 그 끝까지만).</param>
        public void SetPivot(Body body, Vec3d shipPos, bool keepDistance = false)
        {
            var oldDistance = Pivot != null ? PivotBaseDistance(Pivot) * PivotZoom : 0.0;
            Pivot = body;
            PivotZoom = _smoothPivotZoom = 1f;
            if (body == null)
                return;
            if (keepDistance && oldDistance > 0)
            {
                var (min, max) = PivotZoomRange(body);
                PivotZoom = _smoothPivotZoom = Mathf.Clamp((float)(oldDistance / PivotBaseDistance(body)), min, max);
                return; // 각도(Orbit)도 그대로: 같은 방향에서 새 천체를 본다
            }
            var d = body.Position - shipPos;
            if (d.SqrMagnitude < 1)
                return;
            d = d.Normalized;
            Orbit = new Vector2(Mathf.Clamp(-(float)(System.Math.Asin(d.y) * Units.RadToDeg) + 10f, -85f, 85f),
                (float)(System.Math.Atan2(d.x, d.z) * Units.RadToDeg));
        }

        public void Reset(Quaternion shipRotation)
        {
            _follow = shipRotation;
            if (Mode == ViewMode.Selected)
            {
                PivotZoom = 1f;
                return;
            }
            if (Cockpit)
            {
                Orbit = Vector2.zero; // 정면
                return;
            }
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
            if (Mathf.Abs(notches) < 0.01f || Cockpit)
                return;
            // 휠 한 칸에: 우주선 가까이 7.5%, 그보다 멀면 20% (행성 · 태양계 크기에서도 세밀하게).
            // 예전에는 입력이 들어온 프레임마다 한 단계씩 바꿔서, 트랙패드로 한 번 쓸면 최대까지 튀었다.
            if (Mode == ViewMode.Selected && Pivot != null)
            {
                var (min, max) = PivotZoomRange(Pivot);
                PivotZoom = Mathf.Clamp(PivotZoom * Mathf.Pow(1.12f, -notches), min, max);
                return;
            }
            var step = Zoom < 40f ? 1.075f : 1.2f;
            Zoom = Mathf.Clamp(Zoom * Mathf.Pow(step, -notches), MinZoom, ZoomLimit);
        }

        /// <summary>선택 시점 거리 배수 범위: 표면 바로 위(반지름 1.05배)부터 태양계 전체까지.</summary>
        private (float min, float max) PivotZoomRange(Body b)
        {
            var baseDist = PivotBaseDistance(b);
            var min = (float)(b.Radius * 1.05 / baseDist);
            var max = (float)(BaseDistance * (double)ZoomLimit / baseDist);
            return (min, Mathf.Max(min, max));
        }

        /// <summary>선택 시점 기본 거리: 천체 반지름의 3배 (선회 거리와 같다). 아주 작은 천체는 최소 우주선 크기 정도.</summary>
        public static double PivotBaseDistance(Body b) => System.Math.Max(b.Radius * 3, FlightTuning.ShipLength * 1.7f);

        /// <param name="selected">지금 고른 천체 (선택 시점에서 바뀌면 중심을 옮긴다, 없어지면 자유 시점으로)</param>
        public void Update(Vec3d shipPos, Quaternion shipRot, Body selected, float dt)
        {
            if (Mode == ViewMode.Selected && selected != Pivot)
            {
                if (selected == null)
                {
                    Mode = ViewMode.Free;
                    Pivot = null;
                    Orbit = _shipOrbit;
                }
                else
                    SetPivot(selected, shipPos, keepDistance: true);
            }
            _follow = Quaternion.Slerp(_follow, shipRot, 1f - Mathf.Exp(-10f * dt));
            var k = 1f - Mathf.Exp(-12f * dt);
            _smoothZoom = Mathf.Exp(Mathf.Lerp(Mathf.Log(_smoothZoom), Mathf.Log(Zoom), k));
            _smoothPivotZoom = Mathf.Exp(Mathf.Lerp(Mathf.Log(_smoothPivotZoom), Mathf.Log(PivotZoom), k));
            var orbit = Quaternion.Euler(Orbit.x, Orbit.y, 0);
            if (Cockpit)
            {
                // 우주선에 붙은 눈: 우주선 회전 그대로 (Orbit = 고개 돌림)
                Rotation = shipRot * orbit;
                Position = shipPos + Vec3d.Rotate(shipRot, CockpitEye * (SubjectLength / FlightTuning.ShipLength));
                DistanceToShip = 0;
                return;
            }
            Rotation = ChaseView ? _follow * orbit : orbit;
            var fwd = Vec3d.Rotate(Rotation, new Vec3d(0, 0, 1));
            if (Mode == ViewMode.Selected && Pivot != null)
            {
                Position = Pivot.Position - fwd * (PivotBaseDistance(Pivot) * _smoothPivotZoom);
                DistanceToShip = (Position - shipPos).Magnitude;
                return;
            }
            DistanceToShip = BaseDistance * (double)_smoothZoom;
            Position = shipPos - fwd * DistanceToShip;
        }

        /// <summary>카메라 그리기 범위: 가까이 있는 표면과 우주선을 자르지 않게.</summary>
        public static void SetClipPlanes(Camera cam, double distanceToShip, double nearestSurface)
        {
            var near = System.Math.Min(distanceToShip * 0.05, System.Math.Max(nearestSurface * 0.2, 0.05));
            cam.nearClipPlane = (float)System.Math.Clamp(near, 0.05, 1e7);
            cam.farClipPlane = 1e17f; // 약 67만 AU: 갈 수 있는 끝(약 36만 AU) 반대편 끝까지
        }
    }
}
