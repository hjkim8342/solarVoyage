using SolarVoyage.Core.Math;

namespace SolarVoyage.Core.Impact
{
    /// <summary>공격 한 번의 장면 시간표: 얼마나 걸리고, 조각이 얼마나 빨리 흩어지는지. 크기와 속도가 진짜라 천체마다 다르다.</summary>
    public sealed class ImpactScene
    {
        public const int TableSize = 64;
        public const double TableStep = 0.75;

        public ImpactEvent Event { get; }
        /// <summary>표면에서 궤도를 한 바퀴 도는 시간 ÷ 2π: √(R³/GM) (초).</summary>
        public double Orbital { get; }
        /// <summary>흩어지는 빠르기 (m/s) · 반지름만큼 가는 시간 (초).</summary>
        public double Burst { get; }
        public double BurstTime { get; }
        /// <summary>볼 만한 장면이 이어지는 시간 (게임 초).</summary>
        public double Length { get; }
        /// <summary>흩어지는 배율 (1 = 처음): BurstTime × TableStep 간격.</summary>
        public float[] Table { get; } = new float[TableSize];

        public ImpactScene(ImpactEvent e)
        {
            Event = e;
            var b = e.Target;
            var r = b.Radius;
            Orbital = System.Math.Sqrt(r * r * r / b.Gm);
            var escape2 = 2 * b.Gm / r;
            var mass = b.Gm / Units.GravConst;
            var coupled = e.Ratio * ImpactMath.Binding(b);
            var extra = 0.3 * 2 * System.Math.Max(coupled - ImpactMath.Binding(b), 0) / mass;
            Burst = System.Math.Sqrt(escape2 * 1.02 + extra);
            BurstTime = r / Burst;
            // 서로 끌어당기며 흩어지는 배율 a: a' = √(1 − g + g/a)
            var g = escape2 / (Burst * Burst);
            double a = 1;
            for (var i = 0; i < TableSize; i++)
            {
                Table[i] = (float)a;
                const int sub = 20;
                for (var k = 0; k < sub; k++)
                    a += System.Math.Sqrt(1 - g + g / a) * (TableStep / sub);
            }
            var gravity = b.Gm / (r * r);
            Length = e.Kind == AttackKind.Nuke && e.Grade < 5 ? (ImpactMath.HasAir(b) ? 420 : System.Math.Min(60 * System.Math.Sqrt(e.CraterRadius / gravity), Orbital * 4))
                : e.Grade switch
                {
                    1 or 2 => System.Math.Min(25 * System.Math.Sqrt(2 * e.CraterRadius / gravity), Orbital * 5),
                    3 => Orbital * 7,
                    4 => Orbital * 16,
                    _ => BurstTime * 20,
                };
            if (IsNova)
                Length = 14 * Units.Day;
        }

        public double Expand(double units)
        {
            var f = System.Math.Max(units, 0) / TableStep;
            var i = (int)f;
            if (i >= TableSize - 2)
                return Table[TableSize - 2] + (Table[TableSize - 1] - Table[TableSize - 2]) * (f - (TableSize - 2));
            return Table[i] + (Table[i + 1] - Table[i]) * (f - i);
        }

        // ── 자동 배속: 처음은 천천히, 갈수록 빠르게 ───────────────────

        public const double FlightReal = 10, MissileReal = 4, SceneReal = 50;
        private const double Growth = 0.07, NovaGrowth = 0.09, NovaReal = 80;

        public bool IsNova => Event.Destroys && Event.Target.Kind == Bodies.BodyKind.Star;
        /// <summary>별이 터지기 전에 부풀어 오르는 시간 (초).</summary>
        public double Swell => IsNova ? BurstTime : 0;

        /// <summary>닿고 나서 s초(게임)일 때의 배속.</summary>
        public double WarpAt(double s)
        {
            var k = IsNova ? NovaGrowth : Growth;
            var w0 = Length * k / (System.Math.Exp(k * (IsNova ? NovaReal : SceneReal)) - 1);
            return System.Math.Max(w0 + System.Math.Max(s, 0) * k, 0.2);
        }
    }
}
