using System;
using System.Collections.Generic;
using System.Linq;
using SolarVoyage.Core.Data.Bodies;
using SolarVoyage.Core.Data.Tuning;
using SolarVoyage.Core.Math;
using UnityEngine;

namespace SolarVoyage.Core.Bodies
{
    /// <summary>소행성 지대 (트리 2단, 하나씩 목록에 올리지 않는다 — 04 문서).</summary>
    public sealed class BeltRegion
    {
        public string Id { get; }
        public string Name { get; }
        public double InnerRadius { get; }
        public double OuterRadius { get; }
        /// <summary>트리 순서용 (가운데 거리).</summary>
        public double SortKey => (InnerRadius + OuterRadius) / 2;
        /// <summary>정보 창: 이 지대에 있는 이름 있는 천체.</summary>
        public List<Body> Notable { get; } = new();

        public BeltRegion(string id, string name, double inner, double outer)
        {
            Id = id;
            Name = name;
            InnerRadius = inner;
            OuterRadius = outer;
        }

        /// <summary>지대 안에서 from에 가장 가까운 지점 (황도면 위 고리로 본다).</summary>
        public Vec3d NearestPoint(Vec3d from)
        {
            var flat = new Vec3d(from.x, 0, from.z);
            var r = flat.Magnitude;
            var dir = r > 1 ? flat / r : new Vec3d(1, 0, 0);
            var target = System.Math.Clamp(r, InnerRadius, OuterRadius);
            return dir * target;
        }
    }

    /// <summary>태양계 전체: 천체 목록과 시각별 위치.</summary>
    public sealed class SolarSystem
    {
        public Body Sun { get; private set; }
        public List<Body> Bodies { get; } = new();
        public List<Body> Planets { get; } = new();
        public BeltRegion MainBelt { get; private set; }
        public BeltRegion KuiperBelt { get; private set; }
        public string SatelliteSource { get; private set; }
        public double Time { get; private set; } = double.NaN;

        /// <summary>공격 · 충돌 기록 (09 문서).</summary>
        public Impact.ImpactSystem Impacts { get; }

        private SolarSystem() => Impacts = new Impact.ImpactSystem(this);

        private readonly Dictionary<string, Body> _byId = new();
        private PreciseEphemeris _precise;

        public Body Find(string id) => _byId.TryGetValue(id, out var b) ? b : null;

        /// <param name="precise">정밀 위치 (없으면 근사 궤도만)</param>
        public static SolarSystem Build(string satellitesJson, string minorJson, PreciseEphemeris precise = null)
        {
            var s = new SolarSystem { _precise = precise ?? new PreciseEphemeris() };
            s.BuildPlanets();
            if (!string.IsNullOrEmpty(satellitesJson))
                s.AddSatellites(JsonUtility.FromJson<SatelliteFile>(satellitesJson));
            s.MainBelt = new BeltRegion("main_belt", "주 소행성대", WorldTuning.MainBeltInnerAu * Units.AU, WorldTuning.MainBeltOuterAu * Units.AU);
            s.KuiperBelt = new BeltRegion("kuiper_belt", "카이퍼 벨트", WorldTuning.KuiperInnerAu * Units.AU, WorldTuning.KuiperOuterAu * Units.AU);
            if (!string.IsNullOrEmpty(minorJson))
                s.AddMinor(JsonUtility.FromJson<MinorFile>(minorJson));
            s.Update(0);
            return s;
        }

        /// <summary>
        /// 이름 있는 소천체 목록의 i번째를 천체로 넣는다 (이미 있으면 그것). 크기는 밝기(H)로 추정, 질량은 밀도 가정,
        /// 자전은 모른다.
        /// </summary>
        public Body Materialize(MinorCatalog cat, int i)
        {
            var id = cat.Id(i);
            var existing = Find(id);
            if (existing != null)
                return existing;
            var orbit = _precise.Wrap(id, cat.Orbit(i), Sun.Gm);
            var radius = MinorCatalog.DiameterFromH(cat.H(i)) * 500; // km 지름 → m 반지름
            var kind = cat.SemiMajorAxisAu(i) >= 30 ? BodyKind.TransNeptunian : BodyKind.Asteroid;
            var b = Add(new Body(id, cat.Name(i), cat.Name(i), kind, Sun, radius, radius, radius, EstimateGm(radius), true,
                "궤도 · 밝기만 알려짐 (크기는 밝기로 추정)", orbit, new SimpleSpin(cat.Number(i), 0), orbit.SemiMajorAxis));
            b.MassEstimated = true;
            if (!double.IsNaN(Time))
            {
                b.Position = Sun.Position + orbit.RelativePosition(Time);
                b.Velocity = VelocityAt(b, Time);
                b.Orientation = b.Rotation.Orientation(b, Time);
            }
            return b;
        }

