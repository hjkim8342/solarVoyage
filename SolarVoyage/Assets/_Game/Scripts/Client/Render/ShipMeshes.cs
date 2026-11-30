using System.Collections.Generic;
using UnityEngine;

namespace SolarVoyage.Client.Render
{
    /// <summary>
    /// 우주선 모양을 코드로 만든다 (외부 모델 없음). 단면(초타원)을 이어 붙인 매끈한 면(로프트)으로
    /// 동체 · 날개 · 엔진 · 꼬리 날개를 만든다. 앞 = +Z, 길이 약 42 m.
    /// </summary>
    public static class ShipMeshes
    {
        /// <summary>단면 하나: 중심, 두 축 방향과 반지름, 초타원 지수 (2 = 타원, 클수록 둥근 사각형).</summary>
        public struct Section
        {
            public Vector3 C, A, B;
            public float Ha, Hb, N;

            public Section(Vector3 c, Vector3 a, float ha, Vector3 b, float hb, float n)
            {
                C = c;
                A = a;
                B = b;
                Ha = ha;
                Hb = hb;
                N = n;
            }
        }

        /// <summary>Z 방향으로 늘어선 단면 (동체 · 엔진). 너비 반, 높이 반, 위아래 위치.</summary>
        public static Section Z(float z, float halfW, float halfH, float y = 0, float x = 0, float n = 2)
            => new(new Vector3(x, y, z), Vector3.right, halfW, Vector3.up, halfH, n);

        /// <summary>
        /// 단면들을 이어 면을 만든다. 둘레 seg개. 양 끝은 막는다.
        /// UV: u = 둘레 비율 × uTiles, v = 길이(m) ÷ vMeters.
        /// </summary>
        public static Mesh Loft(IList<Section> sections, int seg = 40, float uTiles = 2, float vMeters = 6, bool capStart = true, bool capEnd = true)
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            var cols = seg + 1;
            var along = 0f;
            for (var i = 0; i < sections.Count; i++)
            {
                if (i > 0)
                    along += Vector3.Distance(sections[i].C, sections[i - 1].C);
                for (var j = 0; j <= seg; j++)
                {
                    var t = j / (float)seg * Mathf.PI * 2;
                    verts.Add(Point(sections[i], t));
                    uvs.Add(new Vector2(j / (float)seg * uTiles, along / vMeters));
                }
            }
            for (var i = 0; i < sections.Count - 1; i++)
            for (var j = 0; j < seg; j++)
            {
                var a = i * cols + j;
                var b = a + 1;
                var c = a + cols;
                var d = c + 1;
                tris.AddRange(new[] { a, c, b, b, c, d });
            }
            // 옆면이 바깥을 향하게: 가운데 단면의 한 면 법선이 중심에서 바깥쪽인지 본다.
            {
                var mi = Mathf.Clamp(sections.Count / 2, 0, sections.Count - 2);
                var a0 = mi * cols + seg / 8;
                var fn = Vector3.Cross(verts[a0 + cols] - verts[a0], verts[a0 + 1] - verts[a0]);
                if (Vector3.Dot(fn, verts[a0] - sections[mi].C) < 0)
                    for (var k = 0; k < tris.Count; k += 3)
                        (tris[k + 1], tris[k + 2]) = (tris[k + 2], tris[k + 1]);
            }

            var mesh = new Mesh { name = "Loft" };
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            // 이음매(첫 열 = 마지막 열) 법선을 맞춘다.
            var normals = new List<Vector3>();
            mesh.GetNormals(normals);
            for (var i = 0; i < sections.Count; i++)
            {
                var a = i * cols;
                var b = a + seg;
                var n = (normals[a] + normals[b]).normalized;
                normals[a] = n;
                normals[b] = n;
            }

