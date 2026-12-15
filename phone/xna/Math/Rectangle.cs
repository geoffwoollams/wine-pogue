using System;
using System.Globalization;

namespace Microsoft.Xna.Framework
{
    [Serializable]
    public partial struct Rectangle : IEquatable<Rectangle>
    {
        public int X;
        public int Y;
        public int Width;
        public int Height;

        public Rectangle(int x, int y, int width, int height) { X = x; Y = y; Width = width; Height = height; }
        public int Left => X;
        public int Right => X + Width;
        public int Top => Y;
        public int Bottom => Y + Height;
        public Point Location { get => new Point(X, Y); set { X = value.X; Y = value.Y; } }
        public Point Center => new Point(X + Width / 2, Y + Height / 2);
        public static Rectangle Empty => default;
        public bool IsEmpty => Width == 0 && Height == 0 && X == 0 && Y == 0;

        public void Offset(Point amount) { X += amount.X; Y += amount.Y; }
        public void Offset(int offsetX, int offsetY) { X += offsetX; Y += offsetY; }
        public void Inflate(int horizontalAmount, int verticalAmount)
        {
            X -= horizontalAmount; Y -= verticalAmount; Width += horizontalAmount * 2; Height += verticalAmount * 2;
        }
        public bool Contains(int x, int y) => X <= x && x < X + Width && Y <= y && y < Y + Height;
        public bool Contains(Point value) => Contains(value.X, value.Y);
        public void Contains(ref Point value, out bool result) { result = Contains(value.X, value.Y); }
        public bool Contains(Rectangle value) => X <= value.X && value.X + value.Width <= X + Width && Y <= value.Y && value.Y + value.Height <= Y + Height;
        public void Contains(ref Rectangle value, out bool result) { result = Contains(value); }
        public bool Intersects(Rectangle value) => value.X < X + Width && X < value.X + value.Width && value.Y < Y + Height && Y < value.Y + value.Height;
        public void Intersects(ref Rectangle value, out bool result) { result = Intersects(value); }
        public static Rectangle Intersect(Rectangle value1, Rectangle value2)
        {
            int l = Math.Max(value1.X, value2.X), t = Math.Max(value1.Y, value2.Y);
            int r = Math.Min(value1.X + value1.Width, value2.X + value2.Width), b = Math.Min(value1.Y + value1.Height, value2.Y + value2.Height);
            return r > l && b > t ? new Rectangle(l, t, r - l, b - t) : Empty;
        }
        public static void Intersect(ref Rectangle value1, ref Rectangle value2, out Rectangle result) { result = Intersect(value1, value2); }
        public static Rectangle Union(Rectangle value1, Rectangle value2)
        {
            int l = Math.Min(value1.X, value2.X), t = Math.Min(value1.Y, value2.Y);
            return new Rectangle(l, t, Math.Max(value1.Right, value2.Right) - l, Math.Max(value1.Bottom, value2.Bottom) - t);
        }
        public static void Union(ref Rectangle value1, ref Rectangle value2, out Rectangle result) { result = Union(value1, value2); }
        public bool Equals(Rectangle other) => X == other.X && Y == other.Y && Width == other.Width && Height == other.Height;
        public override bool Equals(object obj) => obj is Rectangle r && Equals(r);
        public override int GetHashCode() => X.GetHashCode() + Y.GetHashCode() + Width.GetHashCode() + Height.GetHashCode();
        public override string ToString()
        {
            var c = CultureInfo.CurrentCulture;
            return "{X:" + X.ToString(c) + " Y:" + Y.ToString(c) + " Width:" + Width.ToString(c) + " Height:" + Height.ToString(c) + "}";
        }
        public static bool operator ==(Rectangle a, Rectangle b) => a.Equals(b);
        public static bool operator !=(Rectangle a, Rectangle b) => !a.Equals(b);
    }
}
