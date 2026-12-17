using System.Collections.Generic;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Flight;
using SolarVoyage.Core.Math;
using UnityEngine.UIElements;
using static SolarVoyage.Client.Ui.UiRoot;

namespace SolarVoyage.Client.Ui
{
    /// <summary>궤도 계산 창 (O, 왼쪽): 목표 · 출발일 · 길 비교 (속도 변화량이 적게 드는 것부터) · 고른 길의 자세한 값 · 출발. 궤도 비행 중에는 날아가는 길 하나와 지나온 · 다음 지점.</summary>
    public sealed class PlanUi
    {
        private readonly VisualElement _panel, _rows, _go, _today, _dateRow;
        private readonly Label _title, _sub, _date, _goText, _note;
        private readonly ScrollView _scroll;
        private readonly List<VisualElement> _steps = new();
        private object _shownRoutes, _shownChosen, _shownNext;
        private bool _shownBusy;

        public PlanUi(VisualElement top)
        {
            _panel = Box(top, "list", "glass", "plan-panel");
            _title = Text(_panel, "list-title light", "");
            _sub = Text(_panel, "list-sub caps", "궤도 계산");

            var date = _dateRow = Box(_panel, "plan-date");
            Text(date, "plan-key", "출발");
            Step(date, "−30일", -30);
            Step(date, "−1일", -1);
            _date = Text(date, "plan-date-text", "");
            Step(date, "+1일", 1);
            Step(date, "+30일", 30);
            _today = Text(date, "plan-step", "지금");
            _today.RegisterCallback<ClickEvent>(_ => GameRoot.Instance.Plan.ShiftDate(0));

            _scroll = new ScrollView(ScrollViewMode.Vertical);
            _scroll.AddToClassList("list-scroll");
            _panel.Add(_scroll);
            _rows = _scroll.contentContainer;
            _note = Text(_panel, "plan-note", "");
            _go = Box(_panel, "plan-go");
            _goText = Text(_go, "", "출발");
            _go.RegisterCallback<ClickEvent>(_ => GameRoot.Instance.Plan.Go());
        }

        private void Step(VisualElement parent, string text, double days)
        {
            var b = Text(parent, "plan-step", text);
            b.RegisterCallback<ClickEvent>(_ => GameRoot.Instance.Plan.ShiftDate(days));
            _steps.Add(b);
        }

        private static string Date(double t) => Fmt.Date(Units.J2000Jd + t / Units.Day);

        private static string Speed(double v) => $"{v / 1000:#,0.0} km/s";

        private static string Name(Route r) => r.Kind switch
        {
            RouteKind.Straight => "직선",
            RouteKind.Transfer => "고효율 궤도",
            RouteKind.MoonAssist => "달 스윙바이",
            _ => "행성 스윙바이",
        };

        private static string About(Route r)
        {
            if (r.Kind == RouteKind.Straight)
                return "엔진을 계속 켜고 곧게 (F와 같다)";
            if (r.Kind == RouteKind.Transfer)
                return "출발 · 도착 때만 분사하고 태양을 돌며 간다";
            var bodies = r.Points.FindAll(p => p.Flyby).ConvertAll(p => p.Body.Name);
            return bodies.Count == 1 ? $"{bodies[0]} 중력으로 방향과 속도를 바꿔 효율을 높인다" : $"{string.Join(" → ", bodies)} 중력으로 방향과 속도를 바꿔 효율을 높인다";
        }

