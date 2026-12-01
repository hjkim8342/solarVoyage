using System;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Data.Tuning;
using SolarVoyage.Core.Math;
using UnityEngine;

namespace SolarVoyage.Core.Flight
{
    public enum AutopilotMode
    {
        None,
        /// <summary>F: 천체(또는 지대의 가장 가까운 지점)로 날아가 멈춘다.</summary>
        Approach,
        /// <summary>G: 선회 거리까지 날아간 뒤 위성처럼 돈다.</summary>
        Orbit,
    }

    /// <summary>
    /// 우주선 비행 (06 문서).
    /// - 속도: 스로틀은 지금 기술 수준(3g, 최고 192 km/s), Shift 부스트는 10초 안에 광속의 99%까지, 떼면 그 속도 유지.
    ///   X는 10초 안에 멈춘다. 진행 방향은 기수 방향을 바로 따른다 (중력 없음, 직선 비행).
    /// - 기준 좌표: 따라가기(T)나 선회 중이면 그 천체 기준, 아니면 태양계 기준. 속도는 기준 좌표에 대한 값.
    /// - 회전 · 스로틀 조작은 현실 시간, 속도 · 위치는 게임 시간으로 움직인다 (배속을 걸어도 조종감은 같다).
    /// </summary>
    public sealed class ShipFlight
    {
        public Vec3d Position { get; private set; }
        public Quaternion Rotation { get; private set; } = Quaternion.identity;
        /// <summary>기수 방향 속도 (m/s, 기준 좌표 기준). 음수 = 후진.</summary>
        public double Speed { get; private set; }
        /// <summary>위아래 평행 이동 속도 (m/s).</summary>
        public double StrafeSpeed { get; private set; }
        /// <summary>스로틀 -0.25 ~ 1.</summary>
        public float Throttle { get; private set; }
        /// <summary>부스트로 올린 뒤 유지하는 속도 (0 = 없음).</summary>
        public double HoldSpeed { get; private set; }
        public bool Boosting { get; private set; }
        public bool FastStopping { get; private set; }

        public Body FollowBody { get; private set; }
        public AutopilotMode Autopilot { get; private set; }
        public Body Target { get; private set; }
        public BeltRegion TargetBelt { get; private set; }
        public bool Orbiting { get; private set; }
        public double OrbitRadius { get; private set; }
        public double OrbitPeriod { get; private set; }
        /// <summary>자동 이동 중 남은 거리 (m) · 도착까지 게임 시간 (초).</summary>
        public double RemainingDistance { get; private set; }
        public double EtaSeconds { get; private set; }
        /// <summary>배속 상한 (자동 이동 · 선회). 없으면 무한.</summary>
        public double WarpCap { get; private set; } = double.PositiveInfinity;

        /// <summary>안내 (경계 · 충돌 · 도착). 화면에 잠깐 띄운다.</summary>
        public event Action<string> Notice;
        /// <summary>F로 도착해서 멈춤 (따라가기 · 선회 버튼을 밝게 표시).</summary>
        public event Action<Body> Arrived;

        private Vector3 _angularVelocity; // 로컬, 도/초
        private Vec3d _offset; // 기준 천체에서의 위치 (따라가기 · 선회 중)
        private Body _frame; // 지금 기준 천체 (null = 태양계)
        // 지난 프레임에 이미 선회 거리(3R) 안에 있던 천체 (F로 들어간 경우 등). 이 천체들은 표면까지만 밀어낸다.
        private readonly System.Collections.Generic.HashSet<Body> _insideKeepOut = new();
        private double _orbitAngle;
        private double _approachAccel;
        private double _userWarp = 1; // 플레이어가 고른 배속 (상한 적용 전)
        private Body _touching; // 지금 비켜 가고 있는 천체 (안내를 한 번만)
        private double _cruise; // 자동 이동 순항 속도 (기본 = 스로틀 최고, 부스트로 올리면 그 속도)
        private bool _followBeforeOrbit;
        /// <summary>선회를 풀면 그 천체를 따라갈지 (선회 중 T로 바꾼다).</summary>
        public bool FollowAfterOrbit => _followBeforeOrbit;

        public ShipFlight(Vec3d position, Quaternion rotation)
        {
            Position = position;
            Rotation = rotation;
        }

        public Vec3d Forward => Vec3d.Rotate(Rotation, new Vec3d(0, 0, 1));
        public Vec3d Up => Vec3d.Rotate(Rotation, new Vec3d(0, 1, 0));
        /// <summary>기준 좌표에 대한 속도 벡터.</summary>
        public Vec3d RelativeVelocity => Forward * Speed + Up * StrafeSpeed;
        /// <summary>태양계 기준 속도.</summary>
        public Vec3d Velocity => RelativeVelocity + (_frame != null ? _frame.Velocity : Vec3d.Zero);
        public Body Frame => _frame;

        // ── 명령 ───────────────────────────────────────────

        // 명령은 서로 바로 바뀐다: F · G · T · X 중 무엇을 누르든 하던 일을 멈추고 바로 새 명령을 한다.
        // 같은 명령을 같은 대상에 다시 누르면 끈다.

