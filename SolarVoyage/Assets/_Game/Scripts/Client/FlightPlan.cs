using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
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
    /// 중력 비행의 예상 경로도 여기서 갱신한다 (둘 다 "앞으로 갈 길"을 그린다).
    /// </summary>
    public sealed class FlightPlan
    {
        public static readonly Color PathColor = new(0.12f, 0.75f, 0.38f, 0.85f);
        private static readonly Color PastColor = new(0.12f, 0.75f, 0.38f, 0.25f);
        private static readonly Color GravityColor = new(0.42f, 0.26f, 0.95f, 0.9f);
        private static readonly Color HitColor = new(1f, 0.25f, 0.15f, 0.95f);

        private readonly GameRoot _g;
        private CancellationTokenSource _cancel;
        private Task<List<Route>> _task;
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

        public void SetDate(double depart)
        {
            Delay = System.Math.Max(0, depart - _g.Clock.Seconds);
            if (Delay < 60) Delay = 0;
            Compute();
        }

        public void Choose(Route r) => Chosen = r;

        public void Compute()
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
            _cancel = new CancellationTokenSource();
            var token = _cancel.Token;
            _wantKind = kind;
            _task = Task.Run(() => planner.Plan(token), token);
        }

        private RouteKind? _wantKind;

        /// <summary>창이 열려 있는 동안 매 프레임: 목표가 바뀌면 다시 계산하고, 끝난 계산을 받는다.</summary>
        public void Update()
        {
            if (_task is { IsCompleted: true })
            {
                var t = _task;
                _task = null;
                if (t.IsFaulted)
                    Debug.LogException(t.Exception);
                else if (!t.IsCanceled)
                {
                    Routes = t.Result;
                    Chosen = Routes.Find(r => r.Kind == _wantKind && r.Possible) ?? Routes.Find(r => r.Kind == RouteKind.Transfer && r.Possible) ?? Routes.Find(r => r.Possible);
                }
            }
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
            ship.StartRoute(r);
            _g.PlanOpen = false;
            Notices.Show(r.Depart - now > 120 ? $"{r.Target.Name}행 궤도 — {Fmt.Duration(r.Depart - now)} 뒤에 출발 분사" : $"{r.Target.Name}행 궤도로 출발");
        }

        // ── 그리기 ──

        private SpacePath _tracedPath;
        private Body _tracedFrom;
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
            else if (ship.InGravity)
                DrawGravity(lines, dots, camPos, t);
            if (!ship.InGravity)
                _prediction = null;
        }

        private void DrawRoute(Route route, OrbitLines lines, DotsView dots, Vec3d camPos, double t)
        {
            var flying = _g.Ship.Autopilot == AutopilotMode.Route;
            var here = route.Path.SegmentAt(t).Center;
            if (_tracedPath != route.Path || _tracedFrom != here)
            {
                _tracedPath = route.Path;
                _tracedFrom = here;
                _traces = PathTrace.From(route.Path, here);
                _marks.Clear();
                foreach (var p in route.Points)
                {
                    var s = route.Path.SegmentAt(p.Time);
                    s.At(p.Time, out var r, out _);
                    var tr = new PathTrace(PathTrace.FrameFor(s.Center, here));
                    tr.Add(p.Time, s.Center, r);
                    _marks.Add((p, tr.Frame, tr.Line[0].r));
                }
            }
            foreach (var tr in _traces)
            {
                var inside = flying && tr.Frame == here && tr.Line[0].t <= t && t <= tr.Line[^1].t;
                PathLines.Draw(lines, tr, t, inside ? _g.Ship.Position : (Vec3d?)null, camPos, PastColor, PathColor, 4000);
            }
            foreach (var (p, frame, r) in _marks)
            {
                var at = (frame.Position + r - camPos).ToVector3();
                var past = p.Time <= t;
                dots.Add(at, 3f, (past ? PastColor : PathColor) * 1.5f);
                if (!past)
                    Marks.Add(($"{p.Label}  ·  {Fmt.Duration(p.Time - t)} 뒤", at, false));
            }
        }

        // ── 중력 비행의 예상 경로 ──

        private GravityField.Prediction _prediction;
        private Task<GravityField.Prediction> _predicting;
        private float _predictAt;
        public GravityField.Prediction Prediction => _g.Ship.InGravity ? _prediction : null;

        /// <summary>예상 경로를 1초에 몇 번 다시 계산한다 (다른 스레드에서).</summary>
        public void UpdatePrediction()
        {
            if (_predicting is { IsCompleted: true })
            {
                if (_predicting.IsFaulted) Debug.LogException(_predicting.Exception);
                else _prediction = _predicting.Result;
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
            _predicting = Task.Run(() => field.Predict(state));
        }

        /// <summary>테스트용: 기다리지 않고 바로 계산한다.</summary>
        public void PredictNow()
        {
            if (_g.Ship.InGravity)
                _prediction = _g.Ship.Field.Predict(_g.Ship.GravityState);
        }

        private void DrawGravity(OrbitLines lines, DotsView dots, Vec3d camPos, double t)
        {
            var p = _prediction;
            if (p == null)
                return;
            for (var i = 0; i < p.Lines.Count; i++)
            {
                var tr = p.Lines[i];
                if (tr.Line.Count > 1 && tr.Line[^1].t > t)
                    PathLines.Draw(lines, tr, t, i == 0 && tr.Frame == _g.Ship.GravityState.Center ? _g.Ship.Position : (Vec3d?)null, camPos, Color.clear, GravityColor, 4000);
            }
            void Mark(double time, string text, Color color, bool warn)
            {
                if (time <= t)
                    return;
                foreach (var tr in p.Lines)
                {
                    if (time > tr.Line[^1].t)
                        continue;
                    var k = tr.Line.FindIndex(x => x.t >= time);
                    var at = (tr.Frame.Position + tr.At(k, tr.OuterNow) - camPos).ToVector3();
                    dots.Add(at, 3.2f, color * 1.6f);
                    Marks.Add((text, at, warn));
                    return;
                }
            }
            if (p.Hit != null)
                Mark(p.HitTime, $"{p.Hit.Name} 표면에 닿음  ·  {Fmt.Duration(p.HitTime - t)} 뒤", HitColor, true);
            else if (p.Center.Parent != null && p.LowTime > t)
                Mark(p.LowTime, $"가장 낮은 곳  ·  {Fmt.Distance(p.Low)}  ·  {Fmt.Duration(p.LowTime - t)} 뒤", GravityColor, false);
            if (p.Near != null && p.Near != p.Hit)
                Mark(p.NearTime, $"{p.Near.Name}에 가장 가까움  ·  {Fmt.Distance(p.NearDistance)}  ·  {Fmt.Duration(p.NearTime - t)} 뒤", GravityColor, false);
        }
    }
}
