using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Math;
using UnityEngine;

namespace SolarVoyage.Client.Render
{
    /// <summary>천체 하나의 그림: 표면 · 구름 · 대기 · 고리 · (태양) 빛 번짐. 위치는 카메라 기준으로 매 프레임 놓는다.</summary>
    public sealed class BodyView
    {
        public Body Body { get; }
        public BodyVisual Visual { get; }
        /// <summary>화면에서 반지름 (픽셀). 점 표시 · 선택에 쓴다.</summary>
        public float PixelRadius { get; private set; }
        public Vector3 CameraRelative { get; private set; }
        public double Distance { get; private set; }
        /// <summary>부서져서 더는 천체로 그리지 않는다 (09 문서).</summary>
        public bool Destroyed => Body.Destroyed;
        /// <summary>부서지는 시각 뒤에도 부풀며 남아 있는 시간 (터지는 별, 초).</summary>
        public double SwellSeconds { get; set; }
        public Mesh SurfaceMesh { get; }
        private readonly Vector3[] _rock;
        private float _clouds01 = 1, _dust;

        private readonly GameObject _root;
        private readonly Transform _surface, _clouds, _atmo, _ring, _glow, _glow2;
        private readonly Renderer _surfaceR, _cloudsR, _atmoR, _ringR, _glowR, _glow2R;
        private readonly Material _surfaceM, _cloudsM, _atmoM;
        private readonly float _cloudPeriodDays = 6f;

        public BodyView(Body body, Transform parent)
        {
            Body = body;
            var irregular = body.Kind != BodyKind.Star && body.Kind != BodyKind.Planet && body.Radius < 200_000;
            Visual = BodyVisuals.For(body.English, body.Kind == BodyKind.Moon, irregular, body.Radius);
            _root = new GameObject(body.English);
            _root.transform.SetParent(parent, false);

            var detail = body.Radius > 1_000_000 ? 256 : body.Radius > 200_000 ? 128 : 64;
            var mesh = Visual.Irregular ? MeshFactory.Rock(body.Id.GetHashCode()) : MeshFactory.Sphere(detail);
            SurfaceMesh = mesh;
            if (Visual.Irregular)
                _rock = mesh.vertices;
            _surface = Child("Surface", mesh, _surfaceM = SurfaceMaterial(), out _surfaceR);

            if (!string.IsNullOrEmpty(Visual.Clouds))
            {
                _cloudsM = RenderAssets.Material("Clouds");
                _cloudsM.SetTexture("_CloudTex", RenderAssets.Texture(Visual.Clouds));
                _clouds = Child("Clouds", MeshFactory.Sphere(256), _cloudsM, out _cloudsR);
            }

            if (Visual.Atmosphere != null)
            {
                _atmoM = AtmosphereMaterial(Visual.Atmosphere, (float)body.Radius);
                _atmo = Child("Atmosphere", MeshFactory.Sphere(128), _atmoM, out _atmoR);
            }

            if (Visual.Ring != null)
            {
                var m = RenderAssets.Material("Ring");
                var tex = RenderAssets.Texture(Visual.Ring.Texture);
                m.SetTexture("_RingTex", tex);
                m.SetFloat("_PlanetRadiusRatio", (float)(body.EquatorialRadius / Visual.Ring.Outer));
                m.SetFloat("_PlanetFlattening", (float)(body.PolarRadius / body.EquatorialRadius));
                m.SetFloat("_Brightness", Visual.Ring.Brightness);
                _ring = Child("Ring", MeshFactory.Ring(Visual.Ring.Inner / Visual.Ring.Outer), m, out _ringR);
                _surfaceM.SetTexture("_RingTex", tex);
                _surfaceM.SetFloat("_RingInner", (float)(Visual.Ring.Inner / body.EquatorialRadius));
                _surfaceM.SetFloat("_RingOuter", (float)(Visual.Ring.Outer / body.EquatorialRadius));
            }

            if (Visual.Kind == SurfaceKind.Star)
            {
                var g = RenderAssets.Material("Glow");
                g.SetColor("_Color", new Color(1f, 0.85f, 0.65f) * 2.5f);
                g.SetFloat("_WorldRadius", (float)body.Radius * 5f);
                g.SetFloat("_MinPixels", 3f); // 아주 멀면 밝은 별처럼 작은 점만 남는다
                g.SetFloat("_Falloff", 2.2f);
                g.SetFloat("_SunDim", 1);
                _glow = Child("Glow", MeshFactory.Quad(), g, out _glowR);
                var g2 = RenderAssets.Material("Glow");
                g2.SetColor("_Color", new Color(1f, 0.72f, 0.45f) * 0.5f);
                g2.SetFloat("_WorldRadius", (float)body.Radius * 18f);
                g2.SetFloat("_MinPixels", 0f); // 실제 크기대로 (거리에 따라 작아진다)
                g2.SetFloat("_Falloff", 1.2f);
                g2.SetFloat("_SunDim", 0.7f);
                _glow2 = Child("Glow2", MeshFactory.Quad(), g2, out _glow2R);
            }
        }

