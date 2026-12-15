using System.Collections.Generic;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Impact;
using SolarVoyage.Core.Math;
using UnityEngine;
using UnityEngine.Rendering;

namespace SolarVoyage.Client.Render
{
    /// <summary>
    /// 공격 한 번의 그림: 날아오는 것 → 빛 (ImpactFlash) · 파편 · 조각 (계산한 궤도대로 난다). 성운은 태양이 터질 때만. 모두 (기록, 지금 시각)으로만 정해진다.
    /// 표면에 남는 자국은 ImpactView가 천체 재질에 넣는다.
    /// </summary>
    public sealed class ImpactEffect
    {
        /// <summary>입자 무리 하나 (Debris 셰이더의 값).</summary>
        private sealed class Emitter
        {
            public Material Mat;
            public int Count;
            /// <summary>셰이더 시간 1 = 몇 초.</summary>
            public double Unit;
            public float From, Until;
        }

        public ImpactEvent Event { get; }
        /// <summary>이 그림을 만들 때의 배수 (쌓인 피해가 달라지면 다시 만든다).</summary>
        public double BuiltRatio { get; }
        public double BuiltCrater { get; }
        private readonly ImpactScene _scene;
        private readonly GameObject _root;
        private readonly List<Emitter> _emitters = new();
        private readonly Material _blast, _flash; // _blast는 초신성만
        private readonly Transform _blastT, _flashT;
        private readonly Renderer _blastR, _flashR;
        private readonly BodyView _targetView, _ghost;
        private readonly MissileView _missile;
        private ChunkSet _chunks;
        private Material _chunkMat;
        private Renderer _chunkR;
        private Transform _chunkT;
        private readonly Vector4[] _pos = new Vector4[256], _rot = new Vector4[256], _seed = new Vector4[256];
        private readonly Vector3 _tumble;

        private double R => Event.Target.Radius;
        private bool Air => ImpactMath.HasAir(Event.Target);
        private bool Fluid => ImpactMath.IsFluid(Event.Target);
        private bool Nuke => Event.Kind == AttackKind.Nuke;

        public BodyView Ghost => _ghost;

        public ImpactEffect(ImpactEvent e, BodyView target, Transform parent)
        {
            Event = e;
            BuiltRatio = e.Ratio;
            BuiltCrater = e.CraterRadius;
            _scene = e.Scene;
            _targetView = target;
            _root = new GameObject("Impact " + e.Seed);
            _root.transform.SetParent(parent, false);
            if (e.Ghost != null)
                _ghost = new BodyView(e.Ghost, _root.transform);
            if (Nuke)
                _missile = new MissileView(_root.transform);

            if (_scene.IsNova)
            {
                _blast = RenderAssets.Material("Blast");
                _blastT = Child("Blast", MeshFactory.Sphere(32), _blast, out _blastR);
            }
            if (e.Kind != AttackKind.Shell && (_scene.IsNova || e.Target.Kind != BodyKind.Star)) // 태양 위에서는 햇빛에 묻힌다
            {
                _flash = RenderAssets.Material("Glow");
                _flash.SetFloat("_Falloff", _scene.IsNova ? 2.4f : 1.3f);
                _flash.SetFloat("_Pull", 1.2f);
                _flashT = Child("Flash", MeshFactory.Quad(), _flash, out _flashR);
            }
            if (!_scene.IsNova && e.Kind != AttackKind.Shell)
                BuildEmitters();
            if (e.Destroys && !Fluid)
                BuildChunks();
        }

        private Transform Child(string name, Mesh mesh, Material mat, out Renderer r)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.enabled = false;
            return go.transform;
        }

        // ── 입자 ─────────────────────────────────────────

