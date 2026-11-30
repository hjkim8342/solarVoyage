using System.Collections.Generic;
using System.Linq;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Data.Tuning;
using SolarVoyage.Core.Flight;
using SolarVoyage.Core.Math;
using UnityEngine;

namespace SolarVoyage.Client.Ui
{
    /// <summary>
    /// 비행 화면 (06 문서 5번): 아래 가운데 버튼 줄 · 왼쪽 아래 비행 정보 · 위 가운데 시간 · 오른쪽 위 선택한 천체 ·
    /// 오른쪽 아래 자세. 목록(M) · 조작법(F1) · 메뉴(Esc) 창.
    /// </summary>
    public sealed class Hud : MonoBehaviour
    {
        private Vector2 _treeScroll;
        private readonly HashSet<Body> _expanded = new();

        private void OnGUI()
        {
            var g = GameRoot.Instance;
            if (g == null || !g.Ready)
                return;
            UiKit.BeginFrame();
            Labels.Draw(g, g.Overlay);
            TimePanel(g);
            Notices.Draw(UiLayout.Margin + UiLayout.TimePanelHeight + 10f);
            FlightPanel(g);
            TargetPanel(g);
            AttitudePanel(g);
            ButtonBar(g);
            if (g.TreeOpen) TreeWindow(g);
            if (g.HelpOpen) HelpWindow(g);
            if (g.MenuOpen) MenuWindow(g);
            UiKit.EndFrame();
        }

        // ── 위 가운데: 시간 ───────────────────────────────

        public static string WarpLabel(double w) => w switch
        {
            1 => "1배",
            60 => "1초 = 1분",
            3600 => "1초 = 1시간",
            86400 => "1초 = 1일",
            525600 => "1분 = 1년",
            _ => $"{w:#,0}배",
        };

        private static void TimePanel(GameRoot g)
        {
            var r = new Rect((Screen.width - UiLayout.TimePanelWidth) / 2f, UiLayout.Margin, UiLayout.TimePanelWidth, UiLayout.TimePanelHeight);
            UiKit.Panel(r);
            var c = g.Clock;
            UiKit.Bold(new Rect(r.x + 14, r.y + 6, r.width - 28, 24), c.Format(), null, TextAnchor.MiddleLeft);
            var real = c.IsRealPosition;
            UiKit.Small(new Rect(r.x + 14, r.y + 30, 200, 20), real ? "● 실제 위치" : "● 추정 위치", real ? UiKit.Good : UiKit.Warn);
            var warp = WarpLabel(c.Warp);
            var capped = c.EffectiveWarp < c.Warp;
            UiKit.Bold(new Rect(r.x + 14, r.y + 6, r.width - 28, 24), "배속 " + warp, capped ? UiKit.Warn : UiKit.Accent, TextAnchor.MiddleRight);
            UiKit.Small(new Rect(r.x + 14, r.y + 30, r.width - 28, 20),
                capped ? $"자동으로 {WarpLabel(System.Math.Round(c.EffectiveWarp))}로 낮춤" : ",  .  배속   /  1배", UiKit.Dim, TextAnchor.MiddleRight);
            UiKit.Tip(r, "시간", ", .  /", "게임 날짜와 배속. 배속은 7단계 (1배 ~ 현실 1분 = 게임 1년).\n" +
                "자동 이동 중에는 도착까지 최소 3초 걸리게, 선회 중에는 최대 1초 = 1시간으로 저절로 낮춘다.\n" +
                "실제 위치: JPL 근사 궤도 요소가 맞는 기간 (기원전 3000 ~ 서기 3000년). 그 밖은 추정.");
        }

        // ── 왼쪽 아래: 비행 정보 ──────────────────────────

        public static string FormatSpeed(double v)
        {
            var a = System.Math.Abs(v);
            if (a >= 0.001 * Units.C) return $"{a / 1000:#,0} km/s  (광속의 {a / Units.C * 100:0.#}%)";
            if (a >= 1000) return $"{a / 1000:#,0.0} km/s";
            return $"{a:0} m/s";
        }