        /// <summary>
        /// T: 따라가기. 하던 자동 이동 · 선회는 바로 멈추고 이 천체를 따라간다.
        /// 선회 거리(반지름 3배)보다 멀면 거기까지 가서 붙는다 (true 반환). 가까우면 그 자리에서 붙는다.
        /// </summary>
        public bool Follow(Body body)
        {
            if (body == null)
                return false;
            var approachingIt = Autopilot == AutopilotMode.Approach && Target == body;
            if (!approachingIt)
                CancelAutopilot();
            FollowBody = body;
            var far = (Position - body.Position).Magnitude > StopDistance(body) * 1.05;
            if (approachingIt)
                return true;
            if (far)
                StartApproach(body, null);
            else
                SetFrame(body);
            return far;
        }

        /// <summary>T를 다시: 따라가기 끄기. 그 천체로 가는 중이었으면 그것도 멈춘다. 그 자리(태양계 기준)에 남는다.</summary>
        public void Unfollow()
        {
            var b = FollowBody;
            FollowBody = null;
            if (Autopilot == AutopilotMode.Approach && Target == b)
                CancelAutopilot();
            else if (Autopilot == AutopilotMode.None)
                SetFrame(null);
        }

        /// <summary>테스트 · 캡처용: 이동 없이 그 자리에서 따라가기 켜기/끄기.</summary>
        public void ToggleFollow(Body body)
        {
            if (body == null || body == FollowBody)
            {
                Unfollow();
                return;
            }
            if (Autopilot != AutopilotMode.None && !(Autopilot == AutopilotMode.Approach && Target == body))
                CancelAutopilot();
            FollowBody = body;
            SetFrame(Autopilot == AutopilotMode.Approach && Target != null ? Target : FollowBody);
        }

        /// <summary>F: 접근. 같은 대상으로 가는 중이면 끈다. 다른 대상이면 바로 그쪽으로 바꾼다.</summary>
        public void ToggleApproach(Body body, BeltRegion belt)
        {
            var same = body != null ? body == Target : belt != null && belt == TargetBelt;
            if (Autopilot == AutopilotMode.Approach && (same || (body == null && belt == null)))
            {
                CancelAutopilot();
                return;
            }
            StartApproach(body, belt);
        }

        private void StartApproach(Body body, BeltRegion belt)
        {
            if (body == null && belt == null)
                return;
            CancelAutopilot();
            Autopilot = AutopilotMode.Approach;
            Target = body;
            TargetBelt = body == null ? belt : null;
            BeginLeg();
        }

        /// <summary>G: 선회. 같은 천체를 선회 중이면 끈다. 다른 천체면 바로 그쪽으로 바꾼다.</summary>
        public void ToggleOrbit(Body body)
        {
            if (Autopilot == AutopilotMode.Orbit && (body == null || body == Target))
            {
                CancelAutopilot();
                return;
            }
            if (body == null)
                return;
            CancelAutopilot();
            _followBeforeOrbit = true; // 선회를 풀면 그 천체를 따라간다 (선회 중 T로 끌 수 있다)
            Autopilot = AutopilotMode.Orbit;
            Target = body;
            OrbitRadius = ChooseOrbitRadius(body);
            OrbitPeriod = Kepler.CircularPeriod(body.Gm, OrbitRadius);
            BeginLeg();
        }

        /// <summary>
        /// X: 제자리 정지. F · G 자동 이동, 선회, T 따라가기를 모두 멈추고 그 자리(태양계 기준)에 선다 (2026-12-01).
        /// 배속을 올리면 천체는 제 궤도를 따라 떠나간다.
        /// </summary>
        public void StopHere(SolarSystem system)
        {
            if (Autopilot != AutopilotMode.None)
                CancelAutopilot();
            FollowBody = null;
            SetFrame(null);
            Throttle = 0;
            HoldSpeed = 0;
            Boosting = false;
            FastStopping = Speed != 0 || StrafeSpeed != 0;
            Notice?.Invoke("정지 — 제자리에 섭니다");
        }

        /// <summary>가장 가까운 천체 (거리 ÷ 반지름이 가장 작은 것, 반지름 1000배 안).</summary>
        public static Body NearestBody(SolarSystem system, Vec3d p)
        {
            Body best = null;
            var bestScore = 1000.0;
            foreach (var b in system.Bodies)
            {
                if (b.Radius <= 0)
                    continue;
                var score = (b.Position - p).Magnitude / b.Radius;
                if (score < bestScore)
                {
                    best = b;
                    bestScore = score;
                }
            }
            return best;
        }

        /// <summary>시작용: 이동 없이 바로 이 천체를 선회한다.</summary>
        public void StartOrbitAt(Body body)
        {
            ToggleOrbit(body);
            Position = Goal(out _);
            Speed = 0;
            StartOrbit();
        }