        /// <summary>
        /// 혜성 목록의 i번째를 천체로 넣는다 (이미 있으면 그것). 핵 크기를 모르면 반지름 1 km로 가정,
        /// 질량은 혜성 핵 밀도(약 530 kg/m³)로 가정한다.
        /// </summary>
        public Body MaterializeComet(CometCatalog cat, int i)
        {
            var id = cat.Id(i);
            var existing = Find(id);
            if (existing != null)
                return existing;
            var orbit = _precise.Wrap(id, cat.Orbit(i), Sun.Gm);
            var known = cat.DiameterKm(i) > 0;
            var radius = known ? cat.DiameterKm(i) * 500 : CometCatalog.AssumedRadius;
            var gm = Units.GravConst * CometCatalog.AssumedDensity * 4.0 / 3.0 * System.Math.PI * radius * radius * radius;
            var b = Add(new Body(id, cat.Name(i), cat.Designation(i), BodyKind.Comet, Sun, radius, radius, radius, gm, !known,
                known ? "궤도 · 핵 크기 측정 (질량은 밀도 가정)" : "궤도만 알려짐 (핵 크기 · 질량은 가정)", orbit,
                new SimpleSpin(cat.Id(i).GetHashCode(), cat.RotationHours(i) * 3600), orbit.SemiMajorAxis));
            b.MassEstimated = true;
            if (!double.IsNaN(Time))
            {
                b.Position = Sun.Position + orbit.RelativePosition(Time);
                b.Velocity = VelocityAt(b, Time);
                b.Orientation = b.Rotation.Orientation(b, Time);
            }
            return b;
        }

        private Body Add(Body b)
        {
            Bodies.Add(b);
            _byId[b.Id] = b;
            return b;
        }

        private void BuildPlanets()
        {
            var sunR = PlanetData.SunRadiusKm * 1000;
            Sun = Add(new Body("sun", "태양", "Sun", BodyKind.Star, null, sunR, sunR, sunR, PlanetData.SunGmKm3s2 * 1e9, false,
                ObservationGrades.For("Sun", "star"), new FixedOrbit(), new IauRotation(PlanetData.SunRotation), 0));
            foreach (var p in PlanetData.Planets)
            {
                var basic = new PlanetOrbit(p.Elements);
                var mu = (PlanetData.SunGmKm3s2 + p.GmKm3s2) * 1e9;
                IOrbit orbit = p.Id == "earth" ? new EarthOrbit(_precise.Wrap("emb", basic, mu)) : _precise.Wrap(p.Id, basic, mu);
                var body = Add(new Body(p.Id, p.Name, p.English, BodyKind.Planet, Sun, p.MeanRadiusKm * 1000,
                    p.EquatorialRadiusKm * 1000, p.PolarRadiusKm * 1000, p.GmKm3s2 * 1e9, false,
                    ObservationGrades.For(p.English, "planet"), orbit, new IauRotation(p.Rotation), basic.SemiMajorAxis));
                Planets.Add(body);
            }
        }

        private void AddSatellites(SatelliteFile file)
        {
            SatelliteSource = file.source;
            foreach (var r in file.satellites)
            {
                if (r.parent == "Pluto")
                    continue; // 명왕성 위성은 명왕성(소천체)을 만든 뒤 붙인다
                var parent = Bodies.FirstOrDefault(b => b.English == r.parent);
                if (parent == null)
                    continue;
                AddSatellite(r, parent);
            }
            _pendingPluto = file.satellites.Where(r => r.parent == "Pluto").ToArray();
        }

