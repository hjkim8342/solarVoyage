using UnityEngine;
using UnityEngine.Rendering;

namespace SolarVoyage.Client.Render
{
    /// <summary>
    /// 내 우주선 (3인칭으로 화면에 보인다). 매끈한 미래형 모양을 코드로 만든다 (ShipMeshes), 길이 약 42 m.
    /// 움직이는 동안 엔진 두 개에서 파란 플라스마 불꽃이 나오고, 부스트 중에는 가운데 줄기가 레이저처럼 길게 뻗는다.
    /// </summary>
    public sealed class ShipView
    {
        public Transform Root { get; }

        private readonly Material _engine;
        private readonly Transform[] _flames = new Transform[2], _beams = new Transform[2];
        private readonly Material _flameMat, _beamMat;
        private readonly Renderer[] _plumeRenderers = new Renderer[4];
        private readonly Light _engineLight;
        private readonly Material _strobe;
        private float _nozzleRadius;
        private float _level, _boost;
        private readonly Renderer _canopy;

        private static readonly Color EngineColor = new(0.35f, 0.65f, 1f);

        public ShipView(Transform parent)
        {
            Root = new GameObject("Ship").transform;
            Root.SetParent(parent, false);

            var panels = ShipMeshes.PanelTexture();
            var hull = new Material(Resources.Load<Material>("Materials/ShipHull")) { name = "Hull" };
            hull.SetColor("_BaseColor", new Color(0.86f, 0.88f, 0.92f));
            hull.SetTexture("_BaseMap", panels);
            hull.SetFloat("_Metallic", 0.55f);
            hull.SetFloat("_Smoothness", 0.68f);
            var dark = new Material(Resources.Load<Material>("Materials/ShipHull")) { name = "Graphite" };
            dark.SetColor("_BaseColor", new Color(0.16f, 0.17f, 0.2f));
            dark.SetTexture("_BaseMap", panels);
            dark.SetFloat("_Metallic", 0.7f);
            dark.SetFloat("_Smoothness", 0.55f);
            var accent = new Material(Resources.Load<Material>("Materials/ShipAccent")) { name = "Accent" };
            accent.SetColor("_BaseColor", new Color(0.1f, 0.32f, 0.65f));
            accent.SetTexture("_BaseMap", panels);
            var glass = Resources.Load<Material>("Materials/ShipGlass");
            _engine = new Material(Resources.Load<Material>("Materials/ShipEngine"));

            Part("Fuselage", ShipMeshes.Fuselage(), hull);
            _canopy = Part("Canopy", ShipMeshes.Canopy(), glass);
            Part("Spine", ShipMeshes.Spine(), dark);
            Part("WingL", ShipMeshes.Wing(-1), dark);
            Part("WingR", ShipMeshes.Wing(1), dark);
            Part("FinL", ShipMeshes.Fin(-1), accent);
            Part("FinR", ShipMeshes.Fin(1), accent);

            _flameMat = RenderAssets.Material("EnginePlume");
            _flameMat.SetColor("_Core", new Color(1.1f, 1.7f, 3.2f));
            _flameMat.SetColor("_Edge", new Color(0.06f, 0.22f, 1.1f));
            _flameMat.SetFloat("_Falloff", 1.3f);
            _flameMat.SetFloat("_Diamonds", 4f);
            _beamMat = RenderAssets.Material("EnginePlume");
            _beamMat.SetColor("_Core", new Color(1.5f, 2.4f, 4.2f));
            _beamMat.SetColor("_Edge", new Color(0.15f, 0.45f, 2.0f));
            _beamMat.SetFloat("_Falloff", 1.7f);
            _beamMat.SetFloat("_Diamonds", 9f);
            _beamMat.SetFloat("_DiamondStrength", 0.25f);
            _beamMat.SetFloat("_Flicker", 0.06f);
            var flameMesh = ShipMeshes.Plume(0.12f, 1.2f);
            var beamMesh = ShipMeshes.Plume(0.25f, 1.0f);

            for (var i = 0; i < 2; i++)
            {
                var side = i == 0 ? -1 : 1;
                Part(side < 0 ? "NacelleL" : "NacelleR", ShipMeshes.Nacelle(side, out var nozzle, out var nr), hull);
                Part("Nozzle", ShipMeshes.NozzleInner(nozzle, nr), _engine);
                _nozzleRadius = nr;
                _flames[i] = Plume("Flame", flameMesh, _flameMat, nozzle, out _plumeRenderers[i * 2]);
                _beams[i] = Plume("Beam", beamMesh, _beamMat, nozzle, out _plumeRenderers[i * 2 + 1]);
            }

            // 엔진 빛이 선체 뒤쪽을 비춘다.
            var lightGo = new GameObject("EngineLight");
            lightGo.transform.SetParent(Root, false);
            lightGo.transform.localPosition = new Vector3(0, 0, -24f);
            _engineLight = lightGo.AddComponent<Light>();
            _engineLight.type = LightType.Point;
            _engineLight.color = new Color(0.45f, 0.7f, 1f);
            _engineLight.range = 45f;
            _engineLight.intensity = 0;
            _engineLight.shadows = LightShadows.None;

            // 항해등: 왼쪽 빨강, 오른쪽 초록 (늘 켜짐), 꼬리 흰색 깜빡임.
            NavLight(new Vector3(-15.7f, -1.25f, -14f), new Color(2.2f, 0.15f, 0.1f));
            NavLight(new Vector3(15.7f, -1.25f, -14f), new Color(0.1f, 2.0f, 0.4f));
            _strobe = NavLight(new Vector3(0, 2.2f, -17.2f), Color.white);
        }

