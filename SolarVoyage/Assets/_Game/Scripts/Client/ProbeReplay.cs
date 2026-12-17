using SolarVoyage.Client.Render;
using SolarVoyage.Client.Ui;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Flight;
using SolarVoyage.Core.Math;
using UnityEngine;

namespace SolarVoyage.Client
{
    /// <summary>
    /// 실제 탐사선 재현 (08 문서): 발사 때로 시간을 돌리고 카메라가 탐사선을 따라간다. 끝내면 원래 시각 · 우주선으로 돌아온다.
    /// 내 우주선은 그동안 멈춰 있고 화면에 나오지 않는다.
    /// </summary>
    public sealed class ProbeReplay
    {
        /// <summary>시작 배속: 1초 = 1분.</summary>
        private const int StartWarp = 2;
        /// <summary>건너뛸 때 사건보다 이만큼 앞에서 시작 (지금 배속으로 몇 초 동안 다가가는 모습이 보이게).</summary>
        private const double LeadSeconds = 4;

        public static readonly Color PastColor = new(1f, 0.72f, 0.42f, 0.85f);
        public static readonly Color AheadColor = new(0.5f, 0.83f, 1f, 0.5f);

        private readonly GameRoot _g;
        private readonly double _savedTime;
        private readonly int _savedWarp;
        private readonly Body _savedBody;
        private readonly BeltRegion _savedBelt;
        private readonly CameraRig.Saved _savedRig;
        private readonly ProbeView _view;
        private readonly double _landerUntil;

        public Probe Probe { get; }
        public Vec3d Position { get; private set; }
        /// <summary>태양 기준 속도.</summary>
        public Vec3d Velocity { get; private set; }
        public Vec3d RelativePosition { get; private set; }
        public Vec3d RelativeVelocity { get; private set; }
        public Quaternion Rotation { get; private set; } = Quaternion.identity;
        public SpacePath.Segment Segment { get; private set; }
        /// <summary>지금 중력을 가장 크게 받는 행성 · 위성 (먼 길이면 null).</summary>
        public Body Near => Segment != null && Segment.Center.Parent != null ? Segment.Center : null;
        public bool Visible => _view.Root.gameObject.activeSelf;
        public int CurrentEvent => Probe.EventAt(_g.Clock.Seconds);
        public bool AtEnd => _g.Clock.Seconds >= Probe.Path.End - 0.5;

        public ProbeReplay(GameRoot g, Probe probe)
        {
            _g = g;
            Probe = probe;
            _savedTime = g.Clock.Seconds;
            _savedWarp = g.Clock.WarpIndex;
            _savedBody = Selection.Body;
            _savedBelt = Selection.Belt;
            _savedRig = g.Rig.Save();
            _view = new ProbeView(probe.model, g.World);
            _landerUntil = probe.model == "apollo" ? System.Array.Find(probe.events, e => e.title == "이글 분리")?.t ?? 0 : double.MaxValue;
            foreach (var id in probe.bodies)
                g.FindOrAdd(id);
            probe.Path.Resolve(g.FindOrAdd);

            Selection.Clear();
            g.Clock.SetWarp(StartWarp);
            g.Clock.StopAt = probe.Path.End;
            g.Rig.SubjectLength = probe.size;
            Seek(probe.Path.Start);
            g.Rig.SetMode(ViewMode.Free, Rotation, Position, null);
            g.Rig.Zoom = 1.6f;
            // 첫 화면: 햇빛을 비스듬히 등지고, 떠나온 천체가 뒤에 보이게
            var toBody = -(Near != null ? RelativePosition : Position).Normalized;
            var toSun = -Position.Normalized;
            var look = (toBody - toSun * 0.9 + Vec3d.Cross(Vec3d.Up, toBody) * 0.35).Normalized;
            g.Rig.Orbit = new Vector2(Mathf.Clamp(-(float)(System.Math.Asin(look.y) * Units.RadToDeg) + 6f, -60f, 60f),
                (float)(System.Math.Atan2(look.x, look.z) * Units.RadToDeg));
            g.Rig.Snap();
        }

        /// <summary>이 시각으로 바로 옮긴다.</summary>
        public void Seek(double t)
        {
            _g.Clock.JumpTo(System.Math.Clamp(t, Probe.Path.Start, Probe.Path.End));
            _g.System.Update(_g.Clock.Seconds);
            Update();
        }

        /// <summary>사건 직전으로 건너뛴다.</summary>
        public void GoToEvent(int i)
        {
            if (i < 0 || i >= Probe.events.Length)
                return;
            Seek(Probe.events[i].t - LeadSeconds * _g.Clock.Warp);
            _g.Clock.Paused = false;
        }