        private SatelliteRecord[] _pendingPluto = Array.Empty<SatelliteRecord>();

        private void AddSatellite(SatelliteRecord r, Body parent)
        {
            var frame = r.frame switch
            {
                "Laplace" => SatelliteFrame.Laplace,
                "equatorial" => SatelliteFrame.Equatorial,
                _ => SatelliteFrame.Ecliptic,
            };
            double poleRa = r.poleRaDeg, poleDec = r.poleDecDeg;
            if (frame == SatelliteFrame.Equatorial || (frame == SatelliteFrame.Laplace && poleRa == 0 && poleDec == 0))
                ParentPole(parent, out poleRa, out poleDec);
            var id = "sat_" + r.code;
            IOrbit orbit = new SatelliteOrbit(r.aKm, r.e, r.periDeg, r.meanAnomalyDeg, r.iDeg, r.nodeDeg, r.periodDays,
                r.apsisPeriodYears, r.nodePeriodYears, r.epochJd, frame, poleRa, poleDec);
            var radius = r.radiusKm * 1000;
            var gm = r.gmKm3s2 > 0 ? r.gmKm3s2 * 1e9 : EstimateGm(radius);
            orbit = _precise.Wrap(id, orbit, parent.Gm + gm);
            IRotation rot;
            if (r.en == "Moon")
                rot = new LunarRotation(PlanetData.MoonRotation);
            else if (radius >= 150_000 || IsKnownSynchronous(r.en, r.aKm, parent))
                rot = new SynchronousRotation(orbit.Period);
            else
                rot = new SimpleSpin(r.code, 10 * 3600);
            var moon = Add(new Body(id, r.name, r.en, BodyKind.Moon, parent, radius, radius, radius, gm, r.radiusEstimated,
                ObservationGrades.For(r.en, "moon"), orbit, rot, orbit.SemiMajorAxis));
            moon.MassEstimated = !(r.gmKm3s2 > 0);
            if (r.en == "Moon" && parent.Orbit is EarthOrbit eo)
                eo.Moon = orbit;
        }

        /// <summary>안쪽 규칙 위성(부모 반지름의 약 100배 안, 큰 것)은 조석 고정으로 본다.</summary>
        private static bool IsKnownSynchronous(string en, double aKm, Body parent)
            => aKm * 1000 < parent.Radius * 100 && en is not ("Hyperion");

        private static void ParentPole(Body parent, out double ra, out double dec)
        {
            switch (parent.English)
            {
                case "Pluto":
                    ra = PlanetData.PlutoPoleRa; dec = PlanetData.PlutoPoleDec; return;
                default:
                    var p = PlanetData.Planets.FirstOrDefault(x => x.English == parent.English);
                    ra = p.Rotation.Ra0; dec = p.Rotation.Dec0; return;
            }
        }

        /// <summary>
        /// 탐사선 · 위성 궤도로 질량을 잰 소천체의 GM (km³/s²). 0 = 모름.
        /// 세레스 · 베스타: Dawn, 베누: OSIRIS-REx, 류구: 하야부사2, 이토카와: 하야부사, 에로스: NEAR,
        /// 에리스 · 하우메아: 위성 궤도, 팔라스: 근접 섭동.
        /// </summary>
        private static double KnownMinorGmKm3s2(int number) => number switch
        {
            1 => 62.6284,
            2 => 13.63,
            4 => 17.2882,
            433 => 4.463e-4,
            25143 => 2.1e-9,
            101955 => 4.892e-9,
            162173 => 3.0e-8,
            136199 => 1108.0,
            136108 => 267.4,
            _ => 0,
        };

        private static double EstimateGm(double radius)
            => Units.GravConst * NavigationTuning.DefaultDensity * 4.0 / 3.0 * System.Math.PI * radius * radius * radius;