            // 끝 막기 (평평한 법선, 모서리가 또렷하게).
            void Cap(int si, bool flip)
            {
                var s = sections[si];
                var center = verts.Count;
                var axis = Vector3.Cross(s.A, s.B).normalized;
                var nrm = flip ? -axis : axis;
                verts.Add(s.C);
                normals.Add(nrm);
                uvs.Add(new Vector2(0.5f, 0.5f));
                for (var j = 0; j <= seg; j++)
                {
                    var t = j / (float)seg * Mathf.PI * 2;
                    verts.Add(Point(s, t));
                    normals.Add(nrm);
                    uvs.Add(new Vector2(0.5f + Mathf.Cos(t) * 0.5f, 0.5f + Mathf.Sin(t) * 0.5f));
                }
                for (var j = 0; j < seg; j++)
                {
                    if (flip)
                        tris.AddRange(new[] { center, center + 2 + j, center + 1 + j });
                    else
                        tris.AddRange(new[] { center, center + 1 + j, center + 2 + j });
                }
            }

            // 단면 진행 방향 = A × B 쪽이면 첫 단면은 그 반대를 향해야 한다.
            if (capStart && sections.Count > 1)
            {
                var dir = sections[1].C - sections[0].C;
                Cap(0, Vector3.Dot(Vector3.Cross(sections[0].A, sections[0].B), dir) > 0);
            }
            if (capEnd && sections.Count > 1)
            {
                var last = sections.Count - 1;
                var dir = sections[last].C - sections[last - 1].C;
                Cap(last, Vector3.Dot(Vector3.Cross(sections[last].A, sections[last].B), dir) < 0);
            }

            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Vector3 Point(Section s, float t)
        {
            var c = Mathf.Cos(t);
            var si = Mathf.Sin(t);
            var e = 2f / s.N;
            var x = Mathf.Sign(c) * Mathf.Pow(Mathf.Abs(c), e);
            var y = Mathf.Sign(si) * Mathf.Pow(Mathf.Abs(si), e);
            return s.C + s.A * (x * s.Ha) + s.B * (y * s.Hb);
        }

        // ── 부품 ─────────────────────────────────────────

        public static Mesh Fuselage() => Loft(new[]
        {
            Z(21.0f, 0.05f, 0.04f, -0.35f, 0, 2.2f),
            Z(20.2f, 0.55f, 0.32f, -0.3f, 0, 2.4f),
            Z(18.0f, 1.35f, 0.75f, -0.2f, 0, 2.8f),
            Z(14.0f, 2.35f, 1.25f, -0.05f, 0, 3.2f),
            Z(9.0f, 3.1f, 1.65f, 0.1f, 0, 3.6f),
            Z(3.0f, 3.6f, 1.95f, 0.2f, 0, 3.8f),
            Z(-4.0f, 3.9f, 2.05f, 0.25f, 0, 3.8f),
            Z(-10.0f, 3.7f, 1.95f, 0.25f, 0, 3.8f),
            Z(-14.5f, 3.1f, 1.7f, 0.2f, 0, 3.6f),
            Z(-16.5f, 2.6f, 1.45f, 0.15f, 0, 3.4f),
            Z(-17.2f, 2.3f, 1.25f, 0.15f, 0, 3.4f),
        }, 48, 2, 6);

        /// <summary>조종석 유리 (동체 위 볼록한 덮개).</summary>
        public static Mesh Canopy() => Loft(new[]
        {
            Z(14.6f, 0.05f, 0.03f, 0.95f, 0, 2.2f),
            Z(13.0f, 0.75f, 0.45f, 1.15f, 0, 2.4f),
            Z(10.5f, 1.25f, 0.85f, 1.35f, 0, 2.6f),
            Z(7.5f, 1.4f, 0.95f, 1.55f, 0, 2.6f),
            Z(4.5f, 1.2f, 0.7f, 1.65f, 0, 2.6f),
            Z(2.5f, 0.6f, 0.3f, 1.75f, 0, 2.4f),
            Z(1.8f, 0.05f, 0.03f, 1.8f, 0, 2.2f),
        }, 36, 1, 4);