        private Emitter Add(int mode, int count, double unit, float start, float until)
        {
            var m = RenderAssets.Material("Debris");
            m.SetFloat("_Mode", mode);
            m.SetFloat("_SeedBase", Event.Seed % 97 + _emitters.Count * 13);
            m.SetColor("_Tone", _targetView.Visual.Kind == SurfaceKind.Airless ? new Color(0.30f, 0.28f, 0.26f) : new Color(0.26f, 0.21f, 0.17f));
            m.SetVector("_Time0", new Vector4(0, 0.2f, until * 0.6f, until));
            var e = new Emitter { Mat = m, Count = count, Unit = unit, From = start, Until = until };
            if (Fluid)
            {
                m.SetFloat("_Soft", 1);
                if (Event.Target.Kind == BodyKind.Star)
                    m.SetFloat("_Dst", (float)BlendMode.One);
            }
            if (Fluid)
                m.SetColor("_Tone", Event.Target.Kind == BodyKind.Star ? new Color(0.5f, 0.13f, 0.03f) : _targetView.Visual.DotColor * 0.35f);
            _emitters.Add(e);
            return e;
        }

        private void BuildEmitters()
        {
            var e = Event;
            var rc = (float)(e.CraterRadius / R);
            var end = (float)(_scene.Length * 1.4 / _scene.Orbital);
            var g = e.Target.Gm / (R * R);
            var unitSpeed = R / _scene.Orbital;
            // 크레이터에서 튀는 빠르기: 구덩이를 넘을 만큼 (중력) 또는 폭발이 미는 만큼
            var coupled = e.Ratio * ImpactMath.Binding(e.Target);
            var density = e.Target.Gm / Units.GravConst / ImpactMath.Volume(R);
            var push = System.Math.Min(System.Math.Sqrt(0.1 * coupled / (density * e.CraterRadius * e.CraterRadius * e.CraterRadius)), 3000);
            var v = (float)(System.Math.Max(System.Math.Sqrt(g * e.CraterRadius), push) / unitSpeed);
            if (e.Grade <= 3 && !(Nuke && Air))
            {
                var big = e.Grade >= 2;
                var n = e.Grade == 3 ? 150_000 : big ? 120_000 : 80_000;
                var c = Add(0, n, _scene.Orbital, 0, end);
                c.Mat.SetVector("_Speed", new Vector4(v * 0.35f, v * (big ? 2.6f : 3.4f), 2.4f, 0.30f));
                c.Mat.SetVector("_Size", new Vector4(rc * 0.004f, rc * 0.05f, 0.9f, rc * 0.85f));
                c.Mat.SetVector("_Look", new Vector4(big ? 0.95f : 0.5f, (float)(_scene.Orbital * 5 / _scene.Length), 0.85f, 1));
                c.Mat.SetVector("_Time0", new Vector4(0, (float)(_scene.Length * 0.03 / _scene.Orbital), end * 0.6f, end));
                c.Mat.SetFloat("_El", 0.75f);
                // 먼저 튀는 빠르고 밝은 불티
                var s = Add(0, 24_000, _scene.Orbital, 0, end * 0.5f);
                s.Mat.SetVector("_Speed", new Vector4(v * 2f, v * 9f, 2.8f, 0.5f));
                s.Mat.SetVector("_Size", new Vector4(rc * 0.003f, rc * 0.02f, 1.1f, rc * 0.4f));
                s.Mat.SetVector("_Look", new Vector4(1.1f, (float)(_scene.Orbital * 9 / _scene.Length), 0.9f, 0.6f));
                s.Mat.SetFloat("_El", 0.6f);
            }
            if (e.Grade == 4)
            {
                var c = Add(0, Fluid ? 130_000 : 170_000, _scene.Orbital, 0, end);
                c.Mat.SetVector("_Speed", new Vector4(0.35f, 1.75f, 1.5f, 0.45f));
                c.Mat.SetVector("_Size", new Vector4(0.0008f, 0.013f, 0.9f, Mathf.Max(rc, 0.45f)));
                c.Mat.SetVector("_Look", new Vector4(0.9f, 0.16f, 0.9f, 1));
                c.Mat.SetVector("_Time0", new Vector4(0, 0.8f, end * 0.7f, end));
                c.Mat.SetFloat("_El", 0.8f);
            }
            if (e.Grade >= 5)
            {
                var until = (float)(_scene.Length * 6 / _scene.BurstTime);
                var planet = R > 2e5;
                if (Fluid)
                    planet = true;
                var c = Add(1, Fluid ? 120_000 : 200_000, _scene.BurstTime, 0, until);
                c.Mat.SetVector("_Size", planet ? new Vector4(0.0007f, 0.016f, 0.9f, 0) : new Vector4(0.002f, 0.03f, 1.0f, 0));
                c.Mat.SetVector("_Look", new Vector4(planet ? 0.82f : 0.6f, planet ? 0.11f : 0.9f, 0.9f, 1));
                c.Mat.SetFloat("_ExpStep", (float)ImpactScene.TableStep);
                var table = new Vector4[ImpactScene.TableSize];
                for (var i = 0; i < table.Length; i++)
                    table[i] = new Vector4(_scene.Table[i], 0, 0, 0);
                c.Mat.SetVectorArray("_Exp", table);
                // 맞은 곳에서 먼저 뿜어 나오는 것
                var unit = _scene.BurstTime;
                var s = Add(0, 60_000, _scene.Orbital, 0, (float)(_scene.Length * 2 / _scene.Orbital));
                var b = (float)(_scene.Burst / unitSpeed);
                s.Mat.SetVector("_Speed", new Vector4(b * 1.0f, b * 3.2f, 2f, 0.55f));
                s.Mat.SetVector("_Size", new Vector4(0.0006f, 0.009f, 0.8f, 0.45f));
                s.Mat.SetVector("_Look", new Vector4(0.95f, (float)(0.22 * _scene.Orbital / unit), 0.9f, 1));
                s.Mat.SetVector("_Time0", new Vector4(0, (float)(1.2 * unit / _scene.Orbital), (float)(_scene.Length / _scene.Orbital), (float)(_scene.Length * 2 / _scene.Orbital)));
                s.Mat.SetFloat("_El", 0.55f);
            }
        }

