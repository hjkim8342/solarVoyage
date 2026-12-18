using System.Collections.Generic;
using System.Linq;
using SolarVoyage.Client.Render;
using SolarVoyage.Client.Audio;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Data.Tuning;
using SolarVoyage.Core.Flight;
using SolarVoyage.Core.Math;
using UnityEngine;
using UnityEngine.UIElements;

namespace SolarVoyage.Client.Ui
{
    /// <summary>
    /// 화면 (UI Toolkit). 어두운 반투명 유리 + 얇은 선 + 큰 숫자.
    /// 왼쪽 위 시간 · 가운데 아래 속도 · 오른쪽 위 고른 천체 · 왼쪽 목록(M) · 천체 이름표 · 안내 · 조작법(F1) · 메뉴(Esc).
    /// 스타일은 Resources/UI/SolarVoyage.uss.
    /// </summary>
    public sealed class UiRoot : MonoBehaviour
    {
        public static UiRoot Instance { get; private set; }

        public PanelSettings Panel { get; private set; }
        private UIDocument _doc;
        private VisualElement _root;

        // 시간
        private Label _date, _clock, _warpLabel, _epochLabel;
        private VisualElement _epochDot;
        private readonly List<VisualElement> _warpTicks = new();
        // 속도
        private Label _speedValue, _speedUnit, _speedC, _goalName, _goalSpeed, _mode, _throttleText, _propulsion;
        private VisualElement _gaugeFill, _gaugeKnob, _throttleFill;
        // 카드
        private VisualElement _card, _cardRows;
        private Label _cardKind, _cardName, _cardEn, _cardDist, _cardLight;
        // 이동 · 시점 패널 (카드 아래)
        private VisualElement _nav, _actApproach, _actOrbit, _actPlan, _actAttack;
        private Label _navTrip;
        private VisualElement _navMove, _navActions;
        private readonly Dictionary<ViewMode, VisualElement> _viewSeg = new();
        private VisualElement _segOverlayOn, _segOverlayOff, _segLabelsOn, _segLabelsOff;
        // 아래 왼쪽
        private Label _where1, _where2, _viewMode, _viewDist, _viewAngle;
        private VisualElement _where;
        private Label _whereTitle;
        // 목록
        private ReplayUi _replay;
        private PlanUi _plan;
        private MobileUi _mobile;
        private VisualElement _top;
        private AttackUi _attack;
        private Label _gravity;
        private VisualElement _cross;
        private VisualElement _speedPanel, _goalPanel;
        private VisualElement _list;
        private ListView _tree;
        private readonly List<TreeItem> _items = new();
        private readonly HashSet<Body> _expanded = new();
        private float _treeRefreshAt;
        // 이름표
        private VisualElement _labels, _reticle;
        private Label _reticleLabel;
        private readonly List<(VisualElement tag, Label text)> _tagPool = new();
        private readonly Dictionary<VisualElement, Body> _tagBody = new();
        // 안내 · 창
        private VisualElement _toasts, _help, _menu, _menuMain, _settings;

        private sealed class TreeItem
        {
            public int Depth;
            public Body Body;
            public BeltRegion Belt;
            /// <summary>묶음 행 (소행성 분류 · 혜성). 소행성대 · 카이퍼 벨트는 Belt도 있다.</summary>
            public string Group;
            /// <summary>이름 있는 소행성 목록(MinorCatalog) 번호. 아니면 -1.</summary>
            public int Minor = -1;
            /// <summary>혜성 목록(CometCatalog) 번호. 아니면 -1.</summary>
            public int Comet = -1;
        }

        private void Awake()
        {
            Instance = this;
            Panel = ScriptableObject.CreateInstance<PanelSettings>();
            UiScale.Apply(Panel);
            Panel.clearColor = false;
            // 실행 파일에서는 테마가 없으면 기본 컨트롤(목록 스크롤 등)이 그려지지 않는다.
            Panel.themeStyleSheet = Resources.Load<ThemeStyleSheet>("UI/RuntimeTheme");
            gameObject.SetActive(false);
            _doc = gameObject.AddComponent<UIDocument>();
            _doc.panelSettings = Panel;
            // UI는 화면에만 있다: 카메라로 우주 쪽을 더듬는 검사를 끈다 (아주 멀리서 보면 "out of view frustum" 오류가 쏟아진다)
            if (FindFirstObjectByType<PanelInputConfiguration>() == null)
                gameObject.AddComponent<PanelInputConfiguration>().processWorldSpaceInput = false;
            gameObject.SetActive(true);
            Notices.Posted += Toast;
        }

        private void OnDestroy()
        {
            Notices.Posted -= Toast;
            if (Instance == this)
                Instance = null;
        }

        private void Start()
        {
            _root = _doc.rootVisualElement;
            _root.Clear();
            _root.styleSheets.Add(Resources.Load<StyleSheet>("UI/SolarVoyage"));
            _root.pickingMode = PickingMode.Ignore;
            // UIDocument 최상위의 높이가 0이 되는 경우가 있어 화면 전체로 고정한다.
            _root.style.position = Position.Absolute;
            _root.style.left = 0;
            _root.style.top = 0;
            _root.style.right = 0;
            _root.style.bottom = 0;
            var top = _top = Box(_root, "sv-root");
            top.pickingMode = PickingMode.Ignore;
            _labels = Box(top, "labels");
            _labels.pickingMode = PickingMode.Ignore;
            _reticle = Box(_labels, "reticle");
            _reticle.pickingMode = PickingMode.Ignore;
            _reticleLabel = Text(_labels, "reticle-label", "");
            _reticleLabel.pickingMode = PickingMode.Ignore;
            _cross = Box(_labels, "cross");
            _cross.pickingMode = PickingMode.Ignore;
            foreach (var arm in new[] { "cross-left", "cross-right", "cross-up", "cross-down" })
                Box(_cross, "cross-arm", arm).pickingMode = PickingMode.Ignore;
            BuildTime(top);
            BuildSpeed(top);
            var right = Box(top, "right-col");
            right.pickingMode = PickingMode.Ignore;
            BuildCard(right);
            BuildNav(right);
            BuildWhere(top);
            BuildHints(top);
            BuildList(top);
            _replay = new ReplayUi(top);
            _attack = new AttackUi(top);
            _plan = new PlanUi(top);
            _toasts = Box(top, "toasts");
            _toasts.pickingMode = PickingMode.Ignore;
            BuildHelp(top);
            BuildMenu(top);
            if (Platform.Mobile)
            {
                _root.styleSheets.Add(Resources.Load<StyleSheet>("UI/SolarVoyageMobile"));
                top.AddToClassList("mobile");
                _tree.fixedItemHeight = 40;
                _mobile = new MobileUi(top, _card, _help, _menu);
            }
        }

        // ── 만들기 ─────────────────────────────────────────

        internal static VisualElement Box(VisualElement parent, params string[] classes)
        {
            var e = new VisualElement();
            foreach (var c in classes) e.AddToClassList(c);
            parent.Add(e);
            return e;
        }

        internal static Label Text(VisualElement parent, string classes, string text)
        {
            var l = new Label(text);
            foreach (var c in classes.Split(' '))
                if (c.Length > 0) l.AddToClassList(c);
            parent.Add(l);
            return l;
        }

        internal static VisualElement Key(VisualElement parent, string key) => Text(parent, "key", key);

        private void BuildTime(VisualElement top)
        {
            var t = Box(top, "time");
            t.pickingMode = PickingMode.Ignore;
            _date = Text(t, "time-date light", "");
            _clock = Text(t, "time-clock", "");
            var warp = Box(t, "warp", "row");
            var ticks = Box(warp, "warp-ticks");
            for (var i = 0; i < WorldTuning.WarpSteps.Length; i++)
                _warpTicks.Add(Box(ticks, "warp-tick"));
            _warpLabel = Text(warp, "warp-label", "");
            var ep = Box(t, "epoch", "row");
            _epochDot = Box(ep, "epoch-dot");
            _epochLabel = Text(ep, "caps", "");
        }

