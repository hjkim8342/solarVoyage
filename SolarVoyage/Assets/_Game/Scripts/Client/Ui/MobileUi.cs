using System;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Flight;
using UnityEngine;
using UnityEngine.UIElements;
using static SolarVoyage.Client.Ui.UiRoot;

namespace SolarVoyage.Client.Ui
{
    /// <summary>
    /// 폰 화면 (11 문서): 왼쪽 위 시간과 시점 · 오른쪽 위 정지 · 목록 · 메뉴, 고른 천체와 이동 단추. 손으로 조종하는 단추는 없다 (사용자 결정 2026-12-18).
    /// 창(목록 · 궤도 계산)은 가로 화면이면 왼쪽, 세로 화면이면 아래쪽에 하나만 연다. 나머지 기능은 메뉴에 있다.
    /// </summary>
    public sealed class MobileUi
    {
        private readonly VisualElement _top, _moves, _approach, _orbit, _plan, _attack;
        private readonly Label _warp, _view;
        private Vector4 _insets;
        private float _insetsAt;

        public static readonly (string group, (string[] keys, string desc)[] rows)[] HelpLeft =
        {
            ("화면", new[]
            {
                (new[] { "끌기" }, "시점 돌리기"),
                (new[] { "두 손가락" }, "벌리면 가까이, 모으면 멀리 — 끝까지 모으면 태양계 전체"),
                (new[] { "누르기" }, "천체 고르기 · 빈 곳은 해제"),
                (new[] { "이름 카드" }, "누르면 자세한 정보 펴기 / 접기"),
            }),
            ("시간", new[]
            {
                (new[] { "− · +" }, "배속 내림 / 올림. 가운데를 누르면 실시간으로"),
            }),
        };

        public static readonly (string group, (string[] keys, string desc)[] rows)[] HelpRight =
        {
            ("이동", new[]
            {
                (new[] { "가기" }, "고른 천체로 날아가 따라간다"),
                (new[] { "선회" }, "고른 천체를 위성처럼 돈다"),
                (new[] { "궤도" }, "가는 길들을 계산해 비교하고, 고른 길로 자동 비행"),
                (new[] { "정지" }, "하던 이동을 멈추고 그 자리에 선다 (오른쪽 위)"),
            }),
        };

        /// <summary>메뉴에 더 넣는 것: 자주 쓰지 않아 화면에 단추를 두지 않은 기능.</summary>
        public static void AddMenu(Action<string, Action> item)
        {
            void Add(string text, Action act) => item(text, () =>
            {
                GameRoot.Instance.MenuOpen = false;
                act();
            });
            Add("궤도선 · 점", () => GameRoot.Instance.CmdToggleOverlay());
            Add("이름표", () => GameRoot.Instance.CmdToggleLabels());
            Add("추진 방식", () => GameRoot.Instance.CmdPropulsion());
            Add("중력 비행", () => GameRoot.Instance.CmdGravity());
            Add("실제 탐사선", () => GameRoot.Instance.CmdProbes());
            Add("UI 숨기기", () => GameRoot.Instance.UiHidden = true);
            Add("조작법", () => GameRoot.Instance.HelpOpen = true);
        }

        public MobileUi(VisualElement top, VisualElement card, VisualElement help, VisualElement menu)
        {
            _top = top;
            var g = GameRoot.Instance;

            // 왼쪽 위: 배속 · 시점
            var time = top.Q(null, "time");
            var warp = Box(time, "m-row");
            Button(warp, "−", () => GameRoot.Instance.Clock.WarpDown(), "m-small");
            _warp = Button(warp, "", () => GameRoot.Instance.Clock.WarpReset(), "m-warp");
            Button(warp, "+", () => GameRoot.Instance.Clock.WarpUp(), "m-small");
            var view = Box(time, "m-row");
            _view = Button(view, "", () => GameRoot.Instance.CmdChaseView(), "m-view");
            Button(view, "조종석", () => GameRoot.Instance.CmdCockpit(), "m-view");

            // 오른쪽 위: 목록 · 메뉴, 고른 천체 카드 (누르면 펴진다), 이동 단추
            var right = top.Q(null, "right-col");
            var head = Box(right, "m-row", "m-head", "m-top");
            head.SendToBack();
            Button(head, "정지", () => GameRoot.Instance.CmdStop(), "m-view");
            Button(head, "목록", () => GameRoot.Instance.CmdList(), "m-view");
            Button(head, "메뉴", () => GameRoot.Instance.MenuOpen = true, "m-view");
            Button(head, "×", () => GameRoot.Instance.UiHidden = false, "m-unhide"); // UI를 숨겼을 때만 보인다
            card.RegisterCallback<ClickEvent>(_ =>
            {
                card.ToggleInClassList("open");
                top.EnableInClassList("card-open", card.ClassListContains("open")); // 펴면 아래 단추 자리까지 쓴다
            });
            _moves = Box(right, "m-row", "m-head");
            _approach = Button(_moves, "가기", () => GameRoot.Instance.CmdApproach(), "m-view");
            _orbit = Button(_moves, "선회", () => GameRoot.Instance.CmdOrbit(), "m-view");
            _plan = Button(_moves, "궤도", () => GameRoot.Instance.CmdPlan(), "m-view");
            _attack = Button(_moves, "공격", () => GameRoot.Instance.CmdAttack(), "m-view");

            // 창 닫기 단추
            top.Query(null, "list").ForEach(p => Button(p, "닫기", () =>
            {
                var g = GameRoot.Instance;
                g.ListOpen = g.PlanOpen = g.AttackOpen = g.ProbesOpen = false;
            }, "m-close"));
            // 메뉴 바깥을 누르면 닫힌다. 창 · 메뉴는 단추보다 위에 둔다
            menu.RegisterCallback<ClickEvent>(e => { if (e.target == menu) GameRoot.Instance.MenuOpen = false; });
            top.Query(null, "list").ForEach(p => p.BringToFront());
            top.Q(null, "toasts").BringToFront();
            help.BringToFront();
            menu.BringToFront();
        }

