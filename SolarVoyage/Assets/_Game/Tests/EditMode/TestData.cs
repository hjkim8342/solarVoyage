using System.IO;
using SolarVoyage.Core.Bodies;
using UnityEngine;

namespace SolarVoyage.Tests
{
    internal static class TestData
    {
        private static SolarSystem _system;

        public static SolarSystem System
        {
            get
            {
                if (_system != null)
                    return _system;
                var dir = Path.Combine(Application.streamingAssetsPath, "data");
                _system = SolarSystem.Build(File.ReadAllText(Path.Combine(dir, "satellites.json")),
                    File.ReadAllText(Path.Combine(dir, "minor_named.json")));
                return _system;
            }
        }
    }
}
