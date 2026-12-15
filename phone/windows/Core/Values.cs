// Silverlight's value types: sizes, points, rectangles, margins, grid lengths, colours, matrices, durations, fonts.
using System;
using System.Globalization;

namespace System.Windows
{
    public partial struct Point : IFormattable
    {
        double x, y;
        public Point(double x, double y) : this() { this.x = x; this.y = y; }
        public double X { get => x; set => x = value; }
        public double Y { get => y; set => y = value; }
        public override string ToString() => ToString(null);
        public string ToString(IFormatProvider provider) => string.Format(provider ?? CultureInfo.InvariantCulture, "{0},{1}", x, y);
        string IFormattable.ToString(string format, IFormatProvider provider) => ToString(provider);
        public static bool operator ==(Point point1, Point point2) => point1.x == point2.x && point1.y == point2.y;
        public static bool operator !=(Point point1, Point point2) => !(point1 == point2);
        public override bool Equals(object o) => o is Point p && p == this;
        public bool Equals(Point value) => value == this;
        public override int GetHashCode() => x.GetHashCode() ^ y.GetHashCode();
    }

    public partial struct Size
    {
        double w, h;
        public Size(double width, double height) : this()
        {
            if (width < 0 || height < 0) throw new ArgumentException("a size is never negative");
            w = width; h = height;
        }
        public double Width { get => w; set { if (IsEmpty) throw new InvalidOperationException(); if (value < 0) throw new ArgumentException(); w = value; } }
        public double Height { get => h; set { if (IsEmpty) throw new InvalidOperationException(); if (value < 0) throw new ArgumentException(); h = value; } }
        public static Size Empty => new Size { w = double.NegativeInfinity, h = double.NegativeInfinity };
        public bool IsEmpty => w < 0;
        public static bool operator ==(Size size1, Size size2) => size1.w == size2.w && size1.h == size2.h;
        public static bool operator !=(Size size1, Size size2) => !(size1 == size2);
        public override bool Equals(object o) => o is Size s && s == this;
        public bool Equals(Size value) => value == this;
        public override int GetHashCode() => w.GetHashCode() ^ h.GetHashCode();
        public override string ToString() => IsEmpty ? "Empty" : string.Format(CultureInfo.InvariantCulture, "{0},{1}", w, h);
    }

    public partial struct Rect : IFormattable
    {
        double x, y, w, h;
        public Rect(double x, double y, double width, double height) : this()
        {
            if (width < 0 || height < 0) throw new ArgumentException("a rectangle's size is never negative");
            this.x = x; this.y = y; w = width; h = height;
        }
        public Rect(Point point1, Point point2) : this()
        {
            x = Math.Min(point1.X, point2.X); y = Math.Min(point1.Y, point2.Y);
            w = Math.Abs(point2.X - point1.X); h = Math.Abs(point2.Y - point1.Y);
        }
        public Rect(Point location, Size size) : this()
        {
            if (size.IsEmpty) { this = Empty; return; }
            x = location.X; y = location.Y; w = size.Width; h = size.Height;
        }
        public double X { get => x; set => x = value; }
        public double Y { get => y; set => y = value; }
        public double Width { get => w; set { if (value < 0) throw new ArgumentException(); w = value; } }
        public double Height { get => h; set { if (value < 0) throw new ArgumentException(); h = value; } }
        public double Left => x;
        public double Top => y;
        public double Right => IsEmpty ? double.NegativeInfinity : x + w;
        public double Bottom => IsEmpty ? double.NegativeInfinity : y + h;
        public static Rect Empty => new Rect { x = double.PositiveInfinity, y = double.PositiveInfinity, w = double.NegativeInfinity, h = double.NegativeInfinity };
        public bool IsEmpty => w < 0;
        public bool Contains(Point point) => !IsEmpty && point.X >= x && point.X <= x + w && point.Y >= y && point.Y <= y + h;
        public void Intersect(Rect rect)
        {
            if (IsEmpty || rect.IsEmpty) { this = Empty; return; }
            double l = Math.Max(x, rect.x), t = Math.Max(y, rect.y), r = Math.Min(Right, rect.Right), b = Math.Min(Bottom, rect.Bottom);
            if (r < l || b < t) { this = Empty; return; }
            x = l; y = t; w = r - l; h = b - t;
        }
        public void Union(Rect rect)
        {
            if (IsEmpty) { this = rect; return; }
            if (rect.IsEmpty) return;
            double l = Math.Min(x, rect.x), t = Math.Min(y, rect.y), r = Math.Max(Right, rect.Right), b = Math.Max(Bottom, rect.Bottom);
            x = l; y = t; w = r - l; h = b - t;
        }
        public void Union(Point point) => Union(new Rect(point, point));
        public override string ToString() => ToString(null);
        public string ToString(IFormatProvider provider) => IsEmpty ? "Empty" : string.Format(provider ?? CultureInfo.InvariantCulture, "{0},{1},{2},{3}", x, y, w, h);
        string IFormattable.ToString(string format, IFormatProvider provider) => ToString(provider);
        public bool Equals(Rect value) => value == this;
        public static bool operator ==(Rect rect1, Rect rect2) => rect1.x == rect2.x && rect1.y == rect2.y && rect1.w == rect2.w && rect1.h == rect2.h;
        public static bool operator !=(Rect rect1, Rect rect2) => !(rect1 == rect2);
        public override bool Equals(object o) => o is Rect r && r == this;
        public override int GetHashCode() => x.GetHashCode() ^ y.GetHashCode() ^ w.GetHashCode() ^ h.GetHashCode();
    }