        public void CancelAutopilot()
        {
            if (Autopilot == AutopilotMode.None)
                return;
            var wasOrbit = Autopilot == AutopilotMode.Orbit;
            Autopilot = AutopilotMode.None;
            WarpCap = double.PositiveInfinity;
            RemainingDistance = 0;
            EtaSeconds = 0;
            Boosting = false;
            // 가는 도중에 풀면 그때 속도를 이어 간다: 스로틀 범위면 스로틀로, 넘으면(부스트) 그 속도 유지.
            var v = System.Math.Max(Speed, 0);
            HoldSpeed = !wasOrbit && v > FlightTuning.ThrottleMaxSpeed ? v : 0;
            Throttle = !wasOrbit && HoldSpeed == 0 ? (float)(v / FlightTuning.ThrottleMaxSpeed) : 0f;
            if (!wasOrbit)
                SetFrame(FollowBody); // 도착 · 취소 뒤에는 원래 기준 (따라가기 중이던 천체, 아니면 태양계)
            if (wasOrbit)
            {
                Orbiting = false;
                // 선회를 풀면 그 자리에서 멈춘다. 기본은 그 천체 기준 (선회 중 T로 껐으면 태양계 기준).
                Speed = 0;
                StrafeSpeed = 0;
                if (_followBeforeOrbit && Target != null)
                {
                    SetFrame(Target);
                    FollowBody = Target;
                }
                else
                {
                    SetFrame(null);
                    FollowBody = null;
                }
            }
            Target = null;
            TargetBelt = null;
        }

        /// <summary>멈추는 거리 = 반지름의 3배 (작은 천체는 표면에서 최소 1 km).</summary>
        public static double StopDistance(Body b)
            => System.Math.Max(b.Radius * NavigationTuning.StopRadiusFactor, b.Radius + NavigationTuning.MinSurfaceGap);

        /// <summary>선회 반지름: 멈추는 거리. 그 근처를 도는 위성과 부딪히면 바깥으로 비킨다.</summary>
        public static double ChooseOrbitRadius(Body b)
        {
            var r = StopDistance(b);
            for (var pass = 0; pass < 4; pass++)
            {
                var moved = false;
                foreach (var c in b.Children)
                {
                    var a = c.Orbit.SemiMajorAxis;
                    var margin = c.Radius + NavigationTuning.MinSurfaceGap * 10;
                    if (System.Math.Abs(a - r) < margin)
                    {
                        r = a + margin * 2;
                        moved = true;
                    }
                }
                if (!moved)
                    break;
            }
            return r;
        }

        private void SetFrame(Body body)
        {
            if (body == _frame)
                return;
            _frame = body;
            _offset = body != null ? Position - body.Position : Vec3d.Zero;
        }

        private void BeginLeg()
        {
            Speed = System.Math.Max(0, Speed);
            HoldSpeed = 0;
            Boosting = false;
            FastStopping = false;
            Throttle = 0;
            var goal = Goal(out _);
            var d = (goal - Position).Magnitude;
            // 아주 짧은 거리는 최소 3초가 걸리게 가속을 낮춘다 (1배 기준).
            // 목표 천체 곁에서는 배속이 자전 상한(NearBodyCap) 아래로 내려가지 않으니, 그 배속으로 3초 걸리게 한다.
            var spinCap = NearBodyCap(Target);
            var floorWarp = double.IsInfinity(spinCap) ? 1 : System.Math.Max(1, System.Math.Min(_userWarp, spinCap));
            var t = NavigationTuning.MinTripSeconds * 1.08 * floorWarp; // 단계 계산으로 조금 일찍 닿는 만큼 여유
            // 자동 이동은 지금 기술 수준 (스로틀과 같은 3g, 최고 192 km/s). Shift를 누르면 부스트.
            _approachAccel = System.Math.Min(FlightTuning.ThrottleAccel, 4 * d / (t * t));
            _approachAccel = System.Math.Max(_approachAccel, 1e-12); // 0만 피한다 (배속이 높으면 아주 작은 가속으로도 3초)
            _cruise = System.Math.Max(FlightTuning.ThrottleMaxSpeed, Speed);
            // 가는 동안은 목표 천체 기준으로 움직인다 (행성은 초속 수십 km로 움직여서, 3g로는 따라잡으며 멈추기 어렵다).
            if (Target != null)
                SetFrame(Target);
            EtaSeconds = EtaFrom(d, Speed, _cruise, _approachAccel);
            WarpCap = ApproachWarpCap();
        }

        private Vec3d Goal(out Vec3d targetCenter)
        {
            if (TargetBelt != null)
            {
                targetCenter = TargetBelt.NearestPoint(Position);
                return targetCenter;
            }
            targetCenter = Target.Position;
            var dist = Autopilot == AutopilotMode.Orbit ? OrbitRadius : StopDistance(Target);
            var away = Position - targetCenter;
            var dir = away.SqrMagnitude > 1 ? away.Normalized : new Vec3d(1, 0, 0);
            if (Autopilot == AutopilotMode.Orbit)
            {
                // 적도면 위의 선회 시작 지점으로 간다.
                var pole = Vec3d.From(Target.Orientation * Vector3.up);
                var flat = dir - pole * Vec3d.Dot(dir, pole);
                dir = flat.SqrMagnitude > 1e-6 ? flat.Normalized : Vec3d.From(Target.Orientation * Vector3.right);
            }
            return targetCenter + dir * dist;
        }

        // ── 한 단계 ────────────────────────────────────────

