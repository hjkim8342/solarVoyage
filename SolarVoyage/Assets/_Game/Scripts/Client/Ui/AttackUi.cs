using System.Collections.Generic;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Impact;
using SolarVoyage.Core.Math;
using UnityEngine;
using UnityEngine.UIElements;
using static SolarVoyage.Client.Ui.UiRoot;

namespace SolarVoyage.Client.Ui
{
    /// <summary>공격 창 (C, 왼쪽): 무엇으로 → 천체 · 속도 → 예상 등급 → 발사(Z) · 되돌리기. 맞을 곳 표시도 여기서 그린다.</summary>
    public sealed class AttackUi
    {
        private readonly VisualElement _panel, _summon, _list, _fire, _restore, _restoreAll, _aim, _meter;
        private readonly Label _title, _about, _size, _speedText, _grade, _ratio, _problem, _fireText, _aimText, _aimReset;
        private readonly Dictionary<AttackKind, Label> _tabs = new();
        private readonly List<(Impactor what, VisualElement row, Label note)> _rows = new();
        private readonly VisualElement _custom;
        private Body _sortedFor;
        private readonly Label[] _speeds = new Label[3], _rocks = new Label[3];
        private readonly VisualElement[] _steps = new VisualElement[5];
        private static readonly string[] GradeColors = { "g1", "g2", "g3", "g4", "g5" };

        private static Weapons W => GameRoot.Instance.Weapons;

        public AttackUi(VisualElement top)
        {
            // 맞을 곳 표시 (천체 위에)
            _aim = Box(top, "aim");
            _aim.pickingMode = PickingMode.Ignore;
            Box(_aim, "aim-dot").pickingMode = PickingMode.Ignore;
            _aimText = Text(_aim, "aim-text", "");
            _aimText.pickingMode = PickingMode.Ignore;

            _panel = Box(top, "list", "glass", "plan-panel");
            _title = Text(_panel, "list-title light", "");
            Text(_panel, "list-sub caps", "공격");
            var tabs = Box(_panel, "seg", "attack-tabs");
            foreach (var (kind, label) in new[] { (AttackKind.Laser, "레이저"), (AttackKind.Nuke, "핵"), (AttackKind.Summon, "소환") })
            {
                var t = Text(tabs, "seg-item", label);
                t.RegisterCallback<ClickEvent>(_ => W.Kind = kind);
                _tabs[kind] = t;
            }
            _about = Text(_panel, "attack-about", "");

            _summon = Box(_panel, "attack-summon");
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.AddToClassList("list-scroll");
            _summon.Add(scroll);
            _list = scroll.contentContainer;
            _custom = Box(_list, "route");
            Text(_custom, "route-name", "소행성 · 혜성");
            var sizes = Box(_custom, "attack-size");
            Button(sizes, "−", () => W.StepSize(-1));
            _size = Text(sizes, "attack-size-text", "");
            Button(sizes, "+", () => W.StepSize(1));
            var rocks = Box(_custom, "seg");
            foreach (var (rock, label) in new[] { (RockKind.Rock, "암석"), (RockKind.Iron, "철"), (RockKind.Ice, "얼음") })
            {
                _rocks[(int)rock] = Text(rocks, "seg-item", label);
                _rocks[(int)rock].RegisterCallback<ClickEvent>(_ => { W.Rock = rock; W.Chosen = null; });
            }
            _custom.RegisterCallback<ClickEvent>(_ => W.Chosen = null);

            var foot = Box(_panel, "attack-foot");
            var speed = Box(foot, "attack-row");
            Text(speed, "attack-key", "속도");
            var seg = Box(speed, "seg", "attack-speeds");
            for (var i = 0; i < 3; i++)
            {
                var k = i;
                _speeds[i] = Text(seg, "seg-item", new[] { "낙하", "3배", "10배" }[i]);
                _speeds[i].RegisterCallback<ClickEvent>(_ => W.SpeedIndex = k);
            }
            _speedText = Text(foot, "attack-speed-text", "");
            _meter = Box(foot, "attack-meter");
            for (var i = 0; i < 5; i++)
                _steps[i] = Box(_meter, "attack-step");
            _grade = Text(foot, "attack-grade", "");
            _ratio = Text(foot, "attack-ratio", "");
            _aimReset = Text(foot, "attack-ratio", "");

            _problem = Text(_panel, "plan-note", "");
            _fire = Box(_panel, "plan-go", "attack-fire");
            Key(_fire, "Z");
            _fireText = Text(_fire, "attack-fire-text", "발사");
            _fire.RegisterCallback<PointerDownEvent>(_ => GameRoot.Instance.FireButton = true);
            _fire.RegisterCallback<PointerUpEvent>(_ => GameRoot.Instance.FireButton = false);
            _fire.RegisterCallback<PointerLeaveEvent>(_ => GameRoot.Instance.FireButton = false);
            var undo = Box(_panel, "attack-undo");
            _restore = Button(undo, "이 천체 되돌리기", () =>
            {
                if (Selection.Body != null)
                    GameRoot.Instance.System.Impacts.Restore(Selection.Body);
            });
            _restoreAll = Button(undo, "모두 되돌리기", () => GameRoot.Instance.System.Impacts.RestoreAll());
        }

