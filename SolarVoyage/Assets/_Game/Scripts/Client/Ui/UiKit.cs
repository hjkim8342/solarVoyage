using System.Collections.Generic;
using UnityEngine;

namespace SolarVoyage.Client.Ui
{
    /// <summary>
    /// 비행 화면(HUD) 그리기 도구 (IMGUI, spaceGame과 같은 모양): 둥근 패널 · 막대 · 켜고 끄는 버튼 · 마우스 오버 설명.
    /// 버튼 · 패널 위에서는 클릭 · 드래그가 우주(선택 · 시점 회전)로 넘어가지 않는다.
    /// </summary>
    public static class UiKit
    {
        public static readonly Color PanelColor = new(0.03f, 0.06f, 0.1f, 0.8f);
        public static readonly Color EdgeColor = new(0.35f, 0.6f, 0.9f, 0.35f);
        public static readonly Color Accent = new(0.35f, 0.78f, 1f);
        public static readonly Color Text = new(0.86f, 0.93f, 1f);
        public static readonly Color Dim = new(0.55f, 0.65f, 0.75f);
        public static readonly Color Good = new(0.45f, 0.9f, 0.55f);
        public static readonly Color Warn = new(1f, 0.7f, 0.35f);
        public static readonly Color Bad = new(1f, 0.42f, 0.38f);

        private static readonly List<Rect> Blocks = new(), Building = new();
        private static string _tipTitle, _tipKey, _tipBody;
        private static GUIStyle _label, _bold, _small, _key, _button, _tipTitleStyle, _tipBodyStyle, _big, _title;

        public static void BeginFrame()
        {
            EnsureStyles();
            Building.Clear();
            if (Event.current.type == EventType.Layout)
                _tipTitle = null;
        }

        public static void EndFrame()
        {
            if (Event.current.type != EventType.Repaint)
                return;
            DrawTooltip();
            Blocks.Clear();
            Blocks.AddRange(Building);
        }

        /// <summary>화면 좌표(왼쪽 아래 원점)가 HUD 위인지.</summary>
        public static bool BlocksPointer(Vector2 screen)
        {
            var gui = new Vector2(screen.x, Screen.height - screen.y);
            foreach (var r in Blocks)
                if (r.Contains(gui))
                    return true;
            return false;
        }

        public static void Block(Rect r) => Building.Add(r);

        public static void Panel(Rect r, float alpha = 1f, bool block = true)
        {
            if (block)
                Block(r);
            if (Event.current.type != EventType.Repaint)
                return;
            var fill = PanelColor;
            fill.a *= alpha;
            Round(r, fill, 0f, 8f);
            Round(r, EdgeColor, 1f, 8f);
        }

        public static void Round(Rect r, Color color, float border, float radius)
            => GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, color, border, radius);

