using SolarVoyage.Core.Math;
using UnityEngine;
using UnityEngine.Rendering;

namespace SolarVoyage.Client.Render
{
    /// <summary>
    /// 내 우주선: 지름 24 m 공 모양 (10 문서). 앞은 둥근 조종석 창과 빛나는 고리, 뒤는 엔진 7개.
    /// 비행 = 파란 불꽃 7개, 부스트 = 가운데로 모여 길게 뻗는 빛줄기, 감속 = 앞쪽 작은 분사구, 방향 전환 = 옆쪽 분사구가 짧게.
    /// </summary>
    public sealed class ShipView
    {
        public Transform Root { get; }

        /// <summary>레이저가 나가는 고리 위의 점들 · 미사일 문 (우주선 기준, m).</summary>
        public static readonly Vector3 DoorAt = new(0, -ShipMeshes.R, 0.5f);

        private readonly Transform[] _flames = new Transform[7], _brakes = new Transform[8], _turns = new Transform[4];
        private readonly Renderer[] _flameR = new Renderer[7], _brakeR = new Renderer[8], _turnR = new Renderer[4];
        private readonly MaterialPropertyBlock _block = new();
        private readonly float[] _nozzle = new float[7];
        private readonly Transform _beam;
        private readonly Renderer _beamR;
        private readonly Material _flameMat, _beamMat, _jetMat, _hull, _ring, _core, _strobe;
        private float _level, _boost, _brake, _laser, _door;
        private Vector2 _turn;

        private static readonly Color EngineColor = new(0.35f, 0.65f, 1f);
        private static readonly int BodyId = Shader.PropertyToID("_SV_ShipBody"), BodyColorId = Shader.PropertyToID("_SV_ShipBodyColor"),
            EngineId = Shader.PropertyToID("_SV_ShipEngine"), IntensityId = Shader.PropertyToID("_Intensity");

        public ShipView(Transform parent)
        {
            Root = new GameObject("Ship").transform;
            Root.SetParent(parent, false);

            _hull = Mat("Hull", new Color(0.86f, 0.88f, 0.92f), 0.82f, 0.72f);
            _hull.SetFloat("_Panels", 1);
            var frame = Mat("Frame", new Color(0.62f, 0.65f, 0.7f), 0.95f, 0.8f);
            var dark = Mat("Dark", new Color(0.09f, 0.1f, 0.12f), 0.6f, 0.5f);
            var cabin = Mat("Cabin", new Color(0.16f, 0.17f, 0.2f), 0.1f, 0.35f);
            cabin.SetColor("_Emission", new Color(0.007f, 0.010f, 0.014f));
            var seat = Mat("Seat", new Color(0.35f, 0.36f, 0.4f), 0.05f, 0.45f);
            seat.SetColor("_Emission", new Color(0.012f, 0.014f, 0.018f));
            _ring = Mat("Ring", Color.black, 0, 0.5f);
            _core = Mat("Core", new Color(0.05f, 0.05f, 0.06f), 0.5f, 0.5f);

            Part("HullFront", ShipMeshes.HullFront(), _hull);
            Part("HullBack", ShipMeshes.HullBack(), _hull);
            Part("Groove", ShipMeshes.RingGroove(), dark);
            Part("Ring", ShipMeshes.RingLight(), _ring);
            Part("WindowFrame", ShipMeshes.WindowFrame(), frame);
            Part("CabinWall", ShipMeshes.CabinWall(), cabin);
            BuildCabin(cabin, seat);
            Part("EngineBay", ShipMeshes.EngineBay(), dark);
            var glass = Mat("Glass", Color.black, 0, 0.97f);
            glass.SetFloat("_Glass", 1);
            glass.SetFloat("_Src", (float)BlendMode.One);
            glass.SetFloat("_Dst", (float)BlendMode.OneMinusSrcAlpha);
            glass.SetFloat("_ZWrite", 0);
            glass.renderQueue = (int)RenderQueue.Transparent;
            Part("Window", ShipMeshes.Window(), glass);

            _flameMat = PlumeMaterial(new Color(1.1f, 1.7f, 3.2f), new Color(0.06f, 0.22f, 1.1f), 1.3f, 4f, 0.35f, 0.12f);
            _beamMat = PlumeMaterial(new Color(1.5f, 2.4f, 4.2f), new Color(0.15f, 0.45f, 2.0f), 1.7f, 9f, 0.25f, 0.06f);
            _jetMat = PlumeMaterial(new Color(1.4f, 2.0f, 3.0f), new Color(0.2f, 0.4f, 1.0f), 1.6f, 2f, 0.2f, 0.2f);
            var flame = ShipMeshes.Plume(0.12f, 1.2f);
            for (var i = 0; i < 7; i++)
            {
                var a = (i - 1) * Mathf.PI / 3 + Mathf.PI / 2;
                var c = i == 0 ? Vector2.zero : new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 4.85f;
                var r = _nozzle[i] = i == 0 ? 2.3f : 1.55f;
                Part("Nozzle", ShipMeshes.Nozzle(c, r), frame);
                Part("Core", ShipMeshes.NozzleGlow(c, r), _core);
                _flames[i] = Plume("Flame", flame, _flameMat, new Vector3(c.x, c.y, -9.1f), out _flameR[i]);
            }
            _beam = Plume("Beam", ShipMeshes.Plume(0.25f, 1.0f), _beamMat, new Vector3(0, 0, -9.1f), out _beamR);

            // 앞쪽 분사구 8개: 감속. 옆쪽 4개 (위 · 아래 · 왼쪽 · 오른쪽): 방향 전환.
            var jet = ShipMeshes.Jet();
            var small = ShipMeshes.Plume(0.3f, 1.5f);
            for (var i = 0; i < 8; i++)
            {
                var a = (i + 0.5f) * Mathf.PI / 4;
                var p = new Vector3(Mathf.Cos(a) * 8.7f, Mathf.Sin(a) * 8.7f, Mathf.Sqrt(144 - 8.7f * 8.7f));
                var aim = Quaternion.LookRotation((p.normalized * 0.45f + Vector3.forward).normalized);
                Place(Part("Jet", jet, frame).transform, p, aim);
                _brakes[i] = Plume("Brake", small, _jetMat, p, out _brakeR[i]);
                _brakes[i].localRotation = aim * Quaternion.Euler(180, 0, 0);
            }
            for (var i = 0; i < 4; i++)
            {
                var a = i * Mathf.PI / 2;
                var p = new Vector3(Mathf.Cos(a) * 11.2f, Mathf.Sin(a) * 11.2f, Mathf.Sqrt(144 - 11.2f * 11.2f));
                var aim = Quaternion.LookRotation(p.normalized);
                Place(Part("Jet", jet, frame).transform, p, aim);
                _turns[i] = Plume("Turn", small, _jetMat, p, out _turnR[i]);
                _turns[i].localRotation = aim * Quaternion.Euler(180, 0, 0);
            }

            // 항해등: 왼쪽 빨강, 오른쪽 초록 (늘 켜짐), 뒤쪽 흰색 깜빡임.
            NavLight(new Vector3(-12.12f, 0, 0), new Color(2.2f, 0.15f, 0.1f));
            NavLight(new Vector3(12.12f, 0, 0), new Color(0.1f, 2.0f, 0.4f));
            _strobe = NavLight(new Vector3(0, 9.0f, -8.1f), Color.white);
        }

