// generated from phone/tools/Color.cs.in by phone/tools/gencolors.py: edit those, not this
using System;
using System.Globalization;
using Microsoft.Xna.Framework.Graphics.PackedVector;

namespace Microsoft.Xna.Framework
{
    /* packed as on the GPU (R8G8B8A8): R in the low byte */
    [Serializable]
    public partial struct Color : IPackedVector<uint>, IPackedVector, IEquatable<Color>
    {
        uint packed;

        internal Color(uint packedValue) { packed = packedValue; }
        static byte Byte(int v) => (byte)(v < 0 ? 0 : v > 255 ? 255 : v);
        static byte Byte(float v) => (byte)(float.IsNaN(v) ? 0 : v <= 0f ? 0 : v >= 1f ? 255 : (int)(v * 255f + 0.5f));
        public Color(int r, int g, int b) : this(r, g, b, 255) { }
        public Color(int r, int g, int b, int a) { packed = Byte(r) | ((uint)Byte(g) << 8) | ((uint)Byte(b) << 16) | ((uint)Byte(a) << 24); }
        public Color(float r, float g, float b) : this(r, g, b, 1f) { }
        public Color(float r, float g, float b, float a) { packed = Byte(r) | ((uint)Byte(g) << 8) | ((uint)Byte(b) << 16) | ((uint)Byte(a) << 24); }
        public Color(Vector3 vector) : this(vector.X, vector.Y, vector.Z, 1f) { }
        public Color(Vector4 vector) : this(vector.X, vector.Y, vector.Z, vector.W) { }

        public byte R { get => (byte)packed; set => packed = (packed & 0xffffff00u) | value; }
        public byte G { get => (byte)(packed >> 8); set => packed = (packed & 0xffff00ffu) | ((uint)value << 8); }
        public byte B { get => (byte)(packed >> 16); set => packed = (packed & 0xff00ffffu) | ((uint)value << 16); }
        public byte A { get => (byte)(packed >> 24); set => packed = (packed & 0x00ffffffu) | ((uint)value << 24); }
        public uint PackedValue { get => packed; set => packed = value; }

        public static Color FromNonPremultiplied(Vector4 vector) => new Color(vector.X * vector.W, vector.Y * vector.W, vector.Z * vector.W, vector.W);
        public static Color FromNonPremultiplied(int r, int g, int b, int a) => new Color(r * a / 255, g * a / 255, b * a / 255, a);
        public Vector3 ToVector3() => new Vector3(R / 255f, G / 255f, B / 255f);
        public Vector4 ToVector4() => new Vector4(R / 255f, G / 255f, B / 255f, A / 255f);
        void IPackedVector.PackFromVector4(Vector4 vector) { this = new Color(vector); }
        public static Color Lerp(Color value1, Color value2, float amount)
            => new Color((int)MathHelper.Lerp(value1.R, value2.R, amount), (int)MathHelper.Lerp(value1.G, value2.G, amount),
                         (int)MathHelper.Lerp(value1.B, value2.B, amount), (int)MathHelper.Lerp(value1.A, value2.A, amount));
        public static Color Multiply(Color value, float scale)
            => new Color((int)(value.R * scale), (int)(value.G * scale), (int)(value.B * scale), (int)(value.A * scale));
        public static Color operator *(Color value, float scale) => Multiply(value, scale);
        public override string ToString()
        {
            var c = CultureInfo.CurrentCulture;
            return "{R:" + R.ToString(c) + " G:" + G.ToString(c) + " B:" + B.ToString(c) + " A:" + A.ToString(c) + "}";
        }
        public override int GetHashCode() => packed.GetHashCode();
        public override bool Equals(object obj) => obj is Color c && Equals(c);
        public bool Equals(Color other) => packed == other.packed;
        public static bool operator ==(Color a, Color b) => a.packed == b.packed;
        public static bool operator !=(Color a, Color b) => a.packed != b.packed;