        /// <param name="realDt">현실 시간 (초)</param>
        /// <param name="gameDt">게임 시간 (초, 배속 적용)</param>
        /// <param name="warp">플레이어가 고른 배속 (상한 적용 전, 자동 이동의 최소 시간 계산용)</param>
        public void Step(ShipInput input, float realDt, double gameDt, double warp, SolarSystem system)
        {
            _userWarp = warp;
            // 자동 이동 중 Shift는 부스트 (취소하지 않는다). 선회 중이거나 다른 조종 키는 자동 이동을 푼다.
            if (input.Stop)
                StopHere(system);
            var manual = Orbiting ? input.AnyManual : input.WithoutBoost().AnyManual;
            if (manual && Autopilot != AutopilotMode.None)
                CancelAutopilot();

            // 기준 좌표가 움직인 만큼 따라 옮긴다.
            if (_frame != null && !Orbiting)
                Position = _frame.Position + _offset;

            Rotate(input, realDt);
            if (Orbiting)
            {
                StepOrbit(gameDt);
            }
            else if (Autopilot != AutopilotMode.None)
            {
                StepAutopilot(gameDt, system, input.Boost);
            }
            else
            {
                UpdateThrottle(input, realDt);
                // 이번 프레임의 게임 시간은 이미 정해졌다 (선회를 막 푼 프레임 등). 지금 상황의 배속 상한으로 잘라 쓴다.
                UpdateSpeed(input, CapDt(gameDt, realDt, ManualWarpCap(input.Boost)));
                // 따라가는 천체가 있으면 그 자전이 보이는 배속까지만.
                WarpCap = System.Math.Min(ManualWarpCap(Boosting), NearBodyCap(_frame));
                Move(RelativeVelocity * CapDt(gameDt, realDt, WarpCap), system);
            }

            PushOutOfBodies(system);
            if (_frame != null && !Orbiting)
                _offset = Position - _frame.Position;
            EnforceBoundary();
        }

        private void Rotate(ShipInput input, float dt)
        {
            if (Autopilot != AutopilotMode.None)
                return;
            var target = new Vector3(input.Pitch * FlightTuning.PitchRate, input.Yaw * FlightTuning.YawRate, -input.Roll * FlightTuning.RollRate);
            var step = FlightTuning.AngularAccel * dt;
            _angularVelocity = Vector3.MoveTowards(_angularVelocity, target, step);
            var q = Rotation * Quaternion.Euler(_angularVelocity * dt);
            if (input.Level && input.Pitch == 0 && input.Roll == 0)
            {
                var fwd = q * Vector3.forward;
                var flat = new Vector3(fwd.x, 0, fwd.z);
                if (flat.sqrMagnitude > 1e-6)
                    q = Quaternion.RotateTowards(q, Quaternion.LookRotation(flat.normalized, Vector3.up), FlightTuning.LevelRate * dt);
            }
            Rotation = Normalize(q);
        }

        private static Quaternion Normalize(Quaternion q)
        {
            var m = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            return m > 0 ? new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m) : Quaternion.identity;
        }

        private void UpdateThrottle(ShipInput input, float dt)
        {
            var rate = dt / FlightTuning.ThrottleChangeSeconds;
            if (input.ThrottleUp || input.ThrottleDown)
            {
                // 스로틀을 만지면 부스트로 올린 속도 유지는 끝난다 (그다음은 지금 기술 수준으로 가감속).
                HoldSpeed = 0;
                FastStopping = false;
                if (input.ThrottleUp) Throttle += rate;
                if (input.ThrottleDown) Throttle -= rate;
                Throttle = Mathf.Clamp(Throttle, -(float)FlightTuning.ReverseFraction, 1f);
            }
            if (input.Stop)
            {
                Throttle = 0;
                HoldSpeed = 0;
                FastStopping = true;
            }
        }

        /// <summary>
        /// 직접 조종 중 배속 상한.
        /// - 부스트로 가속 중 · X로 빠르게 서는 중: ×1. 배속과 상관없이 현실 10초에 걸쳐 가속 · 정지하는 게 보이고,
        ///   서는 동안 몇 AU씩 미끄러지지 않는다.
        /// - 그 밖: 화면에서 1초에 ManualMaxApparentSpeed(1 AU) 넘게 가지 않게 빠를수록 낮춘다.
        /// </summary>
        private double ManualWarpCap(bool boosting)
        {
            if ((boosting && Speed < FlightTuning.MaxSpeed) || (FastStopping && Speed > 0))
                return 1;
            var v = RelativeVelocity.Magnitude;
            return v > 0 ? System.Math.Max(1, FlightTuning.ManualMaxApparentSpeed / v) : double.PositiveInfinity;
        }

        /// <summary>천체 곁 배속 상한 (자전이 보이게). null · 자전 주기를 모르면 상한 없음.</summary>
        private static double NearBodyCap(Body b)
            => b == null ? double.PositiveInfinity : NavigationTuning.SpinWarpCap(b.Rotation.Period);

        /// <summary>
        /// 자동 이동 중 배속 상한: 도착이 현실로 최소 3초 걸리게 남은 시간에 맞춰 낮추되,
        /// 목표 천체의 자전 상한 아래로는 내리지 않는다 (가는 중에 자전이 멈춘 듯 보이다 붙으면 갑자기 빨라지지 않게).
        /// </summary>
        private double ApproachWarpCap()
        {
            var byEta = System.Math.Max(1, EtaSeconds / NavigationTuning.MinTripSeconds);
            var floor = NearBodyCap(Target);
            return double.IsInfinity(floor) ? byEta : System.Math.Max(byEta, floor);
        }

        /// <summary>게임 시간 dt를 현실 시간 × 배속 상한으로 자른다 (float 반올림 차이는 무시).</summary>
        private static double CapDt(double gameDt, float realDt, double cap)
        {
            var max = realDt * cap;
            return gameDt > max * 1.0001 ? max : gameDt;
        }

