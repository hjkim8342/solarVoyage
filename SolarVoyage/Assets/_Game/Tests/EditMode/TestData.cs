using System.IO;
using SolarVoyage.Core.Bodies;
using UnityEngine;

namespace SolarVoyage.Tests
{
    internal static class TestData
    {
        private static SolarSystem _system;

        private static ProbeCatalog _probes;

        /// <summary>탐사선 목록 (중심 천체까지 이은 것).</summary>
        public static ProbeCatalog Probes
        {
            get
            {
                if (_probes != null)
                    return _probes;
                var dir = Path.Combine(Application.streamingAssetsPath, "data");
                var comets = CometCatalog.Load(Path.Combine(dir, "comet_catalog.bin"));
                for (var i = 0; i < comets.Count; i++)
                    if (comets.Designation(i).StartsWith("67P/"))
                        System.MaterializeComet(comets, i);
                _probes = ProbeCatalog.Load(dir);
                foreach (var p in _probes.Probes)
                    NUnit.Framework.Assert.IsTrue(p.Path.Resolve(System.Find), p.name + " 중심 천체를 찾지 못함");
                return _probes;
            }
        }

        public static SolarSystem System
        {
            get
            {
                if (_system != null)
                    return _system;
                var dir = Path.Combine(Application.streamingAssetsPath, "data");
                _system = SolarSystem.Build(File.ReadAllText(Path.Combine(dir, "satellites.json")),
                    File.ReadAllText(Path.Combine(dir, "minor_named.json")),
                    PreciseEphemeris.Load(Path.Combine(dir, "ephemeris.bin")));
                return _system;
            }
        }
    }
}
