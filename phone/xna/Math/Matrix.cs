using System;
using System.Globalization;

namespace Microsoft.Xna.Framework
{
    /* row-major, for row vectors (v * M): the translation is in M41..M43; right-handed, depth from 0 to 1 */
    [Serializable]
    public partial struct Matrix : IEquatable<Matrix>
    {
        public float M11, M12, M13, M14;
        public float M21, M22, M23, M24;
        public float M31, M32, M33, M34;
        public float M41, M42, M43, M44;

        public Matrix(float m11, float m12, float m13, float m14, float m21, float m22, float m23, float m24,
                      float m31, float m32, float m33, float m34, float m41, float m42, float m43, float m44)
        {
            M11 = m11; M12 = m12; M13 = m13; M14 = m14; M21 = m21; M22 = m22; M23 = m23; M24 = m24;
            M31 = m31; M32 = m32; M33 = m33; M34 = m34; M41 = m41; M42 = m42; M43 = m43; M44 = m44;
        }

        public static Matrix Identity => new Matrix(1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f);
        public Vector3 Up { get => new Vector3(M21, M22, M23); set { M21 = value.X; M22 = value.Y; M23 = value.Z; } }
        public Vector3 Down { get => new Vector3(-M21, -M22, -M23); set { M21 = -value.X; M22 = -value.Y; M23 = -value.Z; } }
        public Vector3 Right { get => new Vector3(M11, M12, M13); set { M11 = value.X; M12 = value.Y; M13 = value.Z; } }
        public Vector3 Left { get => new Vector3(-M11, -M12, -M13); set { M11 = -value.X; M12 = -value.Y; M13 = -value.Z; } }
        public Vector3 Forward { get => new Vector3(-M31, -M32, -M33); set { M31 = -value.X; M32 = -value.Y; M33 = -value.Z; } }
        public Vector3 Backward { get => new Vector3(M31, M32, M33); set { M31 = value.X; M32 = value.Y; M33 = value.Z; } }
        public Vector3 Translation { get => new Vector3(M41, M42, M43); set { M41 = value.X; M42 = value.Y; M43 = value.Z; } }

        public static Matrix CreateBillboard(Vector3 objectPosition, Vector3 cameraPosition, Vector3 cameraUpVector, Vector3? cameraForwardVector)
        {
            Vector3 z = objectPosition - cameraPosition;
            float len = z.LengthSquared();
            z = len < 0.0001f ? (cameraForwardVector.HasValue ? -cameraForwardVector.Value : Vector3.Forward) : z * (1f / (float)Math.Sqrt(len));
            Vector3 x = Vector3.Normalize(Vector3.Cross(cameraUpVector, z));
            Vector3 y = Vector3.Cross(z, x);
            return new Matrix(x.X, x.Y, x.Z, 0f, y.X, y.Y, y.Z, 0f, z.X, z.Y, z.Z, 0f, objectPosition.X, objectPosition.Y, objectPosition.Z, 1f);
        }
        public static void CreateBillboard(ref Vector3 objectPosition, ref Vector3 cameraPosition, ref Vector3 cameraUpVector, Vector3? cameraForwardVector, out Matrix result)
        { result = CreateBillboard(objectPosition, cameraPosition, cameraUpVector, cameraForwardVector); }

