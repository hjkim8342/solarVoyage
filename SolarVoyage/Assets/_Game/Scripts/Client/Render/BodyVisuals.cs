using UnityEngine;

namespace SolarVoyage.Client.Render
{
    public enum SurfaceKind
    {
        Rocky,
        Airless,
        Gas,
        Star,
    }

    /// <summary>천체 하나의 그림 설정. 텍스처 이름은 Resources/Textures 안.</summary>
    public sealed class BodyVisual
    {
        public SurfaceKind Kind = SurfaceKind.Airless;
        public string Albedo;
        public Color Tint = Color.white;
        public string Night, Specular, Normal, Clouds;
        public float NightStrength = 0, SpecStrength = 0, NormalStrength = 0;
        /// <summary>데이터가 없으면 잡음으로 표면을 만든다 (0~1).</summary>
        public float ProcNoise;
        public Color RimColor = new(0, 0, 0, 0);
        public AtmosphereSpec Atmosphere;
        public RingSpec Ring;
        /// <summary>바위 모양 (모양을 모르는 작은 천체).</summary>
        public bool Irregular;
        /// <summary>점으로 보일 때 색.</summary>
        public Color DotColor = new(1f, 0.95f, 0.88f);
        /// <summary>우주선 겉면에 비치는 색.</summary>
        public Color ReflectColor => Tint == Color.white ? DotColor : Color.Lerp(Tint, Color.white, 0.2f);
        /// <summary>반사율 (점 밝기 계산).</summary>
        public float Albedo01 = 0.3f;
    }

    public sealed class AtmosphereSpec
    {
        /// <summary>대기 꼭대기 높이 (m).</summary>
        public float Height;
        /// <summary>Rayleigh 산란 계수 (1/m).</summary>
        public Vector3 Rayleigh;
        public float RayleighScaleHeight;
        public float Mie;
        public float MieScaleHeight;
        public Color MieColor = Color.white;
        public float MieG = 0.76f;
        public float Intensity = 20f;
    }

    public sealed class RingSpec
    {
        public string Texture;
        /// <summary>고리 안 · 바깥 반지름 (m).</summary>
        public float Inner, Outer;
        public float Brightness = 1f;
    }