        // ── 조각 ─────────────────────────────────────────

        private void BuildChunks()
        {
            var v = _targetView.Visual;
            _chunks = v.Irregular ? ChunkSet.ForRock(_targetView.SurfaceMesh, 64) : ChunkSet.Sphere;
            _chunkMat = RenderAssets.Material("Chunks");
            if (!string.IsNullOrEmpty(v.Albedo))
                _chunkMat.SetTexture("_MainTex", RenderAssets.Texture(v.Albedo));
            _chunkMat.SetColor("_Tint", v.Tint);
            _chunkMat.SetFloat("_ProcNoise", v.ProcNoise);
            _chunkMat.SetFloat("_NoiseScale", v.Irregular ? 3 : 6);
            _chunkT = Child("Chunks", null, _chunkMat, out _chunkR);
        }

        private static float Rand(int i, int k)
        {
            var x = Mathf.Sin(i * 127.1f + k * 311.7f) * 43758.547f;
            return x - Mathf.Floor(x);
        }

        private void SyncChunks(double s, Vec3d rel)
        {
            var on = s >= 0 && _targetView.PixelRadius > 0.2f;
            _chunkR.enabled = on;
            if (!on)
                return;
            if (_chunks.Mesh == null)
            {
                _chunks.Ready();
                _chunkT.GetComponent<MeshFilter>().sharedMesh = _chunks.Mesh;
                for (var i = 0; i < ChunkSet.Count; i++)
                    _seed[i] = _chunks.Seeds[i];
                _chunkMat.SetVectorArray("_ChunkSeed", _seed);
            }
            else if (_chunkT.GetComponent<MeshFilter>().sharedMesh == null)
            {
                _chunkT.GetComponent<MeshFilter>().sharedMesh = _chunks.Mesh;
                for (var i = 0; i < ChunkSet.Count; i++)
                    _seed[i] = _chunks.Seeds[i];
                _chunkMat.SetVectorArray("_ChunkSeed", _seed);
            }
            // 조각은 부서진 순간의 자세에서 흩어진다
            var q = Event.Target.Rotation.Orientation(Event.Target, Event.Time);
            _chunkT.SetPositionAndRotation(rel.ToVector3(), q);
            _chunkT.localScale = Vector3.one * (float)R;
            var hit = Event.LocalHit.ToVector3();
            var push = Quaternion.Inverse(q) * Event.Incoming.ToVector3();
            var x = s / _scene.BurstTime;
            for (var i = 0; i < ChunkSet.Count; i++)
            {
                var c = _chunks.Seeds[i];
                var dist = (c - hit).magnitude;
                var lag = dist * 0.42f; // 충격이 반대편까지 지나가는 데 걸리는 시간
                var m = 0.72f + Rand(i, 1) * 0.45f + Mathf.Exp(-dist * 2.2f) * 0.55f;
                var f = (float)_scene.Expand((x - lag) * m);
                var jit = new Vector3(Rand(i, 2) - 0.5f, Rand(i, 3) - 0.5f, Rand(i, 4) - 0.5f) * 0.3f;
                var p = c * f + (jit + push * (0.28f * Mathf.Exp(-dist))) * (f - 1);
                _pos[i] = new Vector4(p.x, p.y, p.z, 1);
                var spin = (float)System.Math.Max(x - lag, 0) * (0.05f + 0.5f * Rand(i, 5) * Rand(i, 6)) * Mathf.Rad2Deg;
                var axis = new Vector3(Rand(i, 7) - 0.5f, Rand(i, 8) - 0.5f, Rand(i, 9) - 0.5f).normalized;
                var r = Quaternion.AngleAxis(spin, axis);
                _rot[i] = new Vector4(r.x, r.y, r.z, r.w);
            }
            _chunkMat.SetVectorArray("_ChunkPos", _pos);
            _chunkMat.SetVectorArray("_ChunkRot", _rot);
            var planet = R > 2e5;
            var cool = 1 - Mathf.Exp(-(float)x / 16f);
            _chunkMat.SetVector("_Heat", new Vector4(planet ? Mathf.Lerp(0.95f, 0.45f, cool) * (float)Event.Cooling.GlowAt(s) : 0.55f * Mathf.Exp(-(float)x / 3f), planet ? cool : 1, planet ? 1 : 0, Mathf.Exp(-(float)x / 8f)));
            _chunkMat.SetVector("_Core", new Vector4((float)rel.x, (float)rel.y, (float)rel.z, (float)R));
            _chunkMat.SetVector("_HitAt", hit);
        }