        public static Matrix CreateConstrainedBillboard(Vector3 objectPosition, Vector3 cameraPosition, Vector3 rotateAxis, Vector3? cameraForwardVector, Vector3? objectForwardVector)
        {
            Vector3 toCamera = objectPosition - cameraPosition;
            float len = toCamera.LengthSquared();
            toCamera = len < 0.0001f ? (cameraForwardVector.HasValue ? -cameraForwardVector.Value : Vector3.Forward) : toCamera * (1f / (float)Math.Sqrt(len));
            Vector3 x, z;
            if (Math.Abs(Vector3.Dot(rotateAxis, toCamera)) > 0.9982547f)
            {
                z = objectForwardVector ?? Vector3.Forward;
                if (Math.Abs(Vector3.Dot(rotateAxis, z)) > 0.9982547f)
                    z = Math.Abs(rotateAxis.X * Vector3.Forward.X + rotateAxis.Y * Vector3.Forward.Y + rotateAxis.Z * Vector3.Forward.Z) > 0.9982547f ? Vector3.Right : Vector3.Forward;
                x = Vector3.Normalize(Vector3.Cross(rotateAxis, z));
                z = Vector3.Normalize(Vector3.Cross(x, rotateAxis));
            }
            else
            {
                x = Vector3.Normalize(Vector3.Cross(rotateAxis, toCamera));
                z = Vector3.Normalize(Vector3.Cross(x, rotateAxis));
            }
            Vector3 y = rotateAxis;
            return new Matrix(x.X, x.Y, x.Z, 0f, y.X, y.Y, y.Z, 0f, z.X, z.Y, z.Z, 0f, objectPosition.X, objectPosition.Y, objectPosition.Z, 1f);
        }
        public static void CreateConstrainedBillboard(ref Vector3 objectPosition, ref Vector3 cameraPosition, ref Vector3 rotateAxis, Vector3? cameraForwardVector, Vector3? objectForwardVector, out Matrix result)
        { result = CreateConstrainedBillboard(objectPosition, cameraPosition, rotateAxis, cameraForwardVector, objectForwardVector); }

