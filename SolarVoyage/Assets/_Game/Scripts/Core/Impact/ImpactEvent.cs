using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Math;

namespace SolarVoyage.Core.Impact
{
    public enum AttackKind { Laser, Nuke, Summon, /// <summary>터진 태양에서 날아온 충격.</summary>
        Shell }

    public enum RockKind { Rock, Iron, Ice }

    /// <summary>소환해서 떨어뜨리는 것.</summary>
    public sealed class Impactor
    {
        public string Name { get; }
        public double Radius { get; }
        public double Gm { get; }
        public double Density => Gm / Units.GravConst / ImpactMath.Volume(Radius);
        /// <summary>복제한 천체 (직접 만든 소행성이면 null).</summary>
        public Body Source { get; }
        public RockKind Rock { get; }
        public bool IsStar { get; }

        public Impactor(string name, double radius, double gm, Body source = null, RockKind rock = RockKind.Rock, bool star = false)
        {
            Name = name;
            Radius = radius;
            Gm = gm;
            Source = source;
            Rock = rock;
            IsStar = star;
        }

        public static Impactor Asteroid(double diameter, RockKind kind)
        {
            var density = kind switch { RockKind.Iron => 7800.0, RockKind.Ice => 1000.0, _ => 3000.0 };
            var r = diameter / 2;
            return new Impactor(kind switch { RockKind.Iron => "철 소행성", RockKind.Ice => "혜성 (얼음)", _ => "암석 소행성" },
                r, Units.GravConst * density * ImpactMath.Volume(r), null, kind);
        }

        public static Impactor Copy(Body b) => new(b.Name, b.Radius, b.Gm, b, star: b.Kind == BodyKind.Star);

        /// <summary>적색왜성: 프록시마 센타우리 (태양 질량의 0.122배, 반지름의 0.154배).</summary>
        public static Impactor RedDwarf(Body sun) => new("적색왜성", sun.Radius * 0.154, sun.Gm * 0.122, sun, star: true);

        /// <summary>목표보다 큰 것은 떨어뜨릴 수 없다 (같은 크기까지는 된다). 별은 태양에만.</summary>
        public bool Allowed(Body target) => Radius <= target.Radius * 1.000001 && (!IsStar || target.Kind == BodyKind.Star);
    }

    /// <summary>공격 한 번. 보이는 것은 모두 (이 기록, 지금 시각)으로만 정해진다 — 배속 · 되감기에도 같은 장면이 나온다.</summary>
    public sealed class ImpactEvent
    {
        public AttackKind Kind { get; internal set; }
        public Body Target { get; internal set; }
        public Impactor Impactor { get; internal set; }
        /// <summary>쏜 시각 · 닿은 시각 (J2000 초).</summary>
        public double Launch { get; internal set; }
        public double Time { get; internal set; }
        /// <summary>맞은 곳: 천체에 붙은 좌표의 방향 (길이 1). 천체가 자전하면 같이 돈다.</summary>
        public Vec3d LocalHit { get; internal set; }
        /// <summary>닿는 순간 맞은 곳의 방향 (태양계 좌표) · 날아온 방향.</summary>
        public Vec3d Normal { get; internal set; }
        public Vec3d Incoming { get; internal set; }
        /// <summary>핵: 쏜 자리 (목표 중심 기준).</summary>
        public Vec3d From { get; internal set; }
        public double Speed { get; internal set; }
        public double Energy { get; internal set; }
        /// <summary>이 공격 하나의 에너지가 목표를 묶는 에너지의 몇 배인지.</summary>
        public double OwnRatio { get; internal set; }
        /// <summary>앞선 공격이 남긴 것까지 더한 배수. 등급과 장면은 이것으로 정한다.</summary>
        public double Ratio { get; internal set; }
        public int Grade { get; internal set; }
        /// <summary>이 공격 하나가 판 크레이터 반지름 (m).</summary>
        public double OwnCrater { get; internal set; }
        /// <summary>앞선 크레이터 안을 맞히면 판 부피가 더해져 커진다 (m).</summary>
        public double CraterRadius { get; internal set; }
        public int Seed { get; internal set; }
        /// <summary>이 공격을 일으킨 공격 (태양 폭발이 행성에 준 피해). 없으면 null.</summary>
        public ImpactEvent Cause { get; internal set; }

        /// <summary>날아오는 동안 그릴 천체 (소환만).</summary>
        public Body Ghost { get; internal set; }
        private ImpactScene _scene;
        public ImpactScene Scene => _scene ??= new ImpactScene(this);

        private ImpactFlash _flash;
        public ImpactFlash Flash => _flash ??= new ImpactFlash(this);

        private ImpactCooling _cooling;
        public ImpactCooling Cooling => _cooling ??= new ImpactCooling(this);

        /// <summary>쌓인 피해가 달라져 등급을 다시 정한다.</summary>
        internal void SetRatio(double ratio, double crater)
        {
            if (ratio == Ratio && crater == CraterRadius && Grade > 0)
                return;
            Ratio = ratio;
            CraterRadius = crater;
            Grade = ImpactMath.Grade(ratio);
            _scene = null;
            _cooling = null;
        }

        /// <summary>튀어 나간 것과 빛이 모두 사라졌다 (표면 자국만 남는다).</summary>
        public bool Over(double now) => !Destroys && now > Time + System.Math.Max(System.Math.Max(Scene.Length * 1.5, Flash.Peak + Flash.Fade * 8), Impactor == null ? 0 : Impactor.Radius * 3 / Speed);

        public bool Destroys => Grade >= 5;

        /// <summary>떨어지는 것의 중심 (목표 중심 기준, m). 닿기 전 · 파고드는 동안.</summary>
        public Vec3d ImpactorOffset(double t)
        {
            var s = (t - Time) * Speed;
            if (s > 0)
                s = Impactor.Radius * 1.6 * (1 - System.Math.Exp(-s / (Impactor.Radius * 1.6))); // 파고들며 느려진다
            return Normal * (Target.Radius + Impactor.Radius) + Incoming * s;
        }

        /// <summary>미사일 위치 (목표 중심 기준, m): 쏜 자리에서 맞을 곳까지 표면을 뚫지 않고 휘어 간다.</summary>
        public Vec3d MissileOffset(double t)
        {
            var s = System.Math.Clamp((t - Launch) / (Time - Launch), 0, 1);
            var r0 = From.Magnitude;
            var a = From / r0;
            var ang = System.Math.Acos(System.Math.Clamp(Vec3d.Dot(a, Normal), -1, 1));
            // 멀리서는 곧장 다가오다가 가까워지면서 맞을 곳 위로 돌아 들어간다
            var r = Target.Radius + (r0 - Target.Radius) * (1 - s);
            if (ang < 1e-9)
                return Normal * r;
            var k = r0 * s / System.Math.Max(r0 * s + r * 0.35 * (1 - s), 1e-9);
            k = k * k * (3 - 2 * k);
            var side = (Normal - a * System.Math.Cos(ang)).Normalized;
            return (a * System.Math.Cos(ang * k) + side * System.Math.Sin(ang * k)) * r;
        }
    }
}