        public static void Bar(Rect r, float value, Color fill, bool centered = false)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            Round(r, new Color(1f, 1f, 1f, 0.08f), 0f, r.height / 2f);
            if (centered)
            {
                var mid = r.x + r.width / 2f;
                var w = Mathf.Clamp(value, -1f, 1f) * r.width / 2f;
                var fr = w >= 0f ? new Rect(mid, r.y, w, r.height) : new Rect(mid + w, r.y, -w, r.height);
                if (fr.width > 0.5f)
                    Round(fr, fill, 0f, r.height / 2f);
                GUI.DrawTexture(new Rect(mid - 0.5f, r.y - 2f, 1f, r.height + 4f), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, Dim, 0f, 0f);
            }
            else
            {
                var w = Mathf.Clamp01(value) * r.width;
                if (w > 0.5f)
                    Round(new Rect(r.x, r.y, Mathf.Max(w, r.height), r.height), fill, 0f, r.height / 2f);
            }
        }

        public static void Label(Rect r, string text, Color? color = null, TextAnchor align = TextAnchor.MiddleLeft) => Draw(r, text, _label, color, align);
        public static void Bold(Rect r, string text, Color? color = null, TextAnchor align = TextAnchor.MiddleLeft) => Draw(r, text, _bold, color, align);
        public static void Small(Rect r, string text, Color? color = null, TextAnchor align = TextAnchor.MiddleLeft) => Draw(r, text, _small, color, align);
        public static void Big(Rect r, string text, Color? color = null, TextAnchor align = TextAnchor.MiddleLeft) => Draw(r, text, _big, color, align);
        public static void Title(Rect r, string text, Color? color = null, TextAnchor align = TextAnchor.MiddleLeft) => Draw(r, text, _title, color, align);

        public static Vector2 SmallSize(string text) => _small.CalcSize(new GUIContent(text));
        public static float SmallHeight(string text, float width) => _small.CalcHeight(new GUIContent(text), width);

        private static void Draw(Rect r, string text, GUIStyle style, Color? color, TextAnchor align)
        {
            style.alignment = align;
            style.normal.textColor = color ?? Text;
            GUI.Label(r, text, style);
        }

        /// <summary>켜고 끄는(또는 누르는) 버튼. 누르면 true.</summary>
        public static bool Toggle(Rect r, string label, string key, bool on, bool enabled, string tipTitle, string tipBody, bool highlight = false)
        {
            Block(r);
            var e = Event.current;
            var hover = r.Contains(e.mousePosition);
            if (hover)
            {
                _tipTitle = tipTitle;
                _tipKey = key;
                _tipBody = tipBody + (enabled ? "" : "\n(지금은 쓸 수 없음)");
            }

            if (e.type == EventType.Repaint)
            {
                var bg = on ? new Color(Accent.r * 0.35f, Accent.g * 0.35f, Accent.b * 0.45f, 0.92f) : PanelColor;
                if (highlight && !on)
                    bg = Color.Lerp(bg, new Color(0.25f, 0.5f, 0.3f, 0.95f), 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 6f));
                if (hover && enabled)
                    bg = Color.Lerp(bg, new Color(0.2f, 0.32f, 0.45f, 0.95f), 0.5f);
                Round(r, bg, 0f, 8f);
                Round(r, on ? Accent : highlight ? Good : hover ? new Color(0.5f, 0.75f, 1f, 0.7f) : EdgeColor, on || highlight ? 1.5f : 1f, 8f);
                var lamp = new Rect(r.x + 14f, r.yMax - 6f, r.width - 28f, 3f);
                Round(lamp, on ? Accent : new Color(1f, 1f, 1f, 0.1f), 0f, 1.5f);

                var textColor = !enabled ? new Color(Dim.r, Dim.g, Dim.b, 0.55f) : on ? Color.white : Text;
                _button.normal.textColor = textColor;
                _button.fontSize = r.width < 72f ? UiFonts.NarrowButton : UiFonts.Normal;
                var hasKey = !string.IsNullOrEmpty(key);
                GUI.Label(new Rect(r.x + 2f, r.y + (hasKey ? 16f : 0f), r.width - 4f, r.height - (hasKey ? 24f : 4f)), label, _button);
                if (hasKey)
                {
                    var size = _key.CalcSize(new GUIContent(key));
                    var kb = new Rect(r.x + (r.width - size.x - 8f) / 2f, r.y + 4f, size.x + 8f, 14f);
                    Round(kb, new Color(1f, 1f, 1f, enabled ? 0.12f : 0.05f), 0f, 3f);
                    _key.normal.textColor = enabled ? Dim : new Color(Dim.r, Dim.g, Dim.b, 0.5f);
                    GUI.Label(kb, key, _key);
                }
            }

            if (enabled && e.type == EventType.MouseDown && e.button == 0 && hover)
            {
                e.Use();
                return true;
            }
            return false;
        }

        /// <summary>작은 글자 버튼 (목록 줄 안).</summary>
        public static bool SmallButton(Rect r, string label, bool enabled = true)
        {
            Block(r);
            var e = Event.current;
            var hover = r.Contains(e.mousePosition);
            if (e.type == EventType.Repaint)
            {
                Round(r, hover && enabled ? new Color(0.25f, 0.45f, 0.65f, 0.95f) : new Color(1f, 1f, 1f, enabled ? 0.1f : 0.04f), 0f, 4f);
                _key.normal.textColor = enabled ? Text : Dim;
                _key.fontSize = UiFonts.Small;
                GUI.Label(r, label, _key);
                _key.fontSize = UiFonts.Badge;
            }
            if (enabled && hover && e.type == EventType.MouseDown && e.button == 0)
            {
                e.Use();
                return true;
            }
            return false;
        }

        public static void Tip(Rect r, string title, string key, string body)
        {
            if (r.Contains(Event.current.mousePosition))
            {
                _tipTitle = title;
                _tipKey = key;
                _tipBody = body;
            }
        }

        private static void DrawTooltip()
        {
            if (string.IsNullOrEmpty(_tipTitle))
                return;
            var m = Event.current.mousePosition;
            var title = _tipTitle + (string.IsNullOrEmpty(_tipKey) ? "" : $"   [{_tipKey}]");
            const float w = UiLayout.TooltipWidth;
            var bodyH = string.IsNullOrEmpty(_tipBody) ? 0f : _tipBodyStyle.CalcHeight(new GUIContent(_tipBody), w - 20f);
            var h = 30f + bodyH + 8f;
            var r = new Rect(m.x + 16f, m.y - h - 8f, w, h);
            if (r.xMax > Screen.width - 4f)
                r.x = Screen.width - 4f - w;
            if (r.y < 4f)
                r.y = m.y + 20f;
            Round(r, new Color(0.02f, 0.04f, 0.07f, 0.96f), 0f, 6f);
            Round(r, Accent, 1f, 6f);
            GUI.Label(new Rect(r.x + 10f, r.y + 6f, w - 20f, 22f), title, _tipTitleStyle);
            if (bodyH > 0f)
                GUI.Label(new Rect(r.x + 10f, r.y + 30f, w - 20f, bodyH), _tipBody, _tipBodyStyle);
        }

        private static void EnsureStyles()
        {
            if (_label != null)
                return;
            _label = new GUIStyle(GUI.skin.label) { fontSize = UiFonts.Normal, richText = false, clipping = TextClipping.Clip };
            _bold = new GUIStyle(_label) { fontSize = UiFonts.Bold, fontStyle = FontStyle.Bold };
            _small = new GUIStyle(_label) { fontSize = UiFonts.Small, wordWrap = true };
            _big = new GUIStyle(_label) { fontSize = UiFonts.Big, fontStyle = FontStyle.Bold };
            _title = new GUIStyle(_label) { fontSize = UiFonts.Title, fontStyle = FontStyle.Bold };
            _key = new GUIStyle(_label) { fontSize = UiFonts.Badge, alignment = TextAnchor.MiddleCenter, padding = new RectOffset(0, 0, 0, 0) };
            _button = new GUIStyle(_label) { fontSize = UiFonts.Normal, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            _tipTitleStyle = new GUIStyle(_label) { fontSize = UiFonts.Normal, fontStyle = FontStyle.Bold };
            _tipTitleStyle.normal.textColor = Color.white;
            _tipBodyStyle = new GUIStyle(_label) { fontSize = UiFonts.Small, wordWrap = true };
            _tipBodyStyle.normal.textColor = new Color(0.78f, 0.86f, 0.95f);
        }
    }
}