        private static void FlightPanel(GameRoot g)
        {
            var s = g.Ship;
            var r = new Rect(UiLayout.Margin, Screen.height - UiLayout.Margin - UiLayout.FlightPanelHeight - UiLayout.ButtonHeight - 10f,
                UiLayout.FlightPanelWidth, UiLayout.FlightPanelHeight);
            UiKit.Panel(r);
            var x = r.x + 14;
            var w = r.width - 28;
            var y = r.y + 8;
            UiKit.Small(new Rect(x, y, w, 18), "속도" + (s.Frame != null ? $" ({s.Frame.Name} 기준)" : " (태양계 기준)"), UiKit.Dim);
            y += 18;
            UiKit.Big(new Rect(x, y, w, 28), FormatSpeed(s.Speed));
            y += 30;
            // 속도 막대: 로그 눈금 (1 m/s ~ 광속)
            var frac = (float)(System.Math.Log10(System.Math.Max(System.Math.Abs(s.Speed), 1)) / System.Math.Log10(FlightTuning.MaxSpeed));
            UiKit.Bar(new Rect(x, y, w, 6), frac, s.Boosting ? UiKit.Warn : UiKit.Accent);
            y += 12;
            UiKit.Small(new Rect(x, y, 70, 18), "스로틀", UiKit.Dim);
            UiKit.Bar(new Rect(x + 60, y + 6, w - 120, 6), s.Throttle, s.Throttle < 0 ? UiKit.Warn : UiKit.Good, true);
            UiKit.Small(new Rect(x + w - 56, y, 56, 18), $"{s.Throttle * 100:0}%", UiKit.Text, TextAnchor.MiddleRight);
            y += 20;
            string mode;
            Color modeColor = UiKit.Text;
            if (s.Boosting) { mode = "부스트 — 광속의 99%까지"; modeColor = UiKit.Warn; }
            else if (s.FastStopping) { mode = "정지 중"; }
            else if (s.HoldSpeed > 0) { mode = "속도 유지 (부스트)"; modeColor = UiKit.Accent; }
            else mode = "스로틀 (3g, 최고 192 km/s)";
            UiKit.Small(new Rect(x, y, w, 18), mode, modeColor);
            y += 20;
            string state;
            if (s.Orbiting) state = $"선회: {s.Target.Name} — 반지름 {ShipFlight.FormatDistance(s.OrbitRadius)}, 한 바퀴 {ShipFlight.FormatDuration(s.OrbitPeriod)}";
            else if (s.Autopilot == AutopilotMode.Orbit) state = $"선회하러 가는 중: {s.Target.Name} — {ShipFlight.FormatDistance(s.RemainingDistance)}";
            else if (s.Autopilot == AutopilotMode.Approach) state = $"자동 이동: {(s.Target != null ? s.Target.Name : s.TargetBelt?.Name)} — {ShipFlight.FormatDistance(s.RemainingDistance)}, 약 {ShipFlight.FormatDuration(s.EtaSeconds)}";
            else if (s.FollowBody != null) state = $"따라가는 중: {s.FollowBody.Name}";
            else state = "자유 비행";
            UiKit.Small(new Rect(x, y, w, 36), state, UiKit.Accent);
            y += 36;
            var au = s.Position.Magnitude / Units.AU;
            UiKit.Small(new Rect(x, y, w, 18), $"태양에서 {au:0.000} AU   ·   빛으로 {ShipFlight.FormatDuration(s.Position.Magnitude / Units.C)}", UiKit.Dim);
        }

        // ── 오른쪽 위: 선택한 천체 ────────────────────────

