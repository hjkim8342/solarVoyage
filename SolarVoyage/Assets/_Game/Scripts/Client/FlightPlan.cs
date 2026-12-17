using System;
using System.Collections.Generic;
using System.Threading;
using SolarVoyage.Core;
using SolarVoyage.Client.Render;
using SolarVoyage.Client.Ui;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Flight;
using SolarVoyage.Core.Math;
using UnityEngine;

namespace SolarVoyage.Client
{
    /// <summary>
    /// 궤도 계산 창의 상태 (O): 목표 · 출발일 → 뒤에서 계산 → 고른 길을 우주에 그리고, 출발하면 우주선에 넘긴다.
    /// 중력 비행의 예상 경로도 여기서 계산한다 (아래 글자로만 알리고 우주에는 그리지 않는다, 2026-12-15).
    /// </summary>
    public sealed class FlightPlan
    {
        public static readonly Color PathColor = new(0.12f, 0.75f, 0.38f, 0.85f);
        private static readonly Color PastColor = new(0.12f, 0.75f, 0.38f, 0.25f);

        private readonly GameRoot _g;
        private CancellationTokenSource _cancel;
        private Background _task;
        private List<Route> _found;
        private bool _orbitingWhenPlanned;
        private double _plannedAt;
        private float _again;

        public Body Target { get; private set; }
        /// <summary>출발일을 지금에서 미룬 만큼 (초). 0 = 지금.</summary>
        public double Delay { get; private set; }
        public double Depart { get; private set; }
        public List<Route> Routes { get; private set; }
        public Route Chosen { get; private set; }
        public bool Busy => _task != null;
        public bool CanDelay => _g.Ship.Orbiting;

        public FlightPlan(GameRoot g) => _g = g;

        /// <summary>하던 계산을 그만둔다 (새 계획으로 바꿀 때).</summary>
        public void Cancel() => _cancel?.Cancel();

        // ── 계산 ──

        /// <summary>출발일을 바꾼다 (일 단위로 더하기, 0 = 지금).</summary>
        public void ShiftDate(double days)
        {
            var now = _g.Clock.Seconds;
            var wanted = days == 0 ? now : System.Math.Max(now, System.Math.Max(Depart, now) + days * Units.Day);
            SetDate(wanted);
        }

        public void SetDate(double depart, Tour hint = null)
        {
            Delay = System.Math.Max(0, depart - _g.Clock.Seconds);
            if (Delay < 60) Delay = 0;
            Compute(hint);
        }

        public void Choose(Route r) => Chosen = r;

        /// <param name="hint">미리 골라 둔 길 (더 좋은 출발일을 눌렀을 때): 찾은 것들과 함께 견준다.</param>
        public void Compute(Tour hint = null)
        {
            _cancel?.Cancel();
            _task = null;
            Routes = null;
            var kind = Chosen?.Kind;
            Chosen = null;
            Target = Selection.Body;
            if (Target == null || _g.Replay != null)
                return;
            var now = _g.Clock.Seconds;
            _orbitingWhenPlanned = _g.Ship.Orbiting;
            if (!_orbitingWhenPlanned) Delay = 0;
            _plannedAt = now;
            Depart = now + Delay;
            var planner = new RoutePlanner(_g.System, _g.Ship.RouteStart(_g.System, Depart), Target);
            if (hint != null) planner.Hints.Add(hint);
            _cancel = new CancellationTokenSource();
            _wantKind = kind;
            _found = new List<Route>();
            _task = Background.Run(planner.Plan(_found), _cancel.Token);
        }

        private RouteKind? _wantKind;
        private bool _wasFlying;

        /// <summary>창이 열려 있는 동안 매 프레임: 목표가 바뀌면 다시 계산하고, 끝난 계산을 받는다.</summary>
        public void Update()
        {
            if (_task is { Done: true })
            {
                var t = _task;
                _task = null;
                if (t.Error != null)
                    Debug.LogException(t.Error);
                else if (!t.Canceled)
                {
                    Routes = RoutePlanner.Arrange(_found);
                    Chosen = Routes.Find(r => r.Kind == _wantKind && r.Possible) ?? Routes.Find(r => r.Possible); // 맨 위 = 속도 변화량이 가장 적은 길
                }
            }
            // 도착하거나 자동 비행이 풀리면 창을 닫는다 (두면 이미 닿은 천체까지 다시 계산한다)
            var flying = _g.Ship.Autopilot == AutopilotMode.Route;
            if (_wasFlying && !flying)
                _g.PlanOpen = false;
            _wasFlying = flying;
            if (!_g.PlanOpen || Busy || _g.Ship.Autopilot == AutopilotMode.Route)
                return;
            var now = _g.Clock.Seconds;
            // 출발할 때를 지나쳤거나 선회를 시작 · 끝냈으면 다시
            var late = Routes != null && _orbitingWhenPlanned && Chosen is { Path: not null } && now > Chosen.Depart;
            if (Selection.Body != Target || (Target != null && Routes == null)
                || (Time.unscaledTime > _again && (late || _g.Ship.Orbiting != _orbitingWhenPlanned || now < _plannedAt)))
            {
                _again = Time.unscaledTime + 2f;
                if (Selection.Body != Target) Delay = 0;
                else if (Delay > 0) Delay = System.Math.Max(0, Depart - now);
                Compute();
            }
        }

