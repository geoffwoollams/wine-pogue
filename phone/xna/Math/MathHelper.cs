using System;

namespace Microsoft.Xna.Framework
{
    public static partial class MathHelper
    {
        public const float E = (float)Math.E;
        public const float Log2E = 1.442695f;
        public const float Log10E = 0.4342945f;
        public const float Pi = (float)Math.PI;
        public const float TwoPi = (float)(Math.PI * 2);
        public const float PiOver2 = (float)(Math.PI / 2);
        public const float PiOver4 = (float)(Math.PI / 4);

        public static float ToRadians(float degrees) => degrees * (Pi / 180f);
        public static float ToDegrees(float radians) => radians * (180f / Pi);
        public static float Distance(float value1, float value2) => Math.Abs(value1 - value2);
        public static float Min(float value1, float value2) => Math.Min(value1, value2);
        public static float Max(float value1, float value2) => Math.Max(value1, value2);
        public static float Clamp(float value, float min, float max) => value > max ? max : value < min ? min : value;
        public static float Lerp(float value1, float value2, float amount) => value1 + (value2 - value1) * amount;
        public static float Barycentric(float value1, float value2, float value3, float amount1, float amount2)
            => value1 + (value2 - value1) * amount1 + (value3 - value1) * amount2;
        public static float SmoothStep(float value1, float value2, float amount)
        {
            float t = Clamp(amount, 0f, 1f);
            return Hermite(value1, 0f, value2, 0f, t);
        }
        public static float CatmullRom(float value1, float value2, float value3, float value4, float amount)
        {
            float t2 = amount * amount, t3 = t2 * amount;
            return 0.5f * (2f * value2 + (value3 - value1) * amount + (2f * value1 - 5f * value2 + 4f * value3 - value4) * t2
                           + (3f * value2 - value1 - 3f * value3 + value4) * t3);
        }
        public static float Hermite(float value1, float tangent1, float value2, float tangent2, float amount)
        {
            float s = amount, s2 = s * s, s3 = s2 * s;
            if (amount == 0f) return value1;
            if (amount == 1f) return value2;
            return (2f * s3 - 3f * s2 + 1f) * value1 + (-2f * s3 + 3f * s2) * value2 + (s3 - 2f * s2 + s) * tangent1 + (s3 - s2) * tangent2;
        }
        public static float WrapAngle(float angle)
        {
            angle = (float)Math.IEEERemainder(angle, Math.PI * 2);
            if (angle <= -Pi) angle += TwoPi;
            else if (angle > Pi) angle -= TwoPi;
            return angle;
        }
    }
}