        private void UpdateSpeed(ShipInput input, double dt)
        {
            double target, accel;
            if (input.Boost)
            {
                Boosting = true;
                FastStopping = false;
                target = FlightTuning.MaxSpeed;
                accel = FlightTuning.BoostAccel;
                HoldSpeed = 0;
            }
            else
            {
                if (Boosting)
                {
                    // 떼면 그때 속도를 그대로 유지한다.
                    Boosting = false;
                    HoldSpeed = System.Math.Max(Speed, 0);
                }
                if (FastStopping)
                {
                    target = 0;
                    accel = FlightTuning.BoostAccel;
                    if (Speed == 0)
                        FastStopping = false;
                }
                else if (HoldSpeed > 0)
                {
                    target = HoldSpeed;
                    accel = FlightTuning.ThrottleAccel;
                }
                else
                {
                    target = Throttle * FlightTuning.ThrottleMaxSpeed;
                    accel = FlightTuning.ThrottleAccel;
                }
            }
            Speed = MoveTowards(Speed, target, accel * dt);

            var strafeTarget = input.Strafe * FlightTuning.StrafeSpeed;
            StrafeSpeed = MoveTowards(StrafeSpeed, FastStopping ? 0 : strafeTarget, FlightTuning.StrafeAccel * dt);
        }

        private static double MoveTowards(double v, double target, double maxDelta)
            => System.Math.Abs(target - v) <= maxDelta ? target : v + System.Math.Sign(target - v) * maxDelta;

        /// <summary>멈춘 상태에서 가속 a, 최고 속도 vmax로 출발해 거리 d를 가서 멈추는 시간 (게임 초).</summary>
        public static double TripTime(double d, double a, double vmax)
        {
            var dCrit = vmax * vmax / a; // 가속 + 감속 거리
            return d < dCrit ? 2 * System.Math.Sqrt(d / a) : d / vmax + vmax / a;
        }

        /// <summary>
        /// 거리 d 안에 멈출 수 있는 가장 빠른 속도. 스로틀 최고 속도(192 km/s)보다 빠른 부분(부스트로 얻은 속도)은
        /// 부스트 빠르기로 줄이고, 그 아래는 지금 기술 수준(a)으로 줄인다.
        /// </summary>
        private static double StoppableSpeed(double d, double a)
        {
            var v1 = FlightTuning.ThrottleMaxSpeed;
            var d1 = v1 * v1 / (2 * a);
            return d <= d1 ? System.Math.Sqrt(2 * a * d) : System.Math.Sqrt(v1 * v1 + 2 * FlightTuning.BoostAccel * (d - d1));
        }

        /// <summary>지금 속도 v에서 순항 속도 vc로 가다가 멈추는 데 걸리는 시간 (대략, 게임 초).</summary>
        private static double EtaFrom(double d, double v, double vc, double a)
        {
            var v1 = FlightTuning.ThrottleMaxSpeed;
            var ab = FlightTuning.BoostAccel;
            if (vc <= v1 && v <= v1)
                return TripTime(d, a, vc);
            v = System.Math.Max(v, v1);
            var db = (v * v - v1 * v1) / (2 * ab) + v1 * v1 / (2 * a);
            var tb = (v - v1) / ab + v1 / a;
            return d > db ? (d - db) / v + tb : tb * System.Math.Sqrt(d / db);
        }

        private void StepAutopilot(double dt, SolarSystem system, bool boost)
        {
            if (Target == null && TargetBelt == null)
            {
                CancelAutopilot();
                return;
            }
            var goal = Goal(out _);
            var straight = (goal - Position).Magnitude;
            // 가는 길에 천체가 있으면 선회 거리(반지름 3배) 바깥으로 돌아간다.
            var detour = Detour(goal, system);
            var aim = detour ?? goal;
            var toAim = aim - Position;
            var aimDist = toAim.Magnitude;
            var d = detour.HasValue ? aimDist + (goal - aim).Magnitude : straight;
            RemainingDistance = d;
            var dir = aimDist > 0 ? toAim / aimDist : Forward;

            // 기수를 목표 쪽으로 (보기 좋게 빠르게).
            if (d > 1)
            {
                var want = Quaternion.LookRotation(dir.ToVector3(), Up.ToVector3());
                Rotation = Normalize(Quaternion.Slerp(Rotation, want, 0.25f));
            }

            var a = _approachAccel;
            var speed = System.Math.Max(Speed, 0);
            if (boost)
            {
                Boosting = true;
                _cruise = FlightTuning.MaxSpeed;
            }
            else if (Boosting)
            {
                // 떼면 그때 속도로 순항한다.
                Boosting = false;
                _cruise = System.Math.Max(FlightTuning.ThrottleMaxSpeed, speed);
            }
            var vWanted = System.Math.Min(_cruise, StoppableSpeed(d, a));
            double accel;
            if (vWanted >= speed)
                accel = Boosting ? FlightTuning.BoostAccel : a;
            else
                accel = speed > FlightTuning.ThrottleMaxSpeed ? FlightTuning.BoostAccel : a;
            var v = MoveTowards(speed, vWanted, accel * dt);
            // 남은 시간 (게임 초, 대략).
            EtaSeconds = EtaFrom(d, speed, _cruise, a);
            // 도착이 현실 시간으로 최소 3초는 걸리게 배속만 낮춘다 (우주선 속도는 그대로).
            WarpCap = ApproachWarpCap();

            var travel = v * dt;
            if (detour.HasValue)
                travel = System.Math.Min(travel, aimDist); // 돌아가는 지점을 넘어서 천체 쪽으로 파고들지 않게
            else if (travel >= d - NavigationTuning.ArriveEpsilon)
            {
                Position = goal;
                Speed = 0;
                StrafeSpeed = 0;
                if (Autopilot == AutopilotMode.Orbit)
                {
                    StartOrbit();
                }
                else
                {
                    var arrived = Target;
                    var belt = TargetBelt;
                    // 도착하면 그 천체를 따라간다 (안 그러면 배속을 올릴 때 천체가 떠나 버린다). T로 끌 수 있다.
                    if (arrived != null)
                        FollowBody = arrived;
                    CancelAutopilot();
                    Notice?.Invoke(arrived != null ? $"{arrived.Name}에 도착" : $"{belt?.Name}에 도착");
                    if (arrived != null)
                        Arrived?.Invoke(arrived);
                }
                return;
            }
            Speed = v;
            StrafeSpeed = 0;
            Move(dir * travel, system, goal);
        }

