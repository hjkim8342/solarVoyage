using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace SolarVoyage.Client
{
    /// <summary>
    /// 실행 파일과 웹이 다른 점: 자료 위치, 단축키, 끝내기.
    /// 웹에서는 브라우저가 쓰는 키를 피한다 — F1(도움말) → H, Esc(전체 화면 풀기) → Tab, F12(개발자 도구) → U.
    /// </summary>
    public static class Platform
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        public const bool Web = true;
        [System.Runtime.InteropServices.DllImport("__Internal")] private static extern void SV_Leave();
        [System.Runtime.InteropServices.DllImport("__Internal")] private static extern void SV_Fullscreen();
#else
        public const bool Web = false;
        private static void SV_Leave() { }
        private static void SV_Fullscreen() { }
#endif

        /// <summary>천체 자료 폴더. 웹에서는 페이지가 미리 받아 이 자리에 넣어 둔다 (tools/web/play.js).</summary>
        public static string DataDir => Web ? "/svdata" : Path.Combine(Application.streamingAssetsPath, "data");

        public static string HelpKey => Web ? "H" : "F1";
        public static string MenuKey => Web ? "Tab" : "Esc";
        public static string HideKey => Web ? "U" : "F12";

        public static ButtonControl Help(Keyboard kb) => Web ? kb.hKey : kb.f1Key;
        public static ButtonControl Menu(Keyboard kb) => Web ? kb.tabKey : kb.escapeKey;
        public static ButtonControl Hide(Keyboard kb) => Web ? kb.uKey : kb.f12Key;

        public static void Fullscreen() => SV_Fullscreen();

        public static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            if (Web) SV_Leave(); // 소개 페이지로
            else Application.Quit();
#endif
        }
    }
}
