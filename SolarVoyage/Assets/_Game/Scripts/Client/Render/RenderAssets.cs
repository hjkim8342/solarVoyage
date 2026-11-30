using System.Collections.Generic;
using UnityEngine;

namespace SolarVoyage.Client.Render
{
    /// <summary>셰이더 · 텍스처 불러오기 (Resources). 같은 텍스처는 한 번만 읽는다.</summary>
    public static class RenderAssets
    {
        private static readonly Dictionary<string, Texture2D> Textures = new();

        public static Shader Shader(string name)
        {
            var s = Resources.Load<Shader>("Shaders/" + name);
            if (s == null)
                Debug.LogError($"셰이더 없음: {name}");
            return s;
        }

        public static ComputeShader Compute(string name) => Resources.Load<ComputeShader>("Shaders/" + name);

        public static Texture2D Texture(string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;
            if (Textures.TryGetValue(name, out var t))
                return t;
            t = Resources.Load<Texture2D>("Textures/" + name);
            if (t == null)
                Debug.LogWarning($"텍스처 없음: {name}");
            Textures[name] = t;
            return t;
        }

        public static Material Material(string shader) => new(Shader(shader)) { name = shader };
    }
}
