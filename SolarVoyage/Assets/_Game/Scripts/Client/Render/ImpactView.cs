using System.Collections.Generic;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Impact;
using SolarVoyage.Core.Math;
using UnityEngine;

namespace SolarVoyage.Client.Render
{
    /// <summary>공격 전체의 그림: 공격마다 ImpactEffect 하나, 천체 표면의 자국, 레이저 빛줄기, 주변을 비추는 섬광.</summary>
    public sealed class ImpactView
    {
        private const int MaxHits = 16;
        private readonly GameRoot _g;
        private readonly Dictionary<ImpactEvent, ImpactEffect> _effects = new();
        private readonly List<ImpactEvent> _gone = new();
        private readonly Vector4[] _dir = new Vector4[MaxHits], _a = new Vector4[MaxHits], _b = new Vector4[MaxHits];
        private readonly Vector4[] _burn = new Vector4[ImpactSystem.MaxBurns], _burnHeat = new Vector4[ImpactSystem.MaxBurns];
        private readonly HashSet<BodyView> _marked = new();
        private readonly Material _beam, _spot;
        private readonly Transform _spotT;
        private readonly Renderer _spotR;
        private readonly Vector4[] _from = new Vector4[8];
        private float _adapt, _frame = 1 / 60f, _quality = 1;

        /// <summary>섬광 때문에 눈이 좁아진 정도 → 화면 밝기 (1 = 평소).</summary>
        public float Exposure { get; private set; } = 1;
        /// <summary>햇빛의 세기 (1 = 평소). 태양이 터지면 잠깐 아주 밝았다가 사라진다.</summary>
        public Color SunLight { get; private set; } = Color.white;
        /// <summary>터진 태양의 껍질 반지름 (m, 0 = 없음).</summary>
        public double ShellRadius { get; private set; }

        public IEnumerable<ImpactEffect> Effects => _effects.Values;

        public ImpactView(GameRoot g)
        {
            _g = g;
            NoiseVolume.Begin();
            _beam = RenderAssets.Material("Beam");
            _beam.SetVector("_Color", new Vector4(3.4f, 0.30f, 0.06f, 0));
            _spot = RenderAssets.Material("Glow");
            _spot.SetFloat("_Falloff", 1.8f);
            _spot.SetFloat("_Pull", 1.2f);
            var go = new GameObject("Laser Spot");
            go.transform.SetParent(g.World, false);
            go.AddComponent<MeshFilter>().sharedMesh = MeshFactory.Quad();
            _spotR = go.AddComponent<MeshRenderer>();
            _spotR.sharedMaterial = _spot;
            _spotR.enabled = false;
            _spotT = go.transform;
        }

