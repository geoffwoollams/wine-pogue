using System;
using System.Globalization;

namespace Microsoft.Xna.Framework
{
    [Serializable]
    public partial struct Quaternion : IEquatable<Quaternion>
    {
        public float X;
        public float Y;
        public float Z;
        public float W;

        public static Quaternion Identity => new Quaternion(0f, 0f, 0f, 1f);
        public Quaternion(float x, float y, float z, float w) { X = x; Y = y; Z = z; W = w; }
        public Quaternion(Vector3 vectorPart, float scalarPart) { X = vectorPart.X; Y = vectorPart.Y; Z = vectorPart.Z; W = scalarPart; }

        public override string ToString()
        {
            var c = CultureInfo.CurrentCulture;
            return "{X:" + X.ToString(c) + " Y:" + Y.ToString(c) + " Z:" + Z.ToString(c) + " W:" + W.ToString(c) + "}";
        }
        public bool Equals(Quaternion other) => X == other.X && Y == other.Y && Z == other.Z && W == other.W;
        public override bool Equals(object obj) => obj is Quaternion q && Equals(q);
        public override int GetHashCode() => X.GetHashCode() + Y.GetHashCode() + Z.GetHashCode() + W.GetHashCode();
        public float LengthSquared() => X * X + Y * Y + Z * Z + W * W;
        public float Length() => (float)Math.Sqrt(LengthSquared());
        public void Normalize() { float f = 1f / Length(); X *= f; Y *= f; Z *= f; W *= f; }
        public static Quaternion Normalize(Quaternion quaternion) { quaternion.Normalize(); return quaternion; }
        public static void Normalize(ref Quaternion quaternion, out Quaternion result) { result = Normalize(quaternion); }
        public void Conjugate() { X = -X; Y = -Y; Z = -Z; }
        public static Quaternion Conjugate(Quaternion value) => new Quaternion(-value.X, -value.Y, -value.Z, value.W);
        public static void Conjugate(ref Quaternion value, out Quaternion result) { result = Conjugate(value); }
        public static Quaternion Inverse(Quaternion quaternion)
        {
            float f = 1f / quaternion.LengthSquared();
            return new Quaternion(-quaternion.X * f, -quaternion.Y * f, -quaternion.Z * f, quaternion.W * f);
        }
        public static void Inverse(ref Quaternion quaternion, out Quaternion result) { result = Inverse(quaternion); }
        public static Quaternion CreateFromAxisAngle(Vector3 axis, float angle)
        {
            float s = (float)Math.Sin(angle * 0.5f);
            return new Quaternion(axis.X * s, axis.Y * s, axis.Z * s, (float)Math.Cos(angle * 0.5f));
        }
        public static void CreateFromAxisAngle(ref Vector3 axis, float angle, out Quaternion result) { result = CreateFromAxisAngle(axis, angle); }
        public static Quaternion CreateFromYawPitchRoll(float yaw, float pitch, float roll)
        {
            float sr = (float)Math.Sin(roll * 0.5f), cr = (float)Math.Cos(roll * 0.5f);
            float sp = (float)Math.Sin(pitch * 0.5f), cp = (float)Math.Cos(pitch * 0.5f);
            float sy = (float)Math.Sin(yaw * 0.5f), cy = (float)Math.Cos(yaw * 0.5f);
            return new Quaternion(cy * sp * cr + sy * cp * sr, sy * cp * cr - cy * sp * sr, cy * cp * sr - sy * sp * cr, cy * cp * cr + sy * sp * sr);
        }
        public static void CreateFromYawPitchRoll(float yaw, float pitch, float roll, out Quaternion result) { result = CreateFromYawPitchRoll(yaw, pitch, roll); }
        public static Quaternion CreateFromRotationMatrix(Matrix matrix)
        {
            float trace = matrix.M11 + matrix.M22 + matrix.M33;
            if (trace > 0f)
            {
                float s = (float)Math.Sqrt(trace + 1f), h = 0.5f / s;
                return new Quaternion((matrix.M23 - matrix.M32) * h, (matrix.M31 - matrix.M13) * h, (matrix.M12 - matrix.M21) * h, s * 0.5f);
            }
            if (matrix.M11 >= matrix.M22 && matrix.M11 >= matrix.M33)
            {
                float s = (float)Math.Sqrt(1f + matrix.M11 - matrix.M22 - matrix.M33), h = 0.5f / s;
                return new Quaternion(0.5f * s, (matrix.M12 + matrix.M21) * h, (matrix.M13 + matrix.M31) * h, (matrix.M23 - matrix.M32) * h);
            }
            if (matrix.M22 > matrix.M33)
            {
                float s = (float)Math.Sqrt(1f + matrix.M22 - matrix.M11 - matrix.M33), h = 0.5f / s;
                return new Quaternion((matrix.M21 + matrix.M12) * h, 0.5f * s, (matrix.M32 + matrix.M23) * h, (matrix.M31 - matrix.M13) * h);
            }
            {
                float s = (float)Math.Sqrt(1f + matrix.M33 - matrix.M11 - matrix.M22), h = 0.5f / s;
                return new Quaternion((matrix.M31 + matrix.M13) * h, (matrix.M32 + matrix.M23) * h, 0.5f * s, (matrix.M12 - matrix.M21) * h);
            }
        }
        public static void CreateFromRotationMatrix(ref Matrix matrix, out Quaternion result) { result = CreateFromRotationMatrix(matrix); }
        public static float Dot(Quaternion quaternion1, Quaternion quaternion2)
            => quaternion1.X * quaternion2.X + quaternion1.Y * quaternion2.Y + quaternion1.Z * quaternion2.Z + quaternion1.W * quaternion2.W;
        public static void Dot(ref Quaternion quaternion1, ref Quaternion quaternion2, out float result) { result = Dot(quaternion1, quaternion2); }
        public static Quaternion Slerp(Quaternion quaternion1, Quaternion quaternion2, float amount)
        {
            float cos = Dot(quaternion1, quaternion2), s1, s2;
            bool flip = cos < 0f;
            if (flip) cos = -cos;
            if (cos > 0.999999f) { s1 = 1f - amount; s2 = flip ? -amount : amount; }
            else
            {
                float a = (float)Math.Acos(cos), inv = (float)(1.0 / Math.Sin(a));
                s1 = (float)Math.Sin((1f - amount) * a) * inv;
                s2 = flip ? (float)-Math.Sin(amount * a) * inv : (float)Math.Sin(amount * a) * inv;
            }
            return new Quaternion(s1 * quaternion1.X + s2 * quaternion2.X, s1 * quaternion1.Y + s2 * quaternion2.Y,
                                  s1 * quaternion1.Z + s2 * quaternion2.Z, s1 * quaternion1.W + s2 * quaternion2.W);
        }
        public static void Slerp(ref Quaternion quaternion1, ref Quaternion quaternion2, float amount, out Quaternion result) { result = Slerp(quaternion1, quaternion2, amount); }
        public static Quaternion Lerp(Quaternion quaternion1, Quaternion quaternion2, float amount)
        {
            float a = 1f - amount, b = Dot(quaternion1, quaternion2) >= 0f ? amount : -amount;
            var r = new Quaternion(a * quaternion1.X + b * quaternion2.X, a * quaternion1.Y + b * quaternion2.Y,
                                   a * quaternion1.Z + b * quaternion2.Z, a * quaternion1.W + b * quaternion2.W);
            r.Normalize();
            return r;
        }
        public static void Lerp(ref Quaternion quaternion1, ref Quaternion quaternion2, float amount, out Quaternion result) { result = Lerp(quaternion1, quaternion2, amount); }
        /* value2 then value1: the rotation value1 applied after value2 */
        public static Quaternion Concatenate(Quaternion value1, Quaternion value2) => value2 * value1;
        public static void Concatenate(ref Quaternion value1, ref Quaternion value2, out Quaternion result) { result = Concatenate(value1, value2); }
        public static Quaternion Negate(Quaternion quaternion) => new Quaternion(-quaternion.X, -quaternion.Y, -quaternion.Z, -quaternion.W);
        public static void Negate(ref Quaternion quaternion, out Quaternion result) { result = Negate(quaternion); }
        public static Quaternion Add(Quaternion quaternion1, Quaternion quaternion2) => quaternion1 + quaternion2;
        public static void Add(ref Quaternion quaternion1, ref Quaternion quaternion2, out Quaternion result) { result = quaternion1 + quaternion2; }
        public static Quaternion Subtract(Quaternion quaternion1, Quaternion quaternion2) => quaternion1 - quaternion2;
        public static void Subtract(ref Quaternion quaternion1, ref Quaternion quaternion2, out Quaternion result) { result = quaternion1 - quaternion2; }
        public static Quaternion Multiply(Quaternion quaternion1, Quaternion quaternion2) => quaternion1 * quaternion2;
        public static void Multiply(ref Quaternion quaternion1, ref Quaternion quaternion2, out Quaternion result) { result = quaternion1 * quaternion2; }
        public static Quaternion Multiply(Quaternion quaternion1, float scaleFactor) => quaternion1 * scaleFactor;
        public static void Multiply(ref Quaternion quaternion1, float scaleFactor, out Quaternion result) { result = quaternion1 * scaleFactor; }
        public static Quaternion Divide(Quaternion quaternion1, Quaternion quaternion2) => quaternion1 / quaternion2;
        public static void Divide(ref Quaternion quaternion1, ref Quaternion quaternion2, out Quaternion result) { result = quaternion1 / quaternion2; }

