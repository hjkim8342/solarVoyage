using UnityEngine;

namespace SolarVoyage.Core.Math
{
    /// <summary>
    /// 좌표계 변환. 천문 좌표는 오른손 좌표계 (X, Y, Z), 게임(Unity) 좌표는 Vec3d(X, Z, Y).
    /// - 황도 좌표 (J2000): X = 춘분점, Z = 황도 북극.
    /// - 적도 좌표 (ICRF/J2000): X = 춘분점, Z = 천구 북극.
    /// </summary>
    public static class Frames
    {
        /// <summary>J2000 황도 경사 (IAU 2006): 23° 26′ 21.406″.</summary>
        public const double ObliquityJ2000Rad = 23.4392794 * Units.DegToRad;

        private static readonly double CosE = System.Math.Cos(ObliquityJ2000Rad);
        private static readonly double SinE = System.Math.Sin(ObliquityJ2000Rad);

        /// <summary>황도 오른손 좌표 → 게임 좌표.</summary>
        public static Vec3d FromEcliptic(double x, double y, double z) => new(x, z, y);

        /// <summary>적도 오른손 좌표 → 게임 좌표.</summary>
        public static Vec3d FromEquatorial(double x, double y, double z)
        {
            var ey = CosE * y + SinE * z;
            var ez = -SinE * y + CosE * z;
            return new Vec3d(x, ez, ey);
        }

        /// <summary>게임 좌표 → 적도 오른손 좌표.</summary>
        public static void ToEquatorial(Vec3d g, out double x, out double y, out double z)
        {
            double ex = g.x, ey = g.z, ez = g.y;
            x = ex;
            y = CosE * ey - SinE * ez;
            z = SinE * ey + CosE * ez;
        }

        /// <summary>적경 · 적위(라디안) → 게임 좌표의 단위 벡터.</summary>
        public static Vec3d FromRaDec(double ra, double dec)
        {
            var c = System.Math.Cos(dec);
            return FromEquatorial(c * System.Math.Cos(ra), c * System.Math.Sin(ra), System.Math.Sin(dec));
        }

        /// <summary>적도 좌표 → 게임 좌표 회전을 4×4 행렬로 (셰이더에서 하늘 방향 계산용: 게임 방향 → 적도 방향).</summary>
        public static Matrix4x4 GameToEquatorialMatrix()
        {
            var m = Matrix4x4.identity;
            // 게임 (gx, gy, gz) = 황도 (X=gx, Y=gz, Z=gy) → 적도
            m.SetRow(0, new Vector4(1, 0, 0, 0));
            m.SetRow(1, new Vector4(0, (float)-SinE, (float)CosE, 0));
            m.SetRow(2, new Vector4(0, (float)CosE, (float)SinE, 0));
            return m;
        }

        /// <summary>
        /// 천체 자전 방향 → 게임 회전. 북극(적경 · 적위)과 본초 자오선 각 W (IAU 방식, 라디안).
        /// 메시 기준: 로컬 +y = 북극, 로컬 +x = 경도 0°, 로컬 +z = 동경 90°.
        /// </summary>
        public static Quaternion BodyRotation(double poleRa, double poleDec, double w)
        {
            var pole = FromRaDec(poleRa, poleDec);
            // 천체 적도가 ICRF 적도와 만나는 오름 교점 (적경 α0 + 90°).
            var node = FromRaDec(poleRa + System.Math.PI / 2, 0);
            // 오른손 좌표계에서 pole × node 방향 = 동쪽 90°. 게임 좌표(축 바꿈)에서는 외적 부호가 바뀐다.
            var east = Vec3d.Cross(node, pole);
            var x = node * System.Math.Cos(w) + east * System.Math.Sin(w);
            // 로컬 z = 동경 90° 방향 = pole × x (오른손) → 게임에서는 Cross(x, pole)
            var z = Vec3d.Cross(x, pole);
            return Quaternion.LookRotation(z.ToVector3(), pole.ToVector3());
        }
    }
}
