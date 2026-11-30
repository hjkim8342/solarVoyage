using SolarVoyage.Core.Bodies;

namespace SolarVoyage.Client
{
    /// <summary>지금 고른 것: 천체 하나 또는 소행성 지대 하나.</summary>
    public static class Selection
    {
        public static Body Body { get; private set; }
        public static BeltRegion Belt { get; private set; }

        public static void Select(Body b)
        {
            Body = b;
            Belt = null;
        }

        public static void Select(BeltRegion belt)
        {
            Belt = belt;
            Body = null;
        }

        public static void Clear()
        {
            Body = null;
            Belt = null;
        }

        public static bool Has => Body != null || Belt != null;
        public static string Name => Body?.Name ?? Belt?.Name;
    }
}
