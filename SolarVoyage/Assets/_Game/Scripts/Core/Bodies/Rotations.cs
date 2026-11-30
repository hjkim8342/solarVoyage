using SolarVoyage.Core.Data.Bodies;
using SolarVoyage.Core.Math;
using UnityEngine;

namespace SolarVoyage.Core.Bodies
{
    /// <summary>천체 자세 (로컬 +y = 북극, +x = 경도 0°). 시각만 넣으면 바로 나온다 — 배속과 상관없이 정확.</summary>
    public interface IRotation
    {
        Quaternion Orientation(Body body, double secondsSinceJ2000);
        /// <summary>자전 주기 (초, 음수면 역방향). 모르면 0.</summary>
        double Period { get; }
    }

    public sealed class IauRotation : IRotation
    {
        private readonly IauRotationData _d;

        public IauRotation(IauRotationData d) => _d = d;

        public double Period => _d.WRate != 0 ? 360.0 / _d.WRate * Units.Day : 0;

        public Quaternion Orientation(Body body, double t)
        {
            var T = t / Units.JulianCentury;
            var d = t / Units.Day;
            var ra = (_d.Ra0 + _d.RaRate * T) * Units.DegToRad;
            var dec = (_d.Dec0 + _d.DecRate * T) * Units.DegToRad;
            var w = ((_d.W0 + _d.WRate * d) % 360.0) * Units.DegToRad;
            return Frames.BodyRotation(ra, dec, w);
        }
    }

    /// <summary>동주기 자전 (조석 고정): 경도 0°가 늘 부모를 향하고, 북극은 공전면의 북쪽.</summary>
    public sealed class SynchronousRotation : IRotation
    {
        private readonly double _period;

        public SynchronousRotation(double orbitPeriod) => _period = orbitPeriod;

        public double Period => _period;

        public Quaternion Orientation(Body body, double t)
        {
            if (body.Parent == null)
                return Quaternion.identity;
            var rel = body.Orbit.RelativePosition(t);
            var ahead = body.Orbit.RelativePosition(t + System.Math.Max(1.0, System.Math.Abs(_period) / 1000.0));
            var toParent = (-rel).Normalized;
            // 공전 방향 × 반지름 → 공전면 북쪽 (게임 좌표의 외적은 왼손 방향이므로 순서를 바꾼다)
            var north = Vec3d.Cross(ahead - rel, rel).Normalized;
            if (north.SqrMagnitude < 0.5)
                north = Vec3d.Up;
            var east = Vec3d.Cross(toParent, north);
            return Quaternion.LookRotation(east.ToVector3(), north.ToVector3());
        }
    }

    /// <summary>정보가 없는 작은 천체: 고정된 축으로 일정하게 돈다 (축은 이름으로 정한 씨앗).</summary>
    public sealed class SimpleSpin : IRotation
    {
        private readonly Quaternion _axis;
        private readonly double _period;

        public SimpleSpin(int seed, double periodSeconds)
        {
            var rng = new System.Random(seed);
            _axis = Quaternion.Euler((float)(rng.NextDouble() * 180 - 90), (float)(rng.NextDouble() * 360), 0f);
            _period = periodSeconds;
        }

        public double Period => _period;

        public Quaternion Orientation(Body body, double t)
        {
            var angle = _period != 0 ? (t / _period % 1.0) * 360.0 : 0;
            return _axis * Quaternion.AngleAxis((float)angle, Vector3.up);
        }
    }
}
