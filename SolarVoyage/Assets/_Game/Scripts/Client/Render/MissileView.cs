using SolarVoyage.Core.Impact;
using SolarVoyage.Core.Math;
using UnityEngine;

namespace SolarVoyage.Client.Render
{
    /// <summary>핵미사일: 길이 8 m. 멀어서 몸체가 안 보여도 엔진 불빛은 작은 점으로 보인다.</summary>
    public sealed class MissileView
    {
        private readonly Transform _root, _light;
        private readonly Material _glow;

        public MissileView(Transform parent)
        {
            _root = new GameObject("Missile").transform;
            _root.SetParent(parent, false);
            Part(ShipMeshes.Revolve(new[]
            {
                new Vector2(0.001f, 4.4f), new Vector2(0.18f, 4.0f), new Vector2(0.38f, 3.2f), new Vector2(0.5f, 2.2f), new Vector2(0.52f, 2.0f), new Vector2(0.52f, -3.2f),
                new Vector2(0.42f, -3.4f), new Vector2(0.5f, -4.0f), new Vector2(0.001f, -3.7f),
            }, 28, Vector2.zero), Ship(new Color(0.8f, 0.82f, 0.85f)));
            Part(ShipMeshes.Boxes((new Vector3(0, 0, -2.9f), new Vector3(2.6f, 0.06f, 1.2f), Vector3.zero), (new Vector3(0, 0, -2.9f), new Vector3(0.06f, 2.6f, 1.2f), Vector3.zero)),
                Ship(new Color(0.7f, 0.16f, 0.1f)));
            var flame = RenderAssets.Material("EnginePlume");
            flame.SetColor("_Core", new Color(4f, 2.8f, 1.6f));
            flame.SetColor("_Edge", new Color(1.6f, 0.5f, 0.12f));
            flame.SetFloat("_Intensity", 1.2f);
            var f = Part(ShipMeshes.Plume(0.2f, 1.2f), flame);
            f.localPosition = new Vector3(0, 0, -3.9f);
            f.localScale = new Vector3(0.6f, 0.6f, 14f);
            _glow = RenderAssets.Material("Glow");
            _glow.SetFloat("_WorldRadius", 9f);
            _glow.SetFloat("_MinPixels", 9f);
            _glow.SetColor("_Color", new Color(1f, 0.62f, 0.3f) * 3.5f);
            _light = Part(MeshFactory.Quad(), _glow);
            _light.localPosition = new Vector3(0, 0, -5f);
        }

        private static Material Ship(Color c)
        {
            var m = RenderAssets.Material("Ship");
            m.SetColor("_BaseColor", c);
            m.SetFloat("_Metallic", 0.5f);
            m.SetFloat("_Smoothness", 0.6f);
            return m;
        }

        private Transform Part(Mesh mesh, Material mat)
        {
            var go = new GameObject("Part");
            go.transform.SetParent(_root, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go.transform;
        }

        public void Show(bool on) => _root.gameObject.SetActive(on);

        public void Sync(ImpactEvent e, double now, Vec3d targetRel, float realTime)
        {
            var p = e.MissileOffset(now);
            var h = (e.Time - e.Launch) * 1e-3;
            var d = (e.MissileOffset(now + h) - p).ToVector3();
            _root.position = (targetRel + p).ToVector3();
            if (d.sqrMagnitude > 0)
                _root.rotation = Quaternion.LookRotation(d.normalized);
            _glow.SetColor("_Color", new Color(1f, 0.62f, 0.3f) * (3.2f + 0.5f * Mathf.Sin(realTime * 47)));
        }
    }
}