        private Transform Child(string name, Mesh mesh, Material mat, out Renderer renderer)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            renderer = r;
            return go.transform;
        }

        private Material SurfaceMaterial()
        {
            var v = Visual;
            var m = RenderAssets.Material("Planet");
            if (!string.IsNullOrEmpty(v.Albedo))
                m.SetTexture("_MainTex", RenderAssets.Texture(v.Albedo));
            m.SetColor("_Tint", v.Tint);
            if (!string.IsNullOrEmpty(v.Night))
            {
                m.SetTexture("_NightTex", RenderAssets.Texture(v.Night));
                m.SetFloat("_NightStrength", v.NightStrength);
            }
            if (!string.IsNullOrEmpty(v.Specular))
            {
                m.SetTexture("_SpecTex", RenderAssets.Texture(v.Specular));
                m.SetFloat("_SpecStrength", v.SpecStrength);
            }
            if (!string.IsNullOrEmpty(v.Normal))
            {
                m.SetTexture("_NormalTex", RenderAssets.Texture(v.Normal));
                m.SetFloat("_NormalStrength", v.NormalStrength);
            }
            if (!string.IsNullOrEmpty(v.Clouds))
            {
                m.SetTexture("_CloudTex", RenderAssets.Texture(v.Clouds));
                m.SetFloat("_CloudShadow", 0.55f);
            }
            m.SetFloat("_Airless", v.Kind == SurfaceKind.Airless ? 1 : 0);
            m.SetFloat("_Limb", v.Kind == SurfaceKind.Gas ? 1 : 0);
            m.SetColor("_AtmoColor", v.RimColor);
            m.SetVector("_CraterDepth", new Vector4((float)Core.Impact.ImpactMath.ComplexDepthKm(Body), (float)(Body.Radius / 1000), 0, 0));
            m.SetFloat("_Relief", (float)(Core.Impact.ImpactMath.MaxRelief(Body) / Body.Radius));
            m.SetFloat("_Fluid", v.Kind == SurfaceKind.Star ? 2 : Core.Impact.ImpactMath.IsGas(Body) ? 1 : 0);
            m.SetFloat("_ProcNoise", v.ProcNoise);
            m.SetFloat("_NoiseScale", Visual.Irregular ? 3f : 6f);
            if (v.Kind == SurfaceKind.Star)
                m.SetFloat("_Emission", 14f);
            return m;
        }

        /// <summary>이 방향(천체에 붙은 좌표)의 표면까지 거리 (m). 울퉁불퉁한 천체는 그 모양대로.</summary>
        public double SurfaceAt(Vec3d local)
        {
            if (_rock == null)
                return Body.Radius;
            var d = local.ToVector3();
            float best = -2, r = 1;
            foreach (var v in _rock)
            {
                var m = v.magnitude;
                var k = Vector3.Dot(v, d) / m;
                if (k > best)
                    (best, r) = (k, m);
            }
            return Body.Radius * r;
        }

        /// <summary>그리지 않게 (날아와 부딪힌 천체).</summary>
        public void SetShown(bool on) => _root.SetActive(on);