        /// <summary>고른 길로 출발한다.</summary>
        public void Go()
        {
            var r = Chosen;
            var ship = _g.Ship;
            if (r == null || !r.Possible || Target == null)
                return;
            if (r.Kind == RouteKind.Straight)
            {
                _g.PlanOpen = false;
                if (Delay > 0) Notices.Show("직선은 기다리지 않고 바로 출발합니다");
                if (!(ship.Autopilot == AutopilotMode.Approach && ship.Target == Target))
                    ship.ToggleApproach(Target, null);
                return;
            }
            // 계산한 뒤 시간이 흘렀으면 지금 자리에서 다시 잇는다. 선회 중이면 같은 궤도를 계속 돌고 있으므로 그대로 쓸 수 있다.
            var now = _g.Clock.Seconds;
            if (!_orbitingWhenPlanned || !ship.Orbiting || now > r.Depart)
            {
                var planner = new RoutePlanner(_g.System, ship.RouteStart(_g.System, System.Math.Max(now, Depart)), Target);
                r = planner.Replan(r);
                if (!r.Possible)
                {
                    Notices.Show(r.Problem);
                    Compute();
                    return;
                }
            }
            ship.StartRoute(r); // 창은 그대로 두고 날아가는 길을 보여 준다 (O로 끄고 켠다)
            Notices.Show(r.Depart - now > 120 ? $"{r.Target.Name}행 궤도 — {Fmt.Duration(r.Depart - now)} 뒤에 출발 분사" : $"{r.Target.Name}행 궤도로 출발");
        }

        // ── 그리기 ──

        private SpacePath _tracedPath;
        private SpacePath.Segment _tracedFrom;
        private List<PathTrace> _traces;
        private readonly List<(RoutePoint point, Body frame, Vec3d r)> _marks = new();

        /// <summary>화면 이름표: 글자와 카메라 기준 위치.</summary>
        public readonly List<(string text, Vector3 at, bool warn)> Marks = new();

        public void Draw(OrbitLines lines, DotsView dots, Vec3d camPos)
        {
            Marks.Clear();
            var ship = _g.Ship;
            var t = _g.Clock.Seconds;
            var route = ship.Autopilot == AutopilotMode.Route ? ship.Route : _g.PlanOpen ? Chosen : null;
            if (route != null && route.Path == null)
            {
                // 직선: 지금 자리에서 목표까지
                var a = (ship.Position - camPos).ToVector3();
                var b = (Target.Position - camPos).ToVector3();
                lines.AddSegment(a, b, PathColor);
                return;
            }
            if (route != null)
                DrawRoute(route, lines, dots, camPos, t);
            if (!ship.InGravity)
                _prediction = null;
        }

        private void DrawRoute(Route route, OrbitLines lines, DotsView dots, Vec3d camPos, double t)
        {
            var flying = _g.Ship.Autopilot == AutopilotMode.Route;
            double EdgeOf(Body frame) => frame.Parent != null && frame.Parent.Parent == null ? PathTrace.EdgeAt(frame, _g.Ship.Position) : 0;
            var now = route.Path.SegmentAt(t);
            var here = now.Center;
            if (_tracedPath != route.Path || _tracedFrom != now)
            {
                _tracedPath = route.Path;
                _tracedFrom = now;
                _traces = PathTrace.From(route.Path, now);
                var current = route.Path.Segments.IndexOf(now);
                _marks.Clear();
                foreach (var p in route.Points)
                {
                    var s = route.Path.SegmentAt(p.Time);
                    s.At(p.Time, out var r, out _);
                    var tr = new PathTrace(PathTrace.FrameIn(route.Path, route.Path.Segments.IndexOf(s), current));
                    tr.Add(p.Time, s.Center, r);
                    _marks.Add((p, tr.Frame, tr.Line[0].r));
                }
            }
            foreach (var tr in _traces)
            {
                tr.Edge = EdgeOf(tr.Frame);
                var inside = flying && tr.Frame == here && tr.Line[0].t <= t && t <= tr.Line[^1].t;
                PathLines.Draw(lines, tr, t, inside ? _g.Ship.Position : (Vec3d?)null, camPos, PastColor, PathColor, 4000);
            }
            foreach (var (p, frame, r) in _marks)
            {
                var place = frame.Position;
                if (EdgeOf(frame) is > 0 and var edge)
                    place += (SolarSystem.AbsolutePosition(frame, p.Time) - place) * edge;
                var at = (place + r - camPos).ToVector3();
                var past = p.Time <= t;
                dots.Add(at, 3f, (past ? PastColor : PathColor) * 1.5f);
                if (!past)
                    Marks.Add(($"{p.Label}  ·  {Fmt.Duration(p.Time - t)} 뒤", at, false));
            }
        }

        // ── 중력 비행의 예상 경로 ──

        private GravityField.Prediction _prediction, _next;
        private Background _predicting;
        private float _predictAt;
        public GravityField.Prediction Prediction => _g.Ship.InGravity ? _prediction : null;

        /// <summary>예상 경로를 1초에 몇 번 다시 계산한다 (다른 스레드에서).</summary>
        public void UpdatePrediction()
        {
            if (_predicting is { Done: true })
            {
                if (_predicting.Error != null) Debug.LogException(_predicting.Error);
                else _prediction = _next;
                _predicting = null;
            }
            var ship = _g.Ship;
            if (!ship.InGravity || ship.Landed)
            {
                _prediction = null;
                return;
            }
            if (_predicting != null || Time.unscaledTime < _predictAt)
                return;
            _predictAt = Time.unscaledTime + 0.15f;
            var field = ship.Field;
            var state = ship.GravityState;
            _next = new GravityField.Prediction();
            _predicting = Background.Run(field.Predict(state, _next));
        }

        /// <summary>테스트용: 기다리지 않고 바로 계산한다.</summary>
        public void PredictNow()
        {
            if (_g.Ship.InGravity)
                _prediction = _g.Ship.Field.Predict(_g.Ship.GravityState);
        }
    }
}
