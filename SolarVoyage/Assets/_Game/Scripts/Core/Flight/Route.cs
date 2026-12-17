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
        /// <summary>스윙바이: 표면에서 가장 가까운 거리 (m), 얻은(+) · 잃은(−) 속도 (m/s, 중심 천체 기준).</summary>
        public double Altitude, Gain;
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
            // 목표에 한 번 닿은 뒤로는 모두 도착할 때의 감속을 줄이려는 것
            for (var k = 1; k <= i; k++)
                if (Points[k].Flyby && Points[k].Body == goal)
                    return $"{goal.Name}에 들어갈 때의 감속량을 줄인다";
            var how = System.Math.Abs(p.Gain) < 100 ? "방향을 틀어" : p.Gain > 0 ? "속도를 얻어" : "속도를 줄여";
            if (p.Body.Parent?.Parent != null)
                return $"{how} {p.Body.Parent.Name}의 중력을 벗어난다";
            return next == p.Body ? $"{how} 궤도를 바꾸고 {next.Name}에 다시 온다" : $"{how} {next.Name}까지 간다";
        }
    }
}