        /// <summary>공격 자국 (ImpactView가 매 프레임 계산). clouds = 남은 구름, dust = 하늘을 덮은 먼지 0 ~ 1.</summary>
        public void SetDamage(int hits, Vector4[] dir, Vector4[] a, Vector4[] b, Vector4[] c, int burns, Vector4[] burn, Vector4[] heat, float clouds, float dust)
        {
            foreach (var m in new[] { _surfaceM, _cloudsM })
            {
                if (m == null)
                    continue;
                m.SetFloat("_HitCount", hits);
                m.SetVectorArray("_HitDir", dir);
                m.SetVectorArray("_HitA", a);
                m.SetVectorArray("_HitB", b);
                m.SetVectorArray("_HitC", c);
            }
            _surfaceM.SetFloat("_BurnCount", burns);
            _surfaceM.SetVectorArray("_Burn", burn);
            _surfaceM.SetVectorArray("_BurnHeat", heat);
            _clouds01 = clouds;
            if (_cloudsM != null)
            {
                _cloudsM.SetFloat("_Fade", clouds);
                _surfaceM.SetFloat("_CloudShadow", 0.55f * clouds);
            }
            if (_atmoM != null && !Mathf.Approximately(dust, _dust))
            {
                // 먼지로 흐려진 하늘: 푸른 산란이 줄고 누런 먼지가 가득 찬다
                _dust = dust;
                var s = Visual.Atmosphere;
                var r = (float)Body.Radius;
                _atmoM.SetVector("_Rayleigh", s.Rayleigh * (r * Mathf.Lerp(1, 0.25f, dust)));
                _atmoM.SetFloat("_Mie", Mathf.Max(s.Mie, 2e-6f) * r * Mathf.Lerp(1, 9f, dust));
                _atmoM.SetFloat("_MieH", Mathf.Lerp(s.MieScaleHeight, 9000, dust) / r);
                _atmoM.SetColor("_MieColor", Color.Lerp(s.MieColor, new Color(0.95f, 0.62f, 0.38f), dust));
            }
        }

        private static Material AtmosphereMaterial(AtmosphereSpec a, float radius)
        {
            var m = RenderAssets.Material("Atmosphere");
            m.SetFloat("_PlanetRadius", radius);
            m.SetFloat("_AtmoRadius", (radius + a.Height) / radius);
            m.SetVector("_Rayleigh", a.Rayleigh * radius);
            m.SetFloat("_RayleighH", a.RayleighScaleHeight / radius);
            m.SetFloat("_Mie", a.Mie * radius);
            m.SetFloat("_MieH", a.MieScaleHeight / radius);
            m.SetColor("_MieColor", a.MieColor);
            m.SetFloat("_MieG", a.MieG);
            m.SetFloat("_Intensity", a.Intensity);
            return m;
        }

        /// <summary>카메라 기준으로 놓는다. pixelsPerRadian = 화면 세로 픽셀 / 세로 시야각.</summary>
        public void Sync(Vec3d cameraPos, float pixelsPerRadian, double time)
        {
            var rel = Body.Position - cameraPos;
            Distance = rel.Magnitude;
            CameraRelative = rel.ToVector3();
            var radius = Body.EquatorialRadius;
            PixelRadius = Distance > radius ? (float)(System.Math.Asin(radius / Distance) * pixelsPerRadian) : 1e5f;
            var gone = Body.Destroyed && time >= Body.DestroyedAt + SwellSeconds;
            var swell = Body.Destroyed && !gone ? (float)((time - Body.DestroyedAt) / SwellSeconds) : 0;
            var visible = PixelRadius > 0.35f && !gone;
            _root.transform.SetPositionAndRotation(CameraRelative, Body.Orientation);
            _surfaceR.enabled = visible;
            var eq = (float)Body.EquatorialRadius;
            var pol = (float)Body.PolarRadius;
            _surface.localScale = Visual.Irregular ? Vector3.one * (float)Body.Radius : new Vector3(eq, pol, eq);
            if (swell > 0)
                _surface.localScale *= 1 + 0.45f * swell * swell + 0.02f * Mathf.Sin(swell * 40) * swell; // 부풀며 울렁인다

            if (_clouds != null)
            {
                _cloudsR.enabled = visible && PixelRadius > 2 && _clouds01 > 0.01f;
                _clouds.localScale = new Vector3(eq, pol, eq) * 1.0035f;
                var offset = (float)(time / (_cloudPeriodDays * Units.Day) % 1.0);
                _cloudsM.SetFloat("_Offset", offset);
                _surfaceM.SetFloat("_CloudOffset", offset);
            }
            if (_atmo != null)
            {
                var top = (float)(Body.Radius + Visual.Atmosphere.Height);
                _atmo.localScale = Vector3.one * top;
                _atmoR.enabled = visible && PixelRadius > 1.5f;
                var inside = Distance < top;
                _atmoM.SetFloat("_Inside", inside ? 1 : 0);
                _atmoM.SetFloat("_Cull", inside ? 1 : 2);
            }
            if (_ring != null)
            {
                _ring.localScale = Vector3.one * Visual.Ring.Outer;
                _ringR.enabled = !Body.Destroyed && PixelRadius * Visual.Ring.Outer / eq > 1f;
            }
            if (_glow != null)
            {
                _glowR.enabled = _glow2R.enabled = !gone;
            }
        }

