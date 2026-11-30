using SolarVoyage.Core.Math;

namespace SolarVoyage.Core.Data.Tuning
{
    /// <summary>세계 범위 · 시간 (05 문서). 모두 정한 값.</summary>
    public static class WorldTuning
    {
        /// <summary>갈 수 있는 끝: 태양에서 100 AU.</summary>
        public const double BoundaryRadius = 100 * Units.AU;

        /// <summary>배속 단계 (현실 1초당 게임 초). 마지막 = 현실 1분 = 게임 1년 (365일 × 24시간 × 60분).</summary>
        public static readonly double[] WarpSteps = { 1, 10, 60, 100, 3600, 86400, 525600 };

        /// <summary>날짜 끝: J2000에서 ±100만 년. (과거로 가기는 추후 개발)</summary>
        public const double MaxYearsFromJ2000 = 1_000_000;

        /// <summary>
        /// "실제 위치"로 표시하는 범위 (서기 연도). DE441 범위는 −13,200 ~ 17,191년이지만
        /// 지금 쓰는 JPL 근사 궤도 요소(표 2)는 기원전 3000 ~ 서기 3000년만 유효하므로 그 범위를 쓴다.
        /// DE441을 넣으면 넓힌다.
        /// </summary>
        public const double RealPositionFromYear = -2999, RealPositionToYear = 3000;

        /// <summary>주 소행성대 · 카이퍼 벨트 범위 (AU, 태양 거리).</summary>
        public const double MainBeltInnerAu = 2.1, MainBeltOuterAu = 3.3;
        public const double KuiperInnerAu = 30.0, KuiperOuterAu = 50.0;
    }
}