        private static void TargetPanel(GameRoot g)
        {
            if (!Selection.Has)
                return;
            var ship = g.Ship;
            var lines = new List<(string, Color)>();
            string title, sub;
            double dist;
            if (Selection.Body != null)
            {
                var b = Selection.Body;
                title = b.Name;
                sub = KindName(b) + (b.English != b.Name ? $" · {b.English}" : "");
                dist = (b.Position - ship.Position).Magnitude - b.Radius;
                lines.Add(($"반지름 {b.Radius / 1000:#,0.#} km" + (b.SizeEstimated ? " (추정)" : ""), UiKit.Text));
                if (b.Parent != null && b.Kind == BodyKind.Moon)
                    lines.Add(($"{b.Parent.Name} 둘레 {ShipFlight.FormatDistance(b.Orbit.SemiMajorAxis)}, 공전 {ShipFlight.FormatDuration(b.Orbit.Period)}", UiKit.Dim));
                else if (b.Parent != null)
                    lines.Add(($"태양에서 평균 {b.Orbit.SemiMajorAxis / Units.AU:0.###} AU, 공전 {ShipFlight.FormatDuration(b.Orbit.Period)}", UiKit.Dim));
                if (b.Rotation.Period != 0)
                    lines.Add(($"자전 {ShipFlight.FormatDuration(System.Math.Abs(b.Rotation.Period))}" + (b.Rotation.Period < 0 ? " (역방향)" : ""), UiKit.Dim));
                lines.Add(("관측: " + b.Grade, UiKit.Dim));
                var moons = b.Children.Count(c => c.Kind == BodyKind.Moon);
                if (moons > 0)
                    lines.Add(($"위성 {moons}개", UiKit.Dim));
                lines.Add(($"선회 반지름 {ShipFlight.FormatDistance(ShipFlight.ChooseOrbitRadius(b))}, 한 바퀴 {ShipFlight.FormatDuration(Kepler.CircularPeriod(b.Gm, ShipFlight.ChooseOrbitRadius(b)))}", UiKit.Dim));
            }
            else
            {
                var belt = Selection.Belt;
                title = belt.Name;
                sub = $"소행성 지대 · 태양에서 {belt.InnerRadius / Units.AU:0.#} ~ {belt.OuterRadius / Units.AU:0.#} AU";
                dist = (belt.NearestPoint(ship.Position) - ship.Position).Magnitude;
                lines.Add(("이 지대에 있는 주요 천체 (지금 거리):", UiKit.Dim));
                foreach (var n in belt.Notable.OrderBy(n => (n.Position - ship.Position).Magnitude).Take(10))
                    lines.Add(($"  {n.Name} — {ShipFlight.FormatDistance((n.Position - ship.Position).Magnitude)}", UiKit.Text));
                lines.Add(("지대 안에 들어가 이름표를 보고 찾아간다", UiKit.Dim));
            }
            var w = UiLayout.TargetPanelWidth;
            var h = 100f + lines.Count * 20f;
            var r = new Rect(Screen.width - UiLayout.Margin - w, UiLayout.Margin, w, h);
            UiKit.Panel(r);
            var x = r.x + 14;
            var y = r.y + 8;
            UiKit.Title(new Rect(x, y, w - 28, 24), title, UiKit.Accent);
            y += 24;
            UiKit.Small(new Rect(x, y, w - 28, 18), sub, UiKit.Dim);
            y += 20;
            UiKit.Big(new Rect(x, y, w - 28, 28), ShipFlight.FormatDistance(System.Math.Max(dist, 0)));
            UiKit.Small(new Rect(x, y + 4, w - 28, 24), $"최고 속도로 {ShipFlight.FormatDuration(ShipFlight.TripTime(System.Math.Max(dist, 0), FlightTuning.BoostAccel))}", UiKit.Dim, TextAnchor.MiddleRight);
            y += 34;
            foreach (var (text, color) in lines)
            {
                UiKit.Small(new Rect(x, y, w - 28, 20), text, color);
                y += 20;
            }
        }

        public static string KindName(Body b) => b.Kind switch
        {
            BodyKind.Star => "항성",
            BodyKind.Planet => "행성",
            BodyKind.Moon => $"{b.Parent.Name}의 위성",
            BodyKind.DwarfPlanet => "왜행성",
            BodyKind.TransNeptunian => "해왕성 바깥 천체",
            _ => "소행성",
        };

        // ── 오른쪽 아래: 자세 ─────────────────────────────

