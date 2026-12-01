namespace SolarVoyage.Core.Bodies
{
    /// <summary>소행성 궤도 분류 (목록 트리의 묶음).</summary>
    public enum MinorClass
    {
        NearEarth,
        MarsCrosser,
        MainBelt,
        JupiterTrojan,
        Centaur,
        KuiperBelt,
        ScatteredDisk,
        Other,
    }

    /// <summary>
    /// JPL SBDB 궤도 분류 기준 (a = 긴반지름 AU, q = 근일점 거리 AU, e = 이심률):
    ///   근지구 (NEO: Atira · Aten · Apollo · Amor)  q &lt; 1.3
    ///   화성 횡단 (MCA)                            1.3 ≤ q &lt; 1.666, a &lt; 3.2
    ///   소행성대 (IMB · MBA · OMB = 안쪽 · 가운데 · 바깥)  a &lt; 4.6 (위 둘이 아닌 것)
    ///   목성 트로이군 (TJN)                        4.6 ≤ a &lt; 5.5, e &lt; 0.3
    ///   켄타우루스 (CEN)                           5.5 ≤ a &lt; 30.1
    ///   해왕성 바깥 (TNO)                          a ≥ 30.1 → 50 AU까지 카이퍼 벨트, 그 바깥은 산란 원반 · 분리 천체
    /// 4.6 ≤ a &lt; 5.5이면서 e ≥ 0.3인 것 (목성 역행 공궤도 천체 등)은 JPL에서도 "기타"라 목록에 넣지 않는다.
    /// </summary>
    public static class MinorClasses
    {
        public static MinorClass Classify(double aAu, double e)
        {
            var q = aAu * (1 - e);
            if (q < 1.3) return MinorClass.NearEarth;
            if (aAu < 3.2 && q < 1.666) return MinorClass.MarsCrosser;
            if (aAu < 4.6) return MinorClass.MainBelt;
            if (aAu < 5.5) return e < 0.3 ? MinorClass.JupiterTrojan : MinorClass.Other;
            if (aAu < 30.1) return MinorClass.Centaur;
            return aAu <= 50 ? MinorClass.KuiperBelt : MinorClass.ScatteredDisk;
        }

        public static string Name(MinorClass c) => c switch
        {
            MinorClass.NearEarth => "근지구 소행성",
            MinorClass.MarsCrosser => "화성 횡단 소행성",
            MinorClass.MainBelt => "주 소행성대",
            MinorClass.JupiterTrojan => "목성 트로이군",
            MinorClass.Centaur => "켄타우루스 천체",
            MinorClass.KuiperBelt => "카이퍼 벨트",
            MinorClass.ScatteredDisk => "산란 원반 · 분리 천체",
            _ => "기타 소천체",
        };

        /// <summary>트리에서 행성 사이 어디에 둘지 (AU, 행성 긴반지름과 같이 정렬).</summary>
        public static double SortKeyAu(MinorClass c) => c switch
        {
            MinorClass.NearEarth => 1.1,      // 지구 다음
            MinorClass.MarsCrosser => 1.6,    // 화성 다음
            MinorClass.MainBelt => 2.7,
            MinorClass.JupiterTrojan => 5.25, // 목성 다음
            MinorClass.Centaur => 10,         // 목성 ~ 해왕성 사이를 오간다 (토성 다음)
            MinorClass.KuiperBelt => 40,
            MinorClass.ScatteredDisk => 60,
            _ => 1e9,
        };
    }
}
