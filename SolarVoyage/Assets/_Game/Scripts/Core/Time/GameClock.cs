using System;
using SolarVoyage.Core.Data.Tuning;
using SolarVoyage.Core.Math;

namespace SolarVoyage.Core.Time
{
    /// <summary>
    /// 게임 시각: J2000.0 (2000-01-01 12:00 TT)부터 흐른 초 (double). 서기 3000년에도 오차 1e-4초 이하.
    /// UTC와 TT 차이(약 69초)는 무시한다.
    /// </summary>
    public sealed class GameClock
    {
        public double Seconds { get; private set; }
        public int WarpIndex { get; private set; }
        public double Warp => SceneWarp > 0 ? SceneWarp : WorldTuning.WarpSteps[WarpIndex];
        /// <summary>공격 장면에 맞춘 자동 배속 (0 = 안 씀). 배속 키를 누르면 풀린다.</summary>
        public double SceneWarp { get; set; }

        /// <summary>자동 배속을 풀고 가장 가까운 단계에서 이어 간다.</summary>
        private void LeaveScene()
        {
            if (SceneWarp <= 0)
                return;
            var best = 0;
            for (var i = 1; i < WorldTuning.WarpSteps.Length; i++)
                if (System.Math.Abs(System.Math.Log(WorldTuning.WarpSteps[i] / SceneWarp)) < System.Math.Abs(System.Math.Log(WorldTuning.WarpSteps[best] / SceneWarp)))
                    best = i;
            WarpIndex = best;
            SceneWarp = 0;
        }

        /// <summary>탐사선 재현에서 시간을 잠깐 멈춤.</summary>
        public bool Paused { get; set; }
        /// <summary>이 시각에서 멈춘다 (탐사선 기록의 끝). 없으면 무한.</summary>
        public double StopAt { get; set; } = double.PositiveInfinity;

        /// <summary>다른 시각으로 바로 옮긴다 (탐사선 재현의 시작 · 건너뛰기 · 끝).</summary>
        public void JumpTo(double seconds) => Seconds = seconds;
        public void SetWarp(int index) => WarpIndex = System.Math.Clamp(index, 0, WorldTuning.WarpSteps.Length - 1);

        public double JulianDate => Units.J2000Jd + Seconds / Units.Day;
        public double CenturiesSinceJ2000 => Seconds / Units.JulianCentury;
        public double DaysSinceJ2000 => Seconds / Units.Day;

        public GameClock(double seconds) => Seconds = seconds;

        public static GameClock Now() => new(FromDateTime(DateTime.UtcNow));

        public static double FromDateTime(DateTime utc)
        {
            var j2000 = new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            return (utc - j2000).TotalSeconds;
        }

        /// <summary>현실 dt초만큼 흐르게 하고 게임 dt(초)를 돌려준다. 끝(±100만 년)에서 멈춘다.</summary>
        public double Advance(double realDt)
        {
            if (Paused)
                return 0;
            var dt = realDt * Warp;
            var max = System.Math.Min(WorldTuning.MaxYearsFromJ2000 * Units.Year, System.Math.Max(StopAt, Seconds));
            var next = System.Math.Min(Seconds + dt, max);
            dt = next - Seconds;
            Seconds = next;
            return dt;
        }

        public void WarpUp()
        {
            LeaveScene();
            WarpIndex = System.Math.Min(WarpIndex + 1, WorldTuning.WarpSteps.Length - 1);
        }

        public void WarpDown()
        {
            LeaveScene();
            WarpIndex = System.Math.Max(WarpIndex - 1, 0);
        }

        public void WarpReset()
        {
            SceneWarp = 0;
            WarpIndex = 0;
        }

        /// <summary>서기 연도 (소수, 율리우스년 기준).</summary>
        public double YearDecimal => 2000.0 + Seconds / Units.Year;

        public bool IsRealPosition => YearDecimal >= WorldTuning.RealPositionFromYear && YearDecimal <= WorldTuning.RealPositionToYear;

        /// <summary>율리우스일 → 그레고리력 (역산 그레고리력, 기원전은 천문학식 연도: 0 = 기원전 1년).</summary>
        public static void ToCalendar(double jd, out long year, out int month, out int day, out int hour, out int minute, out int second)
        {
            var z = (long)System.Math.Floor(jd + 0.5);
            var f = jd + 0.5 - z;
            // Richards (2013) 알고리즘, 정수 floor 나눗셈.
            long a = z + 32044;
            long b = FloorDiv(4 * a + 3, 146097);
            long c = a - FloorDiv(146097 * b, 4);
            long d = FloorDiv(4 * c + 3, 1461);
            long e = c - FloorDiv(1461 * d, 4);
            long m = FloorDiv(5 * e + 2, 153);
            day = (int)(e - FloorDiv(153 * m + 2, 5) + 1);
            month = (int)(m + 3 - 12 * FloorDiv(m, 10));
            year = 100 * b + d - 4800 + FloorDiv(m, 10);
            var secs = (int)System.Math.Floor(f * 86400.0);
            hour = secs / 3600;
            minute = secs / 60 % 60;
            second = secs % 60;
        }

        private static long FloorDiv(long a, long b) => (long)System.Math.Floor((double)a / b);

        /// <summary>"2026년 11월 30일 14:05" 형식. 기원전이면 "기원전 n년".</summary>
        public string Format()
        {
            ToCalendar(JulianDate, out var y, out var mo, out var d, out var h, out var mi, out _);
            var year = y > 0 ? $"{y}년" : $"기원전 {1 - y}년";
            return $"{year} {mo}월 {d}일 {h:00}:{mi:00}";
        }
    }
}