    public partial struct Thickness
    {
        double l, t, r, b;
        public Thickness(double uniformLength) : this() { l = t = r = b = uniformLength; }
        public Thickness(double left, double top, double right, double bottom) : this() { l = left; t = top; r = right; b = bottom; }
        public double Left { get => l; set => l = value; }
        public double Top { get => t; set => t = value; }
        public double Right { get => r; set => r = value; }
        public double Bottom { get => b; set => b = value; }
        public override string ToString() => string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3}", l, t, r, b);
        public override bool Equals(object obj) => obj is Thickness o && o == this;
        public bool Equals(Thickness thickness) => thickness == this;
        public override int GetHashCode() => l.GetHashCode() ^ t.GetHashCode() ^ r.GetHashCode() ^ b.GetHashCode();
        public static bool operator ==(Thickness t1, Thickness t2) => t1.l == t2.l && t1.t == t2.t && t1.r == t2.r && t1.b == t2.b;
        public static bool operator !=(Thickness t1, Thickness t2) => !(t1 == t2);
    }

    public partial struct CornerRadius
    {
        double tl, tr, br, bl;
        public CornerRadius(double uniformRadius) : this() { tl = tr = br = bl = uniformRadius; }
        public CornerRadius(double topLeft, double topRight, double bottomRight, double bottomLeft) : this() { tl = topLeft; tr = topRight; br = bottomRight; bl = bottomLeft; }
        public double TopLeft { get => tl; set => tl = value; }
        public double TopRight { get => tr; set => tr = value; }
        public double BottomRight { get => br; set => br = value; }
        public double BottomLeft { get => bl; set => bl = value; }
        public override string ToString() => string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3}", tl, tr, br, bl);
        public override bool Equals(object obj) => obj is CornerRadius o && o == this;
        public bool Equals(CornerRadius cornerRadius) => cornerRadius == this;
        public override int GetHashCode() => tl.GetHashCode() ^ tr.GetHashCode() ^ br.GetHashCode() ^ bl.GetHashCode();
        public static bool operator ==(CornerRadius cr1, CornerRadius cr2) => cr1.tl == cr2.tl && cr1.tr == cr2.tr && cr1.br == cr2.br && cr1.bl == cr2.bl;
        public static bool operator !=(CornerRadius cr1, CornerRadius cr2) => !(cr1 == cr2);
    }

    public partial struct GridLength
    {
        double v; GridUnitType type;
        public GridLength(double pixels) : this(pixels, GridUnitType.Pixel) { }
        public GridLength(double value, GridUnitType type) : this() { v = type == GridUnitType.Auto ? 1 : value; this.type = type; }
        public bool IsAbsolute => type == GridUnitType.Pixel;
        public bool IsAuto => type == GridUnitType.Auto;
        public bool IsStar => type == GridUnitType.Star;
        public double Value => v;
        public GridUnitType GridUnitType => type;
        public static GridLength Auto => new GridLength(1, GridUnitType.Auto);
        public static bool operator ==(GridLength gl1, GridLength gl2) => gl1.type == gl2.type && gl1.v == gl2.v;
        public static bool operator !=(GridLength gl1, GridLength gl2) => !(gl1 == gl2);
        public override bool Equals(object oCompare) => oCompare is GridLength g && g == this;
        public bool Equals(GridLength gridLength) => gridLength == this;
        public override int GetHashCode() => v.GetHashCode() ^ (int)type;
        public override string ToString() => type == GridUnitType.Auto ? "Auto" : type == GridUnitType.Star ? (v == 1 ? "*" : v.ToString(CultureInfo.InvariantCulture) + "*") : v.ToString(CultureInfo.InvariantCulture);
    }

    public partial struct Duration
    {
        TimeSpan span; int kind;   // 0 a time span, 1 automatic, 2 forever
        public Duration(TimeSpan timeSpan) : this() { span = timeSpan; }
        public bool HasTimeSpan => kind == 0;
        public static Duration Automatic => new Duration { kind = 1 };
        public static Duration Forever => new Duration { kind = 2 };
        public TimeSpan TimeSpan => kind == 0 ? span : throw new InvalidOperationException("the duration has no time span");
        public static implicit operator Duration(TimeSpan timeSpan) => new Duration(timeSpan);
        public static Duration operator +(Duration t1, Duration t2) => t1.kind == 0 && t2.kind == 0 ? new Duration(t1.span + t2.span) : t1.kind == 1 || t2.kind == 1 ? Automatic : Forever;
        public static Duration operator -(Duration t1, Duration t2) => t1.kind == 0 && t2.kind == 0 ? new Duration(t1.span - t2.span) : t1.kind == 2 && t2.kind == 0 ? Forever : Automatic;
        public static bool operator ==(Duration t1, Duration t2) => t1.kind == t2.kind && (t1.kind != 0 || t1.span == t2.span);
        public static bool operator !=(Duration t1, Duration t2) => !(t1 == t2);
        public static bool operator >(Duration t1, Duration t2) => Compare(t1, t2) > 0;
        public static bool operator >=(Duration t1, Duration t2) => Compare(t1, t2) >= 0;
        public static bool operator <(Duration t1, Duration t2) => Compare(t1, t2) < 0;
        public static bool operator <=(Duration t1, Duration t2) => Compare(t1, t2) <= 0;
        public static int Compare(Duration t1, Duration t2)
            => t1.kind == 0 && t2.kind == 0 ? t1.span.CompareTo(t2.span) : t1.kind == t2.kind ? 0 : t1.kind == 2 ? 1 : t2.kind == 2 ? -1 : t1.kind == 1 ? -1 : 1;
        public static Duration Plus(Duration duration) => duration;
        public static Duration operator +(Duration duration) => duration;
        public Duration Add(Duration duration) => this + duration;
        public override bool Equals(object value) => value is Duration d && d == this;
        public bool Equals(Duration duration) => duration == this;
        public static bool Equals(Duration t1, Duration t2) => t1 == t2;
        public override int GetHashCode() => kind == 0 ? span.GetHashCode() : kind;
        public Duration Subtract(Duration duration) => this - duration;
        public override string ToString() => kind == 0 ? span.ToString() : kind == 1 ? "Automatic" : "Forever";
    }

    public partial struct FontWeight
    {
        internal int Weight;
        internal FontWeight(int w) { Weight = w; }
        public static bool operator ==(FontWeight left, FontWeight right) => left.Value == right.Value;
        public static bool operator !=(FontWeight left, FontWeight right) => !(left == right);
        internal int Value => Weight == 0 ? 400 : Weight;
        public override bool Equals(object obj) => obj is FontWeight w && w == this;
        public override int GetHashCode() => Value;
        public override string ToString() => Value switch
        {
            100 => "Thin", 200 => "ExtraLight", 300 => "Light", 400 => "Normal", 500 => "Medium", 600 => "SemiBold",
            700 => "Bold", 800 => "ExtraBold", 900 => "Black", 950 => "ExtraBlack", _ => Value.ToString(CultureInfo.InvariantCulture),
        };
    }
    public static partial class FontWeights
    {
        public static FontWeight Thin => new FontWeight(100);
        public static FontWeight ExtraLight => new FontWeight(200);
        public static FontWeight Light => new FontWeight(300);
        public static FontWeight Normal => new FontWeight(400);
        public static FontWeight Medium => new FontWeight(500);
        public static FontWeight SemiBold => new FontWeight(600);
        public static FontWeight Bold => new FontWeight(700);
        public static FontWeight ExtraBold => new FontWeight(800);
        public static FontWeight Black => new FontWeight(900);
        public static FontWeight ExtraBlack => new FontWeight(950);
    }

    public partial struct FontStretch
    {
        internal int Stretch;
        internal FontStretch(int s) { Stretch = s; }
        internal int Value => Stretch == 0 ? 5 : Stretch;
        public static bool operator ==(FontStretch left, FontStretch right) => left.Value == right.Value;
        public static bool operator !=(FontStretch left, FontStretch right) => !(left == right);
        public override bool Equals(object obj) => obj is FontStretch s && s == this;
        public override int GetHashCode() => Value;
        public override string ToString() => new[] { "", "UltraCondensed", "ExtraCondensed", "Condensed", "SemiCondensed", "Normal", "SemiExpanded", "Expanded", "ExtraExpanded", "UltraExpanded" }[Math.Clamp(Value, 1, 9)];
    }
    public static partial class FontStretches
    {
        public static FontStretch UltraCondensed => new FontStretch(1);
        public static FontStretch ExtraCondensed => new FontStretch(2);
        public static FontStretch Condensed => new FontStretch(3);
        public static FontStretch SemiCondensed => new FontStretch(4);
        public static FontStretch Normal => new FontStretch(5);
        public static FontStretch SemiExpanded => new FontStretch(6);
        public static FontStretch Expanded => new FontStretch(7);
        public static FontStretch ExtraExpanded => new FontStretch(8);
        public static FontStretch UltraExpanded => new FontStretch(9);
    }

    public partial struct FontStyle
    {
        internal bool Italic;
        internal FontStyle(bool italic) { Italic = italic; }
        public static bool operator ==(FontStyle left, FontStyle right) => left.Italic == right.Italic;
        public static bool operator !=(FontStyle left, FontStyle right) => !(left == right);
        public override bool Equals(object obj) => obj is FontStyle s && s == this;
        public override int GetHashCode() => Italic ? 1 : 0;
        public override string ToString() => Italic ? "Italic" : "Normal";
    }
    public static partial class FontStyles
    {
        public static FontStyle Normal => new FontStyle(false);
        public static FontStyle Italic => new FontStyle(true);
    }
}

