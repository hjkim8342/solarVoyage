using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace SolarVoyage.Client.Render
{
    /// <summary>실제 탐사선 모양 (Resources/Probes, tools/convert_models.py). 로컬 +z = 안테나나 태양 쪽.</summary>
    public sealed class ProbeView
    {
        public Transform Root { get; }
        public string Model { get; }
        private readonly Transform _lander; // 아폴로: 착륙선 (떼어 낸 뒤 숨긴다)

        public ProbeView(string model, Transform parent)
        {
            Model = model;
            Root = new GameObject("Probe " + model).transform;
            Root.SetParent(parent, false);
            if (model == "apollo")
            {
                // 사령선(꼬리 −z, 코 +z) + 코에 도킹한 착륙선
                var csm = Build("csm", Root);
                csm.localPosition = new Vector3(0, 0, -0.1f);
                _lander = Build("lm", Root);
                _lander.localPosition = new Vector3(0, 0, 0);
            }
            else
                Build(model, Root);
        }

        public bool LanderAttached
        {
            set
            {
                if (_lander != null)
                    _lander.gameObject.SetActive(value);
            }
        }

        public void Dispose() => Object.Destroy(Root.gameObject);

        private static Transform Build(string name, Transform parent)
        {
            var root = new GameObject(name).transform;
            root.SetParent(parent, false);
            var asset = Resources.Load<TextAsset>("Probes/" + name);
            if (asset == null)
            {
                Debug.LogError("탐사선 모양 없음: " + name);
                return root;
            }
            using var r = new BinaryReader(new MemoryStream(asset.bytes));
            if (new string(r.ReadChars(4)) != "SVPM")
                return root;
            int parts = r.ReadInt32(), textures = r.ReadInt32();
            var tex = new Texture2D[textures];
            for (var i = 0; i < textures; i++)
                tex[i] = Resources.Load<Texture2D>($"Probes/{name}_{i}");
            for (var p = 0; p < parts; p++)
            {
                var color = new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), 1);
                r.ReadSingle();
                var t = r.ReadInt32();
                float metal = r.ReadSingle(), smooth = r.ReadSingle();
                int nv = r.ReadInt32(), ni = r.ReadInt32();
                var v = new Vector3[nv];
                var n = new Vector3[nv];
                var uv = new Vector2[nv];
                for (var i = 0; i < nv; i++) v[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                for (var i = 0; i < nv; i++) n[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                for (var i = 0; i < nv; i++) uv[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
                var idx = new int[ni];
                for (var i = 0; i < ni; i++) idx[i] = r.ReadInt32();
                TwoSided(ref v, ref n, ref uv, ref idx);
                var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
                mesh.vertices = v;
                mesh.normals = n;
                mesh.uv = uv;
                mesh.triangles = idx;
                mesh.RecalculateBounds();
                var m = new Material(Resources.Load<Material>("Materials/ShipHull"));
                m.SetTexture("_BaseMap", t >= 0 ? tex[t] : null);
                m.SetColor("_BaseColor", color);
                m.SetFloat("_Metallic", metal);
                m.SetFloat("_Smoothness", smooth);
                var go = new GameObject("part" + p);
                go.transform.SetParent(root, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = m;
                mr.shadowCastingMode = ShadowCastingMode.Off;
            }
            return root;
        }

        /// <summary>얇은 접시 · 전지판은 한 겹이라 뒷면을 따로 만든다 (법선도 뒤집어야 뒷면이 햇빛을 제대로 받는다).</summary>
        private static void TwoSided(ref Vector3[] v, ref Vector3[] n, ref Vector2[] uv, ref int[] idx)
        {
            int nv = v.Length, ni = idx.Length;
            System.Array.Resize(ref v, nv * 2);
            System.Array.Resize(ref n, nv * 2);
            System.Array.Resize(ref uv, nv * 2);
            System.Array.Resize(ref idx, ni * 2);
            for (var i = 0; i < nv; i++)
            {
                v[nv + i] = v[i];
                n[nv + i] = -n[i];
                uv[nv + i] = uv[i];
            }
            for (var i = 0; i < ni; i += 3)
            {
                int a = idx[i], b = idx[i + 1], c = idx[i + 2];
                // 원본에 감긴 방향이 법선과 반대인 면이 섞여 있다
                if (Vector3.Dot(Vector3.Cross(v[b] - v[a], v[c] - v[a]), n[a] + n[b] + n[c]) < 0)
                    (idx[i + 1], idx[i + 2]) = (b, c) = (c, b);
                idx[ni + i] = nv + a;
                idx[ni + i + 1] = nv + c;
                idx[ni + i + 2] = nv + b;
            }
        }
    }
}
