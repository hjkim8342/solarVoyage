using System.Collections.Generic;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Math;
using SolarVoyage.Core.Time;
using UnityEngine;
using UnityEngine.UIElements;
using static SolarVoyage.Client.Ui.UiRoot;

namespace SolarVoyage.Client.Ui
{
    /// <summary>
    /// 실제 탐사선 화면: 왼쪽 창(P) = 탐사선 목록, 재현 중에는 그 탐사선의 사건 목록.
    /// 아래 가운데 = 재생 막대 (속도 · 타임라인 · 멈춤 · 사건 건너뛰기 · 끝내기).
    /// </summary>
    public sealed class ReplayUi
    {
        private readonly VisualElement _panel, _rows, _bar, _ticks, _fill, _knob, _hit;
        private readonly Label _title, _sub, _name, _speed, _speedUnit, _speedSub, _state, _from, _to, _play, _caption, _captionText;
        private readonly ScrollView _scroll;
        private readonly Button2 _back;
        private readonly List<VisualElement> _eventRows = new();
        private Probe _shown;
        private bool _built;
        private int _current = -2;

        private sealed class Button2
        {
            public VisualElement Root;
            public Label Text;
        }

        public ReplayUi(VisualElement top)
        {
            _panel = Box(top, "list", "glass", "probe-panel");
            _title = Text(_panel, "list-title light", "");
            _sub = Text(_panel, "list-sub caps", "");
            _scroll = new ScrollView(ScrollViewMode.Vertical);
            _scroll.AddToClassList("list-scroll");
            _panel.Add(_scroll);
            _rows = _scroll.contentContainer;
            _back = MakeButton(_panel, "", "다른 탐사선 보기", () => GameRoot.Instance.ExitReplay());

            _bar = Box(top, "replay");
            _bar.pickingMode = PickingMode.Ignore;
            _caption = Text(_bar, "replay-caption", "");
            _captionText = Text(_bar, "replay-caption-text", "");
            _name = Text(_bar, "replay-name", "");
            var row = Box(_bar, "speed-value-row");
            row.pickingMode = PickingMode.Ignore;
            _speed = Text(row, "speed-value replay-speed light", "0");
            _speedUnit = Text(row, "speed-unit", "km/s");
            _speedSub = Text(_bar, "speed-c", "");
            var line = Box(_bar, "replay-line");
            _from = Text(line, "replay-date", "");
            _hit = Box(line, "replay-hit");
            var track = Box(_hit, "replay-track");
            track.pickingMode = PickingMode.Ignore;
            _fill = Box(track, "replay-fill");
            _ticks = Box(_hit, "replay-ticks");
            _ticks.pickingMode = PickingMode.Ignore;
            _knob = Box(_hit, "replay-knob");
            _fill.pickingMode = _knob.pickingMode = PickingMode.Ignore;
            _to = Text(line, "replay-date right", "");
            void Scrub(float x)
            {
                var r = GameRoot.Instance.Replay;
                var w = _hit.layout.width;
                if (r != null && w > 0)
                    r.Seek(Mathd(x / w, r.Probe));
            }
            _hit.RegisterCallback<PointerDownEvent>(e => { _hit.CapturePointer(e.pointerId); Scrub(e.localPosition.x); });
            _hit.RegisterCallback<PointerMoveEvent>(e => { if (_hit.HasPointerCapture(e.pointerId)) Scrub(e.localPosition.x); });
            _hit.RegisterCallback<PointerUpEvent>(e => { if (_hit.HasPointerCapture(e.pointerId)) _hit.ReleasePointer(e.pointerId); });

            var buttons = Box(_bar, "replay-buttons");
            MakeButton(buttons, "[", "이전 사건", () => GameRoot.Instance.Replay?.Step(-1));
            _play = MakeButton(buttons, "Space", "멈춤", () => GameRoot.Instance.CmdPlayPause()).Text;
            MakeButton(buttons, "]", "다음 사건", () => GameRoot.Instance.Replay?.Step(1));
            MakeButton(buttons, ",", "느리게", () => GameRoot.Instance.Clock.WarpDown());
            MakeButton(buttons, ".", "빠르게", () => GameRoot.Instance.Clock.WarpUp());
            MakeButton(buttons, "", "끝내기", () => GameRoot.Instance.ExitReplay());
            _state = Text(_bar, "mode glass", "");
        }

        private static double Mathd(float k, Probe p) => p.Path.Start + (p.Path.End - p.Path.Start) * Unwarp(Mathf.Clamp01(k), p);

        // 타임라인 눈금: 사건이 몰린 앞부분이 좁아지지 않게, 시간과 사건 순서를 반씩 섞는다.
        private static double Frac(double t, Probe p)
        {
            var time = (t - p.Path.Start) / (p.Path.End - p.Path.Start);
            var ev = p.events;
            double prevT = p.Path.Start;
            var n = ev.Length;
            var order = 1.0;
            for (var i = 0; i <= n; i++)
            {
                var next = i < n ? ev[i].t : p.Path.End;
                if (t <= next || i == n)
                {
                    order = (i + (next > prevT ? System.Math.Clamp((t - prevT) / (next - prevT), 0, 1) : 1)) / (n + 1);
                    break;
                }
                prevT = next;
            }
            return 0.15 * time + 0.85 * order;
        }