        /// <summary>등뼈 (조종석 뒤에서 꼬리까지 이어지는 등 위 줄기).</summary>
        public static Mesh Spine() => Loft(new[]
        {
            Z(4.0f, 0.05f, 0.05f, 1.7f, 0, 2.5f),
            Z(2.0f, 0.9f, 0.45f, 1.85f, 0, 3f),
            Z(-8.0f, 1.2f, 0.6f, 2.0f, 0, 3.2f),
            Z(-15.0f, 1.0f, 0.5f, 1.8f, 0, 3f),
            Z(-17.0f, 0.7f, 0.35f, 1.5f, 0, 2.8f),
        }, 32, 1, 6);

        /// <summary>날개 하나 (side = -1 왼쪽, +1 오른쪽). 뒤로 젖힌 삼각 날개, 끝이 살짝 아래로.</summary>
        public static Mesh Wing(int side)
        {
            var s = new List<Section>();
            void At(float x, float zLead, float zTrail, float y, float thick)
            {
                var c = new Vector3(x * side, y, (zLead + zTrail) * 0.5f);
                s.Add(new Section(c, Vector3.forward, (zLead - zTrail) * 0.5f, Vector3.up, thick, 1.6f));
            }
            At(2.5f, 4.0f, -13.0f, -0.4f, 0.55f);
            At(6.0f, -0.5f, -14.0f, -0.55f, 0.45f);
            At(10.5f, -6.5f, -15.0f, -0.8f, 0.32f);
            At(14.5f, -11.0f, -15.5f, -1.15f, 0.2f);
            At(15.6f, -12.6f, -15.4f, -1.25f, 0.12f);
            if (side < 0)
                s.Reverse();
            return Loft(s, 28, 1, 6);
        }

        /// <summary>엔진 덮개 (side = -1 / +1). 앞이 흡입구, 뒤가 벌어지는 분사구.</summary>
        public static Mesh Nacelle(int side, out Vector3 nozzle, out float nozzleRadius)
        {
            var x = 4.6f * side;
            const float y = -0.5f;
            nozzle = new Vector3(x, y, -20.6f);
            nozzleRadius = 1.75f;
            return Loft(new[]
            {
                Z(-2.0f, 1.3f, 1.2f, y, x, 2.2f),
                Z(-3.5f, 1.85f, 1.7f, y, x, 2.4f),
                Z(-12.0f, 2.05f, 1.9f, y, x, 2.4f),
                Z(-16.5f, 1.9f, 1.8f, y, x, 2.2f),
                Z(-18.0f, 1.75f, 1.7f, y, x, 2f),
                Z(-20.6f, 2.05f, 2.05f, y, x, 2f),
            }, 40, 2, 6, true, false);
        }

        /// <summary>분사구 안쪽 (빛나는 원판 + 벽).</summary>
        public static Mesh NozzleInner(Vector3 at, float r) => Loft(new[]
        {
            Z(at.z + 0.01f, r * 0.98f, r * 0.98f, at.y, at.x, 2f),
            Z(at.z + 1.6f, r * 0.75f, r * 0.75f, at.y, at.x, 2f),
        }, 40, 1, 2, false, true);

        /// <summary>꼬리 날개 (side = -1 / +1). 바깥으로 기울어진 수직 날개.</summary>
        public static Mesh Fin(int side)
        {
            var tilt = Quaternion.AngleAxis(-18f * side, Vector3.forward);
            var up = tilt * Vector3.up;
            var root = new Vector3(2.4f * side, 1.4f, 0);
            var s = new List<Section>();
            void At(float h, float zLead, float zTrail, float thick)
            {
                var c = root + up * h + new Vector3(0, 0, (zLead + zTrail) * 0.5f);
                s.Add(new Section(c, Vector3.forward, (zLead - zTrail) * 0.5f, tilt * Vector3.right, thick, 1.6f));
            }
            At(0f, -6.0f, -16.5f, 0.35f);
            At(3.0f, -11.0f, -17.0f, 0.25f);
            At(5.2f, -14.5f, -17.4f, 0.14f);
            At(5.6f, -15.6f, -17.4f, 0.08f);
            return Loft(s, 24, 1, 6);
        }

