using System.Collections.Generic;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Math;

namespace SolarVoyage.Core.Flight
{
    public enum RouteKind
    {
        /// <summary>계속 가속하다가 중간부터 감속 (F와 같은 비행).</summary>
        Straight,
        /// <summary>출발 · 도착 때만 분사하고 태양을 돌며 간다.</summary>
        Transfer,
        MoonAssist,
        PlanetAssist,
    }

    /// <summary>길 위의 한 지점: 분사 · 스윙바이 · 도착.</summary>
    public sealed class RoutePoint
    {
        public string Label;
        public double Time;
        /// <summary>분사로 바꾸는 속도 (m/s). 0 = 분사 없음.</summary>
        public double DeltaV;
        public Body Body;
        /// <summary>표면에서 가장 가까운 거리 (m).</summary>
        public double Altitude;
        /// <summary>스윙바이 전 · 후의 속도 (m/s, 중심 천체 기준: 행성이면 태양, 달이면 지구).</summary>
        public double SpeedBefore, SpeedAfter;
        /// <summary>스윙바이로 얻은(+) · 잃은(−) 속도 (m/s).</summary>
        public double Gain => SpeedAfter - SpeedBefore;
        /// <summary>스윙바이하는 천체에 다가가는 속도의 제곱 (m²/s², 중력에 끌려 빨라진 몫은 뺀 것).</summary>
        public double ApproachSq;
        public bool Flyby;
    }

    /// <summary>궤도 계산 결과 하나 (08 문서 1번).</summary>
    public sealed class Route
    {
        public RouteKind Kind;
        public Body Target;
        /// <summary>갈 수 없으면 이유. 갈 수 있으면 null.</summary>
        public string Problem;
        public bool Possible => Problem == null;
        public double Depart, Arrive;
        public double Duration => Arrive - Depart;
        /// <summary>필요한 속도 변화량의 합 (m/s).</summary>
        public double DeltaV;
        /// <summary>출발 속도 (떠나는 천체 기준, 분사 직후) · 최고 속도 (태양 기준) · 도착 속도 (도착 천체 기준, 감속 전). m/s.</summary>
        public double DepartSpeed, MaxSpeed, ArriveSpeed;
        public List<RoutePoint> Points { get; } = new();
        /// <summary>날아갈 길. 직선은 null (F로 날아간다).</summary>
        public SpacePath Path;
        /// <summary>더 좋은 출발일 (J2000 초)과 그때의 속도 변화량 · 걸리는 시간. 없으면 NaN.</summary>
        public double BetterDate = double.NaN, BetterDeltaV, BetterDuration;
        /// <summary>지금은 선회 중이 아니어서, 이 천체를 돌며 기다려야 BetterDate에 떠날 수 있다.</summary>
        public Body WaitAt;
        /// <summary>지금은 못 가지만 떠날 수 있는 날을 안다.</summary>
        public bool Later => !Possible && !double.IsNaN(BetterDate);
        /// <summary>이 길의 뼈대 (거치는 행성 · 날짜)와 더 좋은 출발일에 쓸 뼈대.</summary>
        public Tour Tour, Better;
        /// <summary>도착 궤도: 반지름과 궤도면의 두 축 (도착 지점, 진행 방향).</summary>
        public double OrbitRadius;
        public Vec3d OrbitE1, OrbitE2;

        /// <summary>이 스윙바이를 왜 하는지 (한 줄). 스윙바이가 아니면 null.</summary>
        public string Purpose(RoutePoint p)
        {
            var i = Points.IndexOf(p);
            if (!p.Flyby || i < 0 || i + 1 >= Points.Count)
                return null;
            Body goal = Points[^1].Body, next = Points[i + 1].Body;
            var how = System.Math.Abs(p.Gain) < 100 ? "방향 변경" : p.Gain > 0 ? "가속" : "감속";
            // 목표에 한 번 닿은 뒤로는 모두 목표에 다가가는 속도를 선회 속도 가까이 낮추려는 것
            // (목표보다 느리게 돌고 있으면 태양 기준으로는 빨라진다)
            var met = FirstMeeting();
            if (met >= 0 && i >= met)
                return $"{goal.Name} 선회 속도에 맞추기 위한 {how}";
            if (p.Body.Parent?.Parent != null)
                return $"{p.Body.Parent.Name} 중력 탈출을 위한 {how}";
            return next == p.Body ? $"{next.Name}{Josa(next.Name, "을", "를")} 다시 지나기 위한 {how}" : $"{next.Name}{Josa(next.Name, "으로", "로")} 가기 위한 {how}";
        }

        /// <summary>목표에 처음 닿는 스윙바이의 번호. 없으면 -1.</summary>
        private int FirstMeeting()
        {
            for (var k = 1; k < Points.Count - 1; k++)
                if (Points[k].Flyby && Points[k].Body == Points[^1].Body)
                    return k;
            return -1;
        }

        /// <summary>목표에 처음 닿았을 때 스윙바이로 줄이지 않고 바로 들어갔다면의 도착 속도 (ArriveSpeed와 같은 자리 · 같은 기준). 그런 길이 아니면 NaN.</summary>
        public double ArriveSpeedBefore
        {
            get
            {
                var k = FirstMeeting();
                return k < 0 ? double.NaN : System.Math.Sqrt(System.Math.Max(0, Points[k].ApproachSq + 2 * Points[k].Body.Gm / OrbitRadius));
            }
        }

        /// <summary>도착해서 도는 속도 (도착 천체 기준).</summary>
        public double OrbitSpeed => System.Math.Sqrt(Points[^1].Body.Gm / OrbitRadius);

        /// <summary>속도가 얼마에서 얼마로 바뀌는지: "38.89 → 36.61 km/s (−2.28)".</summary>
        public static string Change(double from, double to)
        {
            double a = System.Math.Round(from / 1000, 2), b = System.Math.Round(to / 1000, 2);
            return $"{a:0.00} → {b:0.00} km/s ({(b >= a ? "+" : "−")}{System.Math.Abs(b - a):0.00})";
        }

        /// <summary>받침에 맞는 조사. "으로"는 ㄹ 받침 뒤에서 "로"가 된다.</summary>
        private static string Josa(string word, string closed, string open)
        {
            var c = word[^1];
            var end = c is >= '가' and <= '힣' ? (c - '가') % 28 : 0;
            return end == 0 || (end == 8 && closed == "으로") ? open : closed;
        }
    }
}