namespace System.Windows.Media
{
    public partial struct Color : IFormattable
    {
        byte a, r, g, b;
        public byte A { get => a; set => a = value; }
        public byte R { get => r; set => r = value; }
        public byte G { get => g; set => g = value; }
        public byte B { get => b; set => b = value; }
        public static Color FromArgb(byte a, byte r, byte g, byte b) => new Color { a = a, r = r, g = g, b = b };
        public override string ToString() => ToString(null);
        public string ToString(IFormatProvider provider) => "#" + a.ToString("X2") + r.ToString("X2") + g.ToString("X2") + b.ToString("X2");
        string IFormattable.ToString(string format, IFormatProvider provider) => ToString(provider);
        public override int GetHashCode() => (a << 24) | (r << 16) | (g << 8) | b;
        public override bool Equals(object o) => o is Color c && c == this;
        public bool Equals(Color color) => color == this;
        public static bool operator ==(Color color1, Color color2) => color1.a == color2.a && color1.r == color2.r && color1.g == color2.g && color1.b == color2.b;
        public static bool operator !=(Color color1, Color color2) => !(color1 == color2);
        /* as a premultiplied 0xAARRGGBB, the way the renderer and WriteableBitmap keep pixels */
        internal uint Premultiplied(double opacity)
        {
            double al = a / 255.0 * Math.Clamp(opacity, 0, 1);
            return ((uint)(al * 255 + 0.5) << 24) | ((uint)(r * al + 0.5) << 16) | ((uint)(g * al + 0.5) << 8) | (uint)(b * al + 0.5);
        }
    }

