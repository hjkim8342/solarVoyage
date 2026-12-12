using UnityEngine;

namespace SolarVoyage.Client.Audio
{
    public enum SoundGroup { Music, Ship, Bodies }

    /// <summary>소리 크기 설정 (0~1). 바꾸면 바로 들리고, 게임을 다시 켜도 남는다.</summary>
    public static class SoundSettings
    {
        private static readonly string[] Keys = { "sound.music", "sound.ship", "sound.bodies" };
        private static readonly float[] Defaults = { 0.7f, 0.6f, 0.8f };
        private static readonly float[] Values = new float[3];
        private static bool _loaded;

        public static float Get(SoundGroup g)
        {
            if (!_loaded)
            {
                for (var i = 0; i < Keys.Length; i++)
                    Values[i] = Mathf.Clamp01(PlayerPrefs.GetFloat(Keys[i], Defaults[i]));
                _loaded = true;
            }
            return Values[(int)g];
        }

        public static void Set(SoundGroup g, float value)
        {
            Get(g);
            Values[(int)g] = Mathf.Clamp01(value);
            PlayerPrefs.SetFloat(Keys[(int)g], Values[(int)g]);
        }

        public static void Save() => PlayerPrefs.Save();

        /// <summary>실제 재생 크기: 귀는 배율로 느끼므로 제곱.</summary>
        public static float Gain(SoundGroup g)
        {
            var v = Get(g);
            return v * v;
        }
    }
}