        private static VisualElement Button(VisualElement parent, string text, System.Action act)
        {
            var b = Text(parent, "plan-step", text);
            b.RegisterCallback<ClickEvent>(e =>
            {
                e.StopPropagation();
                act();
            });
            return b;
        }

        private void BuildList()
        {
            foreach (var what in W.Catalog)
            {
                var w = what;
                var row = Box(_list, "route", "attack-body");
                Text(row, "route-name", w.Name);
                var note = Text(row, "attack-note", $"지름 {Fmt.Distance(w.Radius * 2)}");
                row.RegisterCallback<ClickEvent>(_ =>
                {
                    if (Selection.Body == null || w.Allowed(Selection.Body))
                        W.Chosen = w;
                });
                _rows.Add((w, row, note));
            }
        }

        public void Update(GameRoot g)
        {
            var open = g.AttackOpen && g.Replay == null;
            _panel.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
            UpdateAim(g, open);
            if (!open)
                return;
            if (_rows.Count == 0)
                BuildList();
            var w = g.Weapons;
            var body = Selection.Body;
            _title.text = body != null ? body.Name + " 공격" : "무엇을 공격할까요";
            foreach (var (kind, tab) in _tabs)
                tab.EnableInClassList("on", w.Kind == kind);
            var laser = w.Kind == AttackKind.Laser;
            var summon = w.Kind == AttackKind.Summon;
            _about.text = laser ? "한 점만 달군다. 누르고 있는 동안 계속 쏜다." : w.Kind == AttackKind.Nuke ? "50메가톤. 실제로 터뜨린 가장 큰 핵폭탄." : "";
            _about.style.display = summon ? DisplayStyle.None : DisplayStyle.Flex;
            _summon.style.display = summon ? DisplayStyle.Flex : DisplayStyle.None;
            if (summon)
            {
                _size.text = "지름 " + Size(Weapons.Sizes[w.SizeIndex]);
                _custom.EnableInClassList("on", w.Chosen == null);
                for (var i = 0; i < 3; i++)
                    _rocks[i].EnableInClassList("on", (int)w.Rock == i);
                foreach (var (what, row, note) in _rows)
                {
                    var ok = body == null || what.Allowed(body);
                    row.EnableInClassList("off", !ok);
                    row.EnableInClassList("on", w.Chosen == what);
                    note.text = ok ? $"지름 {Fmt.Distance(what.Radius * 2)}" : what.IsStar && what.Radius <= body.Radius ? "태양에만 떨어뜨릴 수 있습니다" : "목표보다 큽니다";
                }
                if (body != _sortedFor)
                {
                    // 떨어뜨릴 수 있는 것이 위로 (순서는 그대로 큰 것부터)
                    _sortedFor = body;
                    foreach (var (what, row, _) in _rows)
                        if (body != null && what.Allowed(body))
                            row.BringToFront();
                    foreach (var (what, row, _) in _rows)
                        if (body == null || !what.Allowed(body))
                            row.BringToFront();
                }
                for (var i = 0; i < 3; i++)
                    _speeds[i].EnableInClassList("on", w.SpeedIndex == i);
            }
            _speeds[0].parent.parent.style.display = summon ? DisplayStyle.Flex : DisplayStyle.None;
            _speedText.style.display = summon && body != null && !Platform.Mobile ? DisplayStyle.Flex : DisplayStyle.None;
            if (summon && body != null)
            {
                var v = w.SpeedOf(w.Current, w.SpeedIndex);
                _speedText.text = $"{w.Current.Name}  ·  " + (v >= 1000 ? $"{v / 1000:#,0.0} km/s" : $"{v:0.0} m/s");
            }
            var (grade, ratio) = w.Predict();
            var why = w.Blocked();
            var show = grade > 0 && why == null;
            _meter.style.display = _grade.style.display = _ratio.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (Platform.Mobile) // 폰은 창이 낮아 소환 목록이 보이도록 등급 한 줄만 둔다
                _meter.style.display = _ratio.style.display = DisplayStyle.None;
            if (show)
            {
                _grade.text = $"예상  {grade}등급 · {ImpactMath.GradeName(body, grade)}";
                _ratio.text = $"{body.Name}{Josa(body.Name)} 묶는 에너지의 {Times(ratio)}";
                for (var i = 0; i < 5; i++)
                {
                    _steps[i].EnableInClassList("on", i < grade);
                    for (var k = 0; k < 5; k++)
                        _steps[i].EnableInClassList(GradeColors[k], i < grade && k == grade - 1);
                }
            }
            _aimReset.text = w.AimChosen ? "" : body != null && why == null ? "표면을 누르면 맞을 곳을 정합니다" : "";
            _aimReset.style.display = _aimReset.text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            _problem.text = why ?? "";
            _problem.style.display = why != null ? DisplayStyle.Flex : DisplayStyle.None;
            _fire.EnableInClassList("off", why != null);
            _fire.EnableInClassList("firing", w.Lasing);
            _fireText.text = laser ? "누르는 동안 발사" : "발사";
            var impacts = g.System.Impacts;
            _restore.EnableInClassList("off", body == null || !impacts.Touched(body));
            _restoreAll.EnableInClassList("off", !impacts.Any);
        }

