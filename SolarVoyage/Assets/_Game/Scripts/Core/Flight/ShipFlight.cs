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
        /// <summary>계산한 궤도(RoutePlanner)를 그대로 따라간다. 위치가 시각으로 정해져 배속과 상관없이 정확하다.</summary>
        Route,
    }

    /// <summary>
    /// 우주선 비행 (06 문서).
    /// - 속도: 스로틀은 추력 (지금 기술 수준 3g, 속도 상한 없음 — 관성 비행), Shift 부스트는 10초 안에 광속의 99%까지, 떼면 그 속도 유지.
    ///   X는 10초 안에 멈춘다. 진행 방향은 기수 방향을 바로 따른다 (중력 없음, 직선 비행).
    /// - 기준 좌표: F로 도착해 따라가거나 선회 중이면 그 천체 기준, 아니면 태양계 기준. 속도는 기준 좌표에 대한 값.
    /// - 회전 · 스로틀 조작은 현실 시간, 속도 · 위치는 게임 시간으로 움직인다 (배속을 걸어도 조종감은 같다).
    /// </summary>
    /// <summary>추진 방식 (B로 바꾼다).</summary>
    public enum Propulsion
    {
        /// <summary>성간 추진: 광속의 99%까지, Shift 부스트 · X 빠른 정지 (가상의 미래 기술).</summary>
        Interstellar,
        /// <summary>현재 기술: 최고 192 km/s (파커 태양 탐사선 기록), 3g, 부스트 없음, X도 3g로 정지.</summary>
        PresentDay,
    }

    public sealed class ShipFlight
    {
        public Vec3d Position { get; private set; }
        public Quaternion Rotation { get; private set; } = Quaternion.identity;
        /// <summary>기수 방향 속도 (m/s, 기준 좌표 기준). 음수 = 후진.</summary>
        public double Speed { get; private set; }
        /// <summary>
        /// 스로틀 -0.25 ~ 1 = 추력 (3g의 몇 %). 자동 이동 중에는 자동 이동이 쓰는 추력 (−1 ~ 1, 감속은 −). 속도 상한은 없다: 밀고 있는 동안 계속 빨라지고 (광속의 99%까지),
        /// 0이면 엔진을 끄고 그 속도로 관성 비행한다 (2026-12-01, 사용자 결정: 기술로 제한하는 것은 가속도뿐).
        /// </summary>
        public float Throttle { get; private set; }
        public bool Boosting { get; private set; }
        public Propulsion Propulsion { get; private set; } = Propulsion.Interstellar;
        /// <summary>지금 추진 방식의 최고 속도.</summary>
        public double SpeedLimit => Propulsion == Propulsion.PresentDay ? FlightTuning.PresentDayMaxSpeed : FlightTuning.MaxSpeed;
        /// <summary>X 정지 감속: 성간 추진은 부스트 빠르기, 현재 기술은 3g.</summary>
        public double StopAccel => Propulsion == Propulsion.PresentDay ? FlightTuning.ThrottleAccel : FlightTuning.BoostAccel;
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

        /// <summary>안내 (경계 · 충돌 · 도착). 화면에 잠깐 띄운다.</summary>
        public event Action<string> Notice;
        /// <summary>F로 도착해서 멈춤 (따라가기 · 선회 버튼을 밝게 표시).</summary>
        public event Action<Body> Arrived;

        private Vector3 _angularVelocity; // 로컬, 도/초
        /// <summary>지금 돌고 있는 빠르기 −1 ~ 1 (x = 기수 아래 +, y = 오른쪽 +).</summary>
        public Vector2 Turning => new(_angularVelocity.x / FlightTuning.PitchRate, _angularVelocity.y / FlightTuning.YawRate);

        /// <summary>갈 수 있는 끝 (태양에서, m). 기본 100 AU, 게임은 가장 먼 천체가 가는 곳까지 넓힌다 (WorldTuning.BoundaryFor).</summary>
        public double BoundaryRadius { get; set; } = WorldTuning.BoundaryRadius;
        private Vec3d _offset; // 기준 천체에서의 위치 (따라가기 · 선회 중)
        private Body _frame; // 지금 기준 천체 (null = 태양계)
        // 지난 프레임에 이미 선회 거리(3R) 안에 있던 천체 (F로 들어간 경우 등). 이 천체들은 표면까지만 밀어낸다.
        private readonly System.Collections.Generic.HashSet<Body> _insideKeepOut = new();
        private double _orbitAngle;
        private double _approachAccel;
        private Body _touching; // 지금 비켜 가고 있는 천체 (안내를 한 번만)
        private double _cruise; // 자동 이동 순항 속도 (기본 = 상한 없음(광속의 99%), 부스트를 떼면 그 속도)
        private bool _throttleDetent;
        private double _brake;  // 자동 이동 감속 (기본 3g, 부스트로 얻은 속도는 부스트 빠르기로)

        public ShipFlight(Vec3d position, Quaternion rotation)
        {
            Position = position;
            Rotation = rotation;
        }

        public Vec3d Forward => Vec3d.Rotate(Rotation, new Vec3d(0, 0, 1));
        public Vec3d Up => Vec3d.Rotate(Rotation, new Vec3d(0, 1, 0));
        // 중력 비행 · 궤도 비행에서는 기수와 다른 쪽으로도 움직인다: 그때의 속도 (기준 좌표에 대한 값)
        private Vec3d? _velocity;
        /// <summary>기준 좌표에 대한 속도 벡터.</summary>
        public Vec3d RelativeVelocity => _velocity ?? (Orbiting ? Vec3d.Rotate(_heading, new Vec3d(0, 0, 1)) : Forward) * Speed;
        /// <summary>태양계 기준 속도.</summary>
        public Vec3d Velocity => RelativeVelocity + (_frame != null ? _frame.Velocity : Vec3d.Zero);
        public Body Frame => _frame;

        // ── 궤도 비행 (계산한 길 따라가기) ───────────────────

        public Route Route { get; private set; }
        private double _time = double.NaN; // 마지막으로 움직인 시각 (J2000 초)
        private double _burnShow;          // 분사 불꽃을 보여 주는 남은 현실 시간
        /// <summary>분사 순간 (궤도 비행에서 속도를 바꾸는 곳을 지날 때 잠깐).</summary>
        public bool Burning => _burnShow > 0;
        /// <summary>출발할 때를 기다리는 중 (아직 원래 궤도를 돈다).</summary>
        public bool RouteWaiting => Autopilot == AutopilotMode.Route && _time < Route.Depart;
        /// <summary>다음에 지날 지점 (분사 · 스윙바이 · 도착).</summary>
        public RoutePoint NextPoint => Autopilot == AutopilotMode.Route ? Route.Points.Find(p => p.Time > _time) : null;
        /// <summary>목표로 가는 중이면 닿을 천체 (목표 기준 속도를 보여 줄 때). 출발을 기다리거나 남은 스윙바이가 있으면 null.</summary>
        public Body Destination => Autopilot switch
        {
            AutopilotMode.Route => RouteWaiting || Route.Points.Exists(p => p.Flyby && p.Time > _time) ? null : Route.Path.Segments[^1].Center,
            AutopilotMode.Approach => Target,
            AutopilotMode.Orbit => Orbiting ? null : Target,
            _ => null,
        };

        /// <summary>궤도 계산에 넣을 지금 상태. depart = 출발 시각.</summary>
        public RoutePlanner.Start RouteStart(SolarSystem system, double depart)
        {
            var o = RoutePlanner.OriginAt(system, Position);
            var s = new RoutePlanner.Start
            {
                Now = system.Time, Depart = System.Math.Max(depart, system.Time), Origin = o, Propulsion = Propulsion, SpeedLimit = SpeedLimit,
                Position = Position - (o?.Position ?? Vec3d.Zero), Velocity = Velocity - (o?.Velocity ?? Vec3d.Zero),
            };
            if (Orbiting && Target == o)
            {
                s.Orbiting = true;
                s.Radius = OrbitRadius;
                s.Rate = 2 * System.Math.PI / OrbitPeriod;
                s.Angle = _orbitAngle;
                Basis(out s.E1, out s.E2);
            }
            else
                s.Depart = s.Now; // 선회 중이 아니면 기다릴 수 없다
            return s;
        }

        /// <summary>계산한 궤도로 출발한다.</summary>
        public void StartRoute(Route route)
        {
            if (Autopilot != AutopilotMode.None)
            {
                // 도는 중이면 그 궤도가 그대로 이어진다 (길의 첫 구간이 출발을 기다리는 같은 궤도)
                Autopilot = AutopilotMode.None;
                Orbiting = false;
                Target = null;
                TargetBelt = null;
            }
            LeaveGravity();
            FollowBody = null;
            FastStopping = Boosting = false;
            Throttle = 0;
            Route = route;
            Autopilot = AutopilotMode.Route;
            _heading = Rotation;
            _turnFrom = Rotation;
        }

        // 기수가 향할 방향이 순간에 바뀌는 때 (분사 · 선회 시작): 그때 기수에서 새 방향으로 현실 1초쯤에 부드럽게 돈다.
        private Quaternion _heading = Quaternion.identity, _turn = Quaternion.identity;
        private Quaternion? _turnFrom;
        private float _realDt;

        private void SetHeading(Quaternion want)
        {
            if (_turnFrom is { } from)
                _turn = from * Quaternion.Inverse(want);
            _turnFrom = null;
            _heading = want;
            _turn = Quaternion.Slerp(_turn, Quaternion.identity, 1 - Mathf.Exp(-4f * _realDt));
            Rotation = Normalize(_turn * want);
        }

        /// <summary>
        /// 궤도 비행의 기수 방향. 스윙바이하는 동안에도 태양 기준으로 나아가는 쪽을 본다: 행성 기준으로 바꾸면 영향권 경계에서
        /// 길은 그대로인데 기수만 확 돌아간다. 떠나는 · 닿는 행성 곁에서는 그 행성을 도는 방향이므로, 멀어지고 다가가는 만큼 섞는다.
        /// </summary>
        private Vec3d RouteHeading(Vec3d v)
        {
            var planet = _frame;
            while (planet?.Parent?.Parent != null)
                planet = planet.Parent;
            if (planet == null)
                return v;
            var segments = Route.Path.Segments;
            var now = segments.IndexOf(Route.Path.SegmentAt(_routeTime));
            bool leaving = true, arriving = true;
            for (var i = 0; i < segments.Count; i++)
                if (!PathTrace.IsAncestor(planet, segments[i].Center))
                {
                    leaving &= i > now;
                    arriving &= i < now;
                }
            var sun = v + _frame.Velocity;
            if (!leaving && !arriving)
                return sun;
            var near = arriving ? Route.OrbitRadius : segments[0].Center == planet ? segments[0].R[0].Magnitude : StopDistance(planet);
            var reach = RoutePlanner.Influence(planet) * 0.98 - near;
            var x = reach > 0 ? System.Math.Clamp(((Position - planet.Position).Magnitude - near) / reach, 0, 1) : 1;
            return sun - planet.Velocity * (1 - x * x * (3 - 2 * x));
        }

        private double _routeTime;

        private void StepRoute(float realDt, SolarSystem system)
        {
            var t = system.Time;
            var before = double.IsNaN(_time) ? t : _time;
            foreach (var p in Route.Points)
                if (p.Time > before && p.Time <= t)
                {
                    if (p.DeltaV > 0.5) _burnShow = 1.6;
                    _turnFrom = Rotation;
                    Notice?.Invoke(p.Flyby ? $"{p.Label} — 표면에서 {FormatDistance(p.Altitude)}, {p.Body.Parent.Name} 기준 {Route.Change(p.SpeedBefore, p.SpeedAfter)}  ·  {Route.Purpose(p)}"
                        : $"{p.Label} — {FormatSpeed(p.DeltaV)}");
                }
            var path = Route.Path;
            if (t >= path.End)
            {
                ArriveRoute(t);
                return;
            }
            var s = path.State(t, out var r, out var v);
            SetFrame(s.Center.Parent != null ? s.Center : null);
            Position = s.Center.Position + r;
            _offset = r;
            _velocity = v;
            Speed = v.Magnitude;
            EtaSeconds = path.End - t;
            var goal = path.Segments[^1].Center;
            RemainingDistance = (goal.Position - Position).Magnitude - goal.Radius;
            if (Speed > 1e-3)
            {
                var up = s.Hidden ? r.Normalized : Vec3d.Rotate(_heading, new Vec3d(0, 1, 0));
                _routeTime = t;
                SetHeading(Quaternion.LookRotation(RouteHeading(v).Normalized.ToVector3(), up.ToVector3()));
            }
        }

        private void ArriveRoute(double t)
        {
            var route = Route;
            var goal = route.Path.Segments[^1].Center;
            Route = null;
            _velocity = null;
            Autopilot = AutopilotMode.Orbit;
            Target = goal;
            OrbitRadius = route.OrbitRadius;
            OrbitPeriod = Kepler.CircularPeriod(goal.Gm, OrbitRadius);
            _orbitE1 = route.OrbitE1;
            _orbitE2 = route.OrbitE2;
            Orbiting = true;
            _orbitAngle = 0;
            SetFrame(goal);
            _turnFrom = Rotation;
            StepOrbit(t - route.Arrive);
            Notice?.Invoke(route.Target == goal ? $"{goal.Name} 선회 시작 — 반지름 {FormatDistance(OrbitRadius)}, 한 바퀴 {FormatDuration(OrbitPeriod)}"
                : $"{goal.Name} 선회 시작 — {route.Target.Name}까지는 G로 갑니다");
            Arrived?.Invoke(goal);
        }

        // ── 중력 비행 ──────────────────────────────────────

        private GravityField _field;
        private GravityState _fall;
        private bool _landed;
        /// <summary>중력 비행을 켰는지 (J). F · G · 궤도 비행 중에는 그쪽이 먼저고, 풀리면 다시 중력을 받는다.</summary>
        public bool Gravity { get; private set; }
        /// <summary>지금 중력을 받으며 날고 있는지.</summary>
        public bool InGravity { get; private set; }
        /// <summary>표면에 내려앉아 있는지.</summary>
        public bool Landed => InGravity && _landed;
        public GravityState GravityState => _fall;
        public GravityField Field => _field;

        public void SetGravity(bool on, SolarSystem system)
        {
            if (Gravity == on)
                return;
            Gravity = on;
            if (on)
            {
                _field ??= new GravityField(system);
                return;
            }
            if (!InGravity)
                return;
            // 끄면 그때 속도 · 방향 그대로 곧게 난다 (가장 가까이 끌어당기던 천체 기준)
            var v = RelativeVelocity;
            LeaveGravity();
            if (v.SqrMagnitude > 1e-6)
                Rotation = Normalize(Quaternion.LookRotation(v.ToVector3().normalized, SafeUp(v)));
            FollowBody = _frame;
            if (_frame != null)
                _insideKeepOut.Add(_frame);
        }

        private Vector3 SafeUp(Vec3d forward)
        {
            var f = forward.Normalized;
            return (System.Math.Abs(Vec3d.Dot(f, Up)) > 0.98 ? Vec3d.Rotate(Rotation, new Vec3d(1, 0, 0)) : Up).ToVector3();
        }

        private void EnterGravity(SolarSystem system)
        {
            var body = _frame ?? system.Sun;
            _fall = new GravityState { Center = body, R = _frame != null ? _offset : Position, V = RelativeVelocity, T = double.IsNaN(_time) ? system.Time : _time };
            _field.Settle(ref _fall);
            InGravity = true;
            _landed = false;
            FollowBody = null;
        }

        private void LeaveGravity()
        {
            InGravity = false;
            _velocity = null;
        }

        private void StepGravity(ShipInput input, float realDt, double dt, SolarSystem system)
        {
            UpdateThrottle(input, realDt);
            Boosting = input.Boost;
            if (Boosting)
                FastStopping = false;
            var v = _fall.V;
            var speed = v.Magnitude;
            var push = Vec3d.Zero;
            if (Boosting)
                push = Forward * FlightTuning.BoostAccel;
            else if (FastStopping)
            {
                if (speed <= StopAccel * dt)
                {
                    _fall.V = Vec3d.Zero; // 멈췄다. 다음부터는 다시 떨어진다
                    FastStopping = false;
                }
                else
                    push = v * (-StopAccel / speed);
            }
            else
                push = Forward * (Throttle * FlightTuning.ThrottleAccel);
            if (speed >= SpeedLimit && Vec3d.Dot(push, v) > 0)
                push = Vec3d.Zero;
            var hit = _field.Advance(ref _fall, system.Time - _fall.T, push);
            if (_fall.V.Magnitude > FlightTuning.MaxSpeed)
                _fall.V = _fall.V.Normalized * FlightTuning.MaxSpeed;
            if (hit != null && !_landed)
            {
                Throttle = 0;
                FastStopping = false;
                Notice?.Invoke($"{hit.Name} 표면에 닿았습니다");
            }
            _landed = hit != null;
            var c = _fall.Center;
            _frame = c.Parent != null ? c : null;
            _offset = _fall.R;
            Position = c.Position + _fall.R;
            _velocity = _fall.V;
            Speed = _fall.V.Magnitude;
        }

        private static string FormatSpeed(double v)
        {
            v = System.Math.Abs(v);
            return v >= 10000 ? $"{v / 1000:0.0} km/s" : v >= 1000 ? $"{v / 1000:0.00} km/s" : $"{v:0} m/s";
        }

        // ── 명령 ───────────────────────────────────────────

        // 명령은 서로 바로 바뀐다: F · G · X 중 무엇을 누르든 하던 일을 멈추고 바로 새 명령을 한다.
        // 같은 명령을 같은 대상에 다시 누르면 끈다.

        /// <summary>따라가기 끄기. 그 천체로 가는 중이었으면 그것도 멈춘다. 그 자리(태양계 기준)에 남는다.</summary>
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
            LeaveGravity();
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
            LeaveGravity();
            Autopilot = AutopilotMode.Orbit;
            Target = body;
            OrbitRadius = ChooseOrbitRadius(body);
            OrbitPeriod = Kepler.CircularPeriod(body.Gm, OrbitRadius);
            BeginLeg();
        }

        /// <summary>
        /// X: 제자리 정지. F · G 자동 이동, 선회, 따라가기를 모두 멈추고 그 자리(태양계 기준)에 선다 (2026-12-01).
        /// 배속을 올리면 천체는 제 궤도를 따라 떠나간다.
        /// </summary>
        public void StopHere(SolarSystem system)
        {
            if (Autopilot != AutopilotMode.None)
                CancelAutopilot();
            FollowBody = null;
            if (Gravity)
            {
                // 중력 비행: 지금 끌어당기는 천체 기준으로 멈추고, 그다음은 다시 떨어진다
                Throttle = 0;
                FastStopping = true;
                Notice?.Invoke("정지 — 멈춘 뒤에는 다시 중력에 끌립니다 (J로 끄기)");
                return;
            }
            SetFrame(null);
            Throttle = 0;
            Boosting = false;
            FastStopping = Speed != 0;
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
            _turnFrom = null;
            _turn = Quaternion.identity;
        }

        /// <summary>자동 이동 · 선회 끄기. 멈추지 않는다: 그때 속도 그대로 관성 비행한다 (2026-12-13). 멈추는 것은 X.</summary>
        public void CancelAutopilot()
        {
            if (Autopilot == AutopilotMode.None)
                return;
            var route = Autopilot == AutopilotMode.Route;
            Autopilot = AutopilotMode.None;
            RemainingDistance = 0;
            EtaSeconds = 0;
            Boosting = false;
            // 엔진을 끄고 그때 속도로 관성 비행한다 (가는 중이든 선회 중이든 같다).
            Throttle = 0f;
            if (route)
            {
                // 궤도 비행: 그때 있던 천체 기준으로, 날던 방향과 속도 그대로.
                Route = null;
                if (_velocity is { } v && v.SqrMagnitude > 1e-6)
                    Rotation = Normalize(Quaternion.LookRotation(v.ToVector3().normalized, SafeUp(v)));
                _velocity = null;
                FollowBody = Gravity ? null : _frame;
                if (_frame != null)
                    _insideKeepOut.Add(_frame); // 천체에 바짝 붙어 있었으면 밀어내지 않고 그 자리에서 이어 난다
                Target = null;
                return;
            }
            if (Orbiting)
            {
                // 선회하던 천체 기준으로, 선회하던 방향과 속도 그대로.
                Orbiting = false;
                Rotation = _heading;
                _orbitE1 = _orbitE2 = null;
                if (Gravity)
                {
                    Target = null; // 기준은 그대로 두고, 다음 단계에서 이 속도로 중력 비행을 잇는다
                    return;
                }
                FollowBody = Target;
            }
            SetFrame(FollowBody); // 원래 기준 (따라가기 중이던 천체, 아니면 태양계)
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
            Boosting = false;
            FastStopping = false;
            Throttle = 0;
            var goal = Goal(out _);
            var d = (goal - Position).Magnitude;
            // 아주 짧은 거리는 최소 3초(게임 시간)가 걸리게 가속을 낮춘다.
            var t = NavigationTuning.MinTripSeconds * 1.08; // 단계 계산으로 조금 일찍 닿는 만큼 여유
            // 자동 이동은 지금 기술 수준 3g로 가속 · 감속 (속도 상한 없음: 절반은 가속, 절반은 감속). Shift를 누르면 부스트.
            _approachAccel = System.Math.Min(FlightTuning.ThrottleAccel, 4 * d / (t * t));
            _approachAccel = System.Math.Max(_approachAccel, 1e-3);
            _cruise = SpeedLimit;
            // 이미 빨라서 3g로는 못 서면 (부스트로 얻은 속도) 부스트 빠르기로 줄인다.
            _brake = Speed * Speed / (2 * _approachAccel) > d ? FlightTuning.BoostAccel : _approachAccel;
            // 가는 동안은 목표 천체 기준으로 움직인다 (행성은 초속 수십 km로 움직여서, 3g로는 따라잡으며 멈추기 어렵다).
            if (Target != null)
                SetFrame(Target);
            EtaSeconds = EtaFrom(d, Speed, _cruise, _approachAccel, _brake);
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
        /// <summary>추진 방식 바꾸기. 현재 기술로 바꿀 때 최고 속도보다 빠르면 성간 추진으로 그 속도까지 줄인다 (부스트 빠르기).</summary>
        public void SetPropulsion(Propulsion p)
        {
            if (Propulsion == p)
                return;
            Propulsion = p;
            Boosting = false;
            if (Autopilot == AutopilotMode.Approach || Autopilot == AutopilotMode.Orbit)
            {
                // 현재 기술: 192 km/s로 낮춘다. 성간 추진으로 돌아오면 출발할 때처럼 광속의 99%까지.
                _cruise = p == Propulsion.PresentDay ? System.Math.Min(_cruise, SpeedLimit) : SpeedLimit;
                if (Speed > SpeedLimit)
                    _brake = System.Math.Max(_brake, FlightTuning.BoostAccel);
            }
        }

        public void Step(ShipInput input, float realDt, double gameDt, SolarSystem system)
        {
            if (Propulsion == Propulsion.PresentDay)
                input.Boost = false; // 현재 기술에는 부스트가 없다
            // 자동 이동 중 Shift는 부스트 (취소하지 않는다).
            // 선회 중이거나 다른 조종 키는 자동 이동을 푼다.
            if (input.Stop)
                StopHere(system);
            var manual = (Orbiting ? input : input.WithoutBoost()).AnyManual;
            if (manual && Autopilot != AutopilotMode.None)
                CancelAutopilot();

            _realDt = realDt;
            if (_burnShow > 0)
                _burnShow -= realDt;
            if (Autopilot == AutopilotMode.Route)
            {
                StepRoute(realDt, system);
                _time = system.Time;
                return;
            }
            if (Gravity && Autopilot == AutopilotMode.None && system != null && (FollowBody == null || manual))
            {
                // F로 도착해 따라가는 중이면 그대로 있다가, 조종을 하면 그때부터 중력을 받는다.
                if (!InGravity)
                    EnterGravity(system);
                Rotate(input, realDt);
                StepGravity(input, realDt, gameDt, system);
                EnforceBoundary();
                _time = system.Time;
                return;
            }
            if (InGravity)
                LeaveGravity();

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
                UpdateSpeed(input, gameDt);
                Move(RelativeVelocity * gameDt, system);
            }

            PushOutOfBodies(system);
            if (_frame != null && !Orbiting)
                _offset = Position - _frame.Position;
            EnforceBoundary();
            if (system != null)
                _time = system.Time;
        }

        /// <summary>W/S · A/D로 기수를 돌린다. 우주선은 둥글어서 롤이 없고, 위쪽은 늘 자동으로 맞춘다 (10 문서).</summary>
        private void Rotate(ShipInput input, float dt)
        {
            if (Autopilot != AutopilotMode.None)
            {
                _angularVelocity = Vector3.zero; // 기수는 자동 이동이 정한다
                if (!Orbiting) // 선회 중에는 천체 반대쪽이 위 (StepOrbit)
                    Rotation = Normalize(Upright(Rotation, dt));
                return;
            }
            _angularVelocity = Vector3.MoveTowards(_angularVelocity,
                new Vector3(input.Pitch * FlightTuning.PitchRate, input.Yaw * FlightTuning.YawRate, 0), FlightTuning.AngularAccel * dt);
            var q = Rotation * Quaternion.Euler(_angularVelocity * dt);
            // 바로 위 · 아래를 넘어가면 화면이 거꾸로 되므로 그 앞에서 멈춘다.
            float before = Mathf.Abs((Rotation * Vector3.forward).y), after = Mathf.Abs((q * Vector3.forward).y);
            if (after > FlightTuning.MaxForwardY && after > before)
            {
                _angularVelocity.x = 0;
                q = Rotation * Quaternion.Euler(0, _angularVelocity.y * dt, 0);
            }
            Rotation = Normalize(Upright(q, dt));
        }

        /// <summary>기수 방향은 그대로 두고, 화면 위쪽이 황도면 위쪽을 향하게 천천히 돌린다 (거의 수직으로 볼 때는 그대로).</summary>
        private static Quaternion Upright(Quaternion q, float dt)
        {
            var fwd = q * Vector3.forward;
            if (Mathf.Abs(fwd.y) > 0.9998f)
                return q;
            var want = Quaternion.LookRotation(fwd, Vector3.up);
            var rate = Mathf.Clamp(Quaternion.Angle(q, want) * 3f, 2f, FlightTuning.LevelRate);
            return Quaternion.RotateTowards(q, want, rate * dt);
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
                FastStopping = false;
                var prev = Throttle;
                if (input.ThrottleUp) Throttle += rate;
                if (input.ThrottleDown) Throttle -= rate;
                Throttle = Mathf.Clamp(Throttle, -(float)FlightTuning.ReverseFraction, 1f);
                // 0(엔진 끔 = 관성 비행)에서 한 번 멈춘다. 키를 떼고 다시 누르면 반대쪽으로 넘어간다.
                if (_throttleDetent || (prev > 0 && Throttle < 0) || (prev < 0 && Throttle > 0))
                {
                    Throttle = 0;
                    _throttleDetent = true;
                }
            }
            else
                _throttleDetent = false;
            if (input.Stop)
            {
                Throttle = 0;
                FastStopping = true;
            }
        }

        private void UpdateSpeed(ShipInput input, double dt)
        {
            if (input.Boost)
            {
                Boosting = true;
                FastStopping = false;
                Speed = MoveTowards(Speed, FlightTuning.MaxSpeed, FlightTuning.BoostAccel * dt);
            }
            else
            {
                Boosting = false; // 떼면 속도는 그대로 (관성), 스로틀 추력만 더해진다
                if (FastStopping)
                {
                    Speed = MoveTowards(Speed, 0, StopAccel * dt);
                    if (Speed == 0)
                        FastStopping = false;
                }
                else if (System.Math.Abs(Speed) > SpeedLimit)
                {
                    // 현재 기술로 막 바꿨는데 더 빠르다: 그 속도까지 성간 추진으로 줄인다.
                    Speed = MoveTowards(Speed, System.Math.Sign(Speed) * SpeedLimit, FlightTuning.BoostAccel * dt);
                }
                else
                {
                    // 스로틀 = 추력. 성간 추진은 광속의 99%까지, 현재 기술은 192 km/s까지.
                    Speed = System.Math.Clamp(Speed + Throttle * FlightTuning.ThrottleAccel * dt, -SpeedLimit, SpeedLimit);
                }
            }
        }

        private static double MoveTowards(double v, double target, double maxDelta)
            => System.Math.Abs(target - v) <= maxDelta ? target : v + System.Math.Sign(target - v) * maxDelta;

        /// <summary>멈춘 상태에서 가속 a, 최고 속도 vmax로 출발해 거리 d를 가서 멈추는 시간 (게임 초).</summary>
        public static double TripTime(double d, double a, double vmax)
        {
            var dCrit = vmax * vmax / a; // 가속 + 감속 거리
            return d < dCrit ? 2 * System.Math.Sqrt(d / a) : d / vmax + vmax / a;
        }

        /// <summary>속도 v에서 가속 a로 올리다가 감속 b로 거리 d 안에 멈추는 시간 (최고 vmax, 게임 초, 대략).</summary>
        private static double EtaFrom(double d, double v, double vmax, double a, double b)
        {
            if (d <= 0)
                return 0;
            v = System.Math.Max(v, 0);
            if (v * v / (2 * b) >= d)
                return v > 0 ? 2 * d / v : 0;
            // 최고점 vp: (vp² − v²)/2a + vp²/2b = d
            var vp = System.Math.Sqrt((d + v * v / (2 * a)) / (1 / (2 * a) + 1 / (2 * b)));
            if (vp <= vmax)
                return System.Math.Max(vp - v, 0) / a + vp / b;
            var dUp = (vmax * vmax - v * v) / (2 * a);
            var dDown = vmax * vmax / (2 * b);
            return System.Math.Max(vmax - v, 0) / a + (d - dUp - dDown) / vmax + vmax / b;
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
                // 떼면 그때 속도로 순항한다 (Shift를 떼면 그 속도 유지).
                Boosting = false;
                _cruise = speed;
            }
            if (Boosting || speed * speed / (2 * _brake) > d * 1.01)
                _brake = System.Math.Max(_brake, FlightTuning.BoostAccel); // 부스트로 얻은 속도는 부스트 빠르기로 줄인다
            var vWanted = System.Math.Min(_cruise, System.Math.Sqrt(2 * _brake * d));
            var accel = vWanted >= speed ? (Boosting ? FlightTuning.BoostAccel : a) : _brake;
            var v = MoveTowards(speed, vWanted, accel * dt);
            // 스로틀 표시 = 지금 쓰는 추력 (3g = 100%, 감속은 −, 순항은 0). 짧은 거리는 3g보다 약하게 민다.
            if (dt > 0)
                Throttle = (float)System.Math.Clamp((v - speed) / dt / FlightTuning.ThrottleAccel, -1, 1);
            // 남은 시간 (게임 초, 대략).
            EtaSeconds = EtaFrom(d, speed, _cruise, a, _brake);

            var travel = v * dt;
            if (detour.HasValue)
                travel = System.Math.Min(travel, aimDist); // 돌아가는 지점을 넘어서 천체 쪽으로 파고들지 않게
            else if (travel >= d - NavigationTuning.ArriveEpsilon)
            {
                Position = goal;
                Speed = 0;
                if (Autopilot == AutopilotMode.Orbit)
                {
                    StartOrbit();
                }
                else
                {
                    var arrived = Target;
                    var belt = TargetBelt;
                    // 도착하면 그 천체를 따라간다 (안 그러면 배속을 올릴 때 천체가 떠나 버린다).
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
            _heading = Rotation;
            _turnFrom = Rotation;
            SetFrame(Target);
            FollowBody = null;
            _orbitE1 = _orbitE2 = null;
            Basis(out var e1, out var e2);
            var rel = Position - Target.Position;
            _orbitAngle = System.Math.Atan2(Vec3d.Dot(rel, e2), Vec3d.Dot(rel, e1));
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
            Basis(out e1, out e2);
            radius = OrbitRadius;
            if (Orbiting)
                angle = _orbitAngle;
            return true;
        }

        // 궤도 비행으로 도착했으면 들어온 방향 그대로의 궤도면 (아니면 적도면)
        private Vec3d? _orbitE1, _orbitE2;

        private void Basis(out Vec3d e1, out Vec3d e2)
        {
            if (_orbitE1.HasValue)
            {
                e1 = _orbitE1.Value;
                e2 = _orbitE2.Value;
            }
            else
                OrbitBasis(Target, out e1, out e2);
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
            Basis(out var e1, out var e2);
            var radial = e1 * System.Math.Cos(_orbitAngle) + e2 * System.Math.Sin(_orbitAngle);
            var tangent = e2 * System.Math.Cos(_orbitAngle) - e1 * System.Math.Sin(_orbitAngle);
            Position = Target.Position + radial * OrbitRadius;
            Speed = Kepler.CircularSpeed(Target.Gm, OrbitRadius);
            SetHeading(Quaternion.LookRotation(tangent.ToVector3(), radial.ToVector3()));
            _offset = Position - Target.Position;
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
            if (r <= BoundaryRadius)
                return;
            Position = Position * (BoundaryRadius / r);
            if (_frame != null)
            {
                SetFrame(null);
                FollowBody = null;
            }
            if (Autopilot != AutopilotMode.None)
                CancelAutopilot();
            LeaveGravity();
            Speed = 0;
            Throttle = 0;
            Boosting = false;
            Notice?.Invoke($"태양계 끝 (태양에서 {FormatDistance(BoundaryRadius)}) — 더 바깥으로는 갈 수 없습니다");
        }

        /// <summary>테스트 · 시작용: 위치를 직접 정한다.</summary>
        public void Teleport(Vec3d position, Quaternion rotation)
        {
            Position = position;
            Rotation = rotation;
            Speed = 0;
            LeaveGravity();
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
