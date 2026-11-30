using System;
using UnityEngine;

namespace SolarVoyage.Core.Math
{
    /// <summary>
    /// 배정밀도(double) 3차원 벡터. 위치는 모두 이것으로 저장한다 (단위 m).
    /// 축은 Unity와 같게 둔다: x = 춘분점 방향, y = 황도 북극, z = 황도면 안에서 x에서 90° (황경 90°).
    /// 즉 황도 좌표 (X, Y, Z) → Vec3d(X, Z, Y).
    /// </summary>
    [Serializable]
    public struct Vec3d : IEquatable<Vec3d>
    {
        public double x, y, z;

        public Vec3d(double x, double y, double z)
        {
            this.x = x;
            this.y = y;
            this.z = z;
        }

        public static readonly Vec3d Zero = new(0, 0, 0);
        public static readonly Vec3d Up = new(0, 1, 0);

        public double Magnitude => System.Math.Sqrt(x * x + y * y + z * z);
        public double SqrMagnitude => x * x + y * y + z * z;

        public Vec3d Normalized
        {
            get
            {
                var m = Magnitude;
                return m > 0 ? this / m : Zero;
            }
        }

        public static Vec3d operator +(Vec3d a, Vec3d b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vec3d operator -(Vec3d a, Vec3d b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vec3d operator -(Vec3d a) => new(-a.x, -a.y, -a.z);
        public static Vec3d operator *(Vec3d a, double s) => new(a.x * s, a.y * s, a.z * s);
        public static Vec3d operator *(double s, Vec3d a) => new(a.x * s, a.y * s, a.z * s);
        public static Vec3d operator /(Vec3d a, double s) => new(a.x / s, a.y / s, a.z / s);

        public static double Dot(Vec3d a, Vec3d b) => a.x * b.x + a.y * b.y + a.z * b.z;

        /// <summary>Unity와 같은 식의 외적 (Vector3.Cross와 같은 결과).</summary>
        public static Vec3d Cross(Vec3d a, Vec3d b) => new(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);

        public static double Distance(Vec3d a, Vec3d b) => (a - b).Magnitude;

        public static Vec3d Lerp(Vec3d a, Vec3d b, double t) => a + (b - a) * t;

        public Vector3 ToVector3() => new((float)x, (float)y, (float)z);
        public static Vec3d From(Vector3 v) => new(v.x, v.y, v.z);

        /// <summary>쿼터니언으로 돌린다 (방향 벡터용).</summary>
        public static Vec3d Rotate(Quaternion q, Vec3d v)
        {
            // q * v (double로 계산)
            double qx = q.x, qy = q.y, qz = q.z, qw = q.w;
            double tx = 2 * (qy * v.z - qz * v.y);
            double ty = 2 * (qz * v.x - qx * v.z);
            double tz = 2 * (qx * v.y - qy * v.x);
            return new Vec3d(
                v.x + qw * tx + (qy * tz - qz * ty),
                v.y + qw * ty + (qz * tx - qx * tz),
                v.z + qw * tz + (qx * ty - qy * tx));
        }

        public bool Equals(Vec3d o) => x == o.x && y == o.y && z == o.z;
        public override bool Equals(object obj) => obj is Vec3d o && Equals(o);
        public override int GetHashCode() => HashCode.Combine(x, y, z);
        public override string ToString() => $"({x:G6}, {y:G6}, {z:G6})";
    }
}
