using System;

namespace SolarVoyage.Client.Ui
{
    /// <summary>잠깐 뜨는 안내 (도착 · 경계 · 충돌 등). 화면(UiRoot)이 받아서 보여 준다.</summary>
    public static class Notices
    {
        public static event Action<string> Posted;
        public static void Show(string text) => Posted?.Invoke(Platform.Words(text));
    }
}
