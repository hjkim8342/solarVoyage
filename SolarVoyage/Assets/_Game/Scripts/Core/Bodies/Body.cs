using System.Collections.Generic;
using SolarVoyage.Core.Math;
using UnityEngine;

namespace SolarVoyage.Core.Bodies
{
    public enum BodyKind
    {
        Star,
        Planet,
        Moon,
        DwarfPlanet,
        Asteroid,
        TransNeptunian,
        Comet,
    }

    /// <summary>천체 하나. 위치는 SolarSystem.Update가 시각마다 채운다.</summary>
    public sealed class Body
    {
        public string Id { get; }
        /// <summary>화면 이름 (한국어).</summary>
        public string Name { get; }
        public string English { get; }
        public BodyKind Kind { get; }
        public Body Parent { get; }
        public List<Body> Children { get; } = new();

        /// <summary>평균 반지름 (m).</summary>
        public double Radius { get; }
        /// <summary>적도 · 극 반지름 (m). 납작한 정도를 그릴 때 쓴다.</summary>
        public double EquatorialRadius { get; }
        public double PolarRadius { get; }
        /// <summary>GM (m³/s²). 모르면 밀도로 추정.</summary>
        public double Gm { get; }
        public bool SizeEstimated { get; }
        /// <summary>GM을 몰라서 밀도(2 g/cm³)로 가정한 값이면 true.</summary>
        public bool MassEstimated { get; internal set; }
        /// <summary>관측 등급 설명 (02 문서).</summary>
        public string Grade { get; }

        public IOrbit Orbit { get; }
        /// <summary>근사 궤도 요소 (정밀 위치를 덮어쓰기 전): 궤도 분류 · 소천체 점 비교용.</summary>
        public IOrbit BasicOrbit => Orbit is PreciseOrbit p ? p.Basic : Orbit;
        public IRotation Rotation { get; }

        /// <summary>태양 중심 위치 (게임 좌표, m).</summary>
        public Vec3d Position { get; internal set; }
        /// <summary>태양 중심 속도 (m/s). 위치 차분으로 구한다.</summary>
        public Vec3d Velocity { get; internal set; }
        public Quaternion Orientation { get; internal set; } = Quaternion.identity;

        /// <summary>공격으로 부서지는 시각 (09 문서). 안 부서지면 무한.</summary>
        public double DestroyedAt { get; internal set; } = double.PositiveInfinity;
        /// <summary>원래 궤도를 벗어나 있다 (지금 시각).</summary>
        public bool Drifting { get; internal set; }
        /// <summary>지금 부서져 있다. 위치는 파편 구름의 중심으로 계속 계산한다.</summary>
        public bool Destroyed { get; internal set; }
        private List<SolarVoyage.Core.Impact.FreeMotion> _free;

        /// <summary>원래 궤도를 벗어나 있으면 그 움직임, 아니면 null.</summary>
        public SolarVoyage.Core.Impact.FreeMotion FreeAt(double t)
        {
            if (_free != null)
                for (var i = _free.Count - 1; i >= 0; i--)
                    if (t >= _free[i].Since)
                        return _free[i];
            return null;
        }

        internal void AddFree(SolarVoyage.Core.Impact.FreeMotion m) => (_free ??= new()).Add(m);
        internal void ClearFree() => _free = null;

        /// <summary>목록(트리) 순서용: 태양에서의 궤도 긴반지름 또는 부모에서의 거리 (m).</summary>
        public double SortKey { get; }

        public Body(string id, string name, string english, BodyKind kind, Body parent, double radius, double eqRadius,
            double polarRadius, double gm, bool sizeEstimated, string grade, IOrbit orbit, IRotation rotation, double sortKey)
        {
            Id = id;
            Name = name;
            English = english;
            Kind = kind;
            Parent = parent;
            Radius = radius;
            EquatorialRadius = eqRadius;
            PolarRadius = polarRadius;
            Gm = gm;
            SizeEstimated = sizeEstimated;
            Grade = grade;
            Orbit = orbit;
            Rotation = rotation;
            SortKey = sortKey;
            parent?.Children.Add(this);
        }

        public bool IsMinor => Kind == BodyKind.Asteroid || Kind == BodyKind.TransNeptunian || Kind == BodyKind.DwarfPlanet || Kind == BodyKind.Comet;

        public override string ToString() => Name;
    }
}