        /// <summary>피해 가는 거리: 선회 · 멈추는 거리와 같은 반지름 3배.</summary>
        public static double AvoidRadius(Body b) => StopDistance(b);

        /// <summary>
        /// 지금 위치 → goal 직선이 어떤 천체의 피하는 구(반지름 3배)를 지나면, 그 구를 돌아가는 중간 지점.
        /// 이미 구 안에 있으면 (출발이 가까움) 구를 지금 높이로 줄인다 — 단 표면 1.3배 아래로는 안 줄인다.
        /// 목표 지점이 구 안이면 (목표 천체 자신 등) 목표 지점 높이로 줄인다.
        /// </summary>
        private Vec3d? Detour(Vec3d goal, SolarSystem system)
        {
            if (system == null)
                return null;
            var p = Position;
            var seg = goal - p;
            var len = seg.Magnitude;
            if (len < 1)
                return null;
            var u = seg / len;
            Body best = null;
            double bestS = double.MaxValue, bestA = 0;
            foreach (var b in system.Bodies)
            {
                var c = b.Position;
                var a = AvoidRadius(b);
                var floor = b.Radius * 1.3 + NavigationTuning.SurfaceClearance;
                var dp = (p - c).Magnitude;
                var dg = (goal - c).Magnitude;
                if (dg < a * 1.001)
                    a = System.Math.Max(System.Math.Min(a, dg * 0.95), System.Math.Min(floor, dg * 0.95));
                if (dp < a * 1.001)
                    a = System.Math.Max(dp * 0.999, System.Math.Min(floor, a));
                var sAlong = Vec3d.Dot(c - p, u);
                if (sAlong < 0 && dp >= a)
                    continue; // 뒤에 있음
                var sc = System.Math.Clamp(sAlong, 0, len);
                var m = (p + u * sc - c).Magnitude;
                if (m >= a)
                    continue;
                if (sc < bestS)
                {
                    best = b;
                    bestS = sc;
                    bestA = a;
                }
            }
            if (best == null)
                return null;

            var center = best.Position;
            var rp = p - center;
            var dist = rp.Magnitude;
            var radius = bestA * 1.1;
            var toGoal = (goal - center).Normalized;
            if (dist > 1.5 * bestA)
            {
                // 멀리서: 구 옆을 스쳐 가는 지점을 향한다.
                var q = p + u * bestS - center;
                var perp = q - u * Vec3d.Dot(q, u);
                if (perp.SqrMagnitude < 1e-6 * bestA * bestA)
                    perp = AnyPerpendicular(u);
                return center + perp.Normalized * radius;
            }
            // 가까이에서: 구 둘레를 따라 목표 쪽으로 20°씩 돈다.
            var rn = dist > 0 ? rp / dist : -u;
            var n = Vec3d.Cross(rn, toGoal);
            if (n.SqrMagnitude < 1e-10)
                n = AnyPerpendicular(rn);
            n = n.Normalized;
            var angle = System.Math.Acos(System.Math.Clamp(Vec3d.Dot(rn, toGoal), -1, 1));
            var step = System.Math.Min(angle, 20 * Units.DegToRad);
            var t = Vec3d.Cross(n, rn); // rn을 n 둘레로 돌리는 방향 (목표 쪽)
            var next = rn * System.Math.Cos(step) + t * System.Math.Sin(step);
            return center + next * radius;
        }

        private static Vec3d AnyPerpendicular(Vec3d v)
        {
            var p = Vec3d.Cross(v, Vec3d.Up);
            if (p.SqrMagnitude < 1e-8)
                p = Vec3d.Cross(v, new Vec3d(1, 0, 0));
            return p.Normalized;
        }

