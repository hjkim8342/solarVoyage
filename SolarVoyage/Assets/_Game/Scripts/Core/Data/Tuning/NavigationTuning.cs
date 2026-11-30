namespace SolarVoyage.Core.Data.Tuning
{
    /// <summary>자동 이동(F) · 선회(G) · 따라가기(T) 수치 (06 문서 1 · 2번). 모두 임시값.</summary>
    public static class NavigationTuning
    {
        /// <summary>멈추는 거리 · 선회 반지름 = 천체 중심에서 반지름의 3배.</summary>
        public const double StopRadiusFactor = 3.0;
        /// <summary>아주 작은 천체는 표면에서 최소 이 거리 (m).</summary>
        public const double MinSurfaceGap = 1000.0;
        /// <summary>자동 이동은 최소 이 시간(현실 초)은 걸리게 한다.</summary>
        public const double MinTripSeconds = 3.0;
        /// <summary>도착 판정 거리 (m, 목표 지점에서).</summary>
        public const double ArriveEpsilon = 1.0;
        /// <summary>선회 중 배속 상한 (1초 = 1시간).</summary>
        public const double OrbitWarpCap = 3600.0;
        /// <summary>질량을 모르는 작은 천체의 밀도 (kg/m³) — 선회 속도 계산용.</summary>
        public const double DefaultDensity = 2000.0;
        /// <summary>충돌: 표면에서 이 거리 안으로는 못 들어간다 (m).</summary>
        public const double SurfaceClearance = 50.0;
    }
}