        public void Sync(Vec3d cam, float pixelsPerRadian, float realDt)
        {
            NoiseVolume.Upload();
            var sys = _g.System.Impacts;
            var now = _g.Clock.Seconds;
            foreach (var e in sys.Events)
            {
                if (_effects.ContainsKey(e) || _g.ViewOf(e.Target) == null || e.Kind == AttackKind.Shell && (!e.Destroys || _g.ViewOf(e.Target).PixelRadius < 2))
                    continue;
                _effects[e] = new ImpactEffect(e, _g.ViewOf(e.Target), _g.World);
            }
            _gone.Clear();
            foreach (var e in _effects.Keys)
                if (sys.Suspended || !Contains(sys.Events, e))
                    _gone.Add(e);
            foreach (var e in _gone)
            {
                _effects[e].Dispose();
                _effects.Remove(e);
            }

            // 60프레임보다 느리면 입자와 연기의 정밀도를 낮춘다. 장면이 모두 끝나면 되돌린다.
            _frame = Mathf.Lerp(_frame, Mathf.Min(realDt, 0.1f), 0.08f);
            if (_effects.Count == 0)
                _quality = 1;
            else if (_frame > 1 / 55f)
                _quality = Mathf.Max(_quality - realDt * 0.35f, 0.3f);
            BlastPass.Instance.Clear();
            BlastPass.Instance.MaxHeight = (int)Mathf.Lerp(260, 600, Mathf.InverseLerp(0.3f, 1, _quality));

            ImpactEffect brightest = null;
            var power = 0f;
            foreach (var x in _effects.Values)
            {
                x.Sync(now, cam, pixelsPerRadian, Time.unscaledTime, _quality);
                if (x.FlashPower <= 0)
                    continue;
                var d = (x.FlashAt).Magnitude;
                var p = x.FlashPower * Mathf.Clamp01((float)(x.FlashReach * 6 / System.Math.Max(d, 1)));
                if (brightest == null || p > power)
                    (brightest, power) = (x, p);
            }
            BlastPass.Instance.Submit();
            if (brightest != null)
            {
                var at = brightest.FlashAt.ToVector3();
                Shader.SetGlobalVector("_SV_FlashPos", new Vector4(at.x, at.y, at.z, (float)brightest.FlashReach));
                var f = brightest.FlashPower;
                Shader.SetGlobalVector("_SV_FlashColor", Color.Lerp(new Color(1f, 0.42f, 0.15f), new Color(1f, 0.93f, 0.85f), f) * (f * 9f));
            }
            else
                Shader.SetGlobalVector("_SV_FlashPos", Vector4.zero);
            _adapt = Mathf.MoveTowards(_adapt, Mathf.Clamp01(power), realDt * (power > _adapt ? 3f : 0.5f));
            Exposure = 1f / (1f + _adapt * 1.2f);
            Listen(sys, now, realDt);
            SyncMarks(sys, now);
            SunLight = Color.white;
            ShellRadius = 0;
            if (sys.Nova is { } nova && now > nova.Time + nova.Scene.Swell)
            {
                var s = now - nova.Time - nova.Scene.Swell;
                var day = (float)(s / Units.Day);
                var flash = 7f * Mathf.Exp(-day * 14) + 1.3f * Mathf.Exp(-day * 0.8f) + 0.05f;
                SunLight = Color.Lerp(new Color(1f, 0.5f, 0.36f), Color.white, Mathf.Exp(-day * 0.8f)) * flash;
                ShellRadius = (now - nova.Time) * ImpactSystem.ShellSpeed(nova);
            }
            Shader.SetGlobalFloat("_SV_ShellRadius", (float)ShellRadius);
        }

        /// <summary>충돌 뒤 무너지는 소리의 크기 0 ~ 1.</summary>
        public float Rumble { get; private set; }
        private double _heard = double.NaN;

        /// <summary>이번 프레임에 닿은 공격의 소리.</summary>
        private void Listen(ImpactSystem sys, double now, float realDt)
        {
            // 소리는 현실 시간으로 잦아든다: 1배속이면 장면이 몇 시간이라 계속 울리고, 큰 배속이면 바로 끊긴다.
            Rumble = sys.Suspended || sys.Events.Count == 0 ? 0 : Rumble * Mathf.Exp(-realDt / 8);
            foreach (var e in sys.Events)
            {
                if (e.Kind == AttackKind.Shell)
                    continue;
                var hit = e.Time + e.Scene.Swell;
                if (_heard < hit && now >= hit && now - _heard < e.Scene.Length)
                {
                    _g.Sound.Play(e.Scene.IsNova ? "attack_nova" : e.Grade >= 4 ? "attack_hit_big" : e.Grade >= 2 ? "attack_hit_mid" : "attack_hit_small", e.Grade == 1 ? 0.8f : 1f);
                    Rumble = Mathf.Max(Rumble, (e.Grade - 2) / 3f);
                }
            }
            _heard = now;
        }

        private static bool Contains(IReadOnlyList<ImpactEvent> list, ImpactEvent e)
        {
            for (var i = 0; i < list.Count; i++)
                if (list[i] == e)
                    return true;
            return false;
        }

        // ── 표면에 남는 자국 ────────────────────────────────────

