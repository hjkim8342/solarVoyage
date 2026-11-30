using SolarVoyage.Client;
using SolarVoyage.Client.Ui;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace SolarVoyage.EditorTools
{
    /// <summary>
    /// 장면을 코드로 만든다 (사람이 손으로 만지지 않아도 똑같이 다시 만들 수 있게).
    /// 메뉴: SolarVoyage/Build Main Scene. 명령줄: -executeMethod SolarVoyage.EditorTools.SceneBuilder.BuildFromCommandLine
    /// </summary>
    public static class SceneBuilder
    {
        public const string ScenePath = "Assets/_Game/Scenes/Main.unity";
        private const string MaterialDir = "Assets/_Game/Resources/Materials";

        [MenuItem("SolarVoyage/Build Main Scene")]
        public static void Build()
        {
            BuildMaterials();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 55f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 1e14f;
            cam.allowHDR = true;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            var data = camGo.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = true;

            var lightGo = new GameObject("Sun Light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.6f;
            light.shadows = LightShadows.None;

            var root = new GameObject("GameRoot");
            root.AddComponent<GameRoot>();
            root.AddComponent<Hud>();

            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
            Debug.Log("[SceneBuilder] built " + ScenePath);
        }

        private static void BuildMaterials()
        {
            if (!AssetDatabase.IsValidFolder(MaterialDir))
                AssetDatabase.CreateFolder("Assets/_Game/Resources", "Materials");
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            Make("ShipHull", lit, new Color(0.78f, 0.8f, 0.84f), 0.75f, 0.62f, Color.black);
            Make("ShipAccent", lit, new Color(0.12f, 0.3f, 0.55f), 0.6f, 0.7f, Color.black);
            Make("ShipGlass", lit, new Color(0.02f, 0.03f, 0.05f), 0.2f, 0.95f, Color.black);
            Make("ShipEngine", lit, new Color(0.05f, 0.08f, 0.12f), 0.0f, 0.5f, new Color(0.35f, 0.65f, 1f) * 2f);
        }

        private static void Make(string name, Shader shader, Color color, float metallic, float smoothness, Color emission)
        {
            var path = $"{MaterialDir}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(shader);
                AssetDatabase.CreateAsset(m, path);
            }
            m.shader = shader;
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Smoothness", smoothness);
            if (emission.maxColorComponent > 0)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", emission);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            EditorUtility.SetDirty(m);
        }

        public static void BuildFromCommandLine()
        {
            try
            {
                AssetDatabase.Refresh();
                Build();
                EditorApplication.Exit(0);
            }
            catch (System.Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }
    }
}
