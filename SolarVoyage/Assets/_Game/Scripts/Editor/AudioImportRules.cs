using UnityEditor;
using UnityEngine;

namespace SolarVoyage.EditorTools
{
    /// <summary>소리 가져오기 설정: 배경음은 읽으면서 재생(메모리 절약), 나머지는 압축한 채 메모리에.</summary>
    public sealed class AudioImportRules : AssetPostprocessor
    {
        private void OnPreprocessAudio()
        {
            if (!assetPath.Contains("/Resources/Audio/"))
                return;
            var ai = (AudioImporter)assetImporter;
            var music = System.IO.Path.GetFileName(assetPath).StartsWith("music_");
            var s = ai.defaultSampleSettings;
            s.loadType = music ? AudioClipLoadType.Streaming : AudioClipLoadType.CompressedInMemory;
            s.compressionFormat = AudioCompressionFormat.Vorbis;
            s.quality = 0.8f;
            s.preloadAudioData = !music;
            ai.defaultSampleSettings = s;
            ai.loadInBackground = false;
        }
    }
}
