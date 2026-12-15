using System;
using System.Collections.Generic;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Math;
using UnityEngine;

namespace SolarVoyage.Core.Impact
{
    /// <summary>레이저가 지나간 자국 하나.</summary>
    public struct Burn
    {
        public Vec3d Local;
        public double Radius, Time;
    }

    /// <summary>
    /// 지금까지 한 공격 기록과, 그것이 천체에 남긴 것 (부서짐 · 궤도 변화). 게임을 다시 켜면 비어 있다.
    /// </summary>
    public sealed class ImpactSystem
    {
        public const int MaxBurns = 40;
        /// <summary>태양이 터질 때 껍질의 에너지 가운데 천체를 부수는 데 쓰이는 비율.</summary>
        private const double ShellCoupling = 0.01;

        private readonly SolarSystem _system;
        private readonly List<ImpactEvent> _events = new();
        private readonly Dictionary<Body, List<Burn>> _burns = new();
        private int _seed = 1;

        public IReadOnlyList<ImpactEvent> Events => _events;
        /// <summary>탐사선 재현 중: 모든 천체가 멀쩡하다.</summary>
        public bool Suspended { get; private set; }
        /// <summary>바뀔 때마다 1씩 는다 (그림을 다시 만들 때를 안다).</summary>
        public int Version { get; private set; }

        public ImpactSystem(SolarSystem system) => _system = system;

        public IReadOnlyList<Burn> Burns(Body b) => !Suspended && _burns.TryGetValue(b, out var l) ? l : Array.Empty<Burn>();

        public bool Touched(Body b) => _burns.ContainsKey(b) || _events.Exists(e => e.Target == b);
        public bool Any => _events.Count > 0 || _burns.Count > 0;

        /// <summary>태양을 터뜨린 공격 (없으면 null).</summary>
        public ImpactEvent Nova => Suspended ? null : _events.Find(e => e.Target == _system.Sun && e.Destroys);

        /// <summary>이 천체를 부수는 공격 (아직 날아오는 중이어도).</summary>
        public ImpactEvent Ending(Body b) => _events.Find(e => e.Target == b && e.Destroys);

        // ── 공격 ─────────────────────────────────────────

        /// <summary>레이저 자국을 남긴다. 거의 같은 자리를 계속 쏘면 하나로 합친다.</summary>
        public void AddBurn(Body b, Vec3d local, double radius, double t)
        {
            if (!_burns.TryGetValue(b, out var list))
                _burns[b] = list = new List<Burn>();
            var i = list.FindLastIndex(x => (x.Local - local).Magnitude * b.Radius < System.Math.Max(x.Radius, radius) * 0.6);
            if (i >= 0)
            {
                var same = list[i];
                list.RemoveAt(i);
                list.Add(new Burn { Local = same.Local, Radius = System.Math.Max(same.Radius, radius), Time = t });
                return;
            }
            if (list.Count >= MaxBurns)
                list.RemoveAt(0);
            list.Add(new Burn { Local = local, Radius = radius, Time = t });
        }

        /// <summary>핵미사일. from = 쏜 자리 (목표 중심 기준), flight = 날아가는 시간 (초).</summary>
        public ImpactEvent Nuke(Body target, Vec3d local, Vec3d from, double now, double flight)
        {
            var e = new ImpactEvent
            {
                Kind = AttackKind.Nuke, From = from, Energy = ImpactMath.NukeEnergy, Speed = from.Magnitude / flight,
                OwnCrater = ImpactMath.NukeCrater(target), OwnRatio = ImpactMath.NukeEnergy * ImpactMath.NukeCoupling / ImpactMath.Binding(target),
            };
            return Add(e, target, local, now, now + flight);
        }

