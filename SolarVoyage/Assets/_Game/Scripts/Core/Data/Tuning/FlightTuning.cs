using SolarVoyage.Core.Math;

namespace SolarVoyage.Core.Data.Tuning
{
    /// <summary>비행 수치 (06 문서 3 · 4번). 모두 임시값.</summary>
    public static class FlightTuning
    {
        /// <summary>최고 속도 = 광속의 99%.</summary>
        public const double MaxSpeedFractionOfC = 0.99;
        public const double MaxSpeed = MaxSpeedFractionOfC * Units.C;

        /// <summary>스로틀 100%의 속도: 파커 태양 탐사선 최고 속도 (약 192 km/s, 2024년 12월 근일점).</summary>
        public const double ThrottleMaxSpeed = 192_000.0;
        /// <summary>후진 최대 = 스로틀 최고 속도의 25%.</summary>
        public const double ReverseFraction = 0.25;
        /// <summary>스로틀 가속 · 감속 최대 (지금 기술 수준): 3g.</summary>
        public const double ThrottleAccel = 3 * Units.G0;
        /// <summary>Q/E를 누르고 있을 때 스로틀이 0 → 100% 되는 시간 (초, 현실 시간).</summary>
        public const float ThrottleChangeSeconds = 2.5f;

        /// <summary>
        /// 부스트 · 빠른 정지(X): 최고 속도까지 걸리는 시간 (게임 시간 초). 직접 조종할 때는 그동안 배속을 ×1로
        /// 낮추므로 현실 10초다. 자동 이동(F) 중 부스트는 자동 이동의 배속 상한을 따른다.
        /// </summary>
        public const double BoostSeconds = 10.0;
        public const double BoostAccel = MaxSpeed / BoostSeconds;

        /// <summary>
        /// 직접 조종 중 화면에서 보이는 최고 빠르기 (m / 현실 초) = 1초에 1 AU.
        /// 이보다 빨라지면 배속을 자동으로 낮춘다 (광속 99%면 약 ×500, 화면에서 1초에 1 AU). 최대 배속에서 부스트하면 한 프레임에
        /// 십수 AU를 건너뛰어 태양계 끝으로 순간이동하던 문제를 막는다.
        /// </summary>
        public const double ManualMaxApparentSpeed = Units.AU;

        /// <summary>위 · 아래 평행 이동 속도 (m/s). 우주선 진행 속도에 더해진다.</summary>
        public const double StrafeSpeed = 200.0;
        public const double StrafeAccel = 3 * Units.G0;

        /// <summary>회전 최대 각속도 (도/초) · 각가속도 (도/초²).</summary>
        public const float PitchRate = 40f, YawRate = 40f, RollRate = 70f;
        public const float AngularAccel = 120f;
        /// <summary>수평 맞추기(R) 회전 속도 (도/초).</summary>
        public const float LevelRate = 45f;

        /// <summary>우주선 크기: 길이 (m). 충돌 · 카메라 거리 기준.</summary>
        public const float ShipLength = 42f;
        public const float ShipRadius = 21f;
    }
}
