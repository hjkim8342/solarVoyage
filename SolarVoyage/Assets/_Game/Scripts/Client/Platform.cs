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
        [System.Runtime.InteropServices.DllImport("__Internal")] private static extern float SV_PixelRatio();
        [System.Runtime.InteropServices.DllImport("__Internal")] private static extern float SV_Inset(int side);
        [System.Runtime.InteropServices.DllImport("__Internal")] private static extern void SV_Leave();
        [System.Runtime.InteropServices.DllImport("__Internal")] private static extern void SV_Fullscreen();
#else
        public const bool Web = false;
        private static void SV_Leave() { }
        private static void SV_Fullscreen() { }
        private static float SV_PixelRatio() => 1;
        private static float SV_Inset(int side) => 0;
#endif

        /// <summary>
        /// 폰 브라우저판 (SV_MOBILE로 따로 빌드한다, 11 문서): 손가락 조작과 작은 화면 배치를 쓴다. 공격 · 실제 탐사선 재현도 있다 (2026-12-18).
        /// 테스트에서는 켤 수 있다.
        /// </summary>
#if SV_MOBILE
        public static bool Mobile { get; set; } = true;
#else
        public static bool Mobile { get; set; }
#endif

        /// <summary>화면 픽셀 ÷ CSS 픽셀. 폰판의 UI 크기와 손가락 움직임의 기준.</summary>
        public static float PixelRatio { get; set; } = 0;
        public static float Ratio => PixelRatio > 0 ? PixelRatio : PixelRatio = Mathf.Max(SV_PixelRatio(), 0.5f);

        /// <summary>노치 · 둥근 모서리 · 아래 막대에 가리는 너비 (CSS 픽셀): 왼쪽, 위, 오른쪽, 아래. 홈 화면 아이콘으로 열면 생긴다.</summary>
        public static Vector4 Insets => new(SV_Inset(0), SV_Inset(1), SV_Inset(2), SV_Inset(3));

        private static readonly (string key, string touch)[] TouchWords =
        {
            (" — 드래그로 둘러보기, Y로 돌아가기", " — 끌어서 둘러보기"), ("현재 기술에는 부스트가 없습니다 — B로 성간 추진", "현재 기술에는 부스트가 없습니다 — 메뉴에서 성간 추진으로"),
            ("Shift 부스트", "부스트"), (" (J로 끄기)", ""), ("G로 선회", "선회 버튼으로 선회"), ("는 G로 갑니다", "는 선회 버튼으로 갑니다"),
            ("(클릭 또는 목록 M)", "(화면이나 목록에서)"), ("선회(G) 중", "선회 중"), ("  ·  O 길 정보", ""), ("  ·  X 정지", ""), ("(F와 같다)", "(가기와 같다)"),
        };

        /// <summary>폰판에서는 안내 글의 단축키를 버튼 이름으로 바꾼다.</summary>
        public static string Words(string text)
        {
            if (!Mobile || string.IsNullOrEmpty(text))
                return text;
            foreach (var (key, touch) in TouchWords)
                text = text.Replace(key, touch);
            return text;
        }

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
