using SolarVoyage.Core.Math;

namespace SolarVoyage.Core.Data.Tuning
{
    /// <summary>비행 수치 (06 문서 3 · 4번). 모두 임시값.</summary>
    public static class FlightTuning
    {
        /// <summary>최고 속도 = 광속의 99%.</summary>
        public const double MaxSpeedFractionOfC = 0.99;
        public const double MaxSpeed = MaxSpeedFractionOfC * Units.C;

        /// <summary>
        /// "현재 기술" 추진의 최고 속도: 사람이 만든 것 중 가장 빠른 파커 태양 탐사선의 기록 (약 192 km/s, 2024년 12월 근일점).
        /// </summary>
        public const double PresentDayMaxSpeed = 192_000.0;
        /// <summary>후진 추력 최대 = 앞 추력의 25%.</summary>
        public const double ReverseFraction = 0.25;
        /// <summary>스로틀 100% 추력 (지금 기술 수준): 3g. 기술로 제한하는 것은 가속도뿐, 속도 상한은 광속의 99%만 (2026-12-01).</summary>
        public const double ThrottleAccel = 3 * Units.G0;
        /// <summary>Q/E를 누르고 있을 때 스로틀이 0 → 100% 되는 시간 (초, 현실 시간).</summary>
        public const float ThrottleChangeSeconds = 2.5f;

        /// <summary>
        /// 부스트 · 빠른 정지(X): 최고 속도까지 걸리는 시간 (게임 시간 초). 배속을 따른다 (×1이면 현실 10초).
        /// </summary>
        public const double BoostSeconds = 10.0;
        public const double BoostAccel = MaxSpeed / BoostSeconds;


        /// <summary>회전 최대 각속도 (도/초) · 각가속도 (도/초²).</summary>
        public const float PitchRate = 40f, YawRate = 40f;
        public const float AngularAccel = 120f;
        /// <summary>화면 위쪽을 자동으로 맞추는 가장 빠른 속도 (도/초).</summary>
        public const float LevelRate = 45f;
        /// <summary>기수를 바로 위 · 아래로 세울 수 있는 끝 (88°).</summary>
        public const float MaxForwardY = 0.99939f;

        /// <summary>우주선 카메라 거리 기준 길이 (m).</summary>
        public const float ShipLength = 42f;
        /// <summary>둥근 우주선의 반지름 (m).</summary>
        public const float ShipRadius = 12f;
    }
}