        private void BuildSpeed(VisualElement top)
        {
            var s = _speedPanel = Box(top, "speed");
            s.pickingMode = PickingMode.Ignore;
            var row = Box(s, "speed-value-row");
            _speedValue = Text(row, "speed-value light", "0");
            _speedUnit = Text(row, "speed-unit", "m/s");
            _goalPanel = Box(row, "goal-speed");
            _goalName = Text(_goalPanel, "goal-speed-name", "");
            _goalSpeed = Text(_goalPanel, "goal-speed-value", "");
            _speedC = Text(s, "speed-c", "");
            var gauge = Box(s, "gauge");
            Box(gauge, "gauge-track");
            _gaugeFill = Box(gauge, "gauge-fill");
            foreach (var (frac, text) in new[] { (0f, "1 m/s"), (Log(1e3), "1 km/s"), (Log(1e6), "1,000 km/s"), (1f, "광속") })
            {
                var tick = Box(gauge, "gauge-mark-tick");
                tick.style.left = Length.Percent(frac * 100);
                var m = Text(gauge, "gauge-mark", text);
                m.style.left = Length.Percent(frac * 100);
            }
            _gaugeKnob = Box(gauge, "gauge-knob");
            var th = Box(s, "throttle", "row");
            Text(th, "caps", "스로틀");
            var bar = Box(th, "throttle-bar");
            _throttleFill = Box(bar, "throttle-fill");
            _throttleText = Text(th, "dim", "0%");
            var modes = Box(s, "row", "modes");
            var pr = Box(modes, "propulsion", "row");
            Key(pr, "B");
            _propulsion = Text(pr, "propulsion-label", "");
            pr.RegisterCallback<ClickEvent>(_ => GameRoot.Instance.CmdPropulsion());
            var gr = Box(modes, "propulsion", "row");
            Key(gr, "J");
            _gravity = Text(gr, "propulsion-label", "");
            gr.RegisterCallback<ClickEvent>(_ => GameRoot.Instance.CmdGravity());
            _mode = Text(s, "mode glass", "");
        }

        private static float Log(double v) => (float)(System.Math.Log10(v) / System.Math.Log10(FlightTuning.MaxSpeed));

        private void BuildCard(VisualElement top)
        {
            _card = Box(top, "card", "glass");
            _cardKind = Text(_card, "card-kind caps", "");
            _cardName = Text(_card, "card-name light", "");
            _cardEn = Text(_card, "card-en", "");
            Box(_card, "card-sep");
            _cardDist = Text(_card, "card-dist light", "");
            _cardLight = Text(_card, "card-light", "");
            _cardRows = Box(_card, "card-rows");
        }

        /// <summary>이동(F · G · T)과 시점(V)을 천체 정보와 따로 둔다.</summary>
        private void BuildNav(VisualElement parent)
        {
            _nav = Box(parent, "nav", "glass");
            var head = _navMove = Box(_nav, "nav-head", "row");
            Text(head, "caps", "이동");
            _navTrip = Text(head, "nav-trip", "");
            var actions = _navActions = Box(_nav, "actions");
            _actApproach = Action(actions, "F", "가기", () => GameRoot.Instance.CmdApproach());
            _actOrbit = Action(actions, "G", "선회", () => GameRoot.Instance.CmdOrbit());
            _actPlan = Action(actions, "O", "궤도 계산", () => GameRoot.Instance.CmdPlan());
            _actAttack = Action(actions, "C", "공격", () => GameRoot.Instance.CmdAttack());
            var vh = Box(_nav, "nav-head", "nav-head-view", "row");
            Text(vh, "caps", "시점");
            Key(vh, "V");
            Key(vh, "Y");
            var seg = Box(_nav, "seg");
            foreach (var (mode, label) in new[] { (ViewMode.Chase, "고정"), (ViewMode.Free, "자유"), (ViewMode.Selected, "선택"), (ViewMode.Cockpit, "조종석") })
            {
                var item = Text(seg, "seg-item", label);
                item.RegisterCallback<ClickEvent>(_ => GameRoot.Instance.CmdSetView(mode));
                _viewSeg[mode] = item;
            }
            var oh = Box(_nav, "nav-head", "nav-head-view", "row");
            Text(oh, "caps", "표시");
            Key(oh, "T");
            var oseg = Box(_nav, "seg");
            _segOverlayOn = Text(oseg, "seg-item", "궤도선 · 점");
            _segOverlayOn.RegisterCallback<ClickEvent>(_ => GameRoot.Instance.CmdToggleOverlay(true));
            _segOverlayOff = Text(oseg, "seg-item", "실제 크기");
            _segOverlayOff.RegisterCallback<ClickEvent>(_ => GameRoot.Instance.CmdToggleOverlay(false));
            var lh = Box(_nav, "nav-head", "nav-head-view", "row");
            Text(lh, "caps", "이름표");
            Key(lh, "N");
            var lseg = Box(_nav, "seg");
            _segLabelsOn = Text(lseg, "seg-item", "켬");
            _segLabelsOn.RegisterCallback<ClickEvent>(_ => GameRoot.Instance.CmdToggleLabels(true));
            _segLabelsOff = Text(lseg, "seg-item", "끔");
            _segLabelsOff.RegisterCallback<ClickEvent>(_ => GameRoot.Instance.CmdToggleLabels(false));
        }

        private static VisualElement Action(VisualElement parent, string key, string label, System.Action act)
        {
            var a = Box(parent, "action");
            Key(a, key);
            Text(a, "action-label", label);
            a.RegisterCallback<ClickEvent>(_ => act());
            return a;
        }

        private void BuildWhere(VisualElement top)
        {
            // 왼쪽 아래 상태창: 우주선 위치 · 방향 + 카메라 시점 (모드 · 중심, 거리, 각도)
            var w = _where = Box(top, "where", "glass");
            w.pickingMode = PickingMode.Ignore;
            _whereTitle = Text(w, "caps", "우주선");
            _where1 = StatusRow(w, "위치");
            _where2 = StatusRow(w, "방향");
            Box(w, "where-sep");
            Text(w, "caps", "시점");
            _viewMode = StatusRow(w, "중심");
            _viewDist = StatusRow(w, "거리");
            _viewAngle = StatusRow(w, "각도");
        }

        private static Label StatusRow(VisualElement parent, string key)
        {
            var r = Box(parent, "where-row");
            Text(r, "where-key", key);
            return Text(r, "where-val", "");
        }

        private void BuildHints(VisualElement top)
        {
            var h = Box(top, "hints");
            Hint(h, "X", "정지", () => GameRoot.Instance.CmdStop());
            Hint(h, "M", "목록", () => GameRoot.Instance.CmdList());
            Hint(h, "P", "탐사선", () => GameRoot.Instance.CmdProbes());
            if (Platform.Web)
                Hint(h, "Enter", "전체 화면", Platform.Fullscreen);
            Hint(h, Platform.HelpKey, "조작법", () => GameRoot.Instance.HelpOpen = !GameRoot.Instance.HelpOpen);
            Hint(h, Platform.MenuKey, "메뉴", () => GameRoot.Instance.MenuOpen = !GameRoot.Instance.MenuOpen);
        }

        private static void Hint(VisualElement parent, string key, string label, System.Action act)
        {
            var e = Box(parent, "hint");
            Key(e, key);
            Text(e, "hint-label", label);
            e.RegisterCallback<ClickEvent>(_ => act());
        }

        private void BuildList(VisualElement top)
        {
            _list = Box(top, "list", "glass", "hidden");
            Text(_list, "list-title light", "태양계");
            Text(_list, "list-sub caps", "행성 · 위성 · 소행성 · 혜성");
            _tree = new ListView
            {
                fixedItemHeight = 30,
                selectionType = SelectionType.None,
                makeItem = MakeRow,
                bindItem = BindRow,
                itemsSource = _items,
            };
            _tree.AddToClassList("list-scroll");
            _list.Add(_tree);
        }