        public static Matrix CreateTranslation(Vector3 position) => CreateTranslation(position.X, position.Y, position.Z);
        public static void CreateTranslation(ref Vector3 position, out Matrix result) { result = CreateTranslation(position); }
        public static Matrix CreateTranslation(float xPosition, float yPosition, float zPosition)
        {
            var m = Identity; m.M41 = xPosition; m.M42 = yPosition; m.M43 = zPosition; return m;
        }
        public static void CreateTranslation(float xPosition, float yPosition, float zPosition, out Matrix result) { result = CreateTranslation(xPosition, yPosition, zPosition); }
        public static Matrix CreateScale(float xScale, float yScale, float zScale)
        {
            var m = Identity; m.M11 = xScale; m.M22 = yScale; m.M33 = zScale; return m;
        }
        public static void CreateScale(float xScale, float yScale, float zScale, out Matrix result) { result = CreateScale(xScale, yScale, zScale); }
        public static Matrix CreateScale(Vector3 scales) => CreateScale(scales.X, scales.Y, scales.Z);
        public static void CreateScale(ref Vector3 scales, out Matrix result) { result = CreateScale(scales); }
        public static Matrix CreateScale(float scale) => CreateScale(scale, scale, scale);
        public static void CreateScale(float scale, out Matrix result) { result = CreateScale(scale); }
        public static Matrix CreateRotationX(float radians)
        {
            float c = (float)Math.Cos(radians), s = (float)Math.Sin(radians);
            var m = Identity; m.M22 = c; m.M23 = s; m.M32 = -s; m.M33 = c; return m;
        }
        public static void CreateRotationX(float radians, out Matrix result) { result = CreateRotationX(radians); }
        public static Matrix CreateRotationY(float radians)
        {
            float c = (float)Math.Cos(radians), s = (float)Math.Sin(radians);
            var m = Identity; m.M11 = c; m.M13 = -s; m.M31 = s; m.M33 = c; return m;
        }
        public static void CreateRotationY(float radians, out Matrix result) { result = CreateRotationY(radians); }
        public static Matrix CreateRotationZ(float radians)
        {
            float c = (float)Math.Cos(radians), s = (float)Math.Sin(radians);
            var m = Identity; m.M11 = c; m.M12 = s; m.M21 = -s; m.M22 = c; return m;
        }
        public static void CreateRotationZ(float radians, out Matrix result) { result = CreateRotationZ(radians); }
        public static Matrix CreateFromAxisAngle(Vector3 axis, float angle)
        {
            float x = axis.X, y = axis.Y, z = axis.Z, s = (float)Math.Sin(angle), c = (float)Math.Cos(angle);
            float xx = x * x, yy = y * y, zz = z * z, xy = x * y, xz = x * z, yz = y * z;
            return new Matrix(xx + c * (1f - xx), xy - c * xy + s * z, xz - c * xz - s * y, 0f,
                              xy - c * xy - s * z, yy + c * (1f - yy), yz - c * yz + s * x, 0f,
                              xz - c * xz + s * y, yz - c * yz - s * x, zz + c * (1f - zz), 0f,
                              0f, 0f, 0f, 1f);
        }
        public static void CreateFromAxisAngle(ref Vector3 axis, float angle, out Matrix result) { result = CreateFromAxisAngle(axis, angle); }
        public static Matrix CreatePerspectiveFieldOfView(float fieldOfView, float aspectRatio, float nearPlaneDistance, float farPlaneDistance)
        {
            if (fieldOfView <= 0f || fieldOfView >= Math.PI) throw new ArgumentOutOfRangeException(nameof(fieldOfView));
            if (nearPlaneDistance <= 0f) throw new ArgumentOutOfRangeException(nameof(nearPlaneDistance));
            if (farPlaneDistance <= 0f) throw new ArgumentOutOfRangeException(nameof(farPlaneDistance));
            if (nearPlaneDistance >= farPlaneDistance) throw new ArgumentOutOfRangeException(nameof(nearPlaneDistance));
            float y = 1f / (float)Math.Tan(fieldOfView * 0.5f), x = y / aspectRatio;
            return new Matrix(x, 0f, 0f, 0f, 0f, y, 0f, 0f, 0f, 0f, farPlaneDistance / (nearPlaneDistance - farPlaneDistance), -1f,
                              0f, 0f, nearPlaneDistance * farPlaneDistance / (nearPlaneDistance - farPlaneDistance), 0f);
        }
        public static void CreatePerspectiveFieldOfView(float fieldOfView, float aspectRatio, float nearPlaneDistance, float farPlaneDistance, out Matrix result)
        { result = CreatePerspectiveFieldOfView(fieldOfView, aspectRatio, nearPlaneDistance, farPlaneDistance); }
        public static Matrix CreatePerspective(float width, float height, float nearPlaneDistance, float farPlaneDistance)
        {
            if (nearPlaneDistance <= 0f || farPlaneDistance <= 0f || nearPlaneDistance >= farPlaneDistance) throw new ArgumentOutOfRangeException(nameof(nearPlaneDistance));
            return new Matrix(2f * nearPlaneDistance / width, 0f, 0f, 0f, 0f, 2f * nearPlaneDistance / height, 0f, 0f,
                              0f, 0f, farPlaneDistance / (nearPlaneDistance - farPlaneDistance), -1f,
                              0f, 0f, nearPlaneDistance * farPlaneDistance / (nearPlaneDistance - farPlaneDistance), 0f);
        }
        public static void CreatePerspective(float width, float height, float nearPlaneDistance, float farPlaneDistance, out Matrix result)
        { result = CreatePerspective(width, height, nearPlaneDistance, farPlaneDistance); }
        public static Matrix CreatePerspectiveOffCenter(float left, float right, float bottom, float top, float nearPlaneDistance, float farPlaneDistance)
        {
            if (nearPlaneDistance <= 0f || farPlaneDistance <= 0f || nearPlaneDistance >= farPlaneDistance) throw new ArgumentOutOfRangeException(nameof(nearPlaneDistance));
            return new Matrix(2f * nearPlaneDistance / (right - left), 0f, 0f, 0f, 0f, 2f * nearPlaneDistance / (top - bottom), 0f, 0f,
                              (left + right) / (right - left), (top + bottom) / (top - bottom), farPlaneDistance / (nearPlaneDistance - farPlaneDistance), -1f,
                              0f, 0f, nearPlaneDistance * farPlaneDistance / (nearPlaneDistance - farPlaneDistance), 0f);
        }
        public static void CreatePerspectiveOffCenter(float left, float right, float bottom, float top, float nearPlaneDistance, float farPlaneDistance, out Matrix result)
        { result = CreatePerspectiveOffCenter(left, right, bottom, top, nearPlaneDistance, farPlaneDistance); }
        public static Matrix CreateOrthographic(float width, float height, float zNearPlane, float zFarPlane)
            => new Matrix(2f / width, 0f, 0f, 0f, 0f, 2f / height, 0f, 0f, 0f, 0f, 1f / (zNearPlane - zFarPlane), 0f,
                          0f, 0f, zNearPlane / (zNearPlane - zFarPlane), 1f);
        public static void CreateOrthographic(float width, float height, float zNearPlane, float zFarPlane, out Matrix result)
        { result = CreateOrthographic(width, height, zNearPlane, zFarPlane); }
        public static Matrix CreateOrthographicOffCenter(float left, float right, float bottom, float top, float zNearPlane, float zFarPlane)
            => new Matrix(2f / (right - left), 0f, 0f, 0f, 0f, 2f / (top - bottom), 0f, 0f, 0f, 0f, 1f / (zNearPlane - zFarPlane), 0f,
                          (left + right) / (left - right), (top + bottom) / (bottom - top), zNearPlane / (zNearPlane - zFarPlane), 1f);
        public static void CreateOrthographicOffCenter(float left, float right, float bottom, float top, float zNearPlane, float zFarPlane, out Matrix result)
        { result = CreateOrthographicOffCenter(left, right, bottom, top, zNearPlane, zFarPlane); }
        public static Matrix CreateLookAt(Vector3 cameraPosition, Vector3 cameraTarget, Vector3 cameraUpVector)
        {
            Vector3 z = Vector3.Normalize(cameraPosition - cameraTarget);
            Vector3 x = Vector3.Normalize(Vector3.Cross(cameraUpVector, z));
            Vector3 y = Vector3.Cross(z, x);
            return new Matrix(x.X, y.X, z.X, 0f, x.Y, y.Y, z.Y, 0f, x.Z, y.Z, z.Z, 0f,
                              -Vector3.Dot(x, cameraPosition), -Vector3.Dot(y, cameraPosition), -Vector3.Dot(z, cameraPosition), 1f);
        }
        public static void CreateLookAt(ref Vector3 cameraPosition, ref Vector3 cameraTarget, ref Vector3 cameraUpVector, out Matrix result)
        { result = CreateLookAt(cameraPosition, cameraTarget, cameraUpVector); }
        public static Matrix CreateWorld(Vector3 position, Vector3 forward, Vector3 up)
        {
            Vector3 z = Vector3.Normalize(-forward);
            Vector3 x = Vector3.Normalize(Vector3.Cross(up, z));
            Vector3 y = Vector3.Cross(z, x);
            return new Matrix(x.X, x.Y, x.Z, 0f, y.X, y.Y, y.Z, 0f, z.X, z.Y, z.Z, 0f, position.X, position.Y, position.Z, 1f);
        }
        public static void CreateWorld(ref Vector3 position, ref Vector3 forward, ref Vector3 up, out Matrix result) { result = CreateWorld(position, forward, up); }
        public static Matrix CreateFromQuaternion(Quaternion quaternion)
        {
            float xx = quaternion.X * quaternion.X, yy = quaternion.Y * quaternion.Y, zz = quaternion.Z * quaternion.Z;
            float xy = quaternion.X * quaternion.Y, zw = quaternion.Z * quaternion.W, zx = quaternion.Z * quaternion.X;
            float yw = quaternion.Y * quaternion.W, yz = quaternion.Y * quaternion.Z, xw = quaternion.X * quaternion.W;
            return new Matrix(1f - 2f * (yy + zz), 2f * (xy + zw), 2f * (zx - yw), 0f,
                              2f * (xy - zw), 1f - 2f * (zz + xx), 2f * (yz + xw), 0f,
                              2f * (zx + yw), 2f * (yz - xw), 1f - 2f * (yy + xx), 0f,
                              0f, 0f, 0f, 1f);
        }
        public static void CreateFromQuaternion(ref Quaternion quaternion, out Matrix result) { result = CreateFromQuaternion(quaternion); }
        public static Matrix CreateFromYawPitchRoll(float yaw, float pitch, float roll) => CreateFromQuaternion(Quaternion.CreateFromYawPitchRoll(yaw, pitch, roll));
        public static void CreateFromYawPitchRoll(float yaw, float pitch, float roll, out Matrix result) { result = CreateFromYawPitchRoll(yaw, pitch, roll); }
        public static Matrix CreateShadow(Vector3 lightDirection, Plane plane)
        {
            Plane p = Plane.Normalize(plane);
            float dot = p.Normal.X * lightDirection.X + p.Normal.Y * lightDirection.Y + p.Normal.Z * lightDirection.Z;
            float x = -p.Normal.X, y = -p.Normal.Y, z = -p.Normal.Z, d = -p.D;
            return new Matrix(x * lightDirection.X + dot, x * lightDirection.Y, x * lightDirection.Z, 0f,
                              y * lightDirection.X, y * lightDirection.Y + dot, y * lightDirection.Z, 0f,
                              z * lightDirection.X, z * lightDirection.Y, z * lightDirection.Z + dot, 0f,
                              d * lightDirection.X, d * lightDirection.Y, d * lightDirection.Z, dot);
        }
        public static void CreateShadow(ref Vector3 lightDirection, ref Plane plane, out Matrix result) { result = CreateShadow(lightDirection, plane); }
        public static Matrix CreateReflection(Plane value)
        {
            Plane p = Plane.Normalize(value);
            float x = p.Normal.X, y = p.Normal.Y, z = p.Normal.Z, a = -2f * x, b = -2f * y, c = -2f * z;
            return new Matrix(a * x + 1f, b * x, c * x, 0f, a * y, b * y + 1f, c * y, 0f, a * z, b * z, c * z + 1f, 0f,
                              a * p.D, b * p.D, c * p.D, 1f);
        }
        public static void CreateReflection(ref Plane value, out Matrix result) { result = CreateReflection(value); }

