using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Flight;
using SolarVoyage.Core.Math;

namespace SolarVoyage.Core.Data.Tuning
{
    /// <summary>천체 소리: 어떤 천체가 어떤 소리를 내고, 얼마나 가까우면 들리는지.</summary>
    public static class SoundTuning
    {
        /// <summary>멈추는 거리(반지름 3배)의 이 배수 안이면 가장 크게.</summary>
        public const double FullWithin = 1.3;
        /// <summary>이 배수 밖이면 안 들린다 (반지름의 약 42배).</summary>
        public const double SilentBeyond = 14;

        /// <summary>천체마다의 소리 이름 (Resources/Audio). 행성 · 태양은 저마다, 나머지는 바위 · 얼음 · 혜성.</summary>
        public static string ClipFor(Body b)
        {
            switch (b.Kind)
            {
                case BodyKind.Star:
                case BodyKind.Planet:
                    return "body_" + b.Id;
                case BodyKind.Comet:
                    return "body_comet";
                case BodyKind.Moon:
                    // 목성 바깥 위성은 얼음이 많다. 이오는 화산 바위.
                    var host = b.Parent;
                    while (host?.Parent != null && host.Parent.Kind != BodyKind.Star)
                        host = host.Parent;
                    return b.English == "Io" || host == null || host.SortKey < IceLine ? "body_rocky" : "body_ice";
                default:
                    return b.SortKey < IceLine ? "body_rocky" : "body_ice";
            }
        }

        /// <summary>이 거리(태양에서) 밖의 작은 천체는 얼음으로 본다.</summary>
        private const double IceLine = 4.5 * Units.AU;

        /// <summary>듣는 곳에서 천체 중심까지의 거리 → 크기 0~1. 거리의 배율(로그)로 고르게 커진다.</summary>
        public static double Nearness(Body b, double distance)
        {
            var x = distance / ShipFlight.StopDistance(b);
            if (x <= FullWithin)
                return 1;
            if (x >= SilentBeyond)
                return 0;
            return 1 - System.Math.Log(x / FullWithin) / System.Math.Log(SilentBeyond / FullWithin);
        }
    }
}