        /// <summary>
        /// 분사 불꽃 모양: 뒤(-Z)로 길이 1, 반지름 1에서 시작해 끝으로 갈수록 좁아지는 관.
        /// UV.y = 0 (분사구) → 1 (끝).
        /// </summary>
        public static Mesh Plume(float tipRadius = 0.15f, float bulge = 1.15f)
        {
            const int rings = 24, seg = 24;
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            for (var i = 0; i <= rings; i++)
            {
                var v = i / (float)rings;
                // 분사구에서 조금 부풀었다가 끝으로 좁아진다.
                var r = Mathf.Lerp(1f, tipRadius, Mathf.Pow(v, 0.8f)) * (1 + (bulge - 1) * Mathf.Sin(Mathf.Min(v * 4, 1) * Mathf.PI * 0.5f) * (1 - v));
                for (var j = 0; j <= seg; j++)
                {
                    var t = j / (float)seg * Mathf.PI * 2;
                    verts.Add(new Vector3(Mathf.Cos(t) * r, Mathf.Sin(t) * r, -v));
                    uvs.Add(new Vector2(j / (float)seg, v));
                }
            }
            for (var i = 0; i < rings; i++)
            for (var j = 0; j < seg; j++)
            {
                var a = i * (seg + 1) + j;
                var b = a + 1;
                var c = a + seg + 1;
                var d = c + 1;
                tris.AddRange(new[] { a, b, c, b, d, c });
            }
            var m = new Mesh { name = "Plume" };
            m.SetVertices(verts);
            m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.bounds = new Bounds(new Vector3(0, 0, -0.5f), new Vector3(3, 3, 1.5f));
            return m;
        }

        /// <summary>선체 판 무늬 텍스처 (밝기만, 색은 재질이 정한다).</summary>
        public static Texture2D PanelTexture(int size = 512)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true, false) { name = "ShipPanels" };
            var px = new Color32[size * size];
            var rng = new System.Random(7);
            // 바탕: 판마다 살짝 다른 밝기
            const int rows = 4;
            var rowH = size / rows;
            var shade = new float[size * size];
            for (var row = 0; row < rows; row++)
            {
                var x = 0;
                var cuts = new List<int> { 0 };
                while (x < size)
                {
                    x += rng.Next(size / 6, size / 3);
                    cuts.Add(Mathf.Min(x, size));
                }
                for (var k = 0; k < cuts.Count - 1; k++)
                {
                    var tone = 0.9f + (float)rng.NextDouble() * 0.1f;
                    for (var yy = row * rowH; yy < (row + 1) * rowH; yy++)
                    for (var xx = cuts[k]; xx < cuts[k + 1]; xx++)
                    {
                        var seam = yy - row * rowH < 2 || xx - cuts[k] < 2;
                        shade[yy * size + xx] = seam ? 0.5f : tone;
                    }
                }
            }
            // 작은 장식: 리벳 줄 · 환기구
            for (var n = 0; n < 14; n++)
            {
                var cx = rng.Next(8, size - 40);
                var cy = rng.Next(8, size - 20);
                var w = rng.Next(14, 40);
                var h = rng.Next(4, 12);
                for (var yy = cy; yy < cy + h; yy++)
                for (var xx = cx; xx < cx + w; xx++)
                    shade[yy * size + xx] = (yy - cy) % 3 == 0 ? 0.55f : 0.72f;
            }
            for (var i = 0; i < px.Length; i++)
            {
                var b = (byte)(Mathf.Clamp01(shade[i]) * 255);
                px[i] = new Color32(b, b, b, 255);
            }
            tex.SetPixels32(px);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 8;
            tex.Apply(true, true);
            return tex;
        }
    }
}