        public bool Decompose(out Vector3 scale, out Quaternion rotation, out Vector3 translation)
        {
            translation = Translation;
            float sx = (float)Math.Sqrt(M11 * M11 + M12 * M12 + M13 * M13);
            float sy = (float)Math.Sqrt(M21 * M21 + M22 * M22 + M23 * M23);
            float sz = (float)Math.Sqrt(M31 * M31 + M32 * M32 + M33 * M33);
            if (Determinant() < 0f) sx = -sx;
            scale = new Vector3(sx, sy, sz);
            if (sx == 0f || sy == 0f || sz == 0f) { rotation = Quaternion.Identity; return false; }
            var m = new Matrix(M11 / sx, M12 / sx, M13 / sx, 0f, M21 / sy, M22 / sy, M23 / sy, 0f, M31 / sz, M32 / sz, M33 / sz, 0f, 0f, 0f, 0f, 1f);
            rotation = Quaternion.CreateFromRotationMatrix(m);
            return true;
        }
        public float Determinant()
        {
            float a = M33 * M44 - M34 * M43, b = M32 * M44 - M34 * M42, c = M32 * M43 - M33 * M42;
            float d = M31 * M44 - M34 * M41, e = M31 * M43 - M33 * M41, f = M31 * M42 - M32 * M41;
            return M11 * (M22 * a - M23 * b + M24 * c) - M12 * (M21 * a - M23 * d + M24 * e)
                 + M13 * (M21 * b - M22 * d + M24 * f) - M14 * (M21 * c - M22 * e + M23 * f);
        }
        public static Matrix Transpose(Matrix matrix)
            => new Matrix(matrix.M11, matrix.M21, matrix.M31, matrix.M41, matrix.M12, matrix.M22, matrix.M32, matrix.M42,
                          matrix.M13, matrix.M23, matrix.M33, matrix.M43, matrix.M14, matrix.M24, matrix.M34, matrix.M44);
        public static void Transpose(ref Matrix matrix, out Matrix result) { result = Transpose(matrix); }
        public static Matrix Invert(Matrix matrix)
        {
            float m11 = matrix.M11, m12 = matrix.M12, m13 = matrix.M13, m14 = matrix.M14, m21 = matrix.M21, m22 = matrix.M22, m23 = matrix.M23, m24 = matrix.M24;
            float m31 = matrix.M31, m32 = matrix.M32, m33 = matrix.M33, m34 = matrix.M34, m41 = matrix.M41, m42 = matrix.M42, m43 = matrix.M43, m44 = matrix.M44;
            float b0 = m33 * m44 - m34 * m43, b1 = m32 * m44 - m34 * m42, b2 = m32 * m43 - m33 * m42;
            float b3 = m31 * m44 - m34 * m41, b4 = m31 * m43 - m33 * m41, b5 = m31 * m42 - m32 * m41;
            float c11 = m22 * b0 - m23 * b1 + m24 * b2, c12 = -(m21 * b0 - m23 * b3 + m24 * b4);
            float c13 = m21 * b1 - m22 * b3 + m24 * b5, c14 = -(m21 * b2 - m22 * b4 + m23 * b5);
            float det = 1f / (m11 * c11 + m12 * c12 + m13 * c13 + m14 * c14);
            float a0 = m23 * m44 - m24 * m43, a1 = m22 * m44 - m24 * m42, a2 = m22 * m43 - m23 * m42;
            float a3 = m21 * m44 - m24 * m41, a4 = m21 * m43 - m23 * m41, a5 = m21 * m42 - m22 * m41;
            float d0 = m23 * m34 - m24 * m33, d1 = m22 * m34 - m24 * m32, d2 = m22 * m33 - m23 * m32;
            float d3 = m21 * m34 - m24 * m31, d4 = m21 * m33 - m23 * m31, d5 = m21 * m32 - m22 * m31;
            Matrix r;
            r.M11 = c11 * det; r.M21 = c12 * det; r.M31 = c13 * det; r.M41 = c14 * det;
            r.M12 = -(m12 * b0 - m13 * b1 + m14 * b2) * det;
            r.M22 = (m11 * b0 - m13 * b3 + m14 * b4) * det;
            r.M32 = -(m11 * b1 - m12 * b3 + m14 * b5) * det;
            r.M42 = (m11 * b2 - m12 * b4 + m13 * b5) * det;
            r.M13 = (m12 * a0 - m13 * a1 + m14 * a2) * det;
            r.M23 = -(m11 * a0 - m13 * a3 + m14 * a4) * det;
            r.M33 = (m11 * a1 - m12 * a3 + m14 * a5) * det;
            r.M43 = -(m11 * a2 - m12 * a4 + m13 * a5) * det;
            r.M14 = -(m12 * d0 - m13 * d1 + m14 * d2) * det;
            r.M24 = (m11 * d0 - m13 * d3 + m14 * d4) * det;
            r.M34 = -(m11 * d1 - m12 * d3 + m14 * d5) * det;
            r.M44 = (m11 * d2 - m12 * d4 + m13 * d5) * det;
            return r;
        }
        public static void Invert(ref Matrix matrix, out Matrix result) { result = Invert(matrix); }
        public static Matrix Lerp(Matrix matrix1, Matrix matrix2, float amount) => matrix1 + (matrix2 - matrix1) * amount;
        public static void Lerp(ref Matrix matrix1, ref Matrix matrix2, float amount, out Matrix result) { result = Lerp(matrix1, matrix2, amount); }
        public static Matrix Transform(Matrix value, Quaternion rotation) => value * CreateFromQuaternion(rotation);
        public static void Transform(ref Matrix value, ref Quaternion rotation, out Matrix result) { result = Transform(value, rotation); }
        public static Matrix Negate(Matrix matrix) => -matrix;
        public static void Negate(ref Matrix matrix, out Matrix result) { result = -matrix; }
        public static Matrix Add(Matrix matrix1, Matrix matrix2) => matrix1 + matrix2;
        public static void Add(ref Matrix matrix1, ref Matrix matrix2, out Matrix result) { result = matrix1 + matrix2; }
        public static Matrix Subtract(Matrix matrix1, Matrix matrix2) => matrix1 - matrix2;
        public static void Subtract(ref Matrix matrix1, ref Matrix matrix2, out Matrix result) { result = matrix1 - matrix2; }
        public static Matrix Multiply(Matrix matrix1, Matrix matrix2) => matrix1 * matrix2;
        public static void Multiply(ref Matrix matrix1, ref Matrix matrix2, out Matrix result) { result = matrix1 * matrix2; }
        public static Matrix Multiply(Matrix matrix1, float scaleFactor) => matrix1 * scaleFactor;
        public static void Multiply(ref Matrix matrix1, float scaleFactor, out Matrix result) { result = matrix1 * scaleFactor; }
        public static Matrix Divide(Matrix matrix1, Matrix matrix2) => matrix1 / matrix2;
        public static void Divide(ref Matrix matrix1, ref Matrix matrix2, out Matrix result) { result = matrix1 / matrix2; }
        public static Matrix Divide(Matrix matrix1, float divider) => matrix1 / divider;
        public static void Divide(ref Matrix matrix1, float divider, out Matrix result) { result = matrix1 / divider; }

