using System;
using System.Collections.Generic;
using System.IO;
using SolarVoyage.Core.Flight;
using SolarVoyage.Core.Math;
using UnityEngine;

namespace SolarVoyage.Core.Bodies
{
    /// <summary>탐사선 하나의 사건 (발사 · 스윙바이 · 도착 …).</summary>
    [Serializable]
    public sealed class ProbeEvent
    {
        public double t;
        public string title, text, body;
        /// <summary>1 = 스윙바이: before → after 태양 기준 속도 (m/s).</summary>
        public int flyby;
        public double before, after;
    }

    /// <summary>실제 탐사선 하나: 이름 · 사건 · 항로.</summary>
    [Serializable]
    public sealed class Probe
    {
        public string id, name, en, subtitle, model, facing;
        /// <summary>대략 크기 (m): 카메라 거리 기준.</summary>
        public float size;
        /// <summary>위치 기록이 없어 알려진 시각에 맞춰 계산한 길.</summary>
        public bool estimated;
        public double start, end, predictedFrom;
        public string[] bodies;
        public ProbeEvent[] events;
        [NonSerialized] public SpacePath Path;

        /// <summary>시각 t까지 일어난 마지막 사건 번호 (-1 = 없음).</summary>
        public int EventAt(double time)
        {
            var i = -1;
            while (i + 1 < events.Length && events[i + 1].t <= time + 0.5)
                i++;
            return i;
        }
    }

    /// <summary>탐사선 목록 (probes.json · probes.bin, tools/build_probes.py).</summary>
    public sealed class ProbeCatalog
    {
        [Serializable]
        private sealed class FileShape
        {
            public string source;
            public Probe[] probes;
        }

        public Probe[] Probes { get; private set; } = Array.Empty<Probe>();

        public Probe Find(string id) => Array.Find(Probes, p => p.id == id);

        public static ProbeCatalog Load(string dataDir)
        {
            var c = new ProbeCatalog();
            string json = System.IO.Path.Combine(dataDir, "probes.json"), bin = System.IO.Path.Combine(dataDir, "probes.bin");
            if (!File.Exists(json) || !File.Exists(bin))
                return c;
            var probes = JsonUtility.FromJson<FileShape>(File.ReadAllText(json)).probes;
            using var r = new BinaryReader(File.OpenRead(bin));
            if (new string(r.ReadChars(4)) != "SVPR" || r.ReadInt32() != probes.Length)
                return c;
            foreach (var p in probes)
            {
                p.Path = new SpacePath();
                var n = r.ReadInt32();
                for (var i = 0; i < n; i++)
                {
                    var s = new SpacePath.Segment
                    {
                        CenterId = System.Text.Encoding.UTF8.GetString(r.ReadBytes(r.ReadByte())),
                        Mu = r.ReadDouble() * 1e9,
                    };
                    var k = r.ReadInt32();
                    var d = new double[k * 7];
                    Buffer.BlockCopy(r.ReadBytes(k * 56), 0, d, 0, k * 56);
                    s.T = new double[k];
                    s.R = new Vec3d[k];
                    s.V = new Vec3d[k];
                    for (var j = 0; j < k; j++)
                    {
                        var o = j * 7;
                        s.T[j] = d[o];
                        // 황도 (x, y, z) km → 게임 (x, z, y) m
                        s.R[j] = new Vec3d(d[o + 1], d[o + 3], d[o + 2]) * 1000;
                        s.V[j] = new Vec3d(d[o + 4], d[o + 6], d[o + 5]) * 1000;
                    }
                    p.Path.Segments.Add(s);
                }
            }
            c.Probes = probes;
            return c;
        }
    }
}