        /// <summary>왼쪽에 더 비우는 너비 (CSS 픽셀).</summary>
        private const float LeftExtra = 14;

        /// <summary>단추 · 창은 가리지 않는 자리 안에 두고, 이름표 · 어두운 바탕 · 속도는 화면 전체를 기준으로 둔다.</summary>
        private void FitInsets()
        {
            if (Time.unscaledTime < _insetsAt)
                return;
            _insetsAt = Time.unscaledTime + 0.5f;
            var raw = Platform.Insets;
            raw.x += LeftExtra; // 아이폰: 알려 준 너비만으로는 왼쪽 단추가 둥근 모서리에 살짝 먹힌다
            var i = raw * UiScale.PerCss;
            if (i == _insets)
                return;
            _insets = i;
            void Set(VisualElement e, float sign)
            {
                e.style.left = i.x * sign;
                e.style.right = i.z * sign;
            }
            Set(_top, 1);
            _top.style.top = i.y;
            _top.style.bottom = i.w;
            foreach (var kind in new[] { "labels", "sheet-backdrop", "speed", "toasts" })
                _top.Query(null, kind).ForEach(e =>
                {
                    Set(e, -1);
                    if (kind is "speed" or "toasts")
                        return;
                    e.style.top = -i.y;
                    e.style.bottom = -i.w;
                });
        }

        private static Label Button(VisualElement parent, string text, Action act, string kind)
        {
            var b = Text(parent, "m-button " + kind, text);
            b.RegisterCallback<ClickEvent>(_ => act());
            return b;
        }

        public void Update(GameRoot g)
        {
            FitInsets();
            var portrait = _top.layout.height > _top.layout.width;
            _top.EnableInClassList("portrait", portrait);
            _top.EnableInClassList("landscape", !portrait);
            var replay = g.Replay != null;
            _top.EnableInClassList("panel-open", g.ListOpen || g.PlanOpen || g.AttackOpen || g.ProbesOpen);
            _top.EnableInClassList("replaying", replay);
            _warp.text = Fmt.Warp(g.Clock.Warp);
            _view.text = g.Rig.Cockpit ? "시점" : g.Rig.ModeName;
            var body = Selection.Body != null;
            var ship = g.Ship;
            _moves.style.display = !replay && (Selection.Has || ship.Autopilot == AutopilotMode.Route) ? DisplayStyle.Flex : DisplayStyle.None;
            _attack.style.display = body ? DisplayStyle.Flex : DisplayStyle.None;
            _attack.EnableInClassList("on", g.AttackOpen);
            _approach.style.display = Selection.Has ? DisplayStyle.Flex : DisplayStyle.None;
            _orbit.style.display = body ? DisplayStyle.Flex : DisplayStyle.None;
            var target = body ? ship.Target == Selection.Body : Selection.Belt != null && ship.TargetBelt == Selection.Belt;
            _approach.EnableInClassList("on", ship.Autopilot == AutopilotMode.Approach && target);
            _orbit.EnableInClassList("on", (ship.Orbiting || ship.Autopilot == AutopilotMode.Orbit) && target);
            _plan.EnableInClassList("on", g.PlanOpen || ship.Autopilot == AutopilotMode.Route);
        }
    }
}
