namespace SolarVoyage.Core.Math
{
    /// <summary>3×3 회전 행렬 (double). 행 우선: Apply(v) = M · v.</summary>
    public readonly struct Mat3d
    {
        public readonly double m00, m01, m02, m10, m11, m12, m20, m21, m22;

        public Mat3d(double m00, double m01, double m02, double m10, double m11, double m12, double m20, double m21, double m22)
        {
            this.m00 = m00; this.m01 = m01; this.m02 = m02;
            this.m10 = m10; this.m11 = m11; this.m12 = m12;
            this.m20 = m20; this.m21 = m21; this.m22 = m22;
        }

        public static readonly Mat3d Identity = new(1, 0, 0, 0, 1, 0, 0, 0, 1);

        /// <summary>x축 둘레로 a 라디안 (오른손 좌표계, 벡터를 돌림).</summary>
        public static Mat3d RotX(double a)
        {
            double c = System.Math.Cos(a), s = System.Math.Sin(a);
            return new Mat3d(1, 0, 0, 0, c, -s, 0, s, c);
        }

        public static Mat3d RotZ(double a)
        {
            double c = System.Math.Cos(a), s = System.Math.Sin(a);
            return new Mat3d(c, -s, 0, s, c, 0, 0, 0, 1);
        }

        public static Mat3d operator *(Mat3d a, Mat3d b) => new(
            a.m00 * b.m00 + a.m01 * b.m10 + a.m02 * b.m20, a.m00 * b.m01 + a.m01 * b.m11 + a.m02 * b.m21, a.m00 * b.m02 + a.m01 * b.m12 + a.m02 * b.m22,
            a.m10 * b.m00 + a.m11 * b.m10 + a.m12 * b.m20, a.m10 * b.m01 + a.m11 * b.m11 + a.m12 * b.m21, a.m10 * b.m02 + a.m11 * b.m12 + a.m12 * b.m22,
            a.m20 * b.m00 + a.m21 * b.m10 + a.m22 * b.m20, a.m20 * b.m01 + a.m21 * b.m11 + a.m22 * b.m21, a.m20 * b.m02 + a.m21 * b.m12 + a.m22 * b.m22);

        /// <summary>오른손 좌표 (X, Y, Z)에 적용한다. Vec3d의 성분 순서와 무관하게 x, y, z를 그대로 받는다.</summary>
        public void Apply(double x, double y, double z, out double ox, out double oy, out double oz)
        {
            ox = m00 * x + m01 * y + m02 * z;
            oy = m10 * x + m11 * y + m12 * z;
            oz = m20 * x + m21 * y + m22 * z;
        }
    }
}