        private static void AttitudePanel(GameRoot g)
        {
            var r = new Rect(Screen.width - UiLayout.Margin - UiLayout.AttitudePanelWidth,
                Screen.height - UiLayout.Margin - UiLayout.AttitudePanelHeight - UiLayout.ButtonHeight - 10f,
                UiLayout.AttitudePanelWidth, UiLayout.AttitudePanelHeight);
            UiKit.Panel(r);
            var f = g.Ship.Rotation * Vector3.forward;
            var heading = Mathf.Repeat(Mathf.Atan2(f.z, f.x) * Mathf.Rad2Deg, 360f); // 황경
            var pitch = Mathf.Asin(Mathf.Clamp(f.y, -1, 1)) * Mathf.Rad2Deg;
            var up = g.Ship.Rotation * Vector3.up;
            var flatRight = Vector3.Cross(Vector3.up, f);
            var roll = flatRight.sqrMagnitude > 1e-6 ? Vector3.SignedAngle(Vector3.Cross(f, flatRight.normalized), up, f) : 0;
            var cw = r.width / 3f;
            string[] names = { "방위 (황경)", "기수", "롤" };
            string[] vals = { $"{heading:0}°", $"{pitch:+0;-0;0}°", $"{roll:+0;-0;0}°" };
            for (var i = 0; i < 3; i++)
            {
                UiKit.Small(new Rect(r.x + cw * i, r.y + 6, cw, 18), names[i], UiKit.Dim, TextAnchor.MiddleCenter);
                UiKit.Big(new Rect(r.x + cw * i, r.y + 24, cw, 30), vals[i], null, TextAnchor.MiddleCenter);
            }
            UiKit.Tip(r, "자세", "R", "기준은 황도면 (지구 공전면). R을 누르고 있으면 수평을 맞춘다.");
        }

        // ── 아래 가운데: 버튼 줄 ──────────────────────────

        private static void ButtonBar(GameRoot g)
        {
            var s = g.Ship;
            var cmdKey = Application.platform is RuntimePlatform.OSXEditor or RuntimePlatform.OSXPlayer ? "⌘V" : "Ctrl+V";
            var hasBody = Selection.Body != null;
            var hl = Time.unscaledTime < g.ArrivalHighlightUntil;
            var buttons = new (string label, string key, bool on, bool enabled, string tip, System.Action act, bool highlight)[]
            {
                ("접근", "F", s.Autopilot == AutopilotMode.Approach, Selection.Has || s.Autopilot == AutopilotMode.Approach,
                    "고른 천체로 날아가 반지름 3배 거리에서 멈춘다. 소행성 지대면 가장 가까운 지점으로. 다시 누르거나 조종 키를 누르면 해제.", g.CmdApproach, false),
                ("선회", "G", s.Autopilot == AutopilotMode.Orbit, hasBody || s.Autopilot == AutopilotMode.Orbit,
                    "고른 천체 둘레를 위성처럼 돈다 (반지름 3배, 실제 중력대로의 속도). 멀면 먼저 날아간다.", g.CmdOrbit, hl),
                ("따라가기", "T", s.FollowBody != null, hasBody || s.FollowBody != null,
                    "고른 천체 기준 좌표에 붙어 같이 움직인다. 끄면 그 자리에 남는다. 자동으로 켜지지 않는다.", g.CmdFollow, hl),
                ("고정 시점", "V", g.Rig.ChaseView, true, "켜면 카메라가 우주선 뒤에 붙어 따라간다. 끄면 자유 시점 (드래그로 회전).", g.CmdChaseView, false),
                ("오버레이", cmdKey, g.Overlay, true, "궤도선 · 이름표 · 진행 방향 선을 켜고 끈다.", () => g.Overlay = !g.Overlay, false),
                ("목록", "M", g.TreeOpen, true, "천체 목록 (태양 → 행성 · 소행성 지대 → 위성).", () => g.TreeOpen = !g.TreeOpen, false),
                ("조작법", "F1", g.HelpOpen, true, "키 목록.", () => g.HelpOpen = !g.HelpOpen, false),
                ("메뉴", "Esc", g.MenuOpen, true, "메뉴.", () => g.MenuOpen = !g.MenuOpen, false),
            };
            var total = buttons.Length * UiLayout.ButtonWidth + (buttons.Length - 1) * UiLayout.ButtonGap;
            var x = (Screen.width - total) / 2f;
            var y = Screen.height - UiLayout.Margin - UiLayout.ButtonHeight;
            foreach (var b in buttons)
            {
                if (UiKit.Toggle(new Rect(x, y, UiLayout.ButtonWidth, UiLayout.ButtonHeight), b.label, b.key, b.on, b.enabled, b.label, b.tip, b.highlight))
                    b.act();
                x += UiLayout.ButtonWidth + UiLayout.ButtonGap;
            }
            UiKit.Small(new Rect(UiLayout.Margin, Screen.height - 22, 200, 18), $"{g.Fps:0} fps", new Color(1, 1, 1, 0.3f));
        }