        // ── 매 프레임 ───────────────────────────────────────

        /// <param name="quality">입자를 그리는 비율 0 ~ 1 (느린 컴퓨터에서 줄인다).</param>
        public void Sync(double now, Vec3d cam, float pixelsPerRadian, float realTime, float quality)
        {
            var s = now - Event.Time;
            var target = Event.Target.Position;
            var rel = target - cam;
            var alive = now >= Event.Launch;
            if (_missile != null)
            {
                _missile.Show(alive && s < 0);
                if (alive && s < 0)
                    _missile.Sync(Event, now, target - cam, realTime);
            }
            if (_ghost != null)
            {
                _ghost.Sync(cam, pixelsPerRadian, now);
                _ghost.SetShown(alive && s < Event.Impactor.Radius * 2.2 / Event.Speed && Event.Grade < 5 || alive && s < Event.Impactor.Radius * 0.8 / Event.Speed);
            }
            if (_chunks != null)
                SyncChunks(s, rel);
            if (_scene.IsNova)
                SyncNova(s - _scene.Swell, rel, alive && s >= 0);
            else if (_flash != null)
                SyncFlash(s, rel);
            if (!alive || s < 0)
                return;
            // 맞은 곳 (지금 시각의 자전만큼 돌아간 자리)
            var n = (Event.Destroys ? Event.Normal : Vec3d.Rotate(Event.Target.Orientation, Event.LocalHit).Normalized).ToVector3();
            foreach (var e in _emitters)
            {
                var t = (float)(s / e.Unit);
                if (t < e.From || t > e.Until)
                    continue;
                var m = e.Mat;
                m.SetFloat("_Grow", 1 / Mathf.Sqrt(quality)); // 줄인 만큼 크게
                var t0 = m.GetVector("_Time0");
                t0.x = t - e.From;
                m.SetVector("_Time0", t0);
                m.SetVector("_Center", new Vector4((float)rel.x, (float)rel.y, (float)rel.z, (float)R));
                m.SetVector("_Dir", new Vector4(n.x, n.y, n.z, 0));
                var ax = Event.Incoming.ToVector3();
                m.SetVector("_Axis", new Vector4(ax.x, ax.y, ax.z, 0.12f));
                Graphics.RenderPrimitives(new RenderParams(m) { worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e15f) }, MeshTopology.Triangles, (int)(e.Count * quality) * 3);
            }
        }

        /// <summary>지금 주변을 비추는 밝기 (가장 밝은 것 하나만 비춘다) · 빛나는 곳 (카메라 기준).</summary>
        public double Light { get; private set; }
        public Vec3d FlashAt { get; private set; }

        /// <summary>3000 K는 주황빛, 7000 K는 흰빛.</summary>
        public Color FlashColor => Event.Flash.Kelvin > 5000 ? new Color(1f, 0.97f, 0.95f) : new Color(1f, 0.62f, 0.33f);

        /// <summary>충돌의 빛: 실제 빠르기로 커지면서 밝아지고 천천히 식는다.</summary>
        private void SyncFlash(double s, Vec3d rel)
        {
            var f = Event.Flash;
            var power = (float)f.PowerAt(s);
            var r = f.RadiusAt(s);
            Light = power * r * r * f.SunsAtRadius;
            _flashR.enabled = power > 0.003f;
            if (!_flashR.enabled)
                return;
            var normal = Event.Destroys ? Event.Normal : Vec3d.Rotate(Event.Target.Orientation, Event.LocalHit).Normalized;
            FlashAt = rel + normal * (R + r * 0.3);
            _flashT.position = FlashAt.ToVector3();
            _flash.SetFloat("_WorldRadius", (float)(r * 1.7)); // 빛 번짐까지
            _flash.SetFloat("_MinPixels", 14f * Mathf.Sqrt(power));
            _flash.SetColor("_Color", FlashColor * (power * Mathf.Lerp(5f, 0.9f, Mathf.Clamp01((float)(r / R) * 2))));
        }

        /// <summary>초신성: 부푼 별이 터져 화면이 하얘지고, 둥근 껍질이 퍼지고, 식으면서 실가닥이 얽힌 성운이 된다.</summary>
        private void SyncNova(double s, Vec3d rel, bool on)
        {
            var day = (float)(s / Units.Day);
            var k = !on || s < 0 ? 0 : Mathf.Exp(-day * 70) + 0.16f * Mathf.Exp(-day * 1.4f); // 며칠에 걸쳐 어두워진다
            k *= 1 - Mathf.Exp(-(float)(s / (R / Units.C))); // 별 전체가 밝아지는 데 빛이 반지름을 건너는 시간이 걸린다
            _flashR.enabled = k > 0.01f;
            if (_flashR.enabled)
            {
                _flashT.position = rel.ToVector3();
                _flash.SetFloat("_WorldRadius", (float)(R * (4 + 6 * k) + s * ImpactSystem.ShellSpeed(Event) * 1.3));
                _flash.SetFloat("_MinPixels", 46f * Mathf.Sqrt(k));
                _flash.SetColor("_Color", Color.Lerp(new Color(1f, 0.6f, 0.4f), new Color(0.92f, 0.95f, 1f), k) * (k * 7f));
            }
            _blastR.enabled = on && s > 0;
            if (!_blastR.enabled)
                return;
            BlastPass.Instance.Add(_blastR, _blast);
            var radius = (float)(1.45 + s * ImpactSystem.ShellSpeed(Event) / R);
            var nebula = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0.1f, 3f, day));
            var scale = R * radius; // 껍질 = 1
            _blast.SetVector("_Cam", (rel * (-1 / scale)).ToVector3());
            _blast.SetVector("_T", new Vector4(0, 1.15f * Mathf.Exp(-day * 1.1f), Mathf.Lerp(1.6f, 0.22f, nebula), Event.Seed * 0.37f % 1));
            _blast.SetVector("_P", new Vector4(1, nebula, 1.5f * nebula * (0.45f + 0.55f * Mathf.Exp(-Mathf.Max(day - 4, 0) * 0.1f)), 0));
            _blast.SetFloat("_Scale", (float)scale);
            _blastT.position = rel.ToVector3();
            _blastT.localScale = Vector3.one * (float)(scale * 1.36);
        }

        public void Dispose()
        {
            _ghost?.Destroy();
            Object.Destroy(_root);
            foreach (var e in _emitters)
                Object.Destroy(e.Mat);
            if (_blast != null)
                Object.Destroy(_blast);
            if (_flash != null)
                Object.Destroy(_flash);
            if (_chunkMat != null)
                Object.Destroy(_chunkMat);
        }
    }
}
