using System;

namespace SolarVoyage.Core.Bodies
{
    // 데이터 팩(StreamingAssets/data) JSON 모양. tools/build_data.py가 만든다.

    [Serializable]
    public sealed class SatelliteFile
    {
        public string source;
        public SatelliteRecord[] satellites;
    }

    [Serializable]
    public sealed class SatelliteRecord
    {
        public string parent, name, en, frame;
        public int code;
        public double epochJd, aKm, e, periDeg, meanAnomalyDeg, iDeg, nodeDeg, periodDays, apsisPeriodYears, nodePeriodYears;
        public double poleRaDeg, poleDecDeg, gmKm3s2, radiusKm;
        public bool radiusEstimated;
    }

    [Serializable]
    public sealed class MinorFile
    {
        public string source;
        public MinorRecord[] bodies;
    }

    [Serializable]
    public sealed class MinorRecord
    {
        public int number;
        public string name, en, kind;
        public double radiusKm, rotationHours, H, epochJd, aAu, e, iDeg, nodeDeg, periDeg, meanAnomalyDeg, meanMotionDegPerDay;
    }
}