        private void Build(FlightPlan plan)
        {
            _rows.Clear();
            if (plan.Routes == null)
            {
                Text(_rows, "plan-wait", plan.Busy ? "계산하는 중…" : Platform.Words("갈 천체를 고르세요 (클릭 또는 목록 M)"));
                return;
            }
            foreach (var route in plan.Routes)
            {
                var r = route;
                var card = Box(_rows, "route");
                card.EnableInClassList("on", r == plan.Chosen);
                card.EnableInClassList("off", !r.Possible && !r.Later);
                Text(card, "route-name", Name(r));
                if (r.Possible)
                {
                    Summary(card, r);
                    card.RegisterCallback<ClickEvent>(_ => plan.Choose(r));
                }
                else if (r.Later)
                    Later(card, r, plan);
                else
                    Text(card, "route-problem", Platform.Words(r.Problem));
                if (r == plan.Chosen)
                    Details(card, r);
                if (r.Possible && !double.IsNaN(r.BetterDate))
                {
                    var b = Text(card, "route-better", $"더 좋은 출발일  {Date(r.BetterDate)}  ·  {r.BetterDeltaV / 1000:0.00} km/s  ·  {Fmt.Duration(r.BetterDuration)}");
                    b.RegisterCallback<ClickEvent>(e =>
                    {
                        e.StopPropagation();
                        plan.Choose(r);
                        plan.SetDate(r.BetterDate, r.Better);
                    });
                }
            }
        }

        /// <summary>지금은 못 가는 길: 없다고 하는 대신 떠날 수 있는 가장 가까운 날을 보여 주고, 누르면 그 날로 맞춘다.</summary>
        private static void Later(VisualElement card, Route r, FlightPlan plan)
        {
            var wait = r.BetterDate - GameRoot.Instance.Clock.Seconds;
            var cols = Box(card, "route-cols");
            Column(cols, "가장 가까운 출발일", Date(r.BetterDate));
            Column(cols, "걸리는 시간", Fmt.Duration(r.BetterDuration));
            Column(cols, "속도 변화량", $"{r.BetterDeltaV / 1000:0.00} km/s");
            if (r.WaitAt != null)
            {
                Text(card, "route-problem", $"{Fmt.Duration(wait)} 뒤  ·  {r.WaitAt.Name}{Josa(r.WaitAt.Name)} 선회하며 기다리면 떠날 수 있습니다");
                return;
            }
            Text(card, "route-better", $"{Fmt.Duration(wait)} 뒤  ·  누르면 이 날짜로 맞춥니다");
            card.RegisterCallback<ClickEvent>(_ =>
            {
                plan.Choose(r);
                plan.SetDate(r.BetterDate, r.Better);
            });
        }

        private static string Josa(string name) => (name[^1] - '가') % 28 > 0 ? "을" : "를";

        private static void Column(VisualElement parent, string key, string value)
        {
            var c = Box(parent, "route-col");
            Text(c, "route-key", key);
            Text(c, "route-val", value);
        }

        /// <param name="next">날아가는 중이면 다음에 지날 지점: 지나온 곳은 흐리게, 다음은 밝게.</param>
        private static void Details(VisualElement card, Route r, RoutePoint next = null)
        {
            var d = Box(card, "route-details");
            Text(d, "route-about", Platform.Words(About(r)));
            void Row(string k, string v, string state = null)
            {
                var row = Box(d, "route-row");
                if (state != null) row.AddToClassList(state);
                Text(row, "route-row-key", k);
                Text(row, "route-row-val", v);
            }
            if (r.Kind == RouteKind.Straight)
            {
                Row("최고 속도", Speed(r.MaxSpeed));
                return;
            }
            Row("출발 속도", $"{Speed(r.DepartSpeed)}  ({r.Points[0].Body?.Name ?? "태양"} 기준)");
            Row("최고 속도", $"{Speed(r.MaxSpeed)}  (태양 기준)");
            var goal = r.Points[^1].Body.Name;
            Row("도착 속도", double.IsNaN(r.ArriveSpeedBefore) ? $"{Speed(r.ArriveSpeed)}  ({goal} 기준, 감속 전)"
                : $"{Route.Change(r.ArriveSpeedBefore, r.ArriveSpeed)}\n{goal} 기준, 스윙바이로 줄이기 전 → 후");
            foreach (var p in r.Points)
            {
                Row(Date(p.Time), p.Flyby
                    ? $"{p.Label}  ·  표면에서 {Fmt.Distance(p.Altitude)}" + (p.DeltaV > 5 ? $"  ·  분사 {p.DeltaV / 1000:0.00} km/s" : "") + $"\n{p.Body.Parent.Name} 기준  {Route.Change(p.SpeedBefore, p.SpeedAfter)}\n목적  ·  {r.Purpose(p)}"
                    : p == r.Points[^1] ? $"{p.Label}  ·  {p.DeltaV / 1000:0.00} km/s\n{goal} 기준  {Route.Change(r.ArriveSpeed, r.OrbitSpeed)}  ·  선회 속도로"
                    : $"{p.Label}  ·  {p.DeltaV / 1000:0.00} km/s",
                    next == null ? null : p == next ? "next" : p.Time < next.Time ? "past" : null);
            }
        }