        /// <summary>조종석 안: 바닥, 좌석 셋, 계기판과 화면, 벽의 등.</summary>
        private void BuildCabin(Material wall, Material seat)
        {
            Part("Deck", ShipMeshes.Boxes(
                (new Vector3(0, -2.6f, 6.8f), new Vector3(11f, 0.2f, 4.6f), Vector3.zero),
                (new Vector3(0, -1.9f, 8.7f), new Vector3(6.4f, 0.9f, 0.7f), new Vector3(-18, 0, 0)),
                (new Vector3(-3.9f, -1.9f, 7.9f), new Vector3(2.2f, 0.9f, 0.7f), new Vector3(-18, -38, 0)),
                (new Vector3(3.9f, -1.9f, 7.9f), new Vector3(2.2f, 0.9f, 0.7f), new Vector3(-18, 38, 0)),
                (new Vector3(0, 3.9f, 5.4f), new Vector3(7f, 0.25f, 0.6f), Vector3.zero)), wall);
            void Seat(float x, float z, float yaw)
            {
                var q = Quaternion.Euler(0, yaw, 0);
                Vector3 At(float px, float py, float pz) => new Vector3(x, 0, z) + q * new Vector3(px, py, pz);
                Part("Seat", ShipMeshes.Boxes(
                    (At(0, -2.2f, 0), new Vector3(0.35f, 0.7f, 0.35f), new Vector3(0, yaw, 0)),
                    (At(0, -1.75f, 0.05f), new Vector3(0.95f, 0.25f, 1.0f), new Vector3(-6, yaw, 0)),
                    (At(0, -0.95f, -0.5f), new Vector3(0.9f, 1.5f, 0.24f), new Vector3(-10, yaw, 0)),
                    (At(0, 0.0f, -0.66f), new Vector3(0.5f, 0.36f, 0.2f), new Vector3(-10, yaw, 0)),
                    (At(-0.56f, -1.4f, 0.05f), new Vector3(0.14f, 0.12f, 0.8f), new Vector3(0, yaw, 0)),
                    (At(0.56f, -1.4f, 0.05f), new Vector3(0.14f, 0.12f, 0.8f), new Vector3(0, yaw, 0))), seat);
            }
            Seat(0, 7.0f, 0);
            Seat(-2.3f, 6.5f, -12);
            Seat(2.3f, 6.5f, 12);
            // 빛나는 것들: 계기 화면 (창 쪽에서도 보이게 뒷벽에도), 천장 등, 바닥 선
            void Light(string name, Color c, params (Vector3, Vector3, Vector3)[] b)
            {
                var m = Mat(name, Color.black, 0, 0.3f);
                m.SetColor("_Emission", c);
                Part(name, ShipMeshes.Boxes(b), m);
            }
            Light("Screens", new Color(0.10f, 0.42f, 0.62f),
                (new Vector3(-1.6f, 0.9f, 4.28f), new Vector3(2.4f, 1.3f, 0.05f), Vector3.zero), (new Vector3(1.6f, 0.9f, 4.28f), new Vector3(2.4f, 1.3f, 0.05f), Vector3.zero),
                (new Vector3(0, 2.4f, 4.28f), new Vector3(1.6f, 0.8f, 0.05f), Vector3.zero));
            Light("Amber", new Color(0.75f, 0.36f, 0.08f),
                (new Vector3(-3.4f, 0.7f, 4.28f), new Vector3(0.5f, 0.16f, 0.05f), Vector3.zero), (new Vector3(-3.4f, 1.05f, 4.28f), new Vector3(0.5f, 0.16f, 0.05f), Vector3.zero),
                (new Vector3(3.4f, 0.7f, 4.28f), new Vector3(0.5f, 0.16f, 0.05f), Vector3.zero), (new Vector3(3.4f, 1.4f, 4.28f), new Vector3(0.5f, 0.16f, 0.05f), Vector3.zero),
                (new Vector3(0, -1.42f, 8.62f), new Vector3(3.2f, 0.05f, 0.12f), new Vector3(-18, 0, 0)));
            Light("Lamp", new Color(0.8f, 0.86f, 0.95f),
                (new Vector3(0, 3.74f, 5.5f), new Vector3(6.4f, 0.06f, 0.14f), Vector3.zero), (new Vector3(0, -2.45f, 4.75f), new Vector3(8.6f, 0.05f, 0.08f), Vector3.zero));
        }