        private void SyncMarks(ImpactSystem sys, double now)
        {
            foreach (var v in _g.Views)
            {
                var touched = !sys.Suspended && sys.Touched(v.Body);
                if (!touched && !_marked.Contains(v))
                    continue;
                if (!touched)
                {
                    _marked.Remove(v);
                    v.SetDamage(0, _dir, _a, _b, 0, _burn, _burnHeat, 1, 0);
                    continue;
                }
                _marked.Add(v);
                v.SwellSeconds = sys.Ending(v.Body)?.Scene.Swell ?? 0;
                if (v.Body.Destroyed && now > v.Body.DestroyedAt + v.SwellSeconds || v.PixelRadius < 1)
                    continue;
                var n = 0;
                float clouds = 1, dust = 0;
                for (var i = sys.Events.Count - 1; i >= 0 && n < MaxHits; i--)
                {
                    var e = sys.Events[i];
                    if (e.Target != v.Body || now < e.Time)
                        continue;
                    Mark(e, now - e.Time, n++, ref clouds, ref dust);
                }
                var burns = sys.Burns(v.Body);
                var m = 0;
                foreach (var b in burns)
                {
                    if (now < b.Time - 1)
                        continue;
                    var d = b.Local.ToVector3();
                    _burn[m] = new Vector4(d.x, d.y, d.z, (float)(b.Radius / v.Body.Radius));
                    var age = now - b.Time;
                    _burnHeat[m++] = new Vector4((float)(0.95 * System.Math.Exp(-age / 6) + 0.25 * System.Math.Exp(-age / 60)), 0, 0, 0);
                }
                v.SetDamage(n, _dir, _a, _b, m, _burn, _burnHeat, clouds, dust);
            }
        }

        /// <summary>맞은 자국 하나의 지금 모습 (천체 반지름 = 1).</summary>
        private void Mark(ImpactEvent e, double s, int i, ref float clouds, ref float dust)
        {
            var r = e.Target.Radius;
            var len = e.Scene.Length;
            var x = (float)(s / len);
            var rc = (float)(e.CraterRadius / r);
            var d = e.LocalHit.ToVector3();
            var air = ImpactMath.HasAir(e.Target);
            var nuke = e.Kind == AttackKind.Nuke;
            float scorch = rc * 3.2f, heat = Mathf.Exp(-x * 2.6f), front = 0, shock = 0, melt = 0, rain = 0, depth = 1;
            if (e.Grade == 1 || nuke)
            {
                heat = Mathf.Exp(-x * 4f);
                if (air)
                {
                    scorch = Mathf.Max(scorch, nuke ? (float)(22_000 / r) : 0);
                    front = (float)(s * 340 / r);
                    shock = 0.9f * Mathf.Exp(-front / (scorch * 1.4f)) * Mathf.Exp(-x * 2);
                }
            }
            else if (e.Grade == 2)
            {
                front = Mathf.PI * (1 - Mathf.Exp(-x * 3.5f)) * 1.02f;
                shock = (air ? 0.8f : 0.35f) * Mathf.Exp(-front * (air ? 1.3f : 2.5f)) * Mathf.Clamp01(3 - x * 3);
                rain = air && x < 2 ? 0.9f * x * 5 * Mathf.Exp(1 - x * 5) * Mathf.Clamp01(rc * 100) : 0;
                dust = Mathf.Max(dust, 0.5f * Mathf.Clamp01(x * 2) * Mathf.Exp(-x * 0.15f) * Mathf.Clamp01(rc * 80));
            }
            else
            {
                front = Mathf.PI * (1 - Mathf.Exp(-x * 4f)) * 1.02f;
                shock = 1.3f * Mathf.Exp(-front * 0.5f) * Mathf.Clamp01(3 - x * 3);
                // 에너지가 클수록 멀리까지 녹는다: 3등급의 끝(1/20배)이면 전체
                var reach = e.Grade == 3 ? Mathf.Lerp(Mathf.Max(0.35f, rc * 1.6f), 3.3f, Mathf.InverseLerp(-5f, -1.6f, Mathf.Log10((float)e.Ratio))) : 3.3f;
                melt = Mathf.Min(reach, front * 1.1f);
                if (melt > 3.2f) melt = 4f;
                heat = Mathf.Max(Mathf.Exp(-x * 0.9f), e.Grade == 3 ? 0.30f : 0.5f);
                rain = x < 2 ? 0.9f * x * 4 * Mathf.Exp(1 - x * 4) : 0;
                clouds = Mathf.Min(clouds, 1 - Mathf.SmoothStep(0, 1, x * (e.Grade == 3 ? 2.2f : 5f)) * Mathf.Clamp01(reach / 2f));
                dust = Mathf.Max(dust, Mathf.Clamp01(x * 3));
                if (e.Grade == 4) depth = 1.25f;
            }
            var fluid = ImpactMath.IsFluid(e.Target);
            if (fluid)
            {
                depth = 0;
                rain = 0;
                clouds = 1;
                dust = 0;
                front = Mathf.PI * (1 - Mathf.Exp(-x * 3f)) * 1.02f;
                shock = new[] { 0f, 0.12f, 0.35f, 0.8f, 1.5f, 2.2f }[e.Grade] * Mathf.Exp(-x * 1.6f);
                melt = e.Grade >= 3 ? Mathf.Min(e.Grade == 3 ? 1.1f : 2.4f, front) : e.Grade == 2 ? rc * 3 : 0;
                scorch = ImpactMath.IsGas(e.Target) ? Mathf.Clamp(rc * 9, 0.025f, 0.7f) : rc * 2.6f;
                heat = Mathf.Max(Mathf.Exp(-x * 1.4f), e.Grade >= 4 ? 0.35f : 0);
                if (e.Scene.IsNova)
                {
                    var u = (float)(s / e.Scene.Swell);
                    front = u * 4f % 3.6f; // 물결이 거듭 돈다
                    shock = 0.5f + 1.2f * u;
                    melt = 4 * Mathf.Clamp01(u * 3);
                    heat = 0.5f + 0.5f * u;
                }
            }
            if (e.Kind == AttackKind.Shell)
            {
                rc = depth = scorch = 0;
                if (e.Grade < 3) heat = melt = rain = dust = 0;
            }
            rc *= 1 - Mathf.Exp(-x * 45f);
            _dir[i] = new Vector4(d.x, d.y, d.z, rc);
            _a[i] = new Vector4(scorch, heat, front, shock);
            _b[i] = new Vector4(melt, depth, e.Seed % 61 * 1.7f, rain);
        }

