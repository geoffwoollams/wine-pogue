using System;
using System.Globalization;

namespace Microsoft.Xna.Framework
{
    [Serializable]
    public partial struct Point : IEquatable<Point>
    {
        public int X;
        public int Y;
        public static Point Zero => default;
        public Point(int x, int y) { X = x; Y = y; }
        public bool Equals(Point other) => X == other.X && Y == other.Y;
        public override bool Equals(object obj) => obj is Point p && Equals(p);
        public override int GetHashCode() => X.GetHashCode() + Y.GetHashCode();
        public override string ToString() => "{X:" + X.ToString(CultureInfo.CurrentCulture) + " Y:" + Y.ToString(CultureInfo.CurrentCulture) + "}";
        public static bool operator ==(Point a, Point b) => a.Equals(b);
        public static bool operator !=(Point a, Point b) => !a.Equals(b);
    }
}