        /// <summary>천체를 소환해 떨어뜨린다. view = 목표에서 카메라 쪽 방향 (길이 옆으로 보이게 길을 정한다).</summary>
        public ImpactEvent Summon(Body target, Impactor what, double speed, Vec3d local, Vec3d view, double now)
        {
            if (!what.Allowed(target))
                throw new ArgumentException("목표보다 큽니다");
            var energy = ImpactMath.CollisionEnergy(target, what.Gm, speed);
            var e = new ImpactEvent
            {
                Kind = AttackKind.Summon, Impactor = what, Speed = speed, Energy = energy, OwnRatio = energy / ImpactMath.Binding(target),
                OwnCrater = ImpactMath.CraterRadius(target, what.Radius * 2, what.Density, speed),
            };
            Add(e, target, local, now, now + SummonFlight);
            // 맞을 곳의 수직선에서 40° 기울어져, 보는 쪽에서 볼 때 옆에서 날아온다
            var side = Vec3d.Cross(view.Normalized, e.Normal);
            if (side.Magnitude < 0.2)
                side = Vec3d.Cross(System.Math.Abs(e.Normal.y) < 0.9 ? Vec3d.Up : new Vec3d(1, 0, 0), e.Normal);
            const double tilt = 40 * Units.DegToRad;
            e.Incoming = -(e.Normal * System.Math.Cos(tilt) + side.Normalized * System.Math.Sin(tilt));
            var src = what.Source;
            e.Ghost = new Body("ghost_" + e.Seed, "소환한 " + what.Name, src?.English ?? what.Name, src?.Kind ?? (what.Rock == RockKind.Ice ? BodyKind.Comet : BodyKind.Asteroid), null,
                what.Radius, src != null ? src.EquatorialRadius * what.Radius / src.Radius : what.Radius, src != null ? src.PolarRadius * what.Radius / src.Radius : what.Radius,
                what.Gm, false, "", new FixedOrbit(), src?.Rotation ?? new SimpleSpin(e.Seed, 5 * 3600), 0);
            MoveGhosts(now);
            return e;
        }

        /// <summary>날아오는 것들을 이 시각의 자리에 놓는다.</summary>
        internal void MoveGhosts(double t)
        {
            foreach (var e in _events)
                if (e.Ghost != null)
                {
                    e.Ghost.Position = e.Target.Position + e.ImpactorOffset(t);
                    e.Ghost.Orientation = e.Ghost.Rotation.Orientation(e.Ghost, t);
                }
        }

        /// <summary>소환한 것이 닿기까지 걸리는 시간 (초). 실제 속도로 이만큼 날아올 거리에 나타나므로, 1배속에서도 기다리지 않는다.</summary>
        public const double SummonFlight = 10;

        private ImpactEvent Add(ImpactEvent e, Body target, Vec3d local, double now, double hit)
        {
            e.Target = target;
            e.LocalHit = local.Normalized;
            e.Launch = now;
            e.Time = hit;
            e.Seed = _seed++;
            e.Normal = Vec3d.Rotate(target.Rotation.Orientation(target, hit), e.LocalHit).Normalized;
            e.Incoming = -e.Normal;
            _events.Add(e);
            Rebuild();
            return e;
        }

        // ── 되돌리기 ───────────────────────────────────────

        public void Restore(Body b)
        {
            _burns.Remove(b);
            _events.RemoveAll(e => e.Target == b);
            Rebuild();
        }

        public void RestoreAll()
        {
            _burns.Clear();
            _events.Clear();
            Rebuild();
        }

        public void SetSuspended(bool on)
        {
            if (Suspended == on)
                return;
            Suspended = on;
            Rebuild();
        }

        // ── 쌓인 피해 ───────────────────────────────────────

        /// <summary>한 공격이 닿은 직후 천체에 쌓여 있는 것: 묶는 에너지의 몇 배 · 달궈진 넓이 (전체 = 1).</summary>
        private struct Pile { public double Time, Ratio, Area; }
        private readonly Dictionary<Body, List<Pile>> _piles = new();

        /// <summary>
        /// 시각 t에 남아 있는 앞선 공격의 몫. 중력을 이기지 못하고 되떨어진 에너지는 열이 되어 식는 만큼 줄고,
        /// 암석을 깨는 데 쓰인 몫은 (금이 간 채로) 줄지 않는다.
        /// </summary>
        public double StackedRatio(Body b, double t) => Left(b, t).Ratio;