        public static Quaternion operator -(Quaternion quaternion) => Negate(quaternion);
        public static bool operator ==(Quaternion quaternion1, Quaternion quaternion2) => quaternion1.Equals(quaternion2);
        public static bool operator !=(Quaternion quaternion1, Quaternion quaternion2) => !quaternion1.Equals(quaternion2);
        public static Quaternion operator +(Quaternion a, Quaternion b) => new Quaternion(a.X + b.X, a.Y + b.Y, a.Z + b.Z, a.W + b.W);
        public static Quaternion operator -(Quaternion a, Quaternion b) => new Quaternion(a.X - b.X, a.Y - b.Y, a.Z - b.Z, a.W - b.W);
        public static Quaternion operator *(Quaternion a, Quaternion b)
            => new Quaternion(a.X * b.W + b.X * a.W + (a.Y * b.Z - a.Z * b.Y), a.Y * b.W + b.Y * a.W + (a.Z * b.X - a.X * b.Z),
                              a.Z * b.W + b.Z * a.W + (a.X * b.Y - a.Y * b.X), a.W * b.W - (a.X * b.X + a.Y * b.Y + a.Z * b.Z));
        public static Quaternion operator *(Quaternion a, float s) => new Quaternion(a.X * s, a.Y * s, a.Z * s, a.W * s);
        public static Quaternion operator /(Quaternion a, Quaternion b) => a * Inverse(b);
    }
}