        /// <summary>
        /// 어떤 천체와도 겹치지 않게 한다. 움직이는 천체(위성 등)나 따라가는 천체 때문에 우주선이 어떤 천체의
        /// 선회 거리(반지름 3배) 안으로 들어가게 되면 그 밖으로 밀어낸다.
        /// 예외: 이미 그 안에 있던 천체 · 기준 천체나 목표 천체의 부모(포보스를 따라가면 화성 3R 안) → 표면 밖으로만.
        /// 선회 중에는 선회 궤도 그대로 두고 표면만 지킨다.
        /// </summary>
        private void PushOutOfBodies(SolarSystem system)
        {
            if (system == null)
                return;
            var seen = new System.Collections.Generic.List<Body>();
            foreach (var b in system.Bodies)
            {
                var keep = AvoidRadius(b);
                var off = Position - b.Position;
                var m = off.Magnitude;
                if (m >= keep)
                    continue;
                var floor = b.Radius + NavigationTuning.SurfaceClearance;
                var r = !Orbiting && !_insideKeepOut.Contains(b) && !IsAncestorOf(b, _frame) && !IsAncestorOf(b, Target)
                    ? keep
                    : System.Math.Max(floor, 0);
                if (m < r)
                {
                    Position = b.Position + (m > 0 ? off / m : new Vec3d(0, 1, 0)) * r;
                    m = r;
                }
                if (m < keep * 0.999)
                    seen.Add(b);
            }
            _insideKeepOut.Clear();
            foreach (var b in seen)
                _insideKeepOut.Add(b);
        }

        private static bool IsAncestorOf(Body a, Body b)
        {
            for (var p = b?.Parent; p != null; p = p.Parent)
                if (p == a)
                    return true;
            return false;
        }

        private void StartOrbit()
        {
            Orbiting = true;
            SetFrame(Target);
            FollowBody = null;
            OrbitBasis(Target, out var e1, out var e2);
            var rel = Position - Target.Position;
            _orbitAngle = System.Math.Atan2(Vec3d.Dot(rel, e2), Vec3d.Dot(rel, e1));
            WarpCap = System.Math.Min(NavigationTuning.OrbitWarpCap(OrbitPeriod), NearBodyCap(Target));
            Notice?.Invoke($"{Target.Name} 선회 시작 — 반지름 {FormatDistance(OrbitRadius)}, 한 바퀴 {FormatDuration(OrbitPeriod)}");
        }

        /// <summary>
        /// 선회 경로 (G로 가는 중 · 선회 중): 중심, 면의 두 축, 반지름. angle = 지금 각도 (가는 중이면 NaN).
        /// 점 = center + (e1 cos θ + e2 sin θ) r, θ가 늘어나는 쪽으로 돈다.
        /// </summary>
        public bool OrbitPath(out Vec3d center, out Vec3d e1, out Vec3d e2, out double radius, out double angle)
        {
            center = e1 = e2 = Vec3d.Zero;
            radius = 0;
            angle = double.NaN;
            if (Target == null || (Autopilot != AutopilotMode.Orbit && !Orbiting))
                return false;
            center = Target.Position;
            OrbitBasis(Target, out e1, out e2);
            radius = OrbitRadius;
            if (Orbiting)
                angle = _orbitAngle;
            return true;
        }

        /// <summary>선회 면: 천체 적도면. e1 = 경도 0°, e2 = 자전 방향으로 90°.</summary>
        private static void OrbitBasis(Body b, out Vec3d e1, out Vec3d e2)
        {
            // 자전과 함께 돌지 않는 기준 (관성 좌표): e1 = 적도면과 황도면의 교선 방향.
            var pole = Vec3d.From(b.Orientation * Vector3.up).Normalized;
            e1 = Vec3d.Cross(Vec3d.Up, pole);
            if (e1.SqrMagnitude < 1e-8)
                e1 = new Vec3d(1, 0, 0);
            e1 = e1.Normalized;
            // 게임 좌표에서 Cross(x, pole) = 동쪽 90° (자전 방향).
            e2 = Vec3d.Cross(e1, pole).Normalized;
            if (b.Rotation.Period < 0)
                e2 = -e2;
        }

        private void StepOrbit(double dt)
        {
            if (Target == null)
            {
                CancelAutopilot();
                return;
            }
            var omega = 2 * System.Math.PI / OrbitPeriod;
            _orbitAngle = (_orbitAngle + omega * dt) % (2 * System.Math.PI);
            OrbitBasis(Target, out var e1, out var e2);
            var radial = e1 * System.Math.Cos(_orbitAngle) + e2 * System.Math.Sin(_orbitAngle);
            var tangent = e2 * System.Math.Cos(_orbitAngle) - e1 * System.Math.Sin(_orbitAngle);
            Position = Target.Position + radial * OrbitRadius;
            Speed = Kepler.CircularSpeed(Target.Gm, OrbitRadius);
            Rotation = Quaternion.LookRotation(tangent.ToVector3(), radial.ToVector3());
            _offset = Position - Target.Position;
            WarpCap = System.Math.Min(NavigationTuning.OrbitWarpCap(OrbitPeriod), NearBodyCap(Target));
        }

        /// <summary>
        /// 천체에 들어갈 수 없는 반지름: 선회 거리(반지름 3배).
        /// 이미 그 안에 있으면 (F로 그 안의 위성에 간 경우 등) 지금 높이보다 더 들어가지 못한다.
        /// 자동 이동의 목표 지점이 그 안이면 목표 지점 높이까지는 들어갈 수 있다.
        /// </summary>
        private static double KeepOutRadius(Body b, Vec3d from, Vec3d? goal)
        {
            var a = AvoidRadius(b);
            var floor = b.Radius + NavigationTuning.SurfaceClearance;
            if (goal.HasValue)
            {
                var dg = (goal.Value - b.Position).Magnitude;
                if (dg < a * 1.001)
                    a = System.Math.Max(dg * 0.95, floor);
            }
            var dp = (from - b.Position).Magnitude;
            if (dp < a)
                a = System.Math.Max(dp, floor);
            return a;
        }