        private Pile Left(Body b, double t)
        {
            if (!_piles.TryGetValue(b, out var l))
                return default;
            var i = l.FindLastIndex(x => x.Time <= t);
            if (i < 0)
                return default;
            var p = l[i];
            var binding = ImpactMath.Binding(b);
            var tau = ImpactCooling.TauOf(b, p.Ratio * binding, p.Area * 4 * System.Math.PI * b.Radius * b.Radius);
            var cracked = ImpactMath.IsFluid(b) ? 0 : ImpactMath.RockStrength * ImpactMath.Volume(b.Radius) / binding;
            p.Ratio *= cracked + (1 - cracked) * System.Math.Pow(1 + (t - p.Time) / tau, -1.0 / 3);
            return p;
        }

        /// <summary>앞선 몫(left)이 있는 천체에 own을 더 맞혔을 때의 배수. 작은 공격이 이미 크게 다친 천체의 장면을 되풀이하지는 않는다.</summary>
        public static double Combine(double left, double own)
        {
            var total = left + own;
            var g = ImpactMath.Grade(total);
            return g > ImpactMath.Grade(left) || g == ImpactMath.Grade(own) ? total : own;
        }

        /// <summary>앞선 크레이터 안을 맞히면 그 크레이터가 판 부피에 더해 판다: 반지름 = ∛(앞 + 지금).</summary>
        private static double Crater(List<ImpactEvent> order, ImpactEvent e)
        {
            for (var i = order.IndexOf(e) - 1; i >= 0; i--)
            {
                var o = order[i];
                if (o.Target != e.Target || o.Kind == AttackKind.Shell)
                    continue;
                var apart = System.Math.Acos(System.Math.Clamp(Vec3d.Dot(o.LocalHit, e.LocalHit), -1, 1)) * e.Target.Radius;
                if (apart < o.CraterRadius)
                    return System.Math.Min(System.Math.Cbrt(System.Math.Pow(o.CraterRadius, 3) + System.Math.Pow(e.OwnCrater, 3)), e.Target.Radius * 0.7);
            }
            return e.OwnCrater;
        }

        /// <summary>천체마다 닿은 순서대로 에너지를 쌓아 공격의 등급을 정한다.</summary>
        private void Stack()
        {
            _piles.Clear();
            var order = new List<ImpactEvent>(_events);
            order.Sort((a, b) => a.Time != b.Time ? a.Time.CompareTo(b.Time) : a.Seed.CompareTo(b.Seed));
            foreach (var e in order)
            {
                var left = Left(e.Target, e.Time);
                e.SetRatio(Combine(left.Ratio, e.OwnRatio), Crater(order, e));
                var angle = System.Math.Min(System.Math.Max(ImpactMath.MeltReach(e), e.CraterRadius / e.Target.Radius), System.Math.PI);
                if (!_piles.TryGetValue(e.Target, out var l))
                    _piles[e.Target] = l = new List<Pile>();
                var half = System.Math.Sin(angle / 2);
                l.Add(new Pile { Time = e.Time, Ratio = left.Ratio + e.OwnRatio, Area = System.Math.Min(left.Area + half * half, 1) });
            }
        }

        /// <summary>공격 기록에서 천체의 상태(부서진 시각 · 바뀐 궤도)를 처음부터 다시 만든다.</summary>
        private void Rebuild()
        {
            Version++;
            _events.RemoveAll(e => e.Cause != null);
            foreach (var b in _system.Bodies)
            {
                b.DestroyedAt = double.PositiveInfinity;
                b.ClearFree();
            }
            Stack();
            if (!Suspended)
            {
                var order = _events.FindAll(e => e.Destroys);
                order.Sort((a, b) => a.Time.CompareTo(b.Time));
                foreach (var e in order)
                {
                    if (e.Time >= e.Target.DestroyedAt)
                        continue;
                    e.Target.DestroyedAt = e.Time;
                    if (e.Target == _system.Sun)
                        Explode(e);
                    else
                        Release(e.Target, e.Time);
                }
                if (_events.Exists(e => e.Cause != null))
                {
                    // 태양 폭발의 충격도 앞뒤 공격과 쌓인다
                    Stack();
                    foreach (var e in _events)
                        if (e.Destroys && e.Target != _system.Sun && e.Time < e.Target.DestroyedAt)
                        {
                            e.Target.DestroyedAt = e.Time;
                            Release(e.Target, e.Time);
                        }
                }
            }
            _system.Refresh();
        }

