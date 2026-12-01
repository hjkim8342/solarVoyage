using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace SolarVoyage.EditorTools
{
    /// <summary>
    /// 실행 파일 만들기 (배치 모드):
    ///   Unity -batchmode -quit -projectPath SolarVoyage -executeMethod SolarVoyage.EditorTools.BuildPlayers.Mac   -buildOut &lt;폴더&gt;
    ///   Unity -batchmode -quit -projectPath SolarVoyage -executeMethod SolarVoyage.EditorTools.BuildPlayers.Windows -buildOut &lt;폴더&gt;
    /// </summary>
    public static class BuildPlayers
    {
        private static readonly string[] Scenes = { "Assets/_Game/Scenes/Main.unity" };

        [MenuItem("SolarVoyage/Build/macOS")]
        public static void Mac() => Build(BuildTarget.StandaloneOSX, "SolarVoyage.app", "macOS");

        [MenuItem("SolarVoyage/Build/Windows")]
        public static void Windows() => Build(BuildTarget.StandaloneWindows64, "SolarVoyage.exe", "Windows");

        private static void Build(BuildTarget target, string file, string folder)
        {
            var outDir = Arg("-buildOut") ?? Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "Builds"));
            var path = Path.Combine(outDir, folder, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = Scenes,
                locationPathName = path,
                target = target,
                options = BuildOptions.None,
            });
            var s = report.summary;
            Debug.Log($"[Build] {target} {s.result} → {path}  ({s.totalSize / 1048576} MB, {s.totalTime})");
            if (Application.isBatchMode)
                EditorApplication.Exit(s.result == BuildResult.Succeeded ? 0 : 1);
        }

        private static string Arg(string name)
        {
            var args = System.Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length - 1; i++)
                if (args[i] == name)
                    return args[i + 1];
            return null;
        }
    }
}
