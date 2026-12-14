using SolarVoyage.Core.Bodies;

namespace SolarVoyage.Core.Impact
{
    /// <summary>
    /// 충돌로 달궈진 곳이 식는 빠르기. 남은 열 Q가 넓이 A에서 빛으로 빠져나간다 (슈테판-볼츠만 법칙).
    /// 열이 온도에 비례하면 dT/dt ∝ −T⁴ → T = T₀ (1 + t/τ)^(−1/3), τ = Q / (3 σ T₀⁴ A).
    /// </summary>
    public sealed class ImpactCooling
    {
        private const double StefanBoltzmann = 5.670e-8;
        /// <summary>충돌 에너지 가운데 열로 남는 비율 (정한 값. 나머지는 튀어 나간 것의 움직임과 처음 빛).</summary>
        public const double HeatShare = 0.3;
        /// <summary>처음 온도: 증발한 암석 (K) · 눈에 보이는 붉은빛이 사라지는 온도 (K).</summary>
        public const double HotKelvin = 3000, DarkKelvin = 800;
        /// <summary>가스 행성의 검은 자국이 바람에 흩어지는 시간 (초). 슈메이커-레비 9의 자국은 몇 달 동안 보였다.</summary>
        public const double SootFade = 100 * 86400.0;

        /// <summary>τ (초). 0이면 오래 남는 열이 없다 (작은 충돌: 표면이 장면 안에서 굳는다).</summary>
        public double Tau { get; }
        /// <summary>붉은빛이 사라질 때까지 걸리는 시간 (초).</summary>
        public double DarkAfter { get; }
        private readonly double _hot = HotKelvin;

        public ImpactCooling(ImpactEvent e)
        {
            var b = e.Target;
            var star = b.Kind == BodyKind.Star;
            if (e.Kind == AttackKind.Nuke || e.Grade < (ImpactMath.IsFluid(b) ? 2 : 3) || star && e.Grade != 4)
                return;
            _hot = Hot(b);
            var angle = System.Math.Min(e.Destroys ? System.Math.PI : ImpactMath.MeltReach(e), System.Math.PI);
            var area = 2 * System.Math.PI * b.Radius * b.Radius * (1 - System.Math.Cos(angle));
            if (e.Destroys)
                area *= 4; // 조각으로 나뉘어 열이 빠져나갈 면이 늘었다
            Tau = TauOf(b, e.Ratio * ImpactMath.Binding(b), area);
            DarkAfter = Tau * (System.Math.Pow(HotKelvin / DarkKelvin, 3) - 1);
        }

        /// <summary>별은 제 빛만큼 더 내보내며 가라앉는다.</summary>
        private static double Hot(Body b) => b.Kind == BodyKind.Star ? 5772 : HotKelvin;

        /// <param name="energy">충돌 에너지 (J)</param>
        /// <param name="area">열이 빠져나가는 넓이 (m²)</param>
        public static double TauOf(Body b, double energy, double area)
            => HeatShare * energy / (3 * StefanBoltzmann * System.Math.Pow(Hot(b), 4) * area);

        /// <summary>닿고 나서 s초일 때의 온도 (K).</summary>
        public double KelvinAt(double s) => Tau <= 0 ? _hot : _hot * System.Math.Pow(1 + System.Math.Max(s, 0) / Tau, -1.0 / 3);

        /// <summary>닿고 나서 s초일 때 남은 붉은빛 (처음 = 1, 다 식음 = 0).</summary>
        public double GlowAt(double s)
        {
            var dark = _hot * DarkKelvin / HotKelvin;
            return System.Math.Clamp((KelvinAt(s) - dark) / (_hot - dark), 0, 1);
        }

        /// <summary>가스 행성: 검은 자국과 뒤틀린 구름이 남은 정도. 다 식은 뒤에 흩어진다.</summary>
        public double SootAt(double s) => System.Math.Exp(-System.Math.Max(s - DarkAfter, 0) / SootFade);
    }
}