        private static void Summary(VisualElement card, Route r)
        {
            var cols = Box(card, "route-cols");
            Column(cols, "걸리는 시간", Fmt.Duration(r.Duration));
            Column(cols, "속도 변화량", r.DeltaV < 1e5 ? $"{r.DeltaV / 1000:0.00} km/s" : Speed(r.DeltaV));
            Column(cols, "도착", Date(r.Arrive));
        }

        private static string MoonNote(Route r, Body target)
            => r is { Path: not null } && r.Path.Segments[^1].Center != target ? $"{target?.Parent?.Name}까지 간 뒤 {target?.Name}까지는 G로 갑니다" : "";

        /// <summary>궤도 비행 중: 날아가는 길 하나만.</summary>
        private void UpdateFlying(ShipFlight ship)
        {
            var r = ship.Route;
            _title.text = $"{r.Target.Name}까지";
            _sub.text = "궤도 비행 중";
            _note.text = Platform.Words(MoonNote(r, r.Target));
            _note.style.display = _note.text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            var next = ship.NextPoint;
            if (_shownRoutes == (object)r && _shownNext == (object)next)
                return;
            _shownRoutes = r;
            _shownNext = next;
            _rows.Clear();
            var card = Box(_rows, "route", "on");
            Text(card, "route-name", Name(r));
            Summary(card, r);
            Details(card, r, next);
        }

        public void Update(GameRoot g)
        {
            var plan = g.Plan;
            var open = g.PlanOpen && g.Replay == null;
            _panel.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
            if (!open)
                return;
            var flying = g.Ship.Autopilot == AutopilotMode.Route;
            _dateRow.style.display = _go.style.display = flying ? DisplayStyle.None : DisplayStyle.Flex;
            if (flying)
            {
                UpdateFlying(g.Ship);
                return;
            }
            _sub.text = "궤도 계산";
            _title.text = Selection.Body != null ? $"{Selection.Body.Name}까지" : "어디로 갈까요";
            _date.text = plan.Delay > 0 ? Date(plan.Depart) : "지금";
            foreach (var s in _steps)
                s.EnableInClassList("off", !plan.CanDelay);
            _today.EnableInClassList("off", plan.Delay <= 0);
            _note.text = Platform.Words(!plan.CanDelay ? "출발일은 선회(G) 중일 때 미룰 수 있습니다"
                : MoonNote(plan.Chosen, plan.Target));
            _note.style.display = _note.text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            var ready = plan.Chosen is { Possible: true };
            _go.EnableInClassList("off", !ready);
            _goText.text = ready && plan.Chosen.Kind != RouteKind.Straight && plan.Chosen.Depart - g.Clock.Seconds > 120
                ? $"이 길로 출발  ·  분사까지 {Fmt.Duration(plan.Chosen.Depart - g.Clock.Seconds)}" : "이 길로 출발";
            if (plan.Routes == (object)_shownRoutes && plan.Chosen == (object)_shownChosen && plan.Busy == _shownBusy && _rows.childCount > 0)
                return;
            _shownRoutes = plan.Routes;
            _shownChosen = plan.Chosen;
            _shownBusy = plan.Busy;
            Build(plan);
        }
    }
}
