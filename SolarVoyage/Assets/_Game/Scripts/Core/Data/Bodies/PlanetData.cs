namespace SolarVoyage.Core.Data.Bodies
{
    /// <summary>JPL 근사 궤도 요소 표 2a · 2b (기원전 3000 ~ 서기 3000년, J2000 황도 기준). Standish &amp; Williams (1992).</summary>
    public readonly struct StandishElements
    {
        public readonly double A, ADot, E, EDot, I, IDot, L, LDot, Peri, PeriDot, Node, NodeDot;
        public readonly double B, C, S, F;

        public StandishElements(double a, double e, double i, double l, double peri, double node,
            double aDot, double eDot, double iDot, double lDot, double periDot, double nodeDot,
            double b = 0, double c = 0, double s = 0, double f = 0)
        {
            A = a; E = e; I = i; L = l; Peri = peri; Node = node;
            ADot = aDot; EDot = eDot; IDot = iDot; LDot = lDot; PeriDot = periDot; NodeDot = nodeDot;
            B = b; C = c; S = s; F = f;
        }
    }

    /// <summary>IAU 자전 모델 (WGCCRE 2015, Archinal et al. 2018): 북극 적경 · 적위와 본초 자오선 W (도, T = 세기, d = 일).</summary>
    public readonly struct IauRotationData
    {
        public readonly double Ra0, RaRate, Dec0, DecRate, W0, WRate;

        public IauRotationData(double ra0, double raRate, double dec0, double decRate, double w0, double wRate)
        {
            Ra0 = ra0; RaRate = raRate; Dec0 = dec0; DecRate = decRate; W0 = w0; WRate = wRate;
        }
    }

    public readonly struct PlanetRecord
    {
        public readonly string Id, Name, English;
        /// <summary>평균 · 적도 · 극 반지름 (km).</summary>
        public readonly double MeanRadiusKm, EquatorialRadiusKm, PolarRadiusKm;
        /// <summary>GM (km³/s²).</summary>
        public readonly double GmKm3s2;
        public readonly StandishElements Elements;
        public readonly IauRotationData Rotation;

        public PlanetRecord(string id, string name, string english, double meanR, double eqR, double polR, double gm,
            StandishElements elements, IauRotationData rotation)
        {
            Id = id; Name = name; English = english; MeanRadiusKm = meanR; EquatorialRadiusKm = eqR; PolarRadiusKm = polR;
            GmKm3s2 = gm; Elements = elements; Rotation = rotation;
        }
    }

    /// <summary>
    /// 태양과 행성 8개. 궤도: JPL "Approximate Positions of the Planets" 표 2a/2b.
    /// 크기 · GM: JPL SSD 행성 물리량, IAU 2015. 자전: IAU WGCCRE 2015.
    /// 지구는 지구-달 질량 중심 궤도에서 달 위치로 나눠 구한다 (EarthMoonMassRatio).
    /// </summary>
    public static class PlanetData
    {
        public const double SunRadiusKm = 695_700.0;
        public const double SunGmKm3s2 = 132_712_440_041.279;
        public static readonly IauRotationData SunRotation = new(286.13, 0, 63.87, 0, 84.176, 14.1844000);

        /// <summary>달 질량 / (지구 + 달 질량).</summary>
        public const double MoonMassFraction = 4902.800118 / (398600.435507 + 4902.800118);

        /// <summary>달: IAU 간단 모델 (주기 항 생략).</summary>
        public static readonly IauRotationData MoonRotation = new(269.9949, 0.0031, 66.5392, 0.0130, 38.3213, 13.17635815);

        public static readonly PlanetRecord[] Planets =
        {
            new("mercury", "수성", "Mercury", 2439.4, 2440.53, 2438.26, 22031.868551,
                new StandishElements(0.38709843, 0.20563661, 7.00559432, 252.25166724, 77.45771895, 48.33961819,
                    0.00000000, 0.00002123, -0.00590158, 149472.67486623, 0.15940013, -0.12214182),
                new IauRotationData(281.0103, -0.0328, 61.4155, -0.0049, 329.5988, 6.1385108)),
            new("venus", "금성", "Venus", 6051.8, 6051.8, 6051.8, 324858.592,
                new StandishElements(0.72332102, 0.00676399, 3.39777545, 181.97970850, 131.76755713, 76.67261496,
                    -0.00000026, -0.00005107, 0.00043494, 58517.81560260, 0.05679648, -0.27274174),
                new IauRotationData(272.76, 0, 67.16, 0, 160.20, -1.4813688)),
            new("earth", "지구", "Earth", 6371.0084, 6378.1366, 6356.7519, 398600.435507,
                new StandishElements(1.00000018, 0.01673163, -0.00054346, 100.46691572, 102.93005885, -5.11260389,
                    -0.00000003, -0.00003661, -0.01337178, 35999.37306329, 0.31795260, -0.24123856),
                new IauRotationData(0.00, -0.641, 90.00, -0.557, 190.147, 360.9856235)),
            new("mars", "화성", "Mars", 3389.5, 3396.19, 3376.20, 42828.375816,
                new StandishElements(1.52371243, 0.09336511, 1.85181869, -4.56813164, -23.91744784, 49.71320984,
                    0.00000097, 0.00009149, -0.00724757, 19140.29934243, 0.45223625, -0.26852431),
                new IauRotationData(317.68143, -0.1061, 52.88650, -0.0609, 176.630, 350.89198226)), // IAU 2009: 2015 값은 큰 주기 항(±1.6°)을 빼면 극이 1.3° 어긋난다
            new("jupiter", "목성", "Jupiter", 69911, 71492, 66854, 126686531.9,
                new StandishElements(5.20248019, 0.04853590, 1.29861416, 34.33479152, 14.27495244, 100.29282654,
                    -0.00002864, 0.00018026, -0.00322699, 3034.90371757, 0.18199196, 0.13024619,
                    -0.00012452, 0.06064060, -0.35635438, 38.35125000),
                new IauRotationData(268.056595, -0.006499, 64.495303, 0.002413, 284.95, 870.5360000)),
            new("saturn", "토성", "Saturn", 58232, 60268, 54364, 37931206.23,
                new StandishElements(9.54149883, 0.05550825, 2.49424102, 50.07571329, 92.86136063, 113.63998702,
                    -0.00003065, -0.00032044, 0.00451969, 1222.11494724, 0.54179478, -0.25015002,
                    0.00025899, -0.13434469, 0.87320147, 38.35125000),
                new IauRotationData(40.589, -0.036, 83.537, -0.004, 38.90, 810.7939024)),
            new("uranus", "천왕성", "Uranus", 25362, 25559, 24973, 5793951.3,
                new StandishElements(19.18797948, 0.04685740, 0.77298127, 314.20276625, 172.43404441, 73.96250215,
                    -0.00020455, -0.00001550, -0.00180155, 428.49512595, 0.09266985, 0.05739699,
                    0.00058331, -0.97731848, 0.17689245, 7.67025000),
                new IauRotationData(257.311, 0, -15.175, 0, 203.81, -501.1600928)),
            new("neptune", "해왕성", "Neptune", 24622, 24764, 24341, 6835099.97,
                new StandishElements(30.06952752, 0.00895439, 1.77005520, 304.22289287, 46.68158724, 131.78635853,
                    0.00006447, 0.00000818, 0.00022400, 218.46515314, 0.01009938, -0.00606302,
                    -0.00041348, 0.68346318, -0.10162547, 7.67025000),
                new IauRotationData(299.36, 0, 43.46, 0, 249.978, 541.1397757)),
        };

        /// <summary>왜행성 · 소행성 중 IAU 자전 모델이 있는 것 (MPC 번호 → 모델).</summary>
        public static IauRotationData? MinorRotation(int number) => number switch
        {
            1 => new IauRotationData(291.418, 0, 66.764, 0, 170.650, 952.1532),
            4 => new IauRotationData(309.031, 0, 42.235, 0, 285.39, 1617.3329428),
            134340 => new IauRotationData(132.993, 0, -6.163, 0, 302.695, 56.3625225),
            _ => null,
        };

        /// <summary>명왕성 북극 (위성 궤도 "equatorial" 기준면).</summary>
        public const double PlutoPoleRa = 132.993, PlutoPoleDec = -6.163;
        public const double PlutoGmKm3s2 = 869.3;
    }
}
