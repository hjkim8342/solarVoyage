using SolarVoyage.Core.Flight;
using SolarVoyage.Core.Math;
using UnityEngine;

namespace SolarVoyage.Client.Render
{
    /// <summary>길 한 구간(PathTrace)을 선으로: 지난 쪽과 갈 쪽을 다른 색으로, 지금 위치에서 정확히 이어지게.</summary>
    public static class PathLines
    {
        /// <param name="now">지금 이 구간에 있으면 그 위치 (두 색이 여기서 만난다)</param>
        /// <param name="reach">지금에서 앞뒤로 그리는 점 수 (궤도를 수백 바퀴 도는 구간은 가까운 몇 바퀴만, 끝으로 갈수록 흐리게)</param>
        public static void Draw(OrbitLines lines, PathTrace trace, double t, Vec3d? now, Vec3d camPos, Color past, Color ahead, int reach)
        {
            var line = trace.Line;
            var center = trace.Frame.Position;
            var outer = trace.OuterNow;
            int lo = 0, hi = line.Count;
            while (lo < hi)
            {
                var m = (lo + hi) / 2;
                if (line[m].t <= t) lo = m + 1; else hi = m;
            }
            var split = lo; // line[split]부터가 앞으로 갈 길
            var first = System.Math.Max(0, split - reach);
            var last = System.Math.Min(line.Count - 1, split + reach);
            var cutStart = first > 0;
            var cutEnd = last < line.Count - 1;

            Vector3 At(int i) => (center + trace.At(i, outer) - camPos).ToVector3();
            Color Fade(Color c, int i)
            {
                var d = Mathf.Abs(i - split) / (float)reach;
                var f = i < split && cutStart || i >= split && cutEnd ? 1f - d * d : 1f;
                return new Color(c.r, c.g, c.b, c.a * Mathf.Clamp01(f));
            }
            for (var i = first + 1; i < split; i++)
                lines.AddSegment(At(i - 1), At(i), Fade(past, i - 1), Fade(past, i));
            if (now.HasValue)
            {
                var p = (now.Value - camPos).ToVector3();
                if (split > 0) lines.AddSegment(At(split - 1), p, past);
                if (split <= last) lines.AddSegment(p, At(split), ahead);
            }
            else if (split > 0 && split <= last)
                lines.AddSegment(At(split - 1), At(split), past, ahead);
            for (var i = split + 1; i <= last; i++)
                lines.AddSegment(At(i - 1), At(i), Fade(ahead, i - 1), Fade(ahead, i));
        }
    }
}
