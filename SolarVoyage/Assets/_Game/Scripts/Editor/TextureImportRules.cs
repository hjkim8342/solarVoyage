using UnityEditor;
using UnityEngine;

namespace SolarVoyage.EditorTools
{
    /// <summary>천체 텍스처 가져오기 설정: 최대 8K, 고품질 압축, 경도 방향은 반복 · 위도 방향은 끝에서 멈춤.</summary>
    public sealed class TextureImportRules : AssetPostprocessor
    {
        private void OnPreprocessTexture()
        {
            if (!assetPath.Contains("/Resources/Textures/"))
                return;
            var ti = (TextureImporter)assetImporter;
            var name = System.IO.Path.GetFileNameWithoutExtension(assetPath);
            ti.maxTextureSize = 8192;
            ti.textureCompression = TextureImporterCompression.CompressedHQ;
            ti.mipmapEnabled = true;
            ti.anisoLevel = 8;
            ti.filterMode = FilterMode.Trilinear;
            ti.wrapModeU = TextureWrapMode.Repeat;
            ti.wrapModeV = TextureWrapMode.Clamp;
            ti.textureType = TextureImporterType.Default;
            ti.sRGBTexture = true;
            ti.alphaSource = TextureImporterAlphaSource.None;
            if (name.Contains("normal"))
            {
                ti.textureType = TextureImporterType.NormalMap;
                ti.sRGBTexture = false;
            }
            else if (name.Contains("specular") || name.Contains("clouds"))
            {
                ti.sRGBTexture = false;
            }
            if (name.Contains("ring"))
            {
                ti.wrapModeU = TextureWrapMode.Clamp;
                ti.alphaSource = TextureImporterAlphaSource.FromInput;
                ti.alphaIsTransparency = true;
            }
            if (name == "milkyway")
                ti.mipmapEnabled = false;
        }
    }
}