    public sealed partial class Colors
    {
        internal Colors() { }
        static Color C(uint v) => Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
        public static Color Black => C(0xFF000000);
        public static Color Blue => C(0xFF0000FF);
        public static Color Brown => C(0xFFA52A2A);
        public static Color Cyan => C(0xFF00FFFF);
        public static Color DarkGray => C(0xFFA9A9A9);
        public static Color Gray => C(0xFF808080);
        public static Color Green => C(0xFF008000);
        public static Color LightGray => C(0xFFD3D3D3);
        public static Color Magenta => C(0xFFFF00FF);
        public static Color Orange => C(0xFFFFA500);
        public static Color Purple => C(0xFF800080);
        public static Color Red => C(0xFFFF0000);
        public static Color Transparent => C(0x00FFFFFF);
        public static Color White => C(0xFFFFFFFF);
        public static Color Yellow => C(0xFFFFFF00);
    }

    public partial struct Matrix : IFormattable
    {
        double m11, m12, m21, m22, dx, dy;
        bool set;   // a default Matrix is the identity
        public Matrix(double m11, double m12, double m21, double m22, double offsetX, double offsetY) : this()
        { this.m11 = m11; this.m12 = m12; this.m21 = m21; this.m22 = m22; dx = offsetX; dy = offsetY; set = true; }
        void Init() { if (!set) { m11 = 1; m22 = 1; set = true; } }
        public double M11 { get => set ? m11 : 1; set { Init(); m11 = value; } }
        public double M12 { get => m12; set { Init(); m12 = value; } }
        public double M21 { get => m21; set { Init(); m21 = value; } }
        public double M22 { get => set ? m22 : 1; set { Init(); m22 = value; } }
        public double OffsetX { get => dx; set { Init(); dx = value; } }
        public double OffsetY { get => dy; set { Init(); dy = value; } }
        public static Matrix Identity => new Matrix(1, 0, 0, 1, 0, 0);
        public bool IsIdentity => M11 == 1 && M12 == 0 && M21 == 0 && M22 == 1 && OffsetX == 0 && OffsetY == 0;
        public Point Transform(Point point) => new Point(point.X * M11 + point.Y * M21 + OffsetX, point.X * M12 + point.Y * M22 + OffsetY);
        /* this, then m */
        internal Matrix Then(Matrix m) => new Matrix(
            M11 * m.M11 + M12 * m.M21, M11 * m.M12 + M12 * m.M22,
            M21 * m.M11 + M22 * m.M21, M21 * m.M12 + M22 * m.M22,
            OffsetX * m.M11 + OffsetY * m.M21 + m.OffsetX, OffsetX * m.M12 + OffsetY * m.M22 + m.OffsetY);
        internal bool TryInvert(out Matrix inv)
        {
            double det = M11 * M22 - M12 * M21;
            if (Math.Abs(det) < 1e-12) { inv = Identity; return false; }
            inv = new Matrix(M22 / det, -M12 / det, -M21 / det, M11 / det, (M21 * OffsetY - M22 * OffsetX) / det, (M12 * OffsetX - M11 * OffsetY) / det);
            return true;
        }
        internal static Matrix Translation(double x, double y) => new Matrix(1, 0, 0, 1, x, y);
        public override string ToString() => ToString(null);
        public string ToString(IFormatProvider provider) => IsIdentity ? "Identity" : string.Format(provider ?? CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4},{5}", M11, M12, M21, M22, OffsetX, OffsetY);
        string IFormattable.ToString(string format, IFormatProvider provider) => ToString(provider);
        public override int GetHashCode() => M11.GetHashCode() ^ M12.GetHashCode() ^ M21.GetHashCode() ^ M22.GetHashCode() ^ OffsetX.GetHashCode() ^ OffsetY.GetHashCode();
        public override bool Equals(object o) => o is Matrix m && m == this;
        public bool Equals(Matrix value) => value == this;
        public static bool operator ==(Matrix matrix1, Matrix matrix2)
            => matrix1.M11 == matrix2.M11 && matrix1.M12 == matrix2.M12 && matrix1.M21 == matrix2.M21 && matrix1.M22 == matrix2.M22 && matrix1.OffsetX == matrix2.OffsetX && matrix1.OffsetY == matrix2.OffsetY;
        public static bool operator !=(Matrix matrix1, Matrix matrix2) => !(matrix1 == matrix2);
    }

    public partial class FontFamily
    {
        readonly string source;
        public FontFamily(string familyName) { source = familyName; }
        public string Source => source;
        public override string ToString() => source;
        public override int GetHashCode() => source?.GetHashCode() ?? 0;
        public override bool Equals(object o) => o is FontFamily f && f.source == source;
    }
}