        private static Material Mat(string name, Color color, float metallic, float smoothness)
        {
            var m = RenderAssets.Material("Ship");
            m.name = name;
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Smoothness", smoothness);
            return m;
        }

        private static Material PlumeMaterial(Color core, Color edge, float falloff, float diamonds, float strength, float flicker)
        {
            var m = RenderAssets.Material("EnginePlume");
            m.SetColor("_Core", core);
            m.SetColor("_Edge", edge);
            m.SetFloat("_Falloff", falloff);
            m.SetFloat("_Diamonds", diamonds);
            m.SetFloat("_DiamondStrength", strength);
            m.SetFloat("_Flicker", flicker);
            return m;
        }

        private static void Place(Transform t, Vector3 at, Quaternion q) => t.SetLocalPositionAndRotation(at, q);

        private Renderer Part(string name, Mesh mesh, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(Root, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return r;
        }

        private Transform Plume(string name, Mesh mesh, Material mat, Vector3 at, out Renderer renderer)
        {
            renderer = Part(name, mesh, mat);
            renderer.transform.localPosition = at;
            return renderer.transform;
        }

        private Material NavLight(Vector3 at, Color color)
        {
            var m = RenderAssets.Material("Glow");
            m.SetFloat("_WorldRadius", 0.6f);
            m.SetFloat("_MinPixels", 0f);
            m.SetFloat("_Falloff", 2.2f);
            m.SetColor("_Color", color);
            Part("NavLight", MeshFactory.Quad(), m).transform.localPosition = at;
            return m;
        }

        /// <summary>가까운 천체가 선체에 비치는 모습 (없으면 null).</summary>
        public void SetLight(BodyView near, Vec3d camPos)
        {
            if (near == null)
            {
                Shader.SetGlobalVector(BodyId, Vector4.zero);
                return;
            }
            var p = (near.Body.Position - camPos).ToVector3();
            Shader.SetGlobalVector(BodyId, new Vector4(p.x, p.y, p.z, near.Destroyed ? 0 : (float)near.Body.Radius));
            var au = (float)System.Math.Max(near.Body.Position.Magnitude / Units.AU, 0.05);
            var c = near.Visual.ReflectColor * (Mathf.Clamp(Mathf.Pow(au, -0.5f), 0.3f, 2f) * near.Visual.Albedo01 * 1.5f);
            Shader.SetGlobalVector(BodyColorId, c);
        }

        /// <summary>레이저를 쏘는 중이면 고리가 밝아진다. 미사일 문은 door 0 ~ 1.</summary>
        public void SetWeapons(bool laser, bool door, float dt)
        {
            _laser = Mathf.MoveTowards(_laser, laser ? 1 : 0, dt * 5);
            _door = Mathf.MoveTowards(_door, door ? 1 : 0, dt * 2.5f);
            _hull.SetFloat("_Door", _door);
        }

        /// <param name="level">주 엔진 세기 0 ~ 1 (0 = 꺼짐)</param>
        /// <param name="boost">부스트: 불꽃이 한 줄기로 모여 길게 뻗는다</param>
        /// <param name="brake">감속: 주 엔진을 끄고 앞쪽 분사구</param>
        /// <param name="turn">방향 전환 −1 ~ 1 (x = 기수 아래 +, y = 오른쪽 +)</param>
        public void SetThrust(float level, bool boost, bool brake, Vector2 turn, float dt)
        {
            _level = Mathf.MoveTowards(_level, brake ? 0 : Mathf.Clamp01(level), dt * 2.5f);
            _boost = Mathf.MoveTowards(_boost, boost ? 1f : 0f, dt * (boost ? 1.5f : 3f));
            _brake = Mathf.MoveTowards(_brake, brake ? Mathf.Max(level, 0.5f) : 0f, dt * 4f);
            _turn = Vector2.MoveTowards(_turn, turn, dt * 6f);

            var on = _level > 0.01f || _boost > 0.01f;
            for (var i = 0; i < 7; i++)
            {
                _flameR[i].enabled = on;
                var rad = _nozzle[i] * (0.85f + 0.12f * _level);
                var len = (i == 0 ? 1.35f : 1f) * Mathf.Lerp(3f, 17f, _level) + _boost * 14f;
                _flames[i].localScale = new Vector3(rad, rad, len);
                // 부스트: 둘레의 여섯 줄기가 가운데로 모인다
                if (i > 0)
                {
                    var p = _flames[i].localPosition;
                    var tilt = Mathf.Atan2(new Vector2(p.x, p.y).magnitude * _boost, len) * 0.9f;
                    _flames[i].localRotation = Quaternion.AngleAxis(tilt * Mathf.Rad2Deg, Vector3.Cross(Vector3.back, new Vector3(-p.x, -p.y, 0)).normalized);
                }
            }
            _flameMat.SetFloat(IntensityId, _level * 0.7f + _boost * 0.6f);
            _beamR.enabled = _boost > 0.01f;
            var beam = 2.6f * (0.55f + 0.45f * _boost);
            _beam.localScale = new Vector3(beam, beam, 20f + _boost * 130f);
            _beamMat.SetFloat(IntensityId, _boost * 1.7f);

            for (var i = 0; i < 8; i++)
                Jet(_brakes[i], _brakeR[i], _brake, 0.5f, 8f);
            Jet(_turns[0], _turnR[0], -_turn.y, 0.45f, 4.5f); // 오른쪽에서 뿜으면 왼쪽으로 돈다
            Jet(_turns[1], _turnR[1], _turn.x, 0.45f, 4.5f);  // 위쪽에서 뿜으면 기수가 내려간다
            Jet(_turns[2], _turnR[2], _turn.y, 0.45f, 4.5f);
            Jet(_turns[3], _turnR[3], -_turn.x, 0.45f, 4.5f);

            _core.SetColor("_Emission", EngineColor * (0.06f + _level * 4f + _boost * 12f));
            var ring = 0.35f + _level * 0.9f + _boost * 3.2f + _brake * 0.6f;
            _ring.SetColor("_Emission", Color.Lerp(new Color(0.28f, 0.75f, 1.1f) * ring, new Color(5.5f, 0.6f, 0.35f), _laser));
            Shader.SetGlobalVector(EngineId, EngineColor * (_level * 1.2f + _boost * 3.5f));

            // 뒤쪽 흰 불빛: 1.2초마다 짧게 두 번.
            var t = Time.unscaledTime % 1.2f;
            var flash = t < 0.06f || (t > 0.18f && t < 0.24f) ? 3f : 0f;
            _strobe.SetColor("_Color", new Color(flash, flash, flash * 1.05f));
        }

        private void Jet(Transform t, Renderer r, float power, float radius, float length)
        {
            power = Mathf.Clamp01(power);
            r.enabled = power > 0.02f;
            if (!r.enabled)
                return;
            t.localScale = new Vector3(radius, radius, length * (0.3f + 0.7f * power));
            _block.SetFloat(IntensityId, power * 0.9f);
            r.SetPropertyBlock(_block);
        }
    }
}