        /// <summary>
        /// 이동. 천체의 선회 거리 안으로 들어가려 하면 그 구 표면을 따라 미끄러지듯 비켜 간다 (기수도 그쪽으로 튼다).
        /// </summary>
        private void Move(Vec3d delta, SolarSystem system, Vec3d? goal = null)
        {
            if (system == null || delta.SqrMagnitude <= 0)
            {
                Position += delta;
                return;
            }
            var from = Position;
            var rem = delta;
            Body touched = null;
            for (var iter = 0; iter < 4 && rem.SqrMagnitude > 0; iter++)
            {
                var to = from + rem;
                Body hit = null;
                double hitT = double.MaxValue, hitR = 0;
                foreach (var b in system.Bodies)
                {
                    var r = KeepOutRadius(b, from, goal);
                    if (SegmentSphere(from, to, b.Position, r, out var t) && t < hitT)
                    {
                        hit = b;
                        hitT = t;
                        hitR = r;
                    }
                }
                if (hit == null)
                {
                    from = to;
                    break;
                }
                touched = hit;
                var entry = from + rem * hitT;
                var n = (entry - hit.Position).Normalized;
                from = hit.Position + n * hitR;
                // 남은 이동을 구 표면 접선 방향으로 (길이는 그대로 → 속도를 잃지 않고 돌아 나간다).
                var left = rem * (1 - hitT);
                var len = left.Magnitude;
                var tangent = left - n * Vec3d.Dot(left, n);
                if (tangent.SqrMagnitude < 1e-6 * len * len)
                    tangent = Vec3d.Cross(n, Vec3d.From(Rotation * Vector3.right)); // 정면이면 우주선 위쪽으로
                if (tangent.SqrMagnitude < 1e-12)
                    tangent = AnyPerpendicular(n);
                var dirT = tangent.Normalized;
                rem = dirT * len;
                if (Autopilot == AutopilotMode.None)
                    Rotation = Normalize(Quaternion.LookRotation(dirT.ToVector3(), (Rotation * Vector3.up)));
            }
            Position = from;
            if (touched != null && touched != _touching)
                Notice?.Invoke($"{touched.Name} 선회 거리 — 비켜 갑니다");
            _touching = touched;
        }

        /// <summary>선분 a→b가 구(center, r)에 들어가는 첫 비율 t (0~1). 이미 안에 있으면 들어가는 방향일 때만.</summary>
        public static bool SegmentSphere(Vec3d a, Vec3d b, Vec3d center, double r, out double t)
        {
            t = 0;
            var d = b - a;
            var f = a - center;
            var dd = Vec3d.Dot(d, d);
            if (dd <= 0)
                return false;
            var fd = Vec3d.Dot(f, d);
            var c = Vec3d.Dot(f, f) - r * r;
            if (c < 0)
                return fd < 0; // 안에 있고 더 안쪽으로 가려 함
            if (fd >= 0)
                return false;
            var disc = fd * fd - dd * c;
            if (disc < 0)
                return false;
            t = (-fd - System.Math.Sqrt(disc)) / dd;
            return t >= 0 && t <= 1;
        }

        private void EnforceBoundary()
        {
            var r = Position.Magnitude;
            if (r <= WorldTuning.BoundaryRadius)
                return;
            Position = Position * (WorldTuning.BoundaryRadius / r);
            if (_frame != null)
            {
                SetFrame(null);
                FollowBody = null;
            }
            if (Autopilot != AutopilotMode.None)
                CancelAutopilot();
            Speed = 0;
            StrafeSpeed = 0;
            HoldSpeed = 0;
            Throttle = 0;
            Boosting = false;
            Notice?.Invoke("태양계 끝 (태양에서 100 AU) — 더 바깥으로는 갈 수 없습니다");
        }

        /// <summary>테스트 · 시작용: 위치를 직접 정한다.</summary>
        public void Teleport(Vec3d position, Quaternion rotation)
        {
            Position = position;
            Rotation = rotation;
            Speed = 0;
            StrafeSpeed = 0;
            if (_frame != null)
                _offset = position - _frame.Position;
        }

        public static string FormatDistance(double m)
        {
            if (m >= 0.1 * Units.AU) return $"{m / Units.AU:0.###} AU";
            if (m >= 1e6) return $"{m / 1000:#,0} km";
            if (m >= 1000) return $"{m / 1000:0.#} km";
            return $"{m:0} m";
        }

        public static string FormatDuration(double s)
        {
            if (double.IsInfinity(s) || double.IsNaN(s)) return "—";
            if (s < 60) return $"{s:0.#}초";
            if (s < 3600) return $"{(int)(s / 60)}분 {(int)(s % 60)}초";
            if (s < 86400 * 2) return $"{(int)(s / 3600)}시간 {(int)(s % 3600 / 60)}분";
            if (s < Units.Year) return $"{s / 86400:0.#}일";
            return $"{s / Units.Year:#,0.#}년";
        }
    }
}
