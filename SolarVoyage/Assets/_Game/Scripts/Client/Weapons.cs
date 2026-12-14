using System.Collections.Generic;
using SolarVoyage.Client.Render;
using SolarVoyage.Client.Ui;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Impact;
using SolarVoyage.Core.Math;
using UnityEngine;

namespace SolarVoyage.Client
{
    /// <summary>공격 (09 문서): 무엇으로 · 어디를 쏠지 고르고, 쏜다. 배속은 건드리지 않는다.</summary>
    public sealed class Weapons
    {
        public static readonly double[] Speeds = { 1, 3, 10 };
        /// <summary>직접 만드는 소행성의 지름 (m).</summary>
        public static readonly double[] Sizes = { 10, 20, 50, 100, 200, 500, 1e3, 2e3, 5e3, 1e4, 2e4, 5e4, 1e5, 2e5, 5e5, 1e6 };

        private readonly GameRoot _g;
        public AttackKind Kind { get; set; } = AttackKind.Laser;
        /// <summary>소환할 천체 (null = 직접 만드는 소행성).</summary>
        public Impactor Chosen { get; set; }
        public int SizeIndex { get; private set; } = DefaultSize;
        private const int DefaultSize = 9; // 10 km
        public RockKind Rock { get; set; } = RockKind.Rock;
        public int SpeedIndex { get; set; }
        /// <summary>고를 수 있는 천체: 큰 것부터.</summary>
        public List<Impactor> Catalog { get; } = new();

        private Body _aimBody;
        private Vec3d _aimLocal;
        private ImpactEvent _scene; // 카메라가 따라가는 공격
        private float _doorUntil;

        /// <summary>레이저를 쏘는 중.</summary>
        public bool Lasing { get; private set; }
        public Body Target => Selection.Body;

        public Weapons(GameRoot g)
        {
            _g = g;
            var sun = g.System.Sun;
            Catalog.Add(new Impactor("태양과 같은 별", sun.Radius, sun.Gm, sun, star: true));
            Catalog.Add(Impactor.RedDwarf(sun));
            var list = new List<Body>(g.System.Planets);
            foreach (var b in g.System.Bodies)
                if (b.Kind == BodyKind.DwarfPlanet || b.Kind == BodyKind.Moon && b.Radius > 7e5 || b.Id == "mp_1")
                    list.Add(b);
            list.Sort((a, b) => b.Radius.CompareTo(a.Radius));
            foreach (var b in list)
                Catalog.Add(Impactor.Copy(b));
        }

        /// <summary>고른 무기 · 겨눈 곳 · 따라가던 장면을 처음 상태로.</summary>
        public void Reset()
        {
            Kind = AttackKind.Laser;
            Chosen = null;
            SizeIndex = DefaultSize;
            Rock = RockKind.Rock;
            SpeedIndex = 0;
            _aimBody = null;
            _scene = null;
            _pulled = _doorUntil = 0;
            Lasing = false;
        }

        public Impactor Current => Chosen ?? Impactor.Asteroid(Sizes[SizeIndex], Rock);

        public void StepSize(int d)
        {
            Chosen = null;
            SizeIndex = System.Math.Clamp(SizeIndex + d, 0, Sizes.Length - 1);
        }

        public double SpeedOf(Impactor w, int index) => ImpactMath.FallSpeed(Target, w.Gm, w.Radius) * Speeds[index];

        /// <summary>지금 고른 대로 쏘면 나올 등급과 배수 (레이저는 0).</summary>
        public (int grade, double ratio) Predict()
        {
            if (Target == null || Kind == AttackKind.Laser)
                return (0, 0);
            var ratio = Kind == AttackKind.Nuke ? ImpactMath.NukeEnergy * ImpactMath.NukeCoupling / ImpactMath.Binding(Target)
                : ImpactMath.CollisionEnergy(Target, Current.Gm, SpeedOf(Current, SpeedIndex)) / ImpactMath.Binding(Target);
            ratio = ImpactSystem.Combine(_g.System.Impacts.StackedRatio(Target, _g.Clock.Seconds + ImpactSystem.SummonFlight), ratio);
            return (ImpactMath.Grade(ratio), ratio);
        }

