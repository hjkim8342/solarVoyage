using System;
using System.Collections.Generic;
using SolarVoyage.Core.Bodies;
using SolarVoyage.Core.Math;

namespace SolarVoyage.Core.Flight
{
    /// <summary>
    /// 시각으로 정해지는 길: 구간마다 중심 천체가 있고, 그 천체 기준의 (시각, 위치, 속도) 점들을 두 물체 궤도로 잇는다.
    /// 두 점 사이는 앞 점에서 앞으로 · 뒤 점에서 거꾸로 이어 온 궤도를 부드럽게 섞는다 (둘이 같은 궤도면 정확히 그 궤도).
    /// 실제 탐사선 기록(ProbeCatalog)과 궤도 계산 결과(FlightPlan)가 같이 쓴다. 아무리 빠른 배속에서도 길을 벗어나지 않는다.
    /// </summary>
    public sealed class SpacePath
    {
        public sealed class Segment
        {
            public string CenterId;
            public Body Center;
            public double Mu;
            /// <summary>선으로 그리지 않는 구간 (출발을 기다리며 도는 궤도 등).</summary>
            public bool Hidden;
            public double[] T;
            public Vec3d[] R, V;
            public double Start => T[0];
            public double End => T[^1];
            private List<(double t, Vec3d r)> _line;

            /// <summary>그리기용 점들 (중심 천체 기준). 휘는 곳은 촘촘하게.</summary>
            public List<(double t, Vec3d r)> Line
            {
                get
                {
                    if (_line != null)
                        return _line;
                    _line = new List<(double, Vec3d)>();
                    for (var i = 0; i < T.Length - 1; i++)
                    {
                        // 지금 자리에서 약 3° 돌거나 거리가 15% 바뀔 만큼씩 나아간다 (드문 점 사이에 있는 최근접도 둥글게)
                        var least = (T[i + 1] - T[i]) / 2000;
                        for (var t = T[i]; t < T[i + 1];)
                        {
                            Between(i, t, out var r, out var v);
                            _line.Add((t, r));
                            var r2 = System.Math.Max(r.SqrMagnitude, 1);
                            var turn = 0.05 * r2 / System.Math.Max(Vec3d.Cross(r, v).Magnitude, 1e-9);
                            var reach = 0.15 * r2 / System.Math.Max(System.Math.Abs(Vec3d.Dot(r, v)), 1e-9);
                            var next = t + System.Math.Max(least, System.Math.Min(turn, reach));
                            t = next > T[i + 1] - 0.3 * (next - t) ? T[i + 1] : next;
                        }
                    }
                    _line.Add((T[^1], R[^1]));
                    return _line;
                }
            }

            public void At(double t, out Vec3d r, out Vec3d v)
            {
                var i = Array.BinarySearch(T, t);
                i = System.Math.Clamp(i >= 0 ? i : ~i - 1, 0, T.Length - 2);
                Between(i, t, out r, out v);
            }

            private void Between(int i, double t, out Vec3d r, out Vec3d v)
            {
                double ta = T[i], tb = T[i + 1], dt = tb - ta;
                TwoBody.Propagate(R[i], V[i], Mu, t - ta, out var ra, out var va);
                if (dt <= 0)
                {
                    r = ra;
                    v = va;
                    return;
                }
                TwoBody.Propagate(R[i + 1], V[i + 1], Mu, t - tb, out var rb, out var vb);
                var x = System.Math.Clamp((t - ta) / dt, 0, 1);
                var k = x * x * x * (10 + x * (6 * x - 15));
                var dk = 30 * x * x * (1 - x) * (1 - x) / dt;
                r = ra * (1 - k) + rb * k;
                v = va * (1 - k) + vb * k + (rb - ra) * dk;
            }
        }

        public List<Segment> Segments { get; } = new();

        /// <summary>한 궤도의 일부를 구간으로 넣는다: t0의 상태에서 t1까지. 휘는 빠르기에 맞춰 점을 찍는다.</summary>
        public Segment AddArc(Body center, double mu, Vec3d r0, Vec3d v0, double t0, double t1)
        {
            var t = new List<double> { t0 };
            var r = new List<Vec3d> { r0 };
            var v = new List<Vec3d> { v0 };
            while (t[^1] < t1 && t.Count < 4000)
            {
                var speed = System.Math.Max(v[^1].Magnitude, 1e-3);
                var next = t[^1] + System.Math.Max(0.12 * r[^1].Magnitude / speed, (t1 - t0) / 4000);
                if (next > t1 - 0.25 * (next - t[^1]))
                    next = t1;
                TwoBody.Propagate(r0, v0, mu, next - t0, out var rn, out var vn);
                t.Add(next);
                r.Add(rn);
                v.Add(vn);
            }
            var s = new Segment { CenterId = center.Id, Center = center, Mu = mu, T = t.ToArray(), R = r.ToArray(), V = v.ToArray() };
            Segments.Add(s);
            return s;
        }
        public double Start => Segments[0].Start;
        public double End => Segments[^1].End;

        public Segment SegmentAt(double t)
        {
            foreach (var s in Segments)
                if (t <= s.End)
                    return s;
            return Segments[^1];
        }

        /// <summary>중심 천체를 태양계에서 찾아 잇는다.</summary>
        public bool Resolve(Func<string, Body> find)
        {
            var ok = true;
            foreach (var s in Segments)
                ok &= (s.Center = find(s.CenterId)) != null;
            return ok;
        }

        /// <summary>시각 t의 태양 중심 위치 · 속도 (천체 위치가 그 시각으로 갱신된 뒤 부른다).</summary>
        public Segment State(double t, out Vec3d relative, out Vec3d relativeVelocity)
        {
            t = System.Math.Clamp(t, Start, End);
            var s = SegmentAt(t);
            s.At(t, out relative, out relativeVelocity);
            return s;
        }

        /// <summary>천체 갱신과 상관없이 시각 t의 태양 중심 위치 (계산 · 테스트용).</summary>
        public Vec3d HeliocentricPosition(double t)
        {
            var s = State(t, out var r, out _);
            return SolarSystem.AbsolutePosition(s.Center, System.Math.Clamp(t, Start, End)) + r;
        }
    }
}
