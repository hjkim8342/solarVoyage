using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Math;
using SolarVoyage.Core.Time;

namespace SolarVoyage.Client.Ui
{
    /// <summary>화면 글자 만들기.</summary>
    public static class Fmt
    {
        public static string Date(double jd)
        {
            GameClock.ToCalendar(jd, out var y, out var m, out var d, out _, out _, out _);
            return y > 0 ? $"{y}. {m:00}. {d:00}" : $"기원전 {1 - y}. {m:00}. {d:00}";
        }

        public static string Clock(double jd)
        {
            GameClock.ToCalendar(jd, out _, out _, out _, out var h, out var mi, out var s);
            return $"{h:00}:{mi:00}:{s:00}  UTC";
        }

        public static string Warp(double w) => w switch
        {
            1 => "실시간",
            60 => "1초 = 1분",
            3600 => "1초 = 1시간",
            86400 => "1초 = 1일",
            525600 => "1분 = 1년",
            525600 * 5 => "1분 = 5년",
            525600 * 10 => "1분 = 10년",
            _ => $"× {w:#,0}",
        };

        /// <summary>속도 숫자와 단위.</summary>
        public static (string value, string unit) Speed(double v)
        {
            var a = System.Math.Abs(v);
            if (a < 1000) return ($"{a:0}", "m/s");
            if (a < 1_000_000) return ($"{a / 1000:#,0.0}", "km/s");
            return ($"{a / 1000:#,0}", "km/s");
        }

        public static string Distance(double m) => Core.Flight.ShipFlight.FormatDistance(System.Math.Max(m, 0));
        public static string Duration(double s) => Core.Flight.ShipFlight.FormatDuration(s);

        public static string Kind(Body b) => b.Kind switch
        {
            BodyKind.Star => "항성",
            BodyKind.Planet => "행성",
            BodyKind.Moon => $"{b.Parent.Name}의 위성",
            BodyKind.DwarfPlanet => "왜행성",
            BodyKind.TransNeptunian => "해왕성 바깥 천체",
            BodyKind.Comet => b.English.Contains("P/") ? "주기 혜성" : "혜성",
            _ => "소행성",
        };

        public static string LightTime(double meters) => "빛으로 " + Duration(meters / Units.C);
    }
}