        /// <summary>조종석 시점: 눈이 유리 덮개 안에 있으니 덮개는 그리지 않는다 (안쪽 면 · 반사가 시야를 가린다).</summary>
        public void SetCockpit(bool on) => _canopy.enabled = !on;

        private Renderer Part(string name, Mesh mesh, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(Root, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            return r;
        }

        private Transform Plume(string name, Mesh mesh, Material mat, Vector3 at, out Renderer renderer)
        {
            var go = new GameObject(name);
            go.transform.SetParent(Root, false);
            go.transform.localPosition = at;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            renderer = r;
            return go.transform;
        }

        private Material NavLight(Vector3 at, Color color)
        {
            var m = RenderAssets.Material("Glow");
            m.SetFloat("_WorldRadius", 0.9f);
            m.SetFloat("_MinPixels", 0f);
            m.SetFloat("_Falloff", 2.2f);
            m.SetColor("_Color", color);
            var go = new GameObject("NavLight");
            go.transform.SetParent(Root, false);
            go.transform.localPosition = at;
            go.AddComponent<MeshFilter>().sharedMesh = MeshFactory.Quad();
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
            return m;
        }

        /// <summary>
        /// 엔진 세기. level 0 = 꺼짐 (멈춤), 1 = 최대. boost면 가운데 줄기가 레이저처럼 길게 뻗는다.
        /// 값은 부드럽게 따라간다 (dt = 현실 초).
        /// </summary>
        public void SetThrust(float level, bool boost, float dt)
        {
            _level = Mathf.MoveTowards(_level, Mathf.Clamp01(level), dt * 2.5f);
            _boost = Mathf.MoveTowards(_boost, boost ? 1f : 0f, dt * (boost ? 1.5f : 3f));
            var on = _level > 0.01f || _boost > 0.01f;
            foreach (var r in _plumeRenderers)
                r.enabled = on;

            var rad = _nozzleRadius;
            var flameLen = Mathf.Lerp(4f, 26f, _level) + _boost * 30f;
            var flameRad = rad * (0.85f + 0.15f * _level + 0.1f * _boost);
            var beamLen = Mathf.Lerp(8f, 34f, _level) + _boost * 120f;
            var beamRad = rad * (0.3f + 0.15f * _boost);
            for (var i = 0; i < 2; i++)
            {
                _flames[i].localScale = new Vector3(flameRad, flameRad, flameLen);
                _beams[i].localScale = new Vector3(beamRad, beamRad, beamLen);
            }
            _flameMat.SetFloat("_Intensity", _level * 0.65f + _boost * 0.6f);
            _beamMat.SetFloat("_Intensity", _level * 0.5f + _boost * 1.5f);

            _engine.SetColor("_EmissionColor", EngineColor * (0.25f + _level * 4f + _boost * 10f));
            _engineLight.intensity = (_level * 6f + _boost * 14f);
            _engineLight.enabled = _engineLight.intensity > 0.01f;

            // 꼬리 흰 불빛: 1.2초마다 짧게 두 번.
            var t = Time.unscaledTime % 1.2f;
            var flash = t < 0.06f || (t > 0.18f && t < 0.24f) ? 3f : 0f;
            _strobe.SetColor("_Color", new Color(flash, flash, flash * 1.05f));
        }
    }
}