        // ── 점 · 이름표 표시 규칙 ─────────────────────────────

        /// <summary>이름표를 띄우는지.</summary>
        public bool LabelVisible { get; private set; }
        /// <summary>화면에 (그림이나 점으로) 보이는지 — 클릭으로 고를 수 있다.</summary>
        public bool Shown { get; private set; }
        /// <summary>점 반지름 (px). 0이면 점 없음.</summary>
        public float DotRadius { get; private set; }
        public Color DotColor { get; private set; }
        public bool ShowMoonOrbit { get; private set; }

        public void UpdateVisibility(Body selected, Core.Flight.ShipFlight ship, float pixelsPerRadian)
        {
            var b = Body;
            var isSel = b == selected;
            bool label;
            switch (b.Kind)
            {
                case BodyKind.Star:
                case BodyKind.Planet:
                    label = true;
                    break;
                case BodyKind.Moon:
                {
                    var dp = Distance - 0; // 카메라 → 이 위성
                    var a = b.Orbit.SemiMajorAxis;
                    var parentDist = (b.Parent.Position - (b.Position - new Vec3d(CameraRelative.x, CameraRelative.y, CameraRelative.z))).Magnitude;
                    // 큰 위성은 행성계 안에 있으면, 중간 크기는 가까이 가면, 크기를 모르는 작은 위성은 바로 옆에서만 이름을 띄운다.
                    var range = b.Radius >= 100_000 ? a * 6 : b.Radius >= 20_000 && !b.SizeEstimated ? a * 1.2 : 0;
                    label = isSel || parentDist < range || PixelRadius > 3 || dp < b.Radius * 400;
                    break;
                }
                default:
                {
                    var range = b.Kind == BodyKind.Asteroid && b.Orbit.SemiMajorAxis < 6 * Units.AU ? 0.8 * Units.AU : 10 * Units.AU;
                    label = isSel || Distance < range || PixelRadius > 3;
                    break;
                }
            }
            LabelVisible = label;
            Shown = label || PixelRadius > 0.5f;
            ShowMoonOrbit = b.Kind == BodyKind.Moon && label && (b.Radius >= 50_000 || isSel);

            DotRadius = 0;
            if (!Shown || b.Destroyed || b.Kind == BodyKind.Star || PixelRadius >= 3f)
                return;
            var sunDistAu = System.Math.Max(b.Position.Magnitude / Units.AU, 0.05);
            var ratio = b.Radius / System.Math.Max(Distance, 1);
            var flux = Visual.Albedo01 * ratio * ratio / (sunDistAu * sunDistAu);
            var mag = -2.5 * System.Math.Log10(System.Math.Max(flux, 1e-30));
            var intensity = (float)System.Math.Clamp(System.Math.Pow(10, -0.2 * (mag - 23)), 0.2, 4.0);
            if (label)
                intensity = Mathf.Max(intensity, b.Kind == BodyKind.Planet ? 1.1f : 0.6f);
            var fade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1.2f, 3f, PixelRadius));
            DotRadius = Mathf.Clamp(1.6f + Mathf.Sqrt(intensity), 1.8f, 3.8f);
            DotColor = Visual.DotColor * intensity * fade;
        }

        public void Destroy() => Object.Destroy(_root);
    }
}
