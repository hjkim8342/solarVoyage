using System.Collections.Generic;
using SolarVoyage.Client.Render;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Flight;
using UnityEngine;

namespace SolarVoyage.Client.Ui
{
    /// <summary>천체 이름표 · 선택 표시 (괄호). 이름표를 눌러도 고를 수 있다.</summary>
    public static class Labels
    {
        public static readonly List<(Rect rect, Body body)> LastRects = new();
        private static readonly List<(Rect rect, Body body)> Building = new();
        private static GUIStyle _style;

        public static void Draw(GameRoot g, bool overlay)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            _style ??= new GUIStyle(GUI.skin.label) { fontSize = UiFonts.Label, alignment = TextAnchor.MiddleLeft };
            Building.Clear();
            var cam = g.Cam;
            var taken = new List<Rect>();
            // 큰 것 먼저 (겹치면 작은 것 이름을 숨긴다).
            var views = new List<BodyView>(g.Views);
            views.Sort((a, b) => Priority(b).CompareTo(Priority(a)));
            foreach (var v in views)
            {
                var sel = v.Body == Selection.Body;
                if (!sel && (!overlay || !v.LabelVisible))
                    continue;
                var sp = cam.WorldToScreenPoint(v.CameraRelative);
                if (sp.z <= 0)
                    continue;
                var p = new Vector2(sp.x, Screen.height - sp.y);
                var off = Mathf.Max(v.PixelRadius, 3f) * 0.75f + 6f;
                var text = v.Body.Name;
                var size = _style.CalcSize(new GUIContent(text));
                var r = new Rect(p.x + off, p.y - off - size.y * 0.5f, size.x + 4, size.y);
                if (!sel && Overlaps(taken, r))
                    continue;
                taken.Add(r);
                var c = sel ? UiKit.Accent : v.Body.Kind == BodyKind.Planet || v.Body.Kind == BodyKind.Star ? new Color(0.9f, 0.95f, 1f, 0.9f) : new Color(0.75f, 0.82f, 0.9f, 0.75f);
                _style.normal.textColor = new Color(0, 0, 0, 0.6f);
                GUI.Label(new Rect(r.x + 1, r.y + 1, r.width, r.height), text, _style);
                _style.normal.textColor = c;
                GUI.Label(r, text, _style);
                Building.Add((r, v.Body));
                if (sel)
                    Brackets(p, Mathf.Max(14f, v.PixelRadius + 6f), UiKit.Accent);
            }
            // 소행성 지대를 골랐으면 그 방향 표시
            if (Selection.Belt != null)
            {
                var pt = Selection.Belt.NearestPoint(g.Ship.Position);
                var sp = cam.WorldToScreenPoint((pt - g.Rig.Position).ToVector3());
                if (sp.z > 0)
                {
                    var p = new Vector2(sp.x, Screen.height - sp.y);
                    Brackets(p, 14f, UiKit.Accent);
                    _style.normal.textColor = UiKit.Accent;
                    GUI.Label(new Rect(p.x + 18, p.y - 10, 200, 20), Selection.Belt.Name + " (가장 가까운 곳)", _style);
                }
            }
            LastRects.Clear();
            LastRects.AddRange(Building);
        }

        private static int Priority(BodyView v) => v.Body.Kind switch
        {
            BodyKind.Star => 5,
            BodyKind.Planet => 4,
            BodyKind.DwarfPlanet => 3,
            _ => v.Body.Radius > 500_000 ? 3 : v.Body.Radius > 100_000 ? 2 : 1,
        };

        private static bool Overlaps(List<Rect> taken, Rect r)
        {
            foreach (var t in taken)
                if (t.Overlaps(r))
                    return true;
            return false;
        }

        private static void Brackets(Vector2 c, float r, Color color)
        {
            const float len = 7f, th = 1.5f;
            void Line(float x, float y, float w, float h) => GUI.DrawTexture(new Rect(x, y, w, h), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, color, 0, 0);
            Line(c.x - r, c.y - r, len, th); Line(c.x - r, c.y - r, th, len);
            Line(c.x + r - len, c.y - r, len, th); Line(c.x + r - th, c.y - r, th, len);
            Line(c.x - r, c.y + r - th, len, th); Line(c.x - r, c.y + r - len, th, len);
            Line(c.x + r - len, c.y + r - th, len, th); Line(c.x + r - th, c.y + r - len, th, len);
        }
    }
}