    /// <summary>
    /// 천체별 그림 설정 (텍스처: Solar System Scope, CC BY 4.0 — Credits.md).
    /// 텍스처가 없는 천체는 알려진 대략의 색 + 잡음 (관측 등급 표시로 "추정"임을 알린다).
    /// </summary>
    public static class BodyVisuals
    {
        public static BodyVisual For(string english, bool isMoon, bool irregular, double radius)
        {
            switch (english)
            {
                case "Sun":
                    return new BodyVisual { Kind = SurfaceKind.Star, Albedo = "sun", DotColor = new Color(1f, 0.92f, 0.8f) };
                case "Mercury":
                    return new BodyVisual { Albedo = "mercury", Albedo01 = 0.14f, DotColor = new Color(0.85f, 0.8f, 0.75f) };
                case "Venus":
                    return new BodyVisual
                    {
                        Kind = SurfaceKind.Rocky, Albedo = "venus_atmosphere", Albedo01 = 0.75f, RimColor = new Color(1f, 0.85f, 0.55f, 0.35f),
                        DotColor = new Color(1f, 0.95f, 0.8f),
                        Atmosphere = new AtmosphereSpec
                        {
                            Height = 120_000, Rayleigh = new Vector3(9e-6f, 8e-6f, 5e-6f), RayleighScaleHeight = 15_900,
                            Mie = 8e-6f, MieScaleHeight = 12_000, MieColor = new Color(1f, 0.85f, 0.55f), MieG = 0.7f, Intensity = 18f,
                        },
                    };
                case "Earth":
                    return new BodyVisual
                    {
                        Kind = SurfaceKind.Rocky, Albedo = "earth_daymap", Night = "earth_nightmap", NightStrength = 2.2f,
                        Specular = "earth_specular_map", SpecStrength = 1f, Normal = "earth_normal_map", NormalStrength = 0.6f,
                        Clouds = "earth_clouds", RimColor = new Color(0.35f, 0.6f, 1f, 0.25f), Albedo01 = 0.3f,
                        DotColor = new Color(0.7f, 0.85f, 1f),
                        Atmosphere = new AtmosphereSpec
                        {
                            Height = 100_000, Rayleigh = new Vector3(5.8e-6f, 13.5e-6f, 33.1e-6f), RayleighScaleHeight = 8_000,
                            Mie = 21e-6f, MieScaleHeight = 1_200, MieG = 0.76f, Intensity = 22f,
                        },
                    };
                case "Moon":
                    return new BodyVisual { Albedo = "moon", Albedo01 = 0.12f };
                case "Mars":
                    return new BodyVisual
                    {
                        Kind = SurfaceKind.Rocky, Albedo = "mars", RimColor = new Color(0.9f, 0.6f, 0.45f, 0.15f), Albedo01 = 0.25f,
                        DotColor = new Color(1f, 0.7f, 0.5f),
                        Atmosphere = new AtmosphereSpec
                        {
                            Height = 80_000, Rayleigh = new Vector3(19.9e-6f, 13.6e-6f, 5.8e-6f) * 0.12f, RayleighScaleHeight = 11_100,
                            Mie = 3e-6f, MieScaleHeight = 6_000, MieColor = new Color(0.9f, 0.65f, 0.45f), MieG = 0.65f, Intensity = 14f,
                        },
                    };
                case "Jupiter":
                    return new BodyVisual { Kind = SurfaceKind.Gas, Albedo = "jupiter", Albedo01 = 0.52f, RimColor = new Color(0.6f, 0.7f, 0.9f, 0.12f), DotColor = new Color(1f, 0.93f, 0.82f) };
                case "Saturn":
                    return new BodyVisual
                    {
                        Kind = SurfaceKind.Gas, Albedo = "saturn", Albedo01 = 0.47f, RimColor = new Color(0.8f, 0.75f, 0.6f, 0.1f),
                        DotColor = new Color(1f, 0.92f, 0.75f),
                        Ring = new RingSpec { Texture = "saturn_ring_alpha", Inner = 74_500_000, Outer = 140_220_000, Brightness = 1.1f },
                    };
                case "Uranus":
                    return new BodyVisual { Kind = SurfaceKind.Gas, Albedo = "uranus", Albedo01 = 0.51f, RimColor = new Color(0.6f, 0.9f, 1f, 0.2f), DotColor = new Color(0.75f, 0.95f, 1f) };
                case "Neptune":
                    return new BodyVisual { Kind = SurfaceKind.Gas, Albedo = "neptune", Albedo01 = 0.41f, RimColor = new Color(0.4f, 0.6f, 1f, 0.2f), DotColor = new Color(0.6f, 0.75f, 1f) };
            }
            // 텍스처가 없는 위성 · 소천체: 알려진 대략의 색.
            var v = new BodyVisual { ProcNoise = 0.6f, Irregular = irregular, Albedo01 = 0.1f };
            switch (english)
            {
                case "Io": v.Tint = new Color(0.92f, 0.82f, 0.42f); v.Albedo01 = 0.63f; break;
                case "Europa": v.Tint = new Color(0.88f, 0.82f, 0.72f); v.Albedo01 = 0.67f; break;
                case "Ganymede": v.Tint = new Color(0.6f, 0.56f, 0.5f); v.Albedo01 = 0.43f; break;
                case "Callisto": v.Tint = new Color(0.42f, 0.38f, 0.33f); v.Albedo01 = 0.22f; break;
                case "Titan":
                    v.Tint = new Color(0.85f, 0.62f, 0.3f); v.Albedo01 = 0.22f; v.ProcNoise = 0.15f;
                    v.RimColor = new Color(0.9f, 0.6f, 0.3f, 0.3f);
                    v.Atmosphere = new AtmosphereSpec
                    {
                        Height = 600_000, Rayleigh = new Vector3(3e-6f, 2e-6f, 1e-6f), RayleighScaleHeight = 40_000,
                        Mie = 5e-6f, MieScaleHeight = 50_000, MieColor = new Color(1f, 0.6f, 0.25f), MieG = 0.6f, Intensity = 16f,
                    };
                    break;
                case "Enceladus": v.Tint = new Color(0.97f, 0.97f, 0.98f); v.Albedo01 = 0.99f; v.ProcNoise = 0.25f; break;
                case "Mimas": case "Tethys": case "Dione": case "Rhea": v.Tint = new Color(0.85f, 0.85f, 0.83f); v.Albedo01 = 0.7f; v.ProcNoise = 0.45f; break;
                case "Iapetus": v.Tint = new Color(0.55f, 0.5f, 0.45f); v.Albedo01 = 0.3f; break;
                case "Triton": v.Tint = new Color(0.86f, 0.8f, 0.76f); v.Albedo01 = 0.76f; break;
                case "Miranda": case "Ariel": case "Umbriel": case "Titania": case "Oberon": v.Tint = new Color(0.6f, 0.58f, 0.56f); v.Albedo01 = 0.3f; break;
                case "Pluto": v.Tint = new Color(0.82f, 0.7f, 0.58f); v.Albedo01 = 0.5f; v.ProcNoise = 0.5f; break;
                case "Charon": v.Tint = new Color(0.55f, 0.53f, 0.52f); v.Albedo01 = 0.35f; break;
                case "Eris": v.Tint = new Color(0.93f, 0.93f, 0.93f); v.Albedo01 = 0.96f; break;
                case "Makemake": v.Tint = new Color(0.85f, 0.7f, 0.6f); v.Albedo01 = 0.8f; break;
                case "Haumea": v.Tint = new Color(0.92f, 0.92f, 0.95f); v.Albedo01 = 0.8f; break;
                case "Sedna": v.Tint = new Color(0.75f, 0.45f, 0.35f); v.Albedo01 = 0.32f; break;
                case "Ceres": v.Tint = new Color(0.36f, 0.35f, 0.34f); v.Albedo01 = 0.09f; break;
                case "Vesta": v.Tint = new Color(0.6f, 0.57f, 0.53f); v.Albedo01 = 0.42f; break;
                case "Phobos": case "Deimos": v.Tint = new Color(0.3f, 0.27f, 0.25f); v.Albedo01 = 0.07f; break;
                default:
                    v.Tint = isMoon ? new Color(0.55f, 0.53f, 0.5f) : new Color(0.45f, 0.43f, 0.4f);
                    break;
            }
            v.DotColor = Color.Lerp(v.Tint, Color.white, 0.5f);
            return v;
        }
    }
}