        private VisualElement MakeRow()
        {
            var r = new VisualElement();
            r.AddToClassList("tree-row");
            var indent = Box(r, "tree-indent");
            Box(indent, "tree-guide");
            Text(r, "tree-chevron", "");
            Box(r, "tree-dot");
            Text(r, "tree-name", "");
            Text(r, "tree-count", "");
            Text(r, "tree-dist", "");
            r.RegisterCallback<ClickEvent>(e =>
            {
                if (r.userData is not TreeItem it) return;
                var g = GameRoot.Instance;
                var onChevron = r[1].worldBound.Contains(e.position);
                // 묶음(소행성 분류 · 혜성): 소행성대 · 카이퍼 벨트는 이름을 누르면 지대를 고르고 ▶를 누르면 펼친다.
                if (it.Group != null && (it.Belt == null || onChevron))
                {
                    if (!_expandedGroups.Remove(it.Group)) _expandedGroups.Add(it.Group);
                    RebuildTree();
                    return;
                }
                var body = RowBody(it);
                if (body != null && onChevron && HasMoons(body))
                {
                    if (!_expanded.Remove(body)) _expanded.Add(body);
                    RebuildTree();
                    return;
                }
                if (it.Belt != null) Selection.Select(it.Belt);
                else if (it.Minor >= 0) g.SelectCatalog(it.Minor);
                else if (it.Comet >= 0) g.SelectComet(it.Comet);
                else Selection.Select(it.Body);
                if (e.clickCount >= 2 && g.Replay == null)
                {
                    g.Ship.CancelAutopilot();
                    g.CmdApproach();
                }
                _tree.RefreshItems();
            });
            return r;
        }

        private static bool HasMoons(Body b) => b.Children.Any(c => c.Kind == BodyKind.Moon);

        /// <summary>행의 천체 (소행성 · 혜성은 고르기 전에는 아직 천체가 아니라 null일 수 있다).</summary>
        private static Body RowBody(TreeItem it)
        {
            var g = GameRoot.Instance;
            if (it.Body != null) return it.Body;
            if (it.Minor >= 0) return g.System.Find(g.Catalog.Id(it.Minor));
            if (it.Comet >= 0) return g.System.Find(g.Comets.Id(it.Comet));
            return null;
        }

        private static readonly Color MinorDot = new(0.72f, 0.66f, 0.58f, 0.85f);
        private static readonly Color CometDot = new(0.62f, 0.86f, 1f, 0.9f);

        private void BindRow(VisualElement r, int i)
        {
            var g = GameRoot.Instance;
            var it = _items[i];
            r.userData = it;
            var indent = r[0];
            indent.style.width = it.Depth == 0 ? 4 : it.Depth * 22;
            indent[0].style.display = it.Depth >= 2 ? DisplayStyle.Flex : DisplayStyle.None;
            var chevron = (Label)r[1];
            var dot = r[2];
            var name = (Label)r[3];
            var count = (Label)r[4];
            var dist = (Label)r[5];
            var ship = g.Ship;
            var body = RowBody(it);
            dot.style.borderTopLeftRadius = dot.style.borderTopRightRadius = dot.style.borderBottomLeftRadius = dot.style.borderBottomRightRadius = 5;
            name.EnableInClassList("moon", it.Depth >= 2);
            if (it.Group != null)
            {
                chevron.text = _expandedGroups.Contains(it.Group) ? "▼" : "▶";
                dot.style.backgroundColor = it.Group == CometGroup ? CometDot : it.Belt != null ? new Color(0.8f, 0.75f, 0.65f, 0.6f) : MinorDot;
                dot.style.width = dot.style.height = 8;
                name.text = it.Belt != null ? it.Belt.Name : it.Group == CometGroup ? "혜성" : MinorClasses.Name(GroupClass(it.Group));
                count.text = $"{GroupMembers(it.Group).Count:#,0}개";
                dist.text = it.Belt != null ? Fmt.Distance((it.Belt.NearestPoint(g.FocusPosition) - g.FocusPosition).Magnitude) : "";
            }
            else
            {
                chevron.text = body != null && it.Depth >= 1 && HasMoons(body) ? (_expanded.Contains(body) ? "▼" : "▶") : "";
                var v = body != null ? g.ViewOf(body) : null;
                dot.style.backgroundColor = v != null && it.Comet < 0 ? v.Visual.DotColor : it.Comet >= 0 ? CometDot : it.Minor >= 0 ? MinorDot : Color.white;
                dot.style.width = dot.style.height = it.Depth == 0 ? 10 : it.Depth == 1 ? 8 : 5;
                name.text = body != null ? body.Name : it.Minor >= 0 ? g.Catalog.Name(it.Minor) : g.Comets.Name(it.Comet);
                var moons = body != null && it.Depth >= 1 ? body.Children.Count(x => x.Kind == BodyKind.Moon) : 0;
                count.text = moons > 0 ? $"위성 {moons}" : "";
                var t = g.System.Time;
                var pos = body != null ? body.Position
                    : g.System.Sun.Position + (it.Minor >= 0 ? g.Catalog.HeliocentricPosition(it.Minor, t) : g.Comets.HeliocentricPosition(it.Comet, t));
                dist.text = body is { Destroyed: true } ? "파괴됨" : Fmt.Distance((pos - g.FocusPosition).Magnitude - (body?.Radius ?? 0));
            }
            var sel = Selection.Body;
            r.EnableInClassList("selected", it.Group == null && ((body != null && body == sel) || (it.Belt != null && it.Belt == Selection.Belt)
                || (sel != null && it.Minor >= 0 && sel.Id == g.Catalog.Id(it.Minor)) || (sel != null && it.Comet >= 0 && sel.Id == g.Comets.Id(it.Comet))));
            if (it.Group != null && it.Belt != null)
                r.EnableInClassList("selected", it.Belt == Selection.Belt);
        }

        // ── 목록 묶음 ─────────────────────────────────────
        // 소행성은 궤도 분류(MinorClasses, JPL 기준)대로, 혜성은 따로. 묶음 안은 큰 순서 (혜성은 번호 순).

        private const string CometGroup = "comets";
        private readonly HashSet<string> _expandedGroups = new();
        private Dictionary<MinorClass, List<int>> _minorMembers;
        private List<int> _cometMembers;

        private static string GroupKey(MinorClass c) => "minor:" + c;
        private static MinorClass GroupClass(string key) => System.Enum.Parse<MinorClass>(key.Substring(6));

        private List<int> GroupMembers(string key)
        {
            BuildMembers();
            return key == CometGroup ? _cometMembers : _minorMembers.TryGetValue(GroupClass(key), out var l) ? l : new List<int>();
        }

        private void BuildMembers()
        {
            if (_minorMembers != null)
                return;
            var g = GameRoot.Instance;
            var cat = g.Catalog;
            _minorMembers = new Dictionary<MinorClass, List<int>>();
            var size = new double[cat.Count];
            for (var i = 0; i < cat.Count; i++)
            {
                var c = cat.Class(i);
                if (c == MinorClass.Other)
                    continue;
                if (!_minorMembers.TryGetValue(c, out var l))
                    _minorMembers[c] = l = new List<int>();
                l.Add(i);
                var known = g.System.Find(cat.Id(i));
                size[i] = known != null && !known.SizeEstimated ? known.Radius : MinorCatalog.DiameterFromH(cat.H(i)) * 500;
            }
            foreach (var l in _minorMembers.Values)
                l.Sort((a, b) => size[b].CompareTo(size[a]));
            _cometMembers = Enumerable.Range(0, g.Comets.Count).ToList(); // 주기 혜성 번호 순, 그다음 나머지
        }