        public override string ToString()
        {
            var c = CultureInfo.CurrentCulture;
            string Row(float a, float b, float d, float e, int n) => "{M" + n + "1:" + a.ToString(c) + " M" + n + "2:" + b.ToString(c) + " M" + n + "3:" + d.ToString(c) + " M" + n + "4:" + e.ToString(c) + "}";
            return "{ " + Row(M11, M12, M13, M14, 1) + " " + Row(M21, M22, M23, M24, 2) + " " + Row(M31, M32, M33, M34, 3) + " " + Row(M41, M42, M43, M44, 4) + " }";
        }
        public bool Equals(Matrix other)
            => M11 == other.M11 && M12 == other.M12 && M13 == other.M13 && M14 == other.M14 && M21 == other.M21 && M22 == other.M22
            && M23 == other.M23 && M24 == other.M24 && M31 == other.M31 && M32 == other.M32 && M33 == other.M33 && M34 == other.M34
            && M41 == other.M41 && M42 == other.M42 && M43 == other.M43 && M44 == other.M44;
        public override bool Equals(object obj) => obj is Matrix m && Equals(m);
        public override int GetHashCode()
            => M11.GetHashCode() + M12.GetHashCode() + M13.GetHashCode() + M14.GetHashCode() + M21.GetHashCode() + M22.GetHashCode()
             + M23.GetHashCode() + M24.GetHashCode() + M31.GetHashCode() + M32.GetHashCode() + M33.GetHashCode() + M34.GetHashCode()
             + M41.GetHashCode() + M42.GetHashCode() + M43.GetHashCode() + M44.GetHashCode();

