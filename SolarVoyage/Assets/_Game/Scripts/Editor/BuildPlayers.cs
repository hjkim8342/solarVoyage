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

        /// <summary>
        /// 웹 (WebGPU — 소행성 159만 개를 그래픽카드로 계산하므로 WebGL2로는 안 된다). 결과는 tools/web/pack.py가 나누어 올린다.
        /// </summary>
#if UNITY_WEBGL
        [MenuItem("SolarVoyage/Build/Web")]
        public static void Web()
        {
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL, new[] { UnityEngine.Rendering.GraphicsDeviceType.WebGPU });
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled; // 압축은 pack.py에서
            PlayerSettings.WebGL.dataCaching = false;
            PlayerSettings.WebGL.nameFilesAsHashes = false;
#if SV_MOBILE
            PlayerSettings.WebGL.initialMemorySize = 256; // 폰 브라우저는 메모리를 많이 쓰면 페이지를 닫는다
            PlayerSettings.WebGL.maximumMemorySize = 2048;
#else
            PlayerSettings.WebGL.initialMemorySize = 512;
            PlayerSettings.WebGL.maximumMemorySize = 4096;
#endif
            PlayerSettings.WebGL.wasm2023 = true;
            UnityEditor.WebGL.UserBuildSettings.codeOptimization = UnityEditor.WebGL.WasmCodeOptimization.RuntimeSpeed;
#if SV_MOBILE
            EditorUserBuildSettings.webGLBuildSubtarget = WebGLTextureSubtarget.ASTC;
#else
            EditorUserBuildSettings.webGLBuildSubtarget = WebGLTextureSubtarget.DXT;
#endif
            PlayerSettings.WebGL.powerPreference = WebGLPowerPreference.HighPerformance;
            PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly;
            PlayerSettings.runInBackground = true;
            Build(BuildTarget.WebGL, "SolarVoyage", "Web");
        }
#endif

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
            if (s.result == BuildResult.Succeeded && target == BuildTarget.StandaloneOSX)
                FixMacExecutableName(path);
            Debug.Log($"[Build] {target} {s.result} → {path}  ({s.totalSize / 1048576} MB, {s.totalTime})");
            if (Application.isBatchMode)
                EditorApplication.Exit(s.result == BuildResult.Succeeded ? 0 : 1);
        }

        /// <summary>
        /// macOS 앱 안 실행 파일 이름은 Unity가 제품 이름(태양계 둘러보기)으로 짓는다. 런처 · 스크립트가 찾는 이름은
        /// SolarVoyage라 실행 파일만 그 이름으로 바꾸고 Info.plist를 맞춘 뒤 다시 서명한다 (메뉴 · 창 제목은 한글 그대로).
        /// </summary>
        private static void FixMacExecutableName(string app)
        {
            var plist = Path.Combine(app, "Contents", "Info.plist");
            var macos = Path.Combine(app, "Contents", "MacOS");
            // MacOS 폴더에는 실행 파일 하나뿐 (프로세스 출력으로 읽으면 한글 이름이 깨져서 폴더에서 바로 읽는다)
            var files = Directory.GetFiles(macos);
            if (files.Length != 1)
            {
                Debug.LogError($"[Build] {macos}에 실행 파일이 {files.Length}개");
                return;
            }
            var current = Path.GetFileName(files[0]);
            const string wanted = "SolarVoyage";
            if (current.Length == 0 || current == wanted)
                return;
            File.Move(Path.Combine(macos, current), Path.Combine(macos, wanted));
            Run("/usr/libexec/PlistBuddy", "-c", $"Set CFBundleExecutable {wanted}", plist);
            Run("/usr/bin/codesign", "--force", "--deep", "--sign", "-", app);
            Debug.Log($"[Build] macOS 실행 파일 이름: {current} → {wanted}");
        }

        private static string Run(string exe, params string[] args)
        {
            var psi = new System.Diagnostics.ProcessStartInfo(exe)
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8,
            };
            foreach (var a in args)
                psi.ArgumentList.Add(a);
            using var p = System.Diagnostics.Process.Start(psi);
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode != 0)
                Debug.LogError($"[Build] {exe} 실패: {p.StandardError.ReadToEnd()}");
            return output;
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