        /// <summary>지금 쏠 수 없는 까닭 (없으면 null).</summary>
        public string Blocked()
        {
            if (Target == null)
                return "공격할 천체를 고르세요";
            if (Target.Destroyed)
                return "이미 부서졌습니다";
            if (_g.System.Impacts.Ending(Target) != null)
                return "이미 부서질 공격이 날아가고 있습니다";
            if (Kind == AttackKind.Summon && !Current.Allowed(Target))
                return Current.IsStar && Target.Kind != BodyKind.Star ? "별은 태양에만 떨어뜨릴 수 있습니다" : "목표보다 큽니다";
            return null;
        }

        // ── 맞을 곳 ───────────────────────────────────────

        /// <summary>맞을 곳 (천체에 붙은 방향). 정하지 않았으면 화면에 보이는 면의 한가운데.</summary>
        public Vec3d AimLocal
        {
            get
            {
                if (_aimBody == Target)
                    return _aimLocal;
                var d = (_g.Rig.Position - Target.Position).Normalized;
                return Vec3d.Rotate(Quaternion.Inverse(Target.Orientation), d).Normalized;
            }
        }

        public bool AimChosen => _aimBody != null && _aimBody == Target;

        /// <summary>맞을 곳의 지금 위치 (태양계 좌표).</summary>
        public Vec3d AimPoint
        {
            get
            {
                var l = AimLocal;
                return Target.Position + Vec3d.Rotate(Target.Orientation, l) * _g.ViewOf(Target).SurfaceAt(l);
            }
        }

        /// <summary>공격 창이 열려 있을 때 고른 천체의 표면을 누르면 그곳을 겨눈다.</summary>
        public bool TryAim(Ray ray)
        {
            if (Target == null || Target.Destroyed || _g.ViewOf(Target) is not { PixelRadius: > 4 } v)
                return false;
            if (!Raycast(Vec3d.Zero, Vec3d.From(ray.direction).Normalized, Vec3d.From(v.CameraRelative), Target.Radius, out var hit))
                return false;
            _aimBody = Target;
            _aimLocal = Vec3d.Rotate(Quaternion.Inverse(Target.Orientation), (hit - Vec3d.From(v.CameraRelative)).Normalized).Normalized;
            return true;
        }

        private static bool Raycast(Vec3d o, Vec3d d, Vec3d c, double r, out Vec3d hit)
        {
            var oc = o - c;
            var b = Vec3d.Dot(oc, d);
            var h = b * b - oc.SqrMagnitude + r * r;
            hit = default;
            if (h < 0 || -b - System.Math.Sqrt(h) < 0)
                return false;
            hit = o + d * (-b - System.Math.Sqrt(h));
            return true;
        }

        // ── 쏘기 ─────────────────────────────────────────

        /// <summary>Z. 레이저는 누르고 있는 동안, 나머지는 누를 때 한 번.</summary>
        public void Trigger(bool pressed, bool held)
        {
            Lasing = false;
            if (pressed && Blocked() is { } why)
            {
                Notices.Show(why);
                return;
            }
            if (Kind == AttackKind.Laser)
            {
                Lasing = held && Blocked() == null;
                return;
            }
            if (pressed)
                Fire();
        }

        public void Fire()
        {
            var now = _g.Clock.Seconds;
            var impacts = _g.System.Impacts;
            if (Kind == AttackKind.Nuke)
            {
                var from = _g.Ship.Position + Vec3d.Rotate(_g.Ship.Rotation, Vec3d.From(ShipView.DoorAt)) - Target.Position;
                var flight = System.Math.Max(ImpactScene.MissileFlight, from.Magnitude / (0.9 * Units.C));
                _scene = impacts.Nuke(Target, AimLocal, from, now, flight);
                _doorUntil = Time.unscaledTime + 1.4f;
            }
            else if (Kind == AttackKind.Summon)
            {
                var w = Current;
                var v = SpeedOf(w, SpeedIndex);
                // 날아오는 동안 천체가 자전한다: 지금 겨눈 쪽으로 떨어지도록, 닿을 때 그 방향에 올 곳을 맞힌다
                var t = now + ImpactSystem.SummonFlight;
                var world = Vec3d.Rotate(Target.Orientation, AimLocal);
                var local = AimChosen ? AimLocal : Vec3d.Rotate(Quaternion.Inverse(Target.Rotation.Orientation(Target, t)), world).Normalized;
                _scene = impacts.Summon(Target, w, v, local, _g.Rig.Position - Target.Position, now);
            }
            _pulled = 0;
            _g.Sound.Play(Kind == AttackKind.Nuke ? "attack_launch" : "attack_summon", 0.8f);
        }