        private void RebuildTree()
        {
            var g = GameRoot.Instance;
            var s = g.System;
            BuildMembers();
            _items.Clear();
            _items.Add(new TreeItem { Depth = 0, Body = s.Sun });
            var top = new List<(double key, System.Action add)>();
            foreach (var p in s.Planets)
            {
                var planet = p;
                top.Add((p.SortKey, () =>
                {
                    _items.Add(new TreeItem { Depth = 1, Body = planet });
                    AddMoons(planet, 2);
                }));
            }
            foreach (var c in _minorMembers.Keys)
            {
                var cls = c;
                var belt = c == MinorClass.MainBelt ? s.MainBelt : c == MinorClass.KuiperBelt ? s.KuiperBelt : null;
                top.Add((belt?.SortKey ?? MinorClasses.SortKeyAu(c) * Units.AU, () => AddGroup(GroupKey(cls), belt, i => new TreeItem { Depth = 2, Minor = i })));
            }
            if (g.Comets.Count > 0)
                top.Add((double.MaxValue, () => AddGroup(CometGroup, null, i => new TreeItem { Depth = 2, Comet = i })));
            foreach (var (_, add) in top.OrderBy(x => x.key))
                add();
            _tree.RefreshItems();
        }

        /// <summary>펼친 묶음 · 위성을 모두 접고 맨 위로 (전체 복구).</summary>
        public void CollapseList()
        {
            _expanded.Clear();
            _expandedGroups.Clear();
            RebuildTree();
            _tree.ScrollToItem(0);
        }

        private void AddGroup(string key, BeltRegion belt, System.Func<int, TreeItem> row)
        {
            _items.Add(new TreeItem { Depth = 1, Group = key, Belt = belt });
            if (!_expandedGroups.Contains(key))
                return;
            foreach (var i in GroupMembers(key))
            {
                var it = row(i);
                _items.Add(it);
                var b = RowBody(it);
                if (b != null)
                    AddMoons(b, 3);
            }
        }

        private void AddMoons(Body b, int depth)
        {
            if (!_expanded.Contains(b))
                return;
            foreach (var m in SolarSystem.MoonsOf(b))
                _items.Add(new TreeItem { Depth = depth, Body = m });
        }

        private static readonly (string group, (string[] keys, string desc)[] rows)[] HelpLeft =
        {
            ("이동", new[]
            {
                (new[] { "M" }, "천체 목록 — 누르면 선택, 두 번 누르면 가기"),
                (new[] { "F" }, "고른 천체로 가기 — 지금 기술 속도, Shift로 부스트. 도착하면 따라가기. 다른 천체를 고르고 누르면 바로 그쪽으로"),
                (new[] { "G" }, "고른 천체를 위성처럼 선회 (하던 일은 바로 멈춘다)"),
                (new[] { "O" }, "궤도 계산 — 고른 천체까지 가는 길들을 비교하고, 고른 길로 자동 비행. 가는 중에는 그 길의 정보 켜기 / 끄기"),
                (new[] { "클릭" }, "천체 고르기 · 빈 곳은 해제"),
            }),
            ("실제 탐사선", new[]
            {
                (new[] { "P" }, "탐사선 목록 — 고르면 발사 때로 돌아가 실제 항로를 따라간다"),
                (new[] { "Space" }, "재현 멈춤 / 재생"),
                (new[] { "[", "]" }, "이전 / 다음 사건으로"),
            }),
            ("시간", new[]
            {
                (new[] { ",", "." }, "배속 내림 / 올림 (최대 1분 = 10년)"),
                (new[] { "/" }, "실시간으로"),
            }),
            ("공격", new[]
            {
                (new[] { "C" }, "공격 창 — 레이저 · 핵 · 소환. 표면을 누르면 맞을 곳을 정한다"),
                (new[] { "Z" }, "발사 (레이저는 누르는 동안)"),
            }),
        };

        private static readonly (string group, (string[] keys, string desc)[] rows)[] HelpRight =
        {
            ("조종", new[]
            {
                (new[] { "W", "S" }, "기수 위 / 아래"),
                (new[] { "A", "D" }, "왼쪽 / 오른쪽"),
                (new[] { "Q", "E" }, "스로틀 = 추력 (최대 3g, 속도는 계속 올라감 · 0이면 관성 비행)"),
                (new[] { "B" }, "추진 방식: 성간 추진 (광속의 99%, 부스트) / 현재 기술 (최고 192 km/s, 부스트 없음)"),
                (new[] { "Shift" }, "부스트 — 10초(게임 시간, 배속 따름)에 광속의 99%, 떼면 유지"),
                (new[] { "J" }, "중력 비행 켜기 / 끄기 — 태양 · 행성 · 큰 위성이 끌어당기고, 엔진을 꺼도 궤도를 돈다"),
                (new[] { "X" }, "제자리 정지 — F · G · 선회 · 따라가기를 모두 멈추고 그 자리에 선다"),
            }),
            ("보기", new[]
            {
                (new[] { "드래그" }, "시점 회전"),
                (new[] { "휠" }, "거리 — 끝까지 빼면 태양계 전체"),
                (new[] { "V" }, "시점: 고정 → 자유 → 선택(고른 천체 둘레)"),
                (new[] { "Y" }, "조종석 시점 — 기수 끝에서 정면을 본다. 십자가 기수 방향. 우주선은 숨겨 화면 전체가 바깥 (드래그로 둘러보기). 다시 누르면 하던 시점으로"),
                (new[] { "T" }, "표시 켜기 / 끄기 — 끄면 실제 크기 (궤도선 · 표시용 점 없음)"),
                (new[] { "N" }, "이름표 켜기 / 끄기"),
                (new[] { Platform.HideKey }, $"화면 UI 모두 숨기기 / 보이기 ({Platform.MenuKey} · {Platform.HelpKey}도 다시 보이게)"),
            }),
        };

        private void BuildHelp(VisualElement top)
        {
            _help = Box(top, "sheet-backdrop");
            _help.RegisterCallback<ClickEvent>(e => { if (e.target == _help) GameRoot.Instance.HelpOpen = false; });
            var sheet = Box(_help, "sheet", "glass");
            Text(sheet, "sheet-title light", "조작법");
            sheet.AddToClassList("help");
            Text(sheet, "caps", Platform.Mobile ? "바깥을 누르면 닫힙니다" : Platform.HelpKey + " 닫기");
            var cols = Box(sheet, "help-cols");
            foreach (var groups in Platform.Mobile ? new[] { MobileUi.HelpLeft, MobileUi.HelpRight } : new[] { HelpLeft, HelpRight })
            {
                var col = Box(cols, "help-col");
                foreach (var (group, rows) in groups)
                {
                    Text(col, "help-group caps", group);
                    foreach (var (keys, desc) in rows)
                    {
                        var row = Box(col, "help-row");
                        var ks = Box(row, "help-keys");
                        foreach (var k in keys) Key(ks, k);
                        Text(row, "help-desc", desc);
                    }
                }
                if (Platform.Web && groups == HelpRight)
                {
                    var row = Box(col, "help-row");
                    Key(Box(row, "help-keys"), "Enter");
                    Text(row, "help-desc", "전체 화면 켜기 / 끄기 (Esc로도 끈다)");
                }
            }
        }