        public static Matrix operator -(Matrix m)
            => new Matrix(-m.M11, -m.M12, -m.M13, -m.M14, -m.M21, -m.M22, -m.M23, -m.M24, -m.M31, -m.M32, -m.M33, -m.M34, -m.M41, -m.M42, -m.M43, -m.M44);
        public static bool operator ==(Matrix matrix1, Matrix matrix2) => matrix1.Equals(matrix2);
        public static bool operator !=(Matrix matrix1, Matrix matrix2) => !matrix1.Equals(matrix2);
        public static Matrix operator +(Matrix a, Matrix b)
            => new Matrix(a.M11 + b.M11, a.M12 + b.M12, a.M13 + b.M13, a.M14 + b.M14, a.M21 + b.M21, a.M22 + b.M22, a.M23 + b.M23, a.M24 + b.M24,
                          a.M31 + b.M31, a.M32 + b.M32, a.M33 + b.M33, a.M34 + b.M34, a.M41 + b.M41, a.M42 + b.M42, a.M43 + b.M43, a.M44 + b.M44);
        public static Matrix operator -(Matrix a, Matrix b)
            => new Matrix(a.M11 - b.M11, a.M12 - b.M12, a.M13 - b.M13, a.M14 - b.M14, a.M21 - b.M21, a.M22 - b.M22, a.M23 - b.M23, a.M24 - b.M24,
                          a.M31 - b.M31, a.M32 - b.M32, a.M33 - b.M33, a.M34 - b.M34, a.M41 - b.M41, a.M42 - b.M42, a.M43 - b.M43, a.M44 - b.M44);
        public static Matrix operator *(Matrix a, Matrix b)
        {
            Matrix r;
            r.M11 = a.M11 * b.M11 + a.M12 * b.M21 + a.M13 * b.M31 + a.M14 * b.M41;
            r.M12 = a.M11 * b.M12 + a.M12 * b.M22 + a.M13 * b.M32 + a.M14 * b.M42;
            r.M13 = a.M11 * b.M13 + a.M12 * b.M23 + a.M13 * b.M33 + a.M14 * b.M43;
            r.M14 = a.M11 * b.M14 + a.M12 * b.M24 + a.M13 * b.M34 + a.M14 * b.M44;
            r.M21 = a.M21 * b.M11 + a.M22 * b.M21 + a.M23 * b.M31 + a.M24 * b.M41;
            r.M22 = a.M21 * b.M12 + a.M22 * b.M22 + a.M23 * b.M32 + a.M24 * b.M42;
            r.M23 = a.M21 * b.M13 + a.M22 * b.M23 + a.M23 * b.M33 + a.M24 * b.M43;
            r.M24 = a.M21 * b.M14 + a.M22 * b.M24 + a.M23 * b.M34 + a.M24 * b.M44;
            r.M31 = a.M31 * b.M11 + a.M32 * b.M21 + a.M33 * b.M31 + a.M34 * b.M41;
            r.M32 = a.M31 * b.M12 + a.M32 * b.M22 + a.M33 * b.M32 + a.M34 * b.M42;
            r.M33 = a.M31 * b.M13 + a.M32 * b.M23 + a.M33 * b.M33 + a.M34 * b.M43;
            r.M34 = a.M31 * b.M14 + a.M32 * b.M24 + a.M33 * b.M34 + a.M34 * b.M44;
            r.M41 = a.M41 * b.M11 + a.M42 * b.M21 + a.M43 * b.M31 + a.M44 * b.M41;
            r.M42 = a.M41 * b.M12 + a.M42 * b.M22 + a.M43 * b.M32 + a.M44 * b.M42;
            r.M43 = a.M41 * b.M13 + a.M42 * b.M23 + a.M43 * b.M33 + a.M44 * b.M43;
            r.M44 = a.M41 * b.M14 + a.M42 * b.M24 + a.M43 * b.M34 + a.M44 * b.M44;
            return r;
        }
        public static Matrix operator *(Matrix m, float s)
            => new Matrix(m.M11 * s, m.M12 * s, m.M13 * s, m.M14 * s, m.M21 * s, m.M22 * s, m.M23 * s, m.M24 * s,
                          m.M31 * s, m.M32 * s, m.M33 * s, m.M34 * s, m.M41 * s, m.M42 * s, m.M43 * s, m.M44 * s);
        public static Matrix operator *(float s, Matrix m) => m * s;
        public static Matrix operator /(Matrix a, Matrix b)
            => new Matrix(a.M11 / b.M11, a.M12 / b.M12, a.M13 / b.M13, a.M14 / b.M14, a.M21 / b.M21, a.M22 / b.M22, a.M23 / b.M23, a.M24 / b.M24,
                          a.M31 / b.M31, a.M32 / b.M32, a.M33 / b.M33, a.M34 / b.M34, a.M41 / b.M41, a.M42 / b.M42, a.M43 / b.M43, a.M44 / b.M44);
        public static Matrix operator /(Matrix m, float d) => m * (1f / d);
    }
}