        public static Color Transparent => new Color(0u);
        public static Color AliceBlue => new Color(0xFFFFF8F0u);
        public static Color AntiqueWhite => new Color(0xFFD7EBFAu);
        public static Color Aqua => new Color(0xFFFFFF00u);
        public static Color Aquamarine => new Color(0xFFD4FF7Fu);
        public static Color Azure => new Color(0xFFFFFFF0u);
        public static Color Beige => new Color(0xFFDCF5F5u);
        public static Color Bisque => new Color(0xFFC4E4FFu);
        public static Color Black => new Color(0xFF000000u);
        public static Color BlanchedAlmond => new Color(0xFFCDEBFFu);
        public static Color Blue => new Color(0xFFFF0000u);
        public static Color BlueViolet => new Color(0xFFE22B8Au);
        public static Color Brown => new Color(0xFF2A2AA5u);
        public static Color BurlyWood => new Color(0xFF87B8DEu);
        public static Color CadetBlue => new Color(0xFFA09E5Fu);
        public static Color Chartreuse => new Color(0xFF00FF7Fu);
        public static Color Chocolate => new Color(0xFF1E69D2u);
        public static Color Coral => new Color(0xFF507FFFu);
        public static Color CornflowerBlue => new Color(0xFFED9564u);
        public static Color Cornsilk => new Color(0xFFDCF8FFu);
        public static Color Crimson => new Color(0xFF3C14DCu);
        public static Color Cyan => new Color(0xFFFFFF00u);
        public static Color DarkBlue => new Color(0xFF8B0000u);
        public static Color DarkCyan => new Color(0xFF8B8B00u);
        public static Color DarkGoldenrod => new Color(0xFF0B86B8u);
        public static Color DarkGray => new Color(0xFFA9A9A9u);
        public static Color DarkGreen => new Color(0xFF006400u);
        public static Color DarkKhaki => new Color(0xFF6BB7BDu);
        public static Color DarkMagenta => new Color(0xFF8B008Bu);
        public static Color DarkOliveGreen => new Color(0xFF2F6B55u);
        public static Color DarkOrange => new Color(0xFF008CFFu);
        public static Color DarkOrchid => new Color(0xFFCC3299u);
        public static Color DarkRed => new Color(0xFF00008Bu);
        public static Color DarkSalmon => new Color(0xFF7A96E9u);
        public static Color DarkSeaGreen => new Color(0xFF8BBC8Fu);
        public static Color DarkSlateBlue => new Color(0xFF8B3D48u);
        public static Color DarkSlateGray => new Color(0xFF4F4F2Fu);
        public static Color DarkTurquoise => new Color(0xFFD1CE00u);
        public static Color DarkViolet => new Color(0xFFD30094u);
        public static Color DeepPink => new Color(0xFF9314FFu);
        public static Color DeepSkyBlue => new Color(0xFFFFBF00u);
        public static Color DimGray => new Color(0xFF696969u);
        public static Color DodgerBlue => new Color(0xFFFF901Eu);
        public static Color Firebrick => new Color(0xFF2222B2u);
        public static Color FloralWhite => new Color(0xFFF0FAFFu);
        public static Color ForestGreen => new Color(0xFF228B22u);
        public static Color Fuchsia => new Color(0xFFFF00FFu);
        public static Color Gainsboro => new Color(0xFFDCDCDCu);
        public static Color GhostWhite => new Color(0xFFFFF8F8u);
        public static Color Gold => new Color(0xFF00D7FFu);
        public static Color Goldenrod => new Color(0xFF20A5DAu);
        public static Color Gray => new Color(0xFF808080u);
        public static Color Green => new Color(0xFF008000u);
        public static Color GreenYellow => new Color(0xFF2FFFADu);
        public static Color Honeydew => new Color(0xFFF0FFF0u);
        public static Color HotPink => new Color(0xFFB469FFu);
        public static Color IndianRed => new Color(0xFF5C5CCDu);
        public static Color Indigo => new Color(0xFF82004Bu);
        public static Color Ivory => new Color(0xFFF0FFFFu);
        public static Color Khaki => new Color(0xFF8CE6F0u);
        public static Color Lavender => new Color(0xFFFAE6E6u);
        public static Color LavenderBlush => new Color(0xFFF5F0FFu);
        public static Color LawnGreen => new Color(0xFF00FC7Cu);
        public static Color LemonChiffon => new Color(0xFFCDFAFFu);
        public static Color LightBlue => new Color(0xFFE6D8ADu);
        public static Color LightCoral => new Color(0xFF8080F0u);
        public static Color LightCyan => new Color(0xFFFFFFE0u);
        public static Color LightGoldenrodYellow => new Color(0xFFD2FAFAu);
        public static Color LightGreen => new Color(0xFF90EE90u);
        public static Color LightGray => new Color(0xFFD3D3D3u);
        public static Color LightPink => new Color(0xFFC1B6FFu);
        public static Color LightSalmon => new Color(0xFF7AA0FFu);
        public static Color LightSeaGreen => new Color(0xFFAAB220u);
        public static Color LightSkyBlue => new Color(0xFFFACE87u);
        public static Color LightSlateGray => new Color(0xFF998877u);
        public static Color LightSteelBlue => new Color(0xFFDEC4B0u);
        public static Color LightYellow => new Color(0xFFE0FFFFu);
        public static Color Lime => new Color(0xFF00FF00u);
        public static Color LimeGreen => new Color(0xFF32CD32u);
        public static Color Linen => new Color(0xFFE6F0FAu);
        public static Color Magenta => new Color(0xFFFF00FFu);
        public static Color Maroon => new Color(0xFF000080u);
        public static Color MediumAquamarine => new Color(0xFFAACD66u);
        public static Color MediumBlue => new Color(0xFFCD0000u);
        public static Color MediumOrchid => new Color(0xFFD355BAu);
        public static Color MediumPurple => new Color(0xFFDB7093u);
        public static Color MediumSeaGreen => new Color(0xFF71B33Cu);
        public static Color MediumSlateBlue => new Color(0xFFEE687Bu);
        public static Color MediumSpringGreen => new Color(0xFF9AFA00u);
        public static Color MediumTurquoise => new Color(0xFFCCD148u);
        public static Color MediumVioletRed => new Color(0xFF8515C7u);
        public static Color MidnightBlue => new Color(0xFF701919u);
        public static Color MintCream => new Color(0xFFFAFFF5u);
        public static Color MistyRose => new Color(0xFFE1E4FFu);
        public static Color Moccasin => new Color(0xFFB5E4FFu);
        public static Color NavajoWhite => new Color(0xFFADDEFFu);
        public static Color Navy => new Color(0xFF800000u);
        public static Color OldLace => new Color(0xFFE6F5FDu);
        public static Color Olive => new Color(0xFF008080u);
        public static Color OliveDrab => new Color(0xFF238E6Bu);
        public static Color Orange => new Color(0xFF00A5FFu);
        public static Color OrangeRed => new Color(0xFF0045FFu);
        public static Color Orchid => new Color(0xFFD670DAu);
        public static Color PaleGoldenrod => new Color(0xFFAAE8EEu);
        public static Color PaleGreen => new Color(0xFF98FB98u);
        public static Color PaleTurquoise => new Color(0xFFEEEEAFu);
        public static Color PaleVioletRed => new Color(0xFF9370DBu);
        public static Color PapayaWhip => new Color(0xFFD5EFFFu);
        public static Color PeachPuff => new Color(0xFFB9DAFFu);
        public static Color Peru => new Color(0xFF3F85CDu);
        public static Color Pink => new Color(0xFFCBC0FFu);
        public static Color Plum => new Color(0xFFDDA0DDu);
        public static Color PowderBlue => new Color(0xFFE6E0B0u);
        public static Color Purple => new Color(0xFF800080u);
        public static Color Red => new Color(0xFF0000FFu);
        public static Color RosyBrown => new Color(0xFF8F8FBCu);
        public static Color RoyalBlue => new Color(0xFFE16941u);
        public static Color SaddleBrown => new Color(0xFF13458Bu);
        public static Color Salmon => new Color(0xFF7280FAu);
        public static Color SandyBrown => new Color(0xFF60A4F4u);
        public static Color SeaGreen => new Color(0xFF578B2Eu);
        public static Color SeaShell => new Color(0xFFEEF5FFu);
        public static Color Sienna => new Color(0xFF2D52A0u);
        public static Color Silver => new Color(0xFFC0C0C0u);
        public static Color SkyBlue => new Color(0xFFEBCE87u);
        public static Color SlateBlue => new Color(0xFFCD5A6Au);
        public static Color SlateGray => new Color(0xFF908070u);
        public static Color Snow => new Color(0xFFFAFAFFu);
        public static Color SpringGreen => new Color(0xFF7FFF00u);
        public static Color SteelBlue => new Color(0xFFB48246u);
        public static Color Tan => new Color(0xFF8CB4D2u);
        public static Color Teal => new Color(0xFF808000u);
        public static Color Thistle => new Color(0xFFD8BFD8u);
        public static Color Tomato => new Color(0xFF4763FFu);
        public static Color Turquoise => new Color(0xFFD0E040u);
        public static Color Violet => new Color(0xFFEE82EEu);
        public static Color Wheat => new Color(0xFFB3DEF5u);
        public static Color White => new Color(0xFFFFFFFFu);
        public static Color WhiteSmoke => new Color(0xFFF5F5F5u);
        public static Color Yellow => new Color(0xFF00FFFFu);
        public static Color YellowGreen => new Color(0xFF32CD9Au);
    }
}