        private void BuildMenu(VisualElement top)
        {
            _menu = Box(top, "sheet-backdrop");
            _menuMain = Box(_menu, "sheet", "glass");
            _menuMain.style.alignItems = Align.Center;
            Text(_menuMain, "sheet-title light", "태양계 둘러보기");
            Text(_menuMain, "caps", "실제 크기의 태양계");
            MenuItem(_menuMain, "계속", () => GameRoot.Instance.MenuOpen = false);
            MenuItem(_menuMain, "시점 처음으로", () =>
            {
                var g = GameRoot.Instance;
                g.Rig.Zoom = 1f;
                g.Rig.Reset(g.FocusRotation);
                g.MenuOpen = false;
            });
            MenuItem(_menuMain, "전체 복구", () => GameRoot.Instance.ResetAll());
            MenuItem(_menuMain, "설정", () => GameRoot.Instance.SettingsOpen = true);
            if (Platform.Mobile)
                MobileUi.AddMenu((text, act) => MenuItem(_menuMain, text, act));
            else if (Platform.Web)
                MenuItem(_menuMain, "전체 화면", Platform.Fullscreen);
            MenuItem(_menuMain, "끝내기", Platform.Quit);

            _settings = Box(_menu, "sheet", "glass");
            _settings.style.alignItems = Align.Center;
            Text(_settings, "sheet-title light", "설정");
            Text(_settings, "caps", "소리 크기");
            VolumeRow(_settings, "배경음", SoundGroup.Music);
            VolumeRow(_settings, "우주선", SoundGroup.Ship);
            VolumeRow(_settings, "천체", SoundGroup.Bodies);
            var screen = Text(_settings, "caps", "화면");
            screen.style.marginTop = 22;
            // 끄는 동안에는 숫자만 바꾸고, 놓을 때 크기를 바꾼다 (잡고 있는 막대가 움직이지 않게)
            SliderRow(_settings, "UI 크기", UiScale.Min, () => UiScale.Value, v => UiScale.Value = v, () => UiScale.Apply(Panel));
            MenuItem(_settings, "뒤로", () => GameRoot.Instance.SettingsOpen = false);
        }

        /// <summary>이름 · 막대 · 숫자. 막대를 누르거나 끌면 바로 바뀐다.</summary>
        private static void VolumeRow(VisualElement parent, string name, SoundGroup group)
            => SliderRow(parent, name, 0, () => SoundSettings.Get(group), v => SoundSettings.Set(group, v), null);

