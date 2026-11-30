using System.Collections.Generic;
using UnityEngine;

namespace SolarVoyage.Client.Ui
{
    /// <summary>화면 위쪽에 잠깐 뜨는 안내 (도착 · 경계 · 충돌 등).</summary>
    public static class Notices
    {
        private const float Seconds = 4.5f;
        private static readonly List<(string text, float until)> Items = new();

        public static void Show(string text)
        {
            Items.RemoveAll(i => i.text == text);
            Items.Add((text, Time.unscaledTime + Seconds));
            if (Items.Count > 4)
                Items.RemoveAt(0);
        }

        public static void Draw(float top)
        {
            Items.RemoveAll(i => i.until < Time.unscaledTime);
            var y = top;
            foreach (var (text, until) in Items)
            {
                var alpha = Mathf.Clamp01((until - Time.unscaledTime) / 0.6f);
                var size = UiKit.SmallSize(text);
                var w = Mathf.Min(size.x + 36f, Screen.width - 40f);
                var r = new Rect((Screen.width - w) / 2f, y, w, 30f);
                UiKit.Panel(r, alpha, false);
                UiKit.Label(r, text, new Color(1f, 1f, 1f, alpha), TextAnchor.MiddleCenter);
                y += 36f;
            }
        }
    }
}
