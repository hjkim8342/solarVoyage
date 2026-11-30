namespace SolarVoyage.Core.Math
{
    /// <summary>물리 상수와 단위.</summary>
    public static class Units
    {
        public const double DegToRad = System.Math.PI / 180.0;
        public const double RadToDeg = 180.0 / System.Math.PI;

        /// <summary>천문단위 (m), IAU 2012.</summary>
        public const double AU = 149_597_870_700.0;
        /// <summary>빛의 속도 (m/s).</summary>
        public const double C = 299_792_458.0;
        /// <summary>표준 중력 가속도 (m/s²).</summary>
        public const double G0 = 9.80665;
        /// <summary>만유인력 상수 (m³/kg/s²).</summary>
        public const double GravConst = 6.6743e-11;

        public const double Day = 86400.0;
        /// <summary>율리우스년 (s).</summary>
        public const double Year = 365.25 * Day;
        public const double JulianCentury = 36525.0 * Day;

        /// <summary>J2000.0의 율리우스일.</summary>
        public const double J2000Jd = 2451545.0;
    }
}