        // ── 매 프레임 ───────────────────────────────────────

        /// <summary>마지막으로 쏜 공격의 장면이 끝날 때까지 카메라를 맞춘다.</summary>
        public void FollowScene()
        {
            if (_scene == null)
                return;
            var s = _g.Clock.Seconds - _scene.Time;
            if (s > _scene.Scene.Length || _g.System.Impacts.Suspended || !Exists(_scene))
            {
                _scene = null;
                return;
            }
            PullBack(s);
        }

        private float _pulled; // 마지막으로 맞춘 거리 배수 (다르면 손으로 바꾼 것)

        /// <summary>흩어지는 천체가 화면에 들어오게 카메라를 뒤로 뺀다. 휠을 굴리면 손을 뗀다.</summary>
        private void PullBack(double s)
        {
            if (!_scene.Destroys || s < 0 || _g.Rig.Cockpit || _g.Rig.ChaseView || Selection.Body != _scene.Target)
            {
                _pulled = 0;
                return;
            }
            var rig = _g.Rig;
            var r = _scene.Target.Radius;
            var sc = _scene.Scene;
            var want = sc.IsNova ? System.Math.Max(3.4 * r * sc.Expand(s / sc.BurstTime), 0) : r * System.Math.Min(2.6 * sc.Expand(s / sc.BurstTime * 0.8), 14);
            var selected = rig.Mode == ViewMode.Selected;
            var now = selected ? rig.PivotZoom : rig.Zoom;
            if (_pulled > 0 && Mathf.Abs(now / _pulled - 1) > 0.01f)
                return;
            var zoom = Mathf.Max(now, (float)(want / (selected ? CameraRig.PivotBaseDistance(_scene.Target) : rig.BaseDistance)));
            _pulled = zoom;
            if (selected) rig.PivotZoom = zoom;
            else rig.Zoom = zoom;
        }

        /// <summary>닿기까지 남은 시간을 보여 줄 공격 (가장 최근 것).</summary>
        public ImpactEvent Incoming
        {
            get
            {
                var l = _g.System.Impacts.Events;
                for (var i = l.Count - 1; i >= 0; i--)
                    if (l[i].Kind != AttackKind.Shell && _g.Clock.Seconds >= l[i].Launch && _g.Clock.Seconds < l[i].Time)
                        return l[i];
                return null;
            }
        }

        private bool Exists(ImpactEvent e)
        {
            foreach (var x in _g.System.Impacts.Events)
                if (x == e)
                    return true;
            return false;
        }

        /// <summary>그리기 직전: 레이저 빛줄기와 자국, 우주선의 고리 · 문.</summary>
        public void Render(Vec3d cam, ShipView ship, ImpactView view, float realDt)
        {
            ship.SetWeapons(Lasing, Time.unscaledTime < _doorUntil, realDt);
            if (!Lasing || Target == null || _g.Replay != null)
            {
                view.HideLaser();
                return;
            }
            var v = _g.ViewOf(Target);
            var from = _g.Ship.Position;
            var aim = AimPoint;
            var dir = (aim - from).Normalized;
            // 겨눈 곳이 우주선 반대편이면, 그쪽으로 쏠 때 먼저 닿는 앞면을 맞힌다
            var at = Raycast(from, dir, Target.Position, Target.Radius, out var hit) && (hit - from).Magnitude < (aim - from).Magnitude - Target.Radius * 0.02 ? hit : aim;
            var local = Vec3d.Rotate(Quaternion.Inverse(Target.Orientation), (at - Target.Position).Normalized).Normalized;
            at = Target.Position + Vec3d.Rotate(Target.Orientation, local) * v.SurfaceAt(local);
            var spot = System.Math.Min(System.Math.Max((at - from).Magnitude * 8e-4, 1.5), Target.Radius * 0.05); // 멀수록 조금 퍼진다
            _g.System.Impacts.AddBurn(Target, local, spot, _g.Clock.Seconds);
            view.DrawLaser((from - cam).ToVector3(), _g.Ship.Rotation, (at - cam).ToVector3(), spot, 1);
        }
    }
}