        // ── 목록 (M): 1단 태양 · 2단 행성과 소행성 지대 · 3단 위성 ───────

        private void TreeWindow(GameRoot g)
        {
            var r = new Rect(UiLayout.Margin, UiLayout.Margin, UiLayout.TreeWidth, Mathf.Min(UiLayout.TreeHeight, Screen.height - 300));
            UiKit.Panel(r);
            UiKit.Title(new Rect(r.x + 14, r.y + 8, r.width - 28, 24), "천체 목록", UiKit.Accent);
            UiKit.Small(new Rect(r.x + 14, r.y + 8, r.width - 28, 24), "M 닫기", UiKit.Dim, TextAnchor.MiddleRight);

            var rows = new List<(int depth, Body body, BeltRegion belt)> { (0, g.System.Sun, null) };
            foreach (var item in g.System.SecondLevel())
            {
                if (item is Body p)
                {
                    rows.Add((1, p, null));
                    if (_expanded.Contains(p))
                        foreach (var m in SolarSystem.MoonsOf(p))
                            rows.Add((2, m, null));
                }
                else if (item is BeltRegion belt)
                {
                    rows.Add((1, null, belt));
                }
            }

            var view = new Rect(r.x + 6, r.y + 40, r.width - 12, r.height - 48);
            var content = new Rect(0, 0, view.width - 16, rows.Count * UiLayout.TreeRowHeight);
            _treeScroll = GUI.BeginScrollView(view, _treeScroll, content);
            var first = Mathf.Max(0, (int)(_treeScroll.y / UiLayout.TreeRowHeight) - 1);
            var last = Mathf.Min(rows.Count, first + (int)(view.height / UiLayout.TreeRowHeight) + 3);
            for (var i = first; i < last; i++)
                TreeRow(g, rows[i], new Rect(0, i * UiLayout.TreeRowHeight, content.width, UiLayout.TreeRowHeight - 2));
            GUI.EndScrollView();
        }

        private void TreeRow(GameRoot g, (int depth, Body body, BeltRegion belt) row, Rect r)
        {
            var sel = (row.body != null && row.body == Selection.Body) || (row.belt != null && row.belt == Selection.Belt);
            var e = Event.current;
            if (e.type == EventType.Repaint && (sel || r.Contains(e.mousePosition)))
                UiKit.Round(r, sel ? new Color(0.2f, 0.4f, 0.6f, 0.55f) : new Color(1, 1, 1, 0.05f), 0, 4);
            var x = r.x + 6 + row.depth * 18;
            if (row.body != null && row.depth == 1 && row.body.Children.Any(c => c.Kind == BodyKind.Moon))
            {
                var open = _expanded.Contains(row.body);
                if (UiKit.SmallButton(new Rect(x, r.y + 3, 18, r.height - 6), open ? "▾" : "▸"))
                {
                    if (open) _expanded.Remove(row.body);
                    else _expanded.Add(row.body);
                }
            }
            x += 22;
            var name = row.body != null ? row.body.Name : "░ " + row.belt.Name;
            if (row.body != null && row.depth == 0) name = "☀ " + name;
            var count = row.body != null && row.depth == 1 ? row.body.Children.Count(c => c.Kind == BodyKind.Moon) : 0;
            if (count > 0) name += $"  ({count})";
            UiKit.Label(new Rect(x, r.y, r.width - x - 110, r.height), name, sel ? UiKit.Accent : row.depth == 2 ? UiKit.Dim : UiKit.Text);
            // 가기 · 선회
            var bx = r.xMax - 104;
            if (UiKit.SmallButton(new Rect(bx, r.y + 2, 48, r.height - 4), "가기"))
            {
                SelectRow(row);
                g.Ship.CancelAutopilot();
                g.CmdApproach();
            }
            if (row.body != null && UiKit.SmallButton(new Rect(bx + 52, r.y + 2, 48, r.height - 4), "선회"))
            {
                SelectRow(row);
                g.Ship.CancelAutopilot();
                g.CmdOrbit();
            }
            if (e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition))
            {
                SelectRow(row);
                e.Use();
            }
        }

