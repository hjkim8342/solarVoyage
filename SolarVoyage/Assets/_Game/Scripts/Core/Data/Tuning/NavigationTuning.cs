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
        /// <summary>
        /// 선회 중 배속 상한: 우주선이 한 바퀴 도는 데 현실로 최소 이 시간(초)은 걸리게 (2026-12-01).
        /// 지구(7.3시간에 한 바퀴)면 약 ×13,000 — 그사이 지구는 1초에 약 55° 자전한다.
        /// 이전에는 1초 = 1시간으로 묶여 배속을 올려도 자전이 거의 멈춘 듯 보였다.
        /// </summary>
        public const double OrbitMinRealSecondsPerTurn = 2.0;
        /// <summary>선회 중 배속 상한의 최솟값 (1초 = 1시간).</summary>
        public const double OrbitMinWarpCap = 3600.0;

        public static double OrbitWarpCap(double orbitPeriod)
            => System.Math.Max(OrbitMinWarpCap, orbitPeriod / OrbitMinRealSecondsPerTurn);
        /// <summary>
        /// 천체 곁에서(따라가기 · 다가가는 중 · 선회) 배속 상한: 그 천체가 한 바퀴 자전하는 데 현실로 최소 이 시간(초) (2026-12-01).
        /// 지구면 약 ×21,500 — 1초에 약 90° 자전. 상한이 없으면 최고 배속(×525,600)에서 1초에 365바퀴 돌아 미친 듯 돌아 보인다.
        /// 다가가는 동안에도 배속이 이 아래로는 내려가지 않아서, 가는 중 · 붙은 뒤 자전 속도가 같다.
        /// </summary>
        public const double MinRealSecondsPerSpin = 4.0;

        /// <summary>자전 주기(초, 음수 = 역방향, 0 = 모름)로 정한 배속 상한. 모르면 상한 없음.</summary>
        public static double SpinWarpCap(double rotationPeriod)
        {
            var p = System.Math.Abs(rotationPeriod);
            return p > 0 ? System.Math.Max(OrbitMinWarpCap, p / MinRealSecondsPerSpin) : double.PositiveInfinity;
        }
        /// <summary>질량을 모르는 작은 천체의 밀도 (kg/m³) — 선회 속도 계산용.</summary>
        public const double DefaultDensity = 2000.0;
        /// <summary>충돌: 표면에서 이 거리 안으로는 못 들어간다 (m).</summary>
        public const double SurfaceClearance = 50.0;
    }
}