        private void UpdateAim(GameRoot g, bool open)
        {
            var w = g.Weapons;
            var coming = g.Replay == null ? w.Incoming : null;
            var body = coming?.Target ?? Selection.Body;
            _aim.style.display = DisplayStyle.None;
            if (body == null || body.Destroyed || coming == null && (!open || w.Blocked() != null || w.Lasing))
                return;
            var local = coming != null ? coming.LocalHit : w.AimLocal;
            var v = g.ViewOf(body);
            if (v == null || v.PixelRadius < 12)
                return;
            var normal = Vec3d.Rotate(body.Orientation, local);
            var at = body.Position + normal * v.SurfaceAt(local) - g.Rig.Position;
            if (Vec3d.Dot(at, normal) > 0)
                return; // 뒷면
            var sp = g.Cam.WorldToScreenPoint(at.ToVector3());
            var width = RootWidth(_panel);
            if (sp.z <= 0 || width <= 0)
                return;
            var k = width / g.Cam.pixelWidth;
            _aim.style.display = DisplayStyle.Flex;
            // 폰판은 _aim이 든 층이 노치만큼 안쪽으로 들어와 있어 그만큼 뺀다
            var o = _aim.parent.worldBound.position - _aim.panel.visualTree.worldBound.position;
            _aim.style.left = sp.x * k - o.x;
            _aim.style.top = (g.Cam.pixelHeight - sp.y) * k - o.y;
            _aim.EnableInClassList("coming", coming != null);
            _aimText.text = coming != null ? $"{coming.Impactor?.Name ?? "핵미사일"}  ·  {Fmt.Duration(coming.Time - g.Clock.Seconds)}" : "";
        }

        private static float RootWidth(VisualElement e) => UiRoot.Instance != null ? UiRoot.Instance.RootLayout.width : e.panel.visualTree.layout.width;

        private static string Size(double m) => m >= 1000 ? $"{m / 1000:#,0} km" : $"{m:0} m";

        private static string Josa(string name)
        {
            var c = name[^1];
            return c >= 0xAC00 && c <= 0xD7A3 && (c - 0xAC00) % 28 != 0 ? "을" : "를";
        }

        /// <summary>배수를 읽기 쉽게: 1.05배, 20분의 1, 100억분의 1.</summary>
        private static string Times(double r)
        {
            if (r >= 100) return $"{r:#,0}배";
            if (r >= 0.1) return $"{r:0.00}배";
            var d = 1 / r;
            foreach (var (unit, name) in new[] { (1e20, "해"), (1e16, "경"), (1e12, "조"), (1e8, "억"), (1e4, "만") })
                if (d >= unit)
                    return d / unit >= 1e4 ? "1해분의 1보다 작음" : $"{d / unit:#,0}{name}분의 1";
            return $"{d:#,0}분의 1";
        }
    }
}