        private static double Unwarp(double k, Probe p)
        {
            double lo = 0, hi = 1;
            for (var i = 0; i < 48; i++)
            {
                var m = (lo + hi) / 2;
                if (Frac(p.Path.Start + (p.Path.End - p.Path.Start) * m, p) < k) lo = m; else hi = m;
            }
            return lo;
        }

        private static Button2 MakeButton(VisualElement parent, string key, string label, System.Action act)
        {
            var a = Box(parent, "action");
            if (key.Length > 0) Key(a, key);
            var t = Text(a, "action-label", label);
            a.RegisterCallback<ClickEvent>(_ => act());
            return new Button2 { Root = a, Text = t };
        }

        private static string Date(double t) => Fmt.Date(Units.J2000Jd + t / Units.Day);

        private void BuildList(GameRoot g)
        {
            _title.text = "실제 탐사선";
            _sub.text = "발사 때로 돌아가 따라가기";
            foreach (var p in g.Probes.Probes)
            {
                var probe = p;
                var r = Box(_rows, "probe-row");
                var head = Box(r, "row");
                Text(head, "probe-name", p.name);
                Text(head, "probe-year", $"{Date(p.start).Substring(0, 4)}");
                Text(r, "probe-sub", p.subtitle + (p.estimated ? "  ·  추정 항로" : ""));
                r.RegisterCallback<ClickEvent>(_ => g.StartReplay(probe));
            }
        }

        private void BuildEvents(Probe p)
        {
            _title.text = p.name;
            _sub.text = p.en;
            _ticks.Clear();
            _eventRows.Clear();
            for (var i = 0; i < p.events.Length; i++)
            {
                var e = p.events[i];
                var index = i;
                var r = Box(_rows, "event-row");
                Text(r, "event-date", Date(e.t));
                Text(r, "event-title", e.title);
                if (e.text.Length > 0)
                    Text(r, "event-text", e.text);
                if (e.flyby == 1)
                    Text(r, "event-speed", $"태양 기준 속도  {e.before / 1000:0.0} → {e.after / 1000:0.0} km/s");
                r.RegisterCallback<ClickEvent>(_ => GameRoot.Instance.Replay?.GoToEvent(index));
                _eventRows.Add(r);
                var tick = Box(_ticks, "replay-tick");
                tick.style.left = Length.Percent((float)Frac(e.t, p) * 100);
            }
            _from.text = Date(p.Path.Start);
            _to.text = Date(p.Path.End);
        }

        public void Update(GameRoot g)
        {
            var replay = g.Replay;
            var probe = replay?.Probe;
            if (!_built || probe != _shown)
            {
                _built = true;
                _shown = probe;
                _current = -2;
                _rows.Clear();
                _scroll.scrollOffset = Vector2.zero;
                if (probe != null) BuildEvents(probe);
                else BuildList(g);
                _back.Root.style.display = probe != null ? DisplayStyle.Flex : DisplayStyle.None;
            }
            _panel.style.display = g.ProbesOpen ? DisplayStyle.Flex : DisplayStyle.None;
            _bar.style.display = replay != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (replay == null)
                return;

            var t = g.Clock.Seconds;
            _name.text = probe.name;
            var (v, u) = Fmt.Speed(replay.Velocity.Magnitude);
            _speed.text = v;
            _speedUnit.text = u;
            var near = replay.Near;
            var (nv, nu) = Fmt.Speed(replay.RelativeVelocity.Magnitude);
            _speedSub.text = "태양 기준" + (near != null
                ? $"   ·   {near.Name} 기준 {nv} {nu}   ·   {near.Name}까지 {Fmt.Distance(replay.RelativePosition.Magnitude - near.Radius)}" : "");
            var f = (float)Frac(t, probe) * 100;
            _fill.style.width = Length.Percent(f);
            _knob.style.left = Length.Percent(f);
            _play.text = g.Clock.Paused ? replay.AtEnd ? "처음부터" : "재생" : "멈춤";

            var kind = probe.estimated ? "추정 항로 — 알려진 시각과 장소에 맞춰 계산" : t >= probe.predictedFrom ? "예측 항로 — 기록 이후는 계산한 값" : "실제 항로 — NASA JPL 위치 기록";
            _state.text = kind;
            _state.EnableInClassList("accent", !probe.estimated && t < probe.predictedFrom);
            _state.EnableInClassList("warm", probe.estimated || t >= probe.predictedFrom);

            var now = replay.CurrentEvent;
            if (now != _current)
            {
                _current = now;
                for (var i = 0; i < _eventRows.Count; i++)
                {
                    _eventRows[i].EnableInClassList("on", i == now);
                    _eventRows[i].EnableInClassList("past", i < now);
                }
                if (now >= 0)
                    _scroll.ScrollTo(_eventRows[now]);
            }
            _caption.text = now >= 0 ? probe.events[now].title : "";
            _captionText.text = now >= 0 ? probe.events[now].text : "";
            // 사건 창이 열려 있으면 거기에 설명이 있다
            _caption.style.display = _captionText.style.display = g.ProbesOpen || now < 0 ? DisplayStyle.None : DisplayStyle.Flex;
        }
    }
}