        private static void SliderRow(VisualElement parent, string name, float min, System.Func<float> get, System.Action<float> set, System.Action done)
        {
            var row = Box(parent, "vol-row");
            Text(row, "vol-name", name);
            var hit = Box(row, "vol-hit"); // 얇은 막대보다 넓게 잡히는 자리
            var track = Box(hit, "vol-track");
            track.pickingMode = PickingMode.Ignore;
            var fill = Box(track, "vol-fill");
            fill.pickingMode = PickingMode.Ignore;
            var knob = Box(track, "vol-knob");
            knob.pickingMode = PickingMode.Ignore;
            var value = Text(row, "vol-value", "");

            void Show()
            {
                var v = get();
                var at = (v - min) / (1 - min) * 100;
                fill.style.width = Length.Percent(at);
                knob.style.left = Length.Percent(at);
                value.text = $"{v * 100:0}";
            }
            void SetFrom(float x)
            {
                var w = hit.layout.width;
                if (float.IsNaN(w) || w <= 0)
                    return;
                set(Mathf.Round(Mathf.Lerp(min, 1, Mathf.Clamp01(x / w)) * 100) / 100);
                Show();
            }
            hit.RegisterCallback<PointerDownEvent>(e =>
            {
                hit.CapturePointer(e.pointerId);
                SetFrom(e.localPosition.x);
            });
            hit.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (hit.HasPointerCapture(e.pointerId))
                    SetFrom(e.localPosition.x);
            });
            hit.RegisterCallback<PointerUpEvent>(e =>
            {
                if (hit.HasPointerCapture(e.pointerId))
                    hit.ReleasePointer(e.pointerId);
                PlayerPrefs.Save();
                done?.Invoke();
            });
            Show();
        }

        private static void MenuItem(VisualElement parent, string text, System.Action act)
        {
            var b = Text(parent, "menu-item", text);
            b.RegisterCallback<ClickEvent>(_ => act());
        }

        // ── 안내 ───────────────────────────────────────────

        private void Toast(string text)
        {
            if (_toasts == null)
                return;
            var t = Text(_toasts, "toast", text);
            t.schedule.Execute(() => t.AddToClassList("fade")).StartingIn(3800);
            t.schedule.Execute(() => t.RemoveFromHierarchy()).StartingIn(4400);
            while (_toasts.childCount > 3)
                _toasts.RemoveAt(0);
        }

        // ── 매 프레임 ───────────────────────────────────────

        /// <summary>화면 좌표(왼쪽 아래 원점)가 화면 요소(창 · 버튼 · 이름표) 위인지.</summary>
        public bool BlocksPointer(Vector2 screen)
        {
            if (_root?.panel == null)
                return false;
            var p = RuntimePanelUtils.ScreenToPanel(_root.panel, new Vector2(screen.x, Screen.height - screen.y));
            var picked = _root.panel.Pick(p);
            return picked != null;
        }

        public Rect RootLayout => _root?.layout ?? default;

        private void LateUpdate()
        {
            var g = GameRoot.Instance;
            if (g == null || !g.Ready || _root == null)
                return;
            if (Platform.Mobile)
                _top.EnableInClassList("ui-off", g.UiHidden); // 폰: 다 숨기고 되살리는 × 단추만 남긴다
            else
                _root.style.display = g.UiHidden ? DisplayStyle.None : DisplayStyle.Flex;
            if (g.UiHidden)
                return;
            if (_items.Count == 0)
                RebuildTree();
            UpdateTime(g);
            if (g.Replay == null)
                UpdateSpeed(g);
            UpdateCard(g);
            UpdateNav(g);
            UpdateWhere(g);
            _list.style.display = g.ListOpen ? DisplayStyle.Flex : DisplayStyle.None;
            var wh = _where.layout.height;
            if (!float.IsNaN(wh) && wh > 0 && !Platform.Mobile)
                _list.style.bottom = 24 + wh + 12; // 왼쪽 아래 상태창 바로 위까지
            _replay.Update(g);
            _plan.Update(g);
            _attack.Update(g);
            _where.style.display = Platform.Mobile || g.ProbesOpen || (g.PlanOpen || g.AttackOpen) && g.Replay == null ? DisplayStyle.None : DisplayStyle.Flex; // 궤도 계산 · 탐사선 창은 아래까지 쓴다
            _toasts.EnableInClassList("high", g.Replay != null);
            _speedPanel.style.display = g.Replay != null || Platform.Mobile && (g.ListOpen || g.PlanOpen) ? DisplayStyle.None : DisplayStyle.Flex;
            _list.EnableInClassList("hidden", false);
            if (g.ListOpen && Time.unscaledTime > _treeRefreshAt)
            {
                _treeRefreshAt = Time.unscaledTime + 0.5f;
                _tree.RefreshItems();
            }
            _help.style.display = g.HelpOpen ? DisplayStyle.Flex : DisplayStyle.None;
            if (!g.MenuOpen)
                g.SettingsOpen = false; // 다음에 열면 메뉴부터
            _menu.style.display = g.MenuOpen ? DisplayStyle.Flex : DisplayStyle.None;
            _menuMain.style.display = g.SettingsOpen ? DisplayStyle.None : DisplayStyle.Flex;
            _settings.style.display = g.SettingsOpen ? DisplayStyle.Flex : DisplayStyle.None;
            UpdateLabels(g);
            _mobile?.Update(g);
        }

        private void UpdateTime(GameRoot g)
        {
            var c = g.Clock;
            _date.text = Fmt.Date(c.JulianDate);
            _clock.text = Fmt.Clock(c.JulianDate);
            for (var i = 0; i < _warpTicks.Count; i++)
                _warpTicks[i].EnableInClassList("on", i <= c.WarpIndex);
            _warpLabel.text = Fmt.Warp(c.Warp);
            _epochDot.EnableInClassList("estimated", !c.IsRealPosition);
            _epochLabel.text = c.IsRealPosition ? "실제 위치" : "추정 위치";
        }

        private void UpdateSpeed(GameRoot g)
        {
            var s = g.Ship;
            var (value, unit) = Fmt.Speed(s.Speed);
            _speedValue.text = value;
            _speedUnit.text = unit;
            var a = System.Math.Abs(s.Speed);
            _speedC.text = a >= 0.0005 * Units.C ? $"광속의 {a / Units.C * 100:0.0}%" : s.Frame != null ? $"{s.Frame.Name} 기준" : "태양계 기준";
            // 목표로 가는 중이면 (스윙바이가 다 끝난 뒤) 오른쪽에 목표 기준 속도
            var goal = s.Destination;
            _goalPanel.style.display = goal != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (goal != null)
            {
                var (gv, gu) = Fmt.Speed((s.Velocity - goal.Velocity).Magnitude);
                _goalName.text = $"{goal.Name} 기준";
                _goalSpeed.text = $"{gv} {gu}";
            }
            var f = Mathf.Clamp01((float)(System.Math.Log10(System.Math.Max(a, 1)) / System.Math.Log10(FlightTuning.MaxSpeed)));
            _gaugeFill.style.width = Length.Percent(f * 100);
            _gaugeKnob.style.left = Length.Percent(f * 100);
            _gaugeFill.EnableInClassList("boost", s.Boosting);
            var th = Mathf.Abs(s.Throttle);
            _throttleFill.style.width = Length.Percent(th * 100);
            _throttleFill.EnableInClassList("reverse", s.Throttle < 0);
            _throttleText.text = $"{s.Throttle * 100:0}%";
            var present = s.Propulsion == Propulsion.PresentDay;
            _propulsion.text = present ? "현재 기술  ·  최고 192 km/s" : "성간 추진  ·  광속의 99%";
            _propulsion.EnableInClassList("present", present);

            _gravity.text = s.Gravity ? "중력 비행  ·  켬" : "중력 비행  ·  끔";
            _gravity.EnableInClassList("gravity", s.Gravity);
            _gravity.EnableInClassList("idle", !s.Gravity);

            string mode;
            var cls = "accent";
            if (s.Autopilot == AutopilotMode.Route)
            {
                var next = s.NextPoint;
                var t = g.Clock.Seconds;
                mode = $"→  {s.Route.Target.Name}행 궤도" + (next != null ? $"  ·  {next.Label} {Fmt.Duration(next.Time - t)} 뒤" : "")
                    + (next != s.Route.Points[^1] ? $"  ·  도착 {Fmt.Duration(s.EtaSeconds)} 뒤" : "") + "  ·  O 길 정보";
            }
            else if (s.InGravity) mode = GravityMode(g, s, ref cls);
            else
            if (s.Orbiting) mode = $"○  {s.Target.Name} 선회 중  ·  반지름 {Fmt.Distance(s.OrbitRadius)}  ·  한 바퀴 {Fmt.Duration(s.OrbitPeriod)}";
            else if (s.Autopilot != AutopilotMode.None)
            {
                var name = s.Target != null ? s.Target.Name : s.TargetBelt?.Name;
                var what = s.Autopilot == AutopilotMode.Orbit ? $"{name} 선회하러 가는 중" : name;
                var boost = s.Boosting ? "부스트 중" : "Shift 부스트";
                mode = $"→  {what}  ·  {Fmt.Distance(s.RemainingDistance)}  ·  약 {Fmt.Duration(s.EtaSeconds)}  ·  {boost}";
                if (s.Boosting) cls = "warm";
            }
            else if (s.Boosting) { mode = "부스트  ·  광속의 99%까지"; cls = "warm"; }
            else if (s.FastStopping) { mode = "정지 중"; cls = "dim"; }
            else if (s.Throttle == 0 && s.Speed != 0) mode = "관성 비행 (엔진 끔)";
            else if (s.FollowBody != null) mode = $"●  {s.FollowBody.Name} 따라가는 중";
            else { mode = "자유 비행"; cls = "dim"; }
            if (s.Orbiting || s.Autopilot != AutopilotMode.None || (s.FollowBody != null && s.Speed != 0))
                mode += "  ·  X 정지";
            _mode.text = Platform.Words(mode);
            _mode.EnableInClassList("accent", cls == "accent");
            _mode.EnableInClassList("warm", cls == "warm");
            _mode.EnableInClassList("dim", cls == "dim");
        }

        private static string GravityMode(GameRoot g, ShipFlight s, ref string cls)
        {
            if (s.Landed)
                return $"●  {s.Frame.Name} 표면";
            if (s.Boosting) { cls = "warm"; return "중력 비행  ·  부스트"; }
            if (s.FastStopping) { cls = "dim"; return "정지 중"; }
            var p = g.Plan.Prediction;
            var around = s.Frame?.Name ?? "태양";
            if (p == null)
                return $"중력 비행  ·  {around} 둘레";
            if (p.Hit != null)
            {
                cls = "warm";
                return $"중력 비행  ·  {p.Hit.Name} 표면까지 {Fmt.Duration(p.HitTime - g.Clock.Seconds)}";
            }
            return $"중력 비행  ·  {around} 둘레  ·  낮은 곳 {Fmt.Distance(p.Low)}" + (double.IsInfinity(p.High) ? "  ·  벗어나는 중" : $"  ·  높은 곳 {Fmt.Distance(p.High)}");
        }

        private void UpdateCard(GameRoot g)
        {
            if (!Selection.Has)
            {
                _card.style.display = DisplayStyle.None;
                return;
            }
            _card.style.display = DisplayStyle.Flex;
            var ship = g.Ship;
            var rows = new List<(string, string)>();
            if (Selection.Body != null)
            {
                var b = Selection.Body;
                _cardKind.text = Fmt.Kind(b);
                if (b.Kind != BodyKind.Comet && b.BasicOrbit is HeliocentricOrbit ho)
                    _cardKind.text += " · " + MinorClasses.Name(MinorClasses.Classify(ho.SemiMajorAxis / Units.AU, ho.Eccentricity));
                _cardName.text = b.Name;
                _cardEn.text = b.English != b.Name ? b.English : "";
                if (b.Id.StartsWith("mp_"))
                    _cardEn.text = (_cardEn.text.Length > 0 ? _cardEn.text + "  ·  " : "") + $"소행성 번호 {b.Id.Substring(3)}";
                var d = (b.Position - g.FocusPosition).Magnitude - b.Radius;
                _cardDist.text = Fmt.Distance(d);
                _cardLight.text = Fmt.LightTime(d);
                var t = g.Clock.Seconds;
                var est = !b.SizeEstimated ? "" : b.Id.StartsWith("mp_") ? "  (밝기로 추정)" : b.Kind == BodyKind.Comet ? "  (핵 크기 모름 · 가정)" : "  (추정)";
                var moons = b.Children.Count(c => c.Kind == BodyKind.Moon);
                if (moons > 0)
                    _cardEn.text = (_cardEn.text.Length > 0 ? _cardEn.text + "  ·  " : "") + $"위성 {moons}개";
                // 질량을 모르는 천체(대부분의 소행성 · 작은 위성)는 밀도 2 g/cm³ 가정값이라 ≈로 표시하고 밀도는 쓰지 않는다.
                var me = b.MassEstimated;
                var ap = me ? "≈ " : "";
                rows.Add(("반지름", $"{b.Radius / 1000:#,0.#} km" + (me ? est : $"  ·  밀도 {BodyFacts.Density(b):0.00} g/cm³{est}")));
                var em = BodyFacts.EarthMasses(b);
                rows.Add(("질량", me ? $"≈ {BodyFacts.Sci(BodyFacts.Mass(b))} kg  (밀도 가정)"
                    : $"{BodyFacts.Sci(BodyFacts.Mass(b))} kg  ·  지구의 {(em >= 0.01 ? BodyFacts.Sig(em) : BodyFacts.Sci(em))}배{est}"));
                rows.Add(("중력", $"{ap}{BodyFacts.Sig(BodyFacts.SurfaceGravity(b))} m/s²  ·  탈출 속도 {ap}{BodyFacts.Speed(BodyFacts.EscapeSpeed(b))}"));
                var ecc = BodyFacts.Eccentricity(b, t);
                var eccText = ecc.HasValue ? $"  ·  이심률 {ecc.Value:0.000}" : "";
                if (b.Kind == BodyKind.Moon)
                    rows.Add(("공전", $"{Fmt.Distance(b.Orbit.SemiMajorAxis)}  ·  {Fmt.Duration(b.Orbit.Period)}{eccText}"));
                else if (b.Parent != null)
                    rows.Add(("공전", $"{b.Orbit.SemiMajorAxis / Units.AU:0.###} AU  ·  {Fmt.Duration(b.Orbit.Period)}{eccText}"));
                if (b.Rotation.Period != 0)
                {
                    var tilt = BodyFacts.AxialTilt(b, t);
                    rows.Add(("자전", Fmt.Duration(System.Math.Abs(b.Rotation.Period)) + (tilt.HasValue ? $"  ·  자전축 {tilt.Value:0.#}°" : "")));
                }
            }
            else
            {
                var belt = Selection.Belt;
                _cardKind.text = "소행성 지대";
                _cardName.text = belt.Name;
                _cardEn.text = $"태양에서 {belt.InnerRadius / Units.AU:0.#} ~ {belt.OuterRadius / Units.AU:0.#} AU";
                var d = (belt.NearestPoint(g.FocusPosition) - g.FocusPosition).Magnitude;
                _cardDist.text = Fmt.Distance(d);
                _cardLight.text = "가장 가까운 곳까지";
                foreach (var n in belt.Notable.OrderBy(n => (n.Position - g.FocusPosition).Magnitude).Take(6))
                    rows.Add((n.Name, Fmt.Distance((n.Position - g.FocusPosition).Magnitude)));
            }
            if (_cardRows.childCount != rows.Count)
            {
                _cardRows.Clear();
                foreach (var _ in rows)
                {
                    var r = Box(_cardRows, "card-row");
                    Text(r, "card-row-key", "");
                    Text(r, "card-row-val", "");
                }
            }
            for (var i = 0; i < rows.Count; i++)
            {
                ((Label)_cardRows[i][0]).text = rows[i].Item1;
                ((Label)_cardRows[i][1]).text = rows[i].Item2;
            }
        }

        private void UpdateNav(GameRoot g)
        {
            var ship = g.Ship;
            var hasBody = Selection.Body != null;
            _navMove.style.display = _navActions.style.display = g.Replay == null ? DisplayStyle.Flex : DisplayStyle.None; // 재현 중에는 우주선을 움직이지 않는다
            var pulse = Time.unscaledTime < g.ArrivalHighlightUntil;
            // 켜짐 표시는 고른 대상에 그 명령을 하고 있을 때만 (다른 대상을 고르고 누르면 바로 그쪽으로 바뀐다).
            var selIsTarget = Selection.Body != null ? ship.Target == Selection.Body : Selection.Belt != null && ship.TargetBelt == Selection.Belt;
            _actApproach.EnableInClassList("on", ship.Autopilot == AutopilotMode.Approach && selIsTarget);
            _actPlan.EnableInClassList("on", g.PlanOpen || ship.Autopilot == AutopilotMode.Route);
            _actAttack.EnableInClassList("on", g.AttackOpen);
            _actAttack.style.display = hasBody ? DisplayStyle.Flex : DisplayStyle.None;
            _actPlan.style.display = hasBody || ship.Autopilot == AutopilotMode.Route ? DisplayStyle.Flex : DisplayStyle.None;
            _actOrbit.EnableInClassList("on", ship.Autopilot == AutopilotMode.Orbit && selIsTarget);
            _actOrbit.EnableInClassList("pulse", pulse && ship.Autopilot == AutopilotMode.None);
            _actOrbit.style.display = hasBody ? DisplayStyle.Flex : DisplayStyle.None;
            _nav.EnableInClassList("no-sel", !Selection.Has);
            var d = Selection.Body != null ? (Selection.Body.Position - g.FocusPosition).Magnitude - Selection.Body.Radius
                : Selection.Belt != null ? (Selection.Belt.NearestPoint(g.FocusPosition) - g.FocusPosition).Magnitude : -1;
            _navTrip.text = d >= 0
                ? $"F {Fmt.Duration(ShipFlight.TripTime(System.Math.Max(d, 0), FlightTuning.ThrottleAccel, ship.SpeedLimit))}"
                  + (ship.Propulsion == Propulsion.Interstellar ? $"  ·  부스트 {Fmt.Duration(ShipFlight.TripTime(System.Math.Max(d, 0), FlightTuning.BoostAccel, FlightTuning.MaxSpeed))}" : "")
                : "천체를 고르세요";
            _segOverlayOn.EnableInClassList("on", g.Overlay);
            _segOverlayOff.EnableInClassList("on", !g.Overlay);
            _segLabelsOn.EnableInClassList("on", g.Labels);
            _segLabelsOff.EnableInClassList("on", !g.Labels);
            foreach (var kv in _viewSeg)
            {
                kv.Value.EnableInClassList("on", g.Rig.Mode == kv.Key);
                kv.Value.EnableInClassList("off", kv.Key == ViewMode.Selected && Selection.Body == null);
            }
        }

        private void UpdateWhere(GameRoot g)
        {
            var r = g.FocusPosition.Magnitude;
            _where1.text = $"태양에서 {r / Units.AU:0.000} AU  ·  {Fmt.LightTime(r)}";
            _whereTitle.text = g.Replay != null ? g.Replay.Probe.name : "우주선";
            var f = g.FocusRotation * Vector3.forward;
            var heading = Mathf.Repeat(Mathf.Atan2(f.z, f.x) * Mathf.Rad2Deg, 360f);
            var pitch = Mathf.Asin(Mathf.Clamp(f.y, -1, 1)) * Mathf.Rad2Deg;
            _where2.text = $"방위 {heading:0}°  ·  기수 {pitch:+0;-0;0}°";

            if (g.Replay != null)
            {
                var toEarth = (g.System.Find("earth").Position - g.FocusPosition).Magnitude;
                _where2.text = $"지구까지 {Fmt.Distance(toEarth)}  ·  {Fmt.LightTime(toEarth)}";
            }

            var rig = g.Rig;
            var pivot = rig.Mode == ViewMode.Selected ? rig.Pivot : null;
            _viewMode.text = rig.Mode switch
            {
                ViewMode.Chase => $"고정 시점  ·  {_whereTitle.text} 뒤",
                ViewMode.Selected when pivot != null => $"선택 시점  ·  {pivot.Name} 둘레",
                ViewMode.Cockpit => "조종석 시점  ·  기수 앞, 우주선 숨김",
                _ => $"자유 시점  ·  {_whereTitle.text} 둘레",
            };
            var dist = pivot != null ? (rig.Position - pivot.Position).Magnitude : rig.DistanceToShip;
            _viewDist.text = rig.Cockpit ? "—" : pivot != null
                && dist / pivot.Radius < 1000 ? $"{Fmt.Distance(dist)}  ·  반지름의 {dist / pivot.Radius:0.#}배"
                : Fmt.Distance(dist);
            // Orbit.x = 아래로 내려다보는 각도(+면 위에서 봄), Orbit.y = 방위. 고정 시점은 우주선 기준, 나머지는 태양계(황도면) 기준.
            var o = rig.Orbit;
            _viewAngle.text = rig.Cockpit
                ? $"고개 {(-o.x):+0;-0;0}°  ·  {(Mathf.Abs(Mathf.DeltaAngle(0, o.y)) < 0.5f ? "정면" : $"{(o.y > 0 ? "오른쪽" : "왼쪽")} {Mathf.Abs(Mathf.DeltaAngle(0, o.y)):0}°")}  ·  우주선 기준"
                : $"높이 {o.x:+0;-0;0}°  ·  방위 {Mathf.Repeat(o.y, 360f):0}°  ·  {(rig.ChaseView ? "우주선 기준" : "황도면 기준")}";
        }

        // ── 천체 이름표 ─────────────────────────────────────

        private void UpdateLabels(GameRoot g)
        {
            var cam = g.Cam;
            var w = _root.layout.width;
            if (float.IsNaN(w) || w <= 0 || cam.pixelWidth <= 0)
                return;
            var k = w / cam.pixelWidth; // 화면 픽셀 → 패널 좌표
            var h = cam.pixelHeight;
            var used = 0;
            var taken = new List<Rect>();
            _tagBody.Clear();
            // 고른 천체: 이름 · 거리 (먼저 자리를 잡아 다른 이름표가 덮지 않게)
            var selRect = UpdateSelectedLabel(g, k, h);
            if (selRect.HasValue)
                taken.Add(selRect.Value);
            var views = g.Views.Where(v => g.Labels && v.LabelVisible && v.Body != Selection.Body)
                .OrderByDescending(v => Priority(v)).ThenBy(v => v.Distance);
            foreach (var v in views)
            {
                var sp = cam.WorldToScreenPoint(v.CameraRelative);
                if (sp.z <= 0 || sp.x < -50 || sp.x > cam.pixelWidth + 50 || sp.y < -50 || sp.y > h + 50)
                    continue;
                var x = sp.x * k;
                var y = (h - sp.y) * k;
                var off = Mathf.Max(v.PixelRadius * k * 0.7f, 0) + 6;
                var rect = new Rect(x + off - 4, y - 9, v.Body.Name.Length * 13 + 14, 18);
                // 태양 · 행성은 겹쳐도 빼지 않고 아래로 비켜 쌓는다 (멀리서 수 · 금 · 지 · 화가 한 점에 모여도 다 보이게).
                // 나머지는 겹치면 생략.
                var always = v.Body.Kind is BodyKind.Star or BodyKind.Planet;
                var shifted = 0f;
                if (taken.Any(t => t.Overlaps(rect)))
                {
                    if (!always)
                        continue;
                    for (var n = 0; n < 16 && taken.Any(t => t.Overlaps(rect)); n++)
                    {
                        rect.y += 18;
                        shifted += 18;
                    }
                }
                taken.Add(rect);
                if (used >= _tagPool.Count)
                    _tagPool.Add(NewTag());
                var (tag, text) = _tagPool[used++];
                tag.style.display = DisplayStyle.Flex;
                // 점은 천체 쪽(DotsView)이 그린다. 이름표는 글자만, 세로 가운데를 천체 높이에 맞춘다 (USS translate -50%).
                tag.style.left = x + 8 + (v.PixelRadius > 4 ? off : 0);
                tag.style.top = y + shifted;
                text.text = v.Body.Name;
                tag.RemoveFromClassList("probe");
                tag.RemoveFromClassList("route-tag");
                tag.EnableInClassList("minor", v.Body.Kind != BodyKind.Planet && v.Body.Kind != BodyKind.Star);
                _tagBody[tag] = v.Body;
            }
            // 재현 중인 탐사선 이름 (멀리서 볼 때)
            if (g.Replay != null && g.Labels && !g.Rig.Cockpit && g.Rig.DistanceToShip > g.Replay.Probe.size * 60)
            {
                var sp = cam.WorldToScreenPoint((g.Replay.Position - g.Rig.Position).ToVector3());
                if (sp.z > 0)
                {
                    if (used >= _tagPool.Count)
                        _tagPool.Add(NewTag());
                    var (tag, text) = _tagPool[used++];
                    tag.style.display = DisplayStyle.Flex;
                    tag.style.left = sp.x * k + 10;
                    tag.style.top = (h - sp.y) * k;
                    text.text = g.Replay.Probe.name;
                    tag.RemoveFromClassList("minor");
                    tag.RemoveFromClassList("route-tag");
                    tag.AddToClassList("probe");
                }
            }
            // 길 위의 지점 (분사 · 스윙바이 · 도착)
            foreach (var (label, at, warn) in g.Plan.Marks)
            {
                var sp = cam.WorldToScreenPoint(at);
                if (sp.z <= 0 || sp.x < -50 || sp.x > cam.pixelWidth + 50 || sp.y < -50 || sp.y > h + 50)
                    continue;
                var rect = new Rect(sp.x * k + 8, (h - sp.y) * k - 9, label.Length * 9 + 14, 18);
                for (var n = 0; n < 16 && taken.Any(t => t.Overlaps(rect)); n++)
                    rect.y += 18;
                taken.Add(rect);
                if (used >= _tagPool.Count)
                    _tagPool.Add(NewTag());
                var (tag, text) = _tagPool[used++];
                tag.style.display = DisplayStyle.Flex;
                tag.style.left = rect.x + 2;
                tag.style.top = rect.y + 9;
                text.text = label;
                tag.RemoveFromClassList("minor");
                tag.EnableInClassList("probe", warn);
                tag.EnableInClassList("route-tag", !warn);
            }
            UpdateCross(g, k, h);
            for (var i = used; i < _tagPool.Count; i++)
                _tagPool[i].tag.style.display = DisplayStyle.None;
        }

        /// <summary>조종석 시점: 기수가 향하는 곳에 십자. 고개를 돌리면 십자가 그쪽으로 옮겨 가고, 시야를 벗어나면 안 보인다.</summary>
        private void UpdateCross(GameRoot g, float k, float h)
        {
            var sp = g.Rig.Cockpit ? g.Cam.WorldToScreenPoint(g.FocusRotation * Vector3.forward * 1000) : default;
            var show = sp.z > 0;
            _cross.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (!show)
                return;
            _cross.style.left = sp.x * k;
            _cross.style.top = (h - sp.y) * k;
        }

        /// <summary>고른 천체 옆 "이름 · 거리". 띄웠으면 그 자리(패널 좌표)를 돌려준다.</summary>
        private Rect? UpdateSelectedLabel(GameRoot g, float k, float h)
        {
            var cam = g.Cam;
            var sel = g.ViewOf(Selection.Body);
            Vector3? target = sel != null ? sel.CameraRelative : Selection.Belt != null ? (Selection.Belt.NearestPoint(g.FocusPosition) - g.Rig.Position).ToVector3() : null;
            _reticle.style.display = DisplayStyle.None; // 둥근 테두리는 그리지 않는다 (2026-12-01, 천체 위치와 어긋나 보여서). 이름 · 거리만.
            if (target.HasValue)
            {
                var sp = cam.WorldToScreenPoint(target.Value);
                if (sp.z > 0)
                {
                    var r = Mathf.Max((sel?.PixelRadius ?? 0) * k + 10, 14);
                    var left = sp.x * k + r * 0.75f + 6;
                    var top = (h - sp.y) * k - r * 0.75f - 18;
                    var dist = sel != null ? (sel.Body.Position - g.FocusPosition).Magnitude - sel.Body.Radius : (Selection.Belt.NearestPoint(g.FocusPosition) - g.FocusPosition).Magnitude;
                    _reticleLabel.style.display = DisplayStyle.Flex;
                    _reticleLabel.style.left = left;
                    _reticleLabel.style.top = top;
                    _reticleLabel.text = $"{Selection.Name}  ·  {Fmt.Distance(dist)}";
                    return new Rect(left - 4, top, _reticleLabel.text.Length * 10 + 12, 18);
                }
            }
            _reticleLabel.style.display = DisplayStyle.None;
            return null;
        }

        private (VisualElement, Label) NewTag()
        {
            var tag = Box(_labels, "tag");
            var text = Text(tag, "tag-text", "");
            tag.RegisterCallback<ClickEvent>(_ =>
            {
                if (_tagBody.TryGetValue(tag, out var b))
                    Selection.Select(b);
            });
            return (tag, text);
        }

        private static int Priority(BodyView v) => v.Body.Kind switch
        {
            BodyKind.Star => 5,
            BodyKind.Planet => 4,
            BodyKind.DwarfPlanet => 3,
            _ => v.Body.Radius > 500_000 ? 3 : v.Body.Radius > 100_000 ? 2 : 1,
        };
    }
}