        /// <summary>다음(+1) · 이전(−1) 사건.</summary>
        public void Step(int direction)
        {
            var now = _g.Clock.Seconds;
            var ev = Probe.events;
            var lead = LeadSeconds * _g.Clock.Warp;
            if (direction > 0)
            {
                for (var i = 0; i < ev.Length; i++)
                    if (ev[i].t > now + lead * 1.05)
                    {
                        GoToEvent(i);
                        return;
                    }
                Seek(Probe.Path.End);
            }
            else
            {
                for (var i = ev.Length - 1; i >= 0; i--)
                    if (ev[i].t < now - lead * 0.25)
                    {
                        GoToEvent(i);
                        return;
                    }
                Seek(Probe.Path.Start);
            }
        }

        /// <summary>천체 위치가 갱신된 뒤 매 프레임.</summary>
        public void Update()
        {
            var t = _g.Clock.Seconds;
            Segment = Probe.Path.State(t, out var r, out var v);
            RelativePosition = r;
            RelativeVelocity = v;
            Position = Segment.Center.Position + r;
            Velocity = Segment.Center.Velocity + v;
            _view.LanderAttached = t < _landerUntil;

            var dir = Probe.facing switch
            {
                "earth" => _g.System.Find("earth").Position - Position,
                "velocity" => RelativeVelocity,
                _ => _g.System.Sun.Position - Position,
            };
            if (dir.SqrMagnitude > 0)
            {
                var f = dir.Normalized;
                var up = System.Math.Abs(f.y) > 0.98 ? new Vec3d(1, 0, 0) : Vec3d.Up;
                var want = Quaternion.LookRotation(f.ToVector3(), up.ToVector3());
                // 영향권을 넘을 때 기준 천체가 바뀌어도 방향이 확 돌지 않게, 그때만 부드럽게 잇는다
                if (_facedFrom != Segment)
                    _turn = _facedFrom == null ? Quaternion.identity : Rotation * Quaternion.Inverse(want);
                _facedFrom = Segment;
                _turn = Quaternion.Slerp(_turn, Quaternion.identity, 1 - Mathf.Exp(-4f * Time.unscaledDeltaTime));
                Rotation = _turn * want;
            }
        }

        public void Render(Vec3d camPos, float pixelsPerRadian, bool overlay, DotsView dots)
        {
            var rel = (Position - camPos).ToVector3();
            var px = Probe.size * 0.5f / Mathf.Max(rel.magnitude, 0.01f) * pixelsPerRadian;
            _view.Root.SetPositionAndRotation(rel, Rotation);
            _view.Root.gameObject.SetActive(!_g.Rig.Cockpit && px > 0.3f);
            if (!overlay || _g.Rig.Cockpit)
                return;
            if (px < 5f)
                dots.Add(rel, 3.2f, new Color(1f, 0.85f, 0.6f) * 2.2f);
            // 사건이 일어난 곳: 길 위의 작은 점 (먼 길의 사건은 태양 기준, 지금 천체 곁의 사건은 그 천체 기준)
            foreach (var e in Probe.events)
            {
                var s = Probe.Path.SegmentAt(e.t);
                if (s != Segment && s.Center.Parent != null)
                    continue;
                s.At(System.Math.Clamp(e.t, s.Start, s.End), out var r, out _);
                var p = (s.Center.Position + r - camPos).ToVector3();
                dots.Add(p, 2f, e.t <= _g.Clock.Seconds ? PastColor : AheadColor * 1.6f);
            }
        }

        private System.Collections.Generic.List<PathTrace> _traces;
        private SpacePath.Segment _tracedFrom, _facedFrom;
        private Quaternion _turn = Quaternion.identity;

        /// <summary>지나온 길 · 갈 길. 먼 길은 태양 기준, 지금 곁에 있는 천체의 길은 그 천체와 함께 움직이게 그린다.</summary>
        public void DrawPath(OrbitLines lines, Vec3d camPos)
        {
            var t = _g.Clock.Seconds;
            if (_tracedFrom != Segment)
                _traces = PathTrace.From(Probe.Path, _tracedFrom = Segment);
            for (var i = 0; i < _traces.Count; i++) // 선 하나가 구간 하나
            {
                var s = Probe.Path.Segments[i];
                var frame = _traces[i].Frame;
                _traces[i].Edge = frame.Kind == BodyKind.Planet ? PathTrace.EdgeAt(frame, Position) : 0;
                PathLines.Draw(lines, _traces[i], t, s == Segment ? Position : (Vec3d?)null, camPos, PastColor, AheadColor, s.Center.Parent == null ? 4000 : 900);
            }
        }

        public void Exit()
        {
            _view.Dispose();
            var c = _g.Clock;
            c.StopAt = double.PositiveInfinity;
            c.Paused = false;
            c.JumpTo(_savedTime);
            c.SetWarp(_savedWarp);
            _g.System.Update(_savedTime);
            _g.Rig.SubjectLength = Core.Data.Tuning.FlightTuning.ShipLength;
            _g.Rig.Restore(_savedRig);
            if (_savedBody != null) Selection.Select(_savedBody);
            else if (_savedBelt != null) Selection.Select(_savedBelt);
            else Selection.Clear();
        }
    }
}
