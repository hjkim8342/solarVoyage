using UnityEngine;
using UnityEngine.UIElements;

namespace SolarVoyage.Client.Ui
{
    /// <summary>
    /// 화면 UI 크기. 창이 어떤 모양이든 1600×900 배치가 모두 들어가는 크기를 100%로 하고(그보다 크면 겹친다), 설정에서 더 줄일 수 있다.
    /// </summary>
    public static class UiScale
    {
        public const float Min = 0.5f;
        private const string Key = "ui.scale";
        private static float _value;

        public static float Value
        {
            get
            {
                if (_value <= 0)
                    _value = Mathf.Clamp(PlayerPrefs.GetFloat(Key, 1), Min, 1);
                return _value;
            }
            set
            {
                _value = Mathf.Clamp(value, Min, 1);
                PlayerPrefs.SetFloat(Key, _value);
            }
        }

        /// <summary>폰판: 설정의 100%가 CSS 1픽셀의 이만큼 (폰 화면이 작아 창이 넘치지 않게, 2026-12-18).</summary>
        private const float PhoneBase = 0.7f;

        /// <summary>폰판에서 CSS 1픽셀이 화면 요소로 얼마인지.</summary>
        public static float PerCss => 1 / (Value * PhoneBase);

        public static void Apply(PanelSettings panel)
        {
            if (Platform.Mobile)
            {
                // 폰: 화면 요소 1 = CSS 0.7픽셀 (배치는 SolarVoyageMobile.uss)
                panel.scaleMode = PanelScaleMode.ConstantPixelSize;
                panel.scale = Platform.Ratio * Value * PhoneBase;
                return;
            }
            panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panel.screenMatchMode = PanelScreenMatchMode.Expand;
            panel.referenceResolution = new Vector2Int(Mathf.RoundToInt(1600 / Value), Mathf.RoundToInt(900 / Value));
        }
    }
}