        // ── 레이저 ─────────────────────────────────────────

        /// <summary>빛줄기 8개가 고리에서 나와 한 점에 모인다. 이번 프레임에만 그린다.</summary>
        public void DrawLaser(Vector3 ship, Quaternion shipRot, Vector3 to, double spotRadius, float power)
        {
            var aim = Quaternion.Inverse(shipRot) * (to - ship).normalized;
            for (var i = 0; i < 8; i++)
            {
                var a = (i + 0.5f) * Mathf.PI / 4;
                var r = ShipMeshes.RingR;
                _from[i] = ship + shipRot * new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 6.4f);
            }
            _beam.SetVectorArray("_From", _from);
            _beam.SetVector("_To", new Vector4(to.x, to.y, to.z, power));
            _beam.SetVector("_Width", new Vector4(0.13f, (float)spotRadius * 0.25f, 0.8f, 0));
            _beam.SetFloat("_Clock", Time.unscaledTime);
            Graphics.RenderPrimitives(new RenderParams(_beam) { worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e15f) }, MeshTopology.Triangles, 8 * 144);
            _spotR.enabled = true;
            _spotT.position = to - to.normalized * (float)(spotRadius * 0.5);
            var fl = 0.85f + 0.15f * Mathf.PerlinNoise(Time.unscaledTime * 23, 0);
            _spot.SetFloat("_WorldRadius", (float)spotRadius * 7 * fl);
            _spot.SetFloat("_MinPixels", 20 * fl);
            _spot.SetColor("_Color", new Color(1f, 0.5f, 0.22f) * (7f * fl * power));
        }

        public void HideLaser() => _spotR.enabled = false;
    }
}
