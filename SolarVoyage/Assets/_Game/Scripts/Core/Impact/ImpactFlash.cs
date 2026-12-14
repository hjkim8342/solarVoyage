using SolarVoyage.Core.Math;

namespace SolarVoyage.Core.Impact
{
    /// <summary>
    /// 충돌의 빛: 달궈진 증기가 실제 빠르기로 커지면서 밝아지고, 낸 에너지만큼 빛나다 식는다.
    /// 충돌: Collins, Melosh, Marcus (2005) 「Earth Impact Effects Program」의 불덩어리 식.
    /// 대기 속 핵: Glasstone, Dolan (1977) 「The Effects of Nuclear Weapons」의 불덩어리 크기 · 밝기 곡선.
    /// </summary>
    public sealed class ImpactFlash
    {
        private const double StefanBoltzmann = 5.670e-8;
        /// <summary>충돌 에너지 가운데 빛으로 나가는 비율 (0.01 ~ 1%로 알려져 있다, 논문의 값).</summary>
        private const double Luminous = 3e-3;

        /// <summary>가장 밝을 때의 반지름 (m) · 그때까지 걸리는 시간 (초).</summary>
        public double Radius { get; }
        public double Peak { get; }
        /// <summary>밝기가 1/e로 주는 시간 (초).</summary>
        public double Fade { get; }
        /// <summary>빛의 온도 (K).</summary>
        public double Kelvin { get; }
        private readonly bool _airNuke;

        public ImpactFlash(ImpactEvent e)
        {
            if (e.Kind == AttackKind.Nuke && ImpactMath.HasAir(e.Target))
            {
                _airNuke = true;
                var kilotons = ImpactMath.NukeEnergy / 4.184e12;
                Radius = 0.3048 * 145 * System.Math.Pow(kilotons, 0.4);
                Peak = 0.0417 * System.Math.Pow(kilotons, 0.44);
                Fade = Peak * 2;
                Kelvin = 7000;
                return;
            }
            Kelvin = 3000;
            // 핵은 땅을 파는 데 쓰인 만큼만 증기가 된다 (공기가 없으면 나머지는 보이지 않는 X선으로 나간다)
            var energy = e.Kind == AttackKind.Nuke ? e.Energy * ImpactMath.NukeCoupling : e.Energy;
            var speed = e.Kind == AttackKind.Nuke ? 2e4 : e.Speed;
            // 행성만 한 충돌은 식의 범위를 넘는다: 빛나는 곳이 천체보다 커지지 않게
            Radius = System.Math.Min(0.002 * System.Math.Pow(energy, 1.0 / 3), e.Target.Radius);
            Peak = Radius / speed;
            var burn = Luminous * energy / (2 * System.Math.PI * Radius * Radius * StefanBoltzmann * System.Math.Pow(Kelvin, 4));
            // 증기는 계속 퍼지며 옅어진다: 다 내기 전에 흩어지면 거기서 끝난다
            Fade = System.Math.Min(burn, Peak * 5);
        }

        /// <summary>닿고 나서 s초일 때의 반지름 (m).</summary>
        public double RadiusAt(double s) => s <= 0 ? 0 : s >= Peak ? Radius : Radius * (_airNuke ? System.Math.Pow(s / Peak, 0.4) : s / Peak);

        /// <summary>닿고 나서 s초일 때의 밝기 (가장 밝을 때 = 1).</summary>
        public double PowerAt(double s)
        {
            if (s <= 0)
                return 0;
            var x = s / Peak;
            var rise = 2 * x * x / (1 + x * x * x * x);
            return x <= 1 || _airNuke ? rise : System.Math.Exp(-(s - Peak) / Fade);
        }

        /// <summary>햇빛(1 AU)의 몇 배로 비추는지: 빛나는 것이 하늘에서 차지하는 크기 × 온도⁴을 태양과 견준 값의 앞자리 수.</summary>
        public double SunsAtRadius => System.Math.Pow(Kelvin / 5772, 4) / (6.957e8 / Units.AU * (6.957e8 / Units.AU));
    }
}