        /// <summary>행성이 부서지면 위성은 그때 속도 그대로 태양 둘레를 돈다.</summary>
        private void Release(Body planet, double t)
        {
            var mu = planet.FreeAt(t) is { Straight: true } ? 0 : _system.Sun.Gm;
            foreach (var c in planet.Children)
                if (c.FreeAt(t) == null)
                    c.AddFree(new FreeMotion(t, SolarSystem.AbsolutePosition(c, t), SolarSystem.VelocityAt(c, t), mu));
        }

        /// <summary>껍질이 퍼지는 속도 (m/s): 흩어지고 남은 에너지가 모두 움직임이 된다.</summary>
        public static double ShellSpeed(ImpactEvent nova)
        {
            var mass = (nova.Target.Gm + (nova.Impactor?.Gm ?? 0)) / Units.GravConst;
            var left = System.Math.Max(nova.Energy - ImpactMath.Binding(nova.Target), ImpactMath.Binding(nova.Target) * 0.1);
            return System.Math.Sqrt(2 * left / mass);
        }

        /// <summary>
        /// 태양이 터지면: 껍질이 지나간 천체는 안쪽에 남은 질량이 없어 그때 속도 그대로 곧게 날아간다.
        /// 껍질이 닿는 시각과 세기로 천체마다 피해를 따로 계산한다.
        /// </summary>
        private void Explode(ImpactEvent nova)
        {
            var v = ShellSpeed(nova);
            var left = v * v / 2 * (nova.Target.Gm + (nova.Impactor?.Gm ?? 0)) / Units.GravConst;
            foreach (var b in _system.Bodies.ToArray())
            {
                if (b == _system.Sun)
                    continue;
                var t = nova.Time;
                for (var i = 0; i < 6; i++) // 껍질이 닿을 때까지 천체도 움직인다
                    t = nova.Time + SolarSystem.AbsolutePosition(b, t).Magnitude / v;
                var pos = SolarSystem.AbsolutePosition(b, t);
                var orbitsSun = b.Parent == _system.Sun || b.FreeAt(t) != null;
                if (orbitsSun)
                    b.AddFree(new FreeMotion(t, pos, SolarSystem.VelocityAt(b, t), 0));
                var energy = left * b.Radius * b.Radius / (4 * pos.SqrMagnitude) * ShellCoupling;
                var ratio = energy / ImpactMath.Binding(b);
                var e = new ImpactEvent
                {
                    Kind = AttackKind.Shell, Target = b, Launch = nova.Time, Time = t, Normal = -pos.Normalized, Incoming = pos.Normalized,
                    Speed = v, Energy = energy, OwnRatio = ratio, OwnCrater = b.Radius, Seed = b.Id.GetHashCode() & 0xffff, Cause = nova,
                };
                e.SetRatio(ratio, b.Radius);
                e.LocalHit = Vec3d.Rotate(Quaternion.Inverse(b.Rotation.Orientation(b, t)), e.Normal);
                _events.Add(e);
                if (!e.Destroys || t >= b.DestroyedAt)
                    continue;
                b.DestroyedAt = t;
                Release(b, t);
            }
        }
    }

    /// <summary>원래 궤도를 벗어난 뒤의 움직임 (태양 중심): 태양 둘레(mu) 또는 곧게(mu = 0).</summary>
    public sealed class FreeMotion
    {
        public double Since { get; }
        private readonly Vec3d _r, _v;
        private readonly double _mu;
        public bool Straight => _mu <= 0;

        public FreeMotion(double since, Vec3d r, Vec3d v, double mu)
        {
            Since = since;
            _r = r;
            _v = v;
            _mu = mu;
        }

        public void At(double t, out Vec3d r, out Vec3d v) => TwoBody.Propagate(_r, _v, _mu, t - Since, out r, out v);
    }
}
