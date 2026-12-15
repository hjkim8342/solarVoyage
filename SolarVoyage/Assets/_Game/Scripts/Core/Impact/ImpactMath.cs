using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Math;

namespace SolarVoyage.Core.Impact
{
    /// <summary>충돌 에너지 · 등급 계산 (09 문서 3번).</summary>
    public static class ImpactMath
    {
        /// <summary>실제로 터뜨린 가장 큰 핵폭탄: 50메가톤 (J).</summary>
        public const double NukeEnergy = 50e6 * 4.184e9;
        /// <summary>핵이 표면에서 터질 때 땅을 부수는 데 쓰이는 비율 (나머지는 빛 · 열로 빠져나간다).</summary>
        public const double NukeCoupling = 0.025;
        /// <summary>암석을 잘게 부수는 데 드는 에너지 (J/m³). 작은 소행성은 중력보다 이 값이 중요하다.</summary>
        public const double RockStrength = 1e7;

        private static readonly double[] GradeLimits = { 1e-10, 1e-5, 0.05, 1 };

        /// <summary>천체를 묶고 있는 에너지 (J): 중력 + 암석의 단단함.</summary>
        public static double Binding(Body b)
        {
            var gravity = 0.6 * b.Gm * b.Gm / (Units.GravConst * b.Radius);
            return IsFluid(b) ? gravity : gravity + RockStrength * Volume(b.Radius);
        }

        public static double Volume(double r) => 4.0 / 3.0 * System.Math.PI * r * r * r;

        public static bool IsFluid(Body b) => b.Kind == BodyKind.Star || IsGas(b);
        public static bool IsGas(Body b) => b.Kind == BodyKind.Planet && b.Radius > 2e7;
        /// <summary>폭발이 구름 · 충격파를 만들 만한 공기가 있는 암석 천체.</summary>
        public static bool HasAir(Body b) => b.English is "Earth" or "Venus" or "Titan" or "Mars";

        /// <summary>서로의 중력으로 떨어졌을 때 부딪치는 속도 (m/s).</summary>
        public static double FallSpeed(Body target, double gm, double radius)
            => System.Math.Sqrt(2 * (target.Gm + gm) / (target.Radius + radius));

        /// <summary>충돌 에너지 ½μv² (μ = 환산 질량).</summary>
        public static double CollisionEnergy(Body target, double gm, double speed)
            => 0.5 * (target.Gm * gm / (target.Gm + gm)) / Units.GravConst * speed * speed;

        /// <summary>등급 1 ~ 5: 묶는 에너지의 몇 배인지로 정한다.</summary>
        public static int Grade(double ratio)
        {
            var g = 1;
            foreach (var limit in GradeLimits)
                if (ratio >= limit)
                    g++;
            return g;
        }

        /// <summary>크레이터 반지름 (m). 충돌 크레이터 크기 법칙 (중력이 정하는 영역), 천체보다 커지지 않게.</summary>
        /// <param name="diameter">떨어진 것의 지름 (m)</param>
        public static double CraterRadius(Body target, double diameter, double density, double speed)
        {
            var g = target.Gm / (target.Radius * target.Radius);
            var targetDensity = target.Gm / Units.GravConst / Volume(target.Radius);
            var d = 1.25 * 1.161 * System.Math.Pow(density / targetDensity, 1.0 / 3) * System.Math.Pow(diameter, 0.78)
                * System.Math.Pow(speed, 0.44) * System.Math.Pow(System.Math.Max(g, 1e-3), -0.22);
            return System.Math.Min(d / 2, target.Radius * 0.7);
        }

        /// <summary>녹거나 뒤틀린 곳의 반지름 (라디안, π 이상 = 전체).</summary>
        public static double MeltReach(ImpactEvent e)
        {
            var rc = e.CraterRadius / e.Target.Radius;
            if (IsFluid(e.Target))
                return e.Grade switch { >= 4 => 2.4, 3 => 1.1, 2 => rc * 3, _ => 0 };
            if (e.Grade < 3)
                return 0;
            if (e.Grade > 3)
                return 3.3;
            // 에너지가 클수록 멀리까지 녹는다: 3등급의 끝(1/20배)이면 전체
            var near = System.Math.Max(0.35, rc * 1.6);
            var k = System.Math.Clamp((System.Math.Log10(e.Ratio) + 5) / 3.4, 0, 1);
            return near + (3.3 - near) * k;
        }

        /// <summary>
        /// 땅이 버틸 수 있는 가장 큰 높낮이 (m). 산 · 크레이터 테두리는 암석의 세기를 넘는 무게면 무너진다:
        /// 높이 ∝ 1/중력 (지구 에베레스트 약 9 km, 화성 올림푸스 산 약 22 km → 중력 × 높이 ≈ 10만 m²/s²). 작은 천체는 반지름의 0.3배까지.
        /// </summary>
        public static double MaxRelief(Body b)
        {
            if (IsFluid(b))
                return 0;
            var g = b.Gm / (b.Radius * b.Radius);
            return System.Math.Min(1e5 / g, b.Radius * 0.3);
        }

        /// <summary>
        /// 큰 크레이터는 무너져 납작해진다: 깊이 (m) = 1.044 km × (지름 km)^0.301 × 달 중력 ÷ 이 천체 중력
        /// (Pike 1980, 달의 복잡 크레이터. 깊이는 중력에 반비례한다). 작은 것은 지름의 0.15배 그대로.
        /// 셰이더에는 앞 계수 1.044 km × 1.62 / g를 넘긴다.
        /// </summary>
        public static double ComplexDepthKm(Body b) => IsFluid(b) ? 0 : 1.044 * 1.62 / (b.Gm / (b.Radius * b.Radius));

        public static double CraterDepth(Body b, double craterRadius)
        {
            var simple = 0.30 * craterRadius;
            return IsFluid(b) ? 0 : System.Math.Min(simple, ComplexDepthKm(b) * 1000 * System.Math.Pow(2 * craterRadius / 1000, 0.301));
        }

        /// <summary>핵이 만드는 크레이터 반지름 (m): 같은 에너지를 주는 암석(20 km/s)으로 바꿔 계산.</summary>
        public static double NukeCrater(Body target)
        {
            const double v = 2e4, rho = 3000;
            var mass = 2 * NukeEnergy * NukeCoupling / (v * v);
            return CraterRadius(target, 2 * System.Math.Pow(mass / rho * 3 / (4 * System.Math.PI), 1.0 / 3), rho, v);
        }

        /// <summary>등급 이름 (목표의 종류에 따라 다르다).</summary>
        public static string GradeName(Body target, int grade)
        {
            if (target.Kind == BodyKind.Star)
                return grade switch { 1 => "밝은 점", 2 => "표면 물결", 3 => "거대 플레어", 4 => "전체가 흔들림", _ => "초신성" };
            if (IsGas(target))
                return grade switch { 1 => "검은 자국", 2 => "큰 검은 자국", 3 => "구름이 뒤틀림", 4 => "가스가 뿜어짐", _ => "파괴" };
            return grade switch { 1 => "크레이터", 2 => "큰 충돌", 3 => "표면이 녹음", 4 => "크게 부서짐", _ => "파괴" };
        }
    }
}