        private static void SelectRow((int depth, Body body, BeltRegion belt) row)
        {
            if (row.body != null) Selection.Select(row.body);
            else Selection.Select(row.belt);
        }

        // ── 조작법 (F1) ───────────────────────────────────

        private static readonly (string key, string desc)[] HelpRows =
        {
            ("M", "천체 목록 — 줄을 누르면 선택, 가기 · 선회"),
            ("F", "선택한 천체로 자동 이동 (반지름 3배에서 멈춤)"),
            ("G", "선택한 천체를 위성처럼 선회"),
            ("T", "천체 따라가기 켜기/끄기"),
            ("W / S", "기수 위 / 아래"),
            ("A / D", "왼쪽 / 오른쪽 방향 전환"),
            ("Z / C", "좌 / 우 롤"),
            ("Q / E", "스로틀 올림 / 내림 (지금 기술 수준: 3g, 최고 192 km/s)"),
            ("Shift", "부스트: 누르는 동안 10초 안에 광속의 99%까지, 떼면 그 속도 유지"),
            ("X", "정지: 10초 안에 멈춤"),
            ("R", "수평 맞추기 (황도면)"),
            ("Space / Ctrl", "위 / 아래 평행 이동"),
            ("마우스 클릭", "천체 선택 (이름표를 눌러도 됨), 빈 곳 = 해제"),
            ("마우스 드래그", "시점 회전 (자유 시점)"),
            ("휠", "카메라 거리 — 멀리 빼면 태양계 전체"),
            ("V", "고정 시점 / 자유 시점"),
            ("⌘V (Ctrl+V)", "오버레이 (궤도선 · 이름표 · 진행 방향)"),
            (",  .", "배속 내림 / 올림 (1배 ~ 1분 = 1년)"),
            ("/", "배속 1배로"),
            ("F1 / Esc", "조작법 / 메뉴"),
        };

        private static void HelpWindow(GameRoot g)
        {
            var r = new Rect((Screen.width - UiLayout.HelpWidth) / 2f, (Screen.height - UiLayout.HelpHeight) / 2f, UiLayout.HelpWidth, UiLayout.HelpHeight);
            UiKit.Panel(r);
            UiKit.Title(new Rect(r.x + 16, r.y + 10, r.width - 32, 24), "조작법", UiKit.Accent);
            UiKit.Small(new Rect(r.x + 16, r.y + 10, r.width - 32, 24), "F1 닫기", UiKit.Dim, TextAnchor.MiddleRight);
            var y = r.y + 44;
            foreach (var (key, desc) in HelpRows)
            {
                UiKit.Bold(new Rect(r.x + 16, y, 130, 26), key, UiKit.Accent);
                UiKit.Label(new Rect(r.x + 150, y, r.width - 166, 26), desc);
                y += 27;
            }
        }

        // ── 메뉴 (Esc) ────────────────────────────────────

        private static void MenuWindow(GameRoot g)
        {
            var r = new Rect((Screen.width - UiLayout.MenuWidth) / 2f, (Screen.height - UiLayout.MenuHeight) / 2f, UiLayout.MenuWidth, UiLayout.MenuHeight);
            UiKit.Panel(r);
            UiKit.Title(new Rect(r.x, r.y + 12, r.width, 26), "solarVoyage", UiKit.Accent, TextAnchor.MiddleCenter);
            var bw = r.width - 60;
            if (UiKit.Toggle(new Rect(r.x + 30, r.y + 52, bw, 44), "계속", "", false, true, "계속", ""))
                g.MenuOpen = false;
            if (UiKit.Toggle(new Rect(r.x + 30, r.y + 104, bw, 44), "시점 초기화", "", false, true, "시점 초기화", "카메라 거리와 방향을 처음으로."))
            {
                g.Rig.Zoom = 1f;
                g.Rig.Reset(g.Ship.Rotation);
                g.MenuOpen = false;
            }
            if (UiKit.Toggle(new Rect(r.x + 30, r.y + 156, bw, 44), "끝내기", "", false, true, "끝내기", ""))
            {
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            }
        }
    }
}