        private void AddMinor(MinorFile file)
        {
            foreach (var r in file.bodies)
            {
                IOrbit orbit = new HeliocentricOrbit(r.aAu, r.e, r.iDeg, r.nodeDeg, r.periDeg, r.meanAnomalyDeg, r.meanMotionDegPerDay, r.epochJd);
                var kind = r.kind switch
                {
                    "dwarf" => BodyKind.DwarfPlanet,
                    "tno" => BodyKind.TransNeptunian,
                    _ => BodyKind.Asteroid,
                };
                var radius = r.radiusKm * 1000;
                var knownGm = r.en == "Pluto" ? PlanetData.PlutoGmKm3s2 : KnownMinorGmKm3s2(r.number);
                var gm = knownGm > 0 ? knownGm * 1e9 : EstimateGm(radius);
                orbit = _precise.Wrap("mp_" + r.number, orbit, Sun.Gm + gm);
                var iau = PlanetData.MinorRotation(r.number);
                IRotation rot = iau.HasValue ? new IauRotation(iau.Value) : new SimpleSpin(r.number, r.rotationHours * 3600);
                var b = Add(new Body("mp_" + r.number, r.name, r.en, kind, Sun, radius, radius, radius, gm, false,
                    ObservationGrades.For(r.en, r.kind), orbit, rot, orbit.SemiMajorAxis));
                b.MassEstimated = !(knownGm > 0);
                var belt = r.aAu < 6 ? MainBelt : KuiperBelt;
                if (r.aAu >= WorldTuning.MainBeltInnerAu && r.aAu <= WorldTuning.MainBeltOuterAu || r.aAu >= WorldTuning.KuiperInnerAu)
                    belt.Notable.Add(b);
                if (r.en == "Pluto")
                    foreach (var sat in _pendingPluto)
                        AddSatellite(sat, b);
            }
        }

        /// <summary>시각(J2000 초)의 위치 · 자세를 모두 계산한다. 부모가 먼저 계산되도록 목록 순서가 부모 → 자식이다.</summary>
        public void Update(double t)
        {
            var dt = double.IsNaN(Time) ? 0 : t - Time;
            foreach (var b in Bodies)
            {
                b.Destroyed = t >= b.DestroyedAt;
                var free = b.FreeAt(t);
                b.Drifting = free != null || b.Parent is { Drifting: true };
                if (free != null)
                {
                    free.At(t, out var fr, out var fv);
                    b.Position = fr;
                    b.Velocity = fv;
                    b.Orientation = b.Rotation.Orientation(b, t);
                    continue;
                }
                var pos = b.Parent == null ? b.Orbit.RelativePosition(t) : b.Parent.Position + b.Orbit.RelativePosition(t);
                if (dt != 0 && System.Math.Abs(dt) < 3600)
                    b.Velocity = (pos - b.Position) / dt;
                else if (dt != 0 || double.IsNaN(Time))
                    b.Velocity = VelocityAt(b, t);
                b.Position = pos;
                b.Orientation = b.Rotation.Orientation(b, t);
            }
            Time = t;
            Impacts.MoveGhosts(t);
        }

        /// <summary>천체의 궤도가 바뀐 뒤 같은 시각을 다시 계산한다.</summary>
        internal void Refresh()
        {
            if (double.IsNaN(Time))
                return;
            var t = Time;
            Time = double.NaN;
            Update(t);
        }

        /// <summary>태양 중심 속도 (수치 미분, 1초).</summary>
        public static Vec3d VelocityAt(Body b, double t)
        {
            if (b.FreeAt(t) is { } free)
            {
                free.At(t, out _, out var v);
                return v;
            }
            var p1 = AbsolutePosition(b, t + 0.5);
            var p0 = AbsolutePosition(b, t - 0.5);
            return p1 - p0;
        }

        /// <summary>다른 시각의 태양 중심 위치 (캐시 없이 계산).</summary>
        public static Vec3d AbsolutePosition(Body b, double t)
        {
            var p = Vec3d.Zero;
            for (var x = b; x != null; x = x.Parent)
            {
                if (x.FreeAt(t) is { } free)
                {
                    free.At(t, out var r, out _);
                    return p + r;
                }
                p += x.Orbit.RelativePosition(t);
            }
            return p;
        }

        /// <summary>트리 3단: 위성을 큰 순서로 (고정).</summary>
        public static IEnumerable<Body> MoonsOf(Body planet)
            => planet.Children.Where(c => c.Kind == BodyKind.Moon).OrderByDescending(c => c.Radius).ThenBy(c => c.SortKey);
    }
}
