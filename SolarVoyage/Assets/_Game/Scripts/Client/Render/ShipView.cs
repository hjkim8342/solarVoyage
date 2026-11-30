using UnityEngine;

namespace SolarVoyage.Client.Render
{
    /// <summary>내 우주선 (3인칭으로 화면에 보인다). 기본 도형으로 만든 임시 모양, 길이 약 42 m.</summary>
    public sealed class ShipView
    {
        public Transform Root { get; }
        private readonly Material _engine;
        private readonly Material[] _plumes;
        private static readonly Color EngineColor = new(0.35f, 0.65f, 1f);

        public ShipView(Transform parent)
        {
            Root = new GameObject("Ship").transform;
            Root.SetParent(parent, false);
            var hull = Resources.Load<Material>("Materials/ShipHull");
            var accent = Resources.Load<Material>("Materials/ShipAccent");
            var glass = Resources.Load<Material>("Materials/ShipGlass");
            _engine = new Material(Resources.Load<Material>("Materials/ShipEngine"));

            Part(PrimitiveType.Capsule, hull, new Vector3(0, 0, -1), new Vector3(90, 0, 0), new Vector3(7, 16, 5));
            Part(PrimitiveType.Sphere, hull, new Vector3(0, 0, 14), Vector3.zero, new Vector3(5.2f, 3.8f, 14));
            Part(PrimitiveType.Sphere, glass, new Vector3(0, 2.1f, 8), Vector3.zero, new Vector3(3.4f, 2.4f, 7));
            // 날개 (뒤로 젖힘)
            Part(PrimitiveType.Cube, accent, new Vector3(-9, -0.6f, -5), new Vector3(0, -24, -4), new Vector3(15, 0.7f, 7));
            Part(PrimitiveType.Cube, accent, new Vector3(9, -0.6f, -5), new Vector3(0, 24, 4), new Vector3(15, 0.7f, 7));
            Part(PrimitiveType.Cube, hull, new Vector3(-15.5f, 0.6f, -9.5f), new Vector3(0, 0, -8), new Vector3(0.8f, 4, 5));
            Part(PrimitiveType.Cube, hull, new Vector3(15.5f, 0.6f, -9.5f), new Vector3(0, 0, 8), new Vector3(0.8f, 4, 5));
            // 꼬리 날개
            Part(PrimitiveType.Cube, accent, new Vector3(0, 3.6f, -12), new Vector3(-20, 0, 0), new Vector3(0.7f, 5.5f, 6));
            // 엔진 두 개 + 분사구
            _plumes = new Material[2];
            for (var s = -1; s <= 1; s += 2)
            {
                Part(PrimitiveType.Cylinder, hull, new Vector3(4.6f * s, -0.4f, -13), new Vector3(90, 0, 0), new Vector3(3.6f, 6.5f, 3.6f));
                Part(PrimitiveType.Cylinder, accent, new Vector3(4.6f * s, -0.4f, -19.4f), new Vector3(90, 0, 0), new Vector3(3.9f, 0.6f, 3.9f));
                Part(PrimitiveType.Cylinder, _engine, new Vector3(4.6f * s, -0.4f, -19.8f), new Vector3(90, 0, 0), new Vector3(3.0f, 0.15f, 3.0f));
                var plume = RenderAssets.Material("Glow");
                plume.SetFloat("_WorldRadius", 7f);
                plume.SetFloat("_MinPixels", 0f);
                plume.SetFloat("_Falloff", 2.4f);
                _plumes[(s + 1) / 2] = plume;
                var go = new GameObject("Plume");
                go.transform.SetParent(Root, false);
                go.transform.localPosition = new Vector3(4.6f * s, -0.4f, -22f);
                go.AddComponent<MeshFilter>().sharedMesh = MeshFactory.Quad();
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = plume;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        private void Part(PrimitiveType type, Material mat, Vector3 pos, Vector3 euler, Vector3 scale)
        {
            var go = GameObject.CreatePrimitive(type);
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(Root, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(euler);
            go.transform.localScale = scale;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        /// <summary>엔진 빛: 스로틀 0~1, 부스트 중이면 아주 밝게.</summary>
        public void SetThrust(float throttle, bool boosting)
        {
            var k = boosting ? 14f : 0.4f + Mathf.Abs(throttle) * 4f;
            _engine.SetColor("_EmissionColor", EngineColor * k);
            foreach (var p in _plumes)
                p.SetColor("_Color", EngineColor * (boosting ? 3.5f : Mathf.Abs(throttle) * 1.2f + 0.05f));
        }
    }
}
