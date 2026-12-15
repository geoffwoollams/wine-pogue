// XNA's bounding volumes, planes and rays: boxes, spheres, frustums, what they contain and where they meet.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Microsoft.Xna.Framework
{
    public partial struct BoundingBox : IEquatable<BoundingBox>
    {
        public const int CornerCount = 8;
        public Vector3 Min;
        public Vector3 Max;

        public BoundingBox(Vector3 min, Vector3 max) { Min = min; Max = max; }

        public Vector3[] GetCorners() { var c = new Vector3[8]; GetCorners(c); return c; }
        public void GetCorners(Vector3[] corners)
        {
            if (corners == null) throw new ArgumentNullException(nameof(corners));
            if (corners.Length < 8) throw new ArgumentOutOfRangeException(nameof(corners));
            corners[0] = new Vector3(Min.X, Max.Y, Max.Z); corners[1] = new Vector3(Max.X, Max.Y, Max.Z);
            corners[2] = new Vector3(Max.X, Min.Y, Max.Z); corners[3] = new Vector3(Min.X, Min.Y, Max.Z);
            corners[4] = new Vector3(Min.X, Max.Y, Min.Z); corners[5] = new Vector3(Max.X, Max.Y, Min.Z);
            corners[6] = new Vector3(Max.X, Min.Y, Min.Z); corners[7] = new Vector3(Min.X, Min.Y, Min.Z);
        }

        public bool Equals(BoundingBox other) => Min == other.Min && Max == other.Max;
        public override bool Equals(object obj) => obj is BoundingBox b && Equals(b);
        public override int GetHashCode() => Min.GetHashCode() + Max.GetHashCode();
        public override string ToString() => string.Format(CultureInfo.CurrentCulture, "{{Min:{0} Max:{1}}}", Min, Max);
        public static bool operator ==(BoundingBox a, BoundingBox b) => a.Equals(b);
        public static bool operator !=(BoundingBox a, BoundingBox b) => !a.Equals(b);

        public static BoundingBox CreateMerged(BoundingBox original, BoundingBox additional) =>
            new BoundingBox(Vector3.Min(original.Min, additional.Min), Vector3.Max(original.Max, additional.Max));
        public static void CreateMerged(ref BoundingBox original, ref BoundingBox additional, out BoundingBox result) => result = CreateMerged(original, additional);
        public static BoundingBox CreateFromSphere(BoundingSphere sphere)
        {
            var r = new Vector3(sphere.Radius);
            return new BoundingBox(sphere.Center - r, sphere.Center + r);
        }
        public static void CreateFromSphere(ref BoundingSphere sphere, out BoundingBox result) => result = CreateFromSphere(sphere);
        public static BoundingBox CreateFromPoints(IEnumerable<Vector3> points)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            bool any = false;
            var min = new Vector3(float.MaxValue); var max = new Vector3(float.MinValue);
            foreach (var p in points) { min = Vector3.Min(min, p); max = Vector3.Max(max, p); any = true; }
            if (!any) throw new ArgumentException("No points.", nameof(points));
            return new BoundingBox(min, max);
        }

        public bool Intersects(BoundingBox box) =>
            Max.X >= box.Min.X && Min.X <= box.Max.X && Max.Y >= box.Min.Y && Min.Y <= box.Max.Y && Max.Z >= box.Min.Z && Min.Z <= box.Max.Z;
        public void Intersects(ref BoundingBox box, out bool result) => result = Intersects(box);
        public bool Intersects(BoundingFrustum frustum) => frustum != null ? frustum.Intersects(this) : throw new ArgumentNullException(nameof(frustum));
        public PlaneIntersectionType Intersects(Plane plane) => plane.Intersects(this);
        public void Intersects(ref Plane plane, out PlaneIntersectionType result) => result = plane.Intersects(this);
        public float? Intersects(Ray ray) => ray.Intersects(this);
        public void Intersects(ref Ray ray, out float? result) => result = ray.Intersects(this);
        public bool Intersects(BoundingSphere sphere)
        {
            var c = Vector3.Clamp(sphere.Center, Min, Max);
            return Vector3.DistanceSquared(sphere.Center, c) <= sphere.Radius * sphere.Radius;
        }
        public void Intersects(ref BoundingSphere sphere, out bool result) => result = Intersects(sphere);

        public ContainmentType Contains(BoundingBox box)
        {
            if (!Intersects(box)) return ContainmentType.Disjoint;
            return Min.X <= box.Min.X && box.Max.X <= Max.X && Min.Y <= box.Min.Y && box.Max.Y <= Max.Y && Min.Z <= box.Min.Z && box.Max.Z <= Max.Z
                ? ContainmentType.Contains : ContainmentType.Intersects;
        }
        public void Contains(ref BoundingBox box, out ContainmentType result) => result = Contains(box);
        public ContainmentType Contains(BoundingFrustum frustum)
        {
            if (frustum == null) throw new ArgumentNullException(nameof(frustum));
            if (!frustum.Intersects(this)) return ContainmentType.Disjoint;
            foreach (var c in frustum.GetCorners()) if (Contains(c) == ContainmentType.Disjoint) return ContainmentType.Intersects;
            return ContainmentType.Contains;
        }
        public ContainmentType Contains(Vector3 point) =>
            point.X >= Min.X && point.X <= Max.X && point.Y >= Min.Y && point.Y <= Max.Y && point.Z >= Min.Z && point.Z <= Max.Z
                ? ContainmentType.Contains : ContainmentType.Disjoint;
        public void Contains(ref Vector3 point, out ContainmentType result) => result = Contains(point);
        public ContainmentType Contains(BoundingSphere sphere)
        {
            if (!Intersects(sphere)) return ContainmentType.Disjoint;
            float r = sphere.Radius; var c = sphere.Center;
            return c.X - Min.X >= r && Max.X - c.X >= r && c.Y - Min.Y >= r && Max.Y - c.Y >= r && c.Z - Min.Z >= r && Max.Z - c.Z >= r
                ? ContainmentType.Contains : ContainmentType.Intersects;
        }
        public void Contains(ref BoundingSphere sphere, out ContainmentType result) => result = Contains(sphere);
    }

    public partial struct BoundingSphere : IEquatable<BoundingSphere>
    {
        public Vector3 Center;
        public float Radius;

        public BoundingSphere(Vector3 center, float radius)
        {
            if (radius < 0) throw new ArgumentException("The radius is negative.", nameof(radius));
            Center = center; Radius = radius;
        }

        public bool Equals(BoundingSphere other) => Center == other.Center && Radius == other.Radius;
        public override bool Equals(object obj) => obj is BoundingSphere s && Equals(s);
        public override int GetHashCode() => Center.GetHashCode() + Radius.GetHashCode();
        public override string ToString() => string.Format(CultureInfo.CurrentCulture, "{{Center:{0} Radius:{1}}}", Center, Radius);
        public static bool operator ==(BoundingSphere a, BoundingSphere b) => a.Equals(b);
        public static bool operator !=(BoundingSphere a, BoundingSphere b) => !a.Equals(b);

        public static BoundingSphere CreateMerged(BoundingSphere original, BoundingSphere additional)
        {
            var d = additional.Center - original.Center;
            float len = d.Length();
            if (len + additional.Radius <= original.Radius) return original;
            if (len + original.Radius <= additional.Radius) return additional;
            float r = (len + original.Radius + additional.Radius) / 2;
            var center = original.Center + d * ((r - original.Radius) / len);
            return new BoundingSphere(center, r);
        }
        public static void CreateMerged(ref BoundingSphere original, ref BoundingSphere additional, out BoundingSphere result) => result = CreateMerged(original, additional);
        public static BoundingSphere CreateFromBoundingBox(BoundingBox box)
        {
            var c = (box.Min + box.Max) * 0.5f;
            return new BoundingSphere(c, Vector3.Distance(c, box.Max));
        }
        public static void CreateFromBoundingBox(ref BoundingBox box, out BoundingSphere result) => result = CreateFromBoundingBox(box);
        // Ritter's sphere: from the two points furthest apart along the axes, grown to take in the rest
        public static BoundingSphere CreateFromPoints(IEnumerable<Vector3> points)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            var list = new List<Vector3>(points);
            if (list.Count == 0) throw new ArgumentException("No points.", nameof(points));
            Vector3 minX = list[0], maxX = list[0], minY = list[0], maxY = list[0], minZ = list[0], maxZ = list[0];
            foreach (var p in list)
            {
                if (p.X < minX.X) minX = p; if (p.X > maxX.X) maxX = p;
                if (p.Y < minY.Y) minY = p; if (p.Y > maxY.Y) maxY = p;
                if (p.Z < minZ.Z) minZ = p; if (p.Z > maxZ.Z) maxZ = p;
            }
            float dx = Vector3.DistanceSquared(minX, maxX), dy = Vector3.DistanceSquared(minY, maxY), dz = Vector3.DistanceSquared(minZ, maxZ);
            Vector3 a = minX, b = maxX;
            if (dy > dx && dy > dz) { a = minY; b = maxY; } else if (dz > dx && dz > dy) { a = minZ; b = maxZ; }
            var center = (a + b) * 0.5f; float r = Vector3.Distance(a, b) * 0.5f;
            foreach (var p in list)
            {
                float d = Vector3.Distance(p, center);
                if (d > r) { float nr = (r + d) / 2; center += (p - center) * ((nr - r) / d); r = nr; }
            }
            return new BoundingSphere(center, r);
        }
        public static BoundingSphere CreateFromFrustum(BoundingFrustum frustum)
        {
            if (frustum == null) throw new ArgumentNullException(nameof(frustum));
            return CreateFromPoints(frustum.GetCorners());
        }

        public bool Intersects(BoundingBox box) => box.Intersects(this);
        public void Intersects(ref BoundingBox box, out bool result) => result = box.Intersects(this);
        public bool Intersects(BoundingFrustum frustum) => frustum != null ? frustum.Intersects(this) : throw new ArgumentNullException(nameof(frustum));
        public PlaneIntersectionType Intersects(Plane plane) => plane.Intersects(this);
        public void Intersects(ref Plane plane, out PlaneIntersectionType result) => result = plane.Intersects(this);
        public float? Intersects(Ray ray) => ray.Intersects(this);
        public void Intersects(ref Ray ray, out float? result) => result = ray.Intersects(this);
        public bool Intersects(BoundingSphere sphere)
        {
            float r = Radius + sphere.Radius;
            return Vector3.DistanceSquared(Center, sphere.Center) <= r * r;
        }
        public void Intersects(ref BoundingSphere sphere, out bool result) => result = Intersects(sphere);

        public ContainmentType Contains(BoundingBox box)
        {
            if (!box.Intersects(this)) return ContainmentType.Disjoint;
            float r2 = Radius * Radius;
            foreach (var c in box.GetCorners()) if (Vector3.DistanceSquared(c, Center) > r2) return ContainmentType.Intersects;
            return ContainmentType.Contains;
        }
        public void Contains(ref BoundingBox box, out ContainmentType result) => result = Contains(box);
        public ContainmentType Contains(BoundingFrustum frustum)
        {
            if (frustum == null) throw new ArgumentNullException(nameof(frustum));
            if (!frustum.Intersects(this)) return ContainmentType.Disjoint;
            float r2 = Radius * Radius;
            foreach (var c in frustum.GetCorners()) if (Vector3.DistanceSquared(c, Center) > r2) return ContainmentType.Intersects;
            return ContainmentType.Contains;
        }
        public ContainmentType Contains(Vector3 point) => Vector3.DistanceSquared(point, Center) <= Radius * Radius ? ContainmentType.Contains : ContainmentType.Disjoint;
        public void Contains(ref Vector3 point, out ContainmentType result) => result = Contains(point);
        public ContainmentType Contains(BoundingSphere sphere)
        {
            float d = Vector3.Distance(Center, sphere.Center);
            if (d > Radius + sphere.Radius) return ContainmentType.Disjoint;
            return d + sphere.Radius <= Radius ? ContainmentType.Contains : ContainmentType.Intersects;
        }
        public void Contains(ref BoundingSphere sphere, out ContainmentType result) => result = Contains(sphere);

        public BoundingSphere Transform(Matrix matrix)
        {
            float sx = matrix.M11 * matrix.M11 + matrix.M12 * matrix.M12 + matrix.M13 * matrix.M13;
            float sy = matrix.M21 * matrix.M21 + matrix.M22 * matrix.M22 + matrix.M23 * matrix.M23;
            float sz = matrix.M31 * matrix.M31 + matrix.M32 * matrix.M32 + matrix.M33 * matrix.M33;
            return new BoundingSphere(Vector3.Transform(Center, matrix), Radius * (float)Math.Sqrt(Math.Max(sx, Math.Max(sy, sz))));
        }
        public void Transform(ref Matrix matrix, out BoundingSphere result) => result = Transform(matrix);
    }

    public partial struct Plane : IEquatable<Plane>
    {
        public Vector3 Normal;
        public float D;

        public Plane(float a, float b, float c, float d) { Normal = new Vector3(a, b, c); D = d; }
        public Plane(Vector3 normal, float d) { Normal = normal; D = d; }
        public Plane(Vector4 value) { Normal = new Vector3(value.X, value.Y, value.Z); D = value.W; }
        public Plane(Vector3 point1, Vector3 point2, Vector3 point3)
        {
            Normal = Vector3.Normalize(Vector3.Cross(point2 - point1, point3 - point1));
            D = -Vector3.Dot(Normal, point1);
        }

        public bool Equals(Plane other) => Normal == other.Normal && D == other.D;
        public override bool Equals(object obj) => obj is Plane p && Equals(p);
        public override int GetHashCode() => Normal.GetHashCode() + D.GetHashCode();
        public override string ToString() => string.Format(CultureInfo.CurrentCulture, "{{Normal:{0} D:{1}}}", Normal, D);
        public static bool operator ==(Plane lhs, Plane rhs) => lhs.Equals(rhs);
        public static bool operator !=(Plane lhs, Plane rhs) => !lhs.Equals(rhs);

        public void Normalize()
        {
            float len = Normal.Length();
            if (Math.Abs(len - 1f) < 1.1920929E-07f) return;
            float f = 1f / len; Normal *= f; D *= f;
        }
        public static Plane Normalize(Plane value) { value.Normalize(); return value; }
        public static void Normalize(ref Plane value, out Plane result) => result = Normalize(value);

        // the plane through the matrix: its normal and distance as a row vector times the inverse transpose
        public static Plane Transform(Plane plane, Matrix matrix)
        {
            var m = Matrix.Invert(matrix);
            float x = plane.Normal.X, y = plane.Normal.Y, z = plane.Normal.Z, d = plane.D;
            return new Plane(x * m.M11 + y * m.M12 + z * m.M13 + d * m.M14,
                             x * m.M21 + y * m.M22 + z * m.M23 + d * m.M24,
                             x * m.M31 + y * m.M32 + z * m.M33 + d * m.M34,
                             x * m.M41 + y * m.M42 + z * m.M43 + d * m.M44);
        }
        public static void Transform(ref Plane plane, ref Matrix matrix, out Plane result) => result = Transform(plane, matrix);
        public static Plane Transform(Plane plane, Quaternion rotation) => new Plane(Vector3.Transform(plane.Normal, rotation), plane.D);
        public static void Transform(ref Plane plane, ref Quaternion rotation, out Plane result) => result = Transform(plane, rotation);

        public float Dot(Vector4 value) => Normal.X * value.X + Normal.Y * value.Y + Normal.Z * value.Z + D * value.W;
        public void Dot(ref Vector4 value, out float result) => result = Dot(value);
        public float DotCoordinate(Vector3 value) => Vector3.Dot(Normal, value) + D;
        public void DotCoordinate(ref Vector3 value, out float result) => result = DotCoordinate(value);
        public float DotNormal(Vector3 value) => Vector3.Dot(Normal, value);
        public void DotNormal(ref Vector3 value, out float result) => result = DotNormal(value);

        public PlaneIntersectionType Intersects(BoundingBox box)
        {
            // the box's corners nearest and furthest along the normal
            var p = new Vector3(Normal.X >= 0 ? box.Max.X : box.Min.X, Normal.Y >= 0 ? box.Max.Y : box.Min.Y, Normal.Z >= 0 ? box.Max.Z : box.Min.Z);
            var n = new Vector3(Normal.X >= 0 ? box.Min.X : box.Max.X, Normal.Y >= 0 ? box.Min.Y : box.Max.Y, Normal.Z >= 0 ? box.Min.Z : box.Max.Z);
            if (DotCoordinate(n) > 0) return PlaneIntersectionType.Front;
            if (DotCoordinate(p) < 0) return PlaneIntersectionType.Back;
            return PlaneIntersectionType.Intersecting;
        }
        public void Intersects(ref BoundingBox box, out PlaneIntersectionType result) => result = Intersects(box);
        public PlaneIntersectionType Intersects(BoundingFrustum frustum)
        {
            if (frustum == null) throw new ArgumentNullException(nameof(frustum));
            bool front = false, back = false;
            foreach (var c in frustum.GetCorners()) { float d = DotCoordinate(c); if (d > 0) front = true; else if (d < 0) back = true; }
            return front && back ? PlaneIntersectionType.Intersecting : front ? PlaneIntersectionType.Front : back ? PlaneIntersectionType.Back : PlaneIntersectionType.Intersecting;
        }
        public PlaneIntersectionType Intersects(BoundingSphere sphere)
        {
            float d = DotCoordinate(sphere.Center);
            if (d > sphere.Radius) return PlaneIntersectionType.Front;
            if (d < -sphere.Radius) return PlaneIntersectionType.Back;
            return PlaneIntersectionType.Intersecting;
        }
        public void Intersects(ref BoundingSphere sphere, out PlaneIntersectionType result) => result = Intersects(sphere);
    }

    public partial struct Ray : IEquatable<Ray>
    {
        public Vector3 Position;
        public Vector3 Direction;

        public Ray(Vector3 position, Vector3 direction) { Position = position; Direction = direction; }

        public bool Equals(Ray other) => Position == other.Position && Direction == other.Direction;
        public override bool Equals(object obj) => obj is Ray r && Equals(r);
        public override int GetHashCode() => Position.GetHashCode() + Direction.GetHashCode();
        public override string ToString() => string.Format(CultureInfo.CurrentCulture, "{{Position:{0} Direction:{1}}}", Position, Direction);
        public static bool operator ==(Ray a, Ray b) => a.Equals(b);
        public static bool operator !=(Ray a, Ray b) => !a.Equals(b);

        // the slab test
        public float? Intersects(BoundingBox box)
        {
            float tmin = float.MinValue, tmax = float.MaxValue;
            if (!Slab(Position.X, Direction.X, box.Min.X, box.Max.X, ref tmin, ref tmax)) return null;
            if (!Slab(Position.Y, Direction.Y, box.Min.Y, box.Max.Y, ref tmin, ref tmax)) return null;
            if (!Slab(Position.Z, Direction.Z, box.Min.Z, box.Max.Z, ref tmin, ref tmax)) return null;
            if (tmax < 0) return null;
            return Math.Max(tmin, 0f);
        }
        static bool Slab(float p, float d, float min, float max, ref float tmin, ref float tmax)
        {
            if (Math.Abs(d) < 1e-6f) return p >= min && p <= max;
            float t1 = (min - p) / d, t2 = (max - p) / d;
            if (t1 > t2) { var t = t1; t1 = t2; t2 = t; }
            tmin = Math.Max(tmin, t1); tmax = Math.Min(tmax, t2);
            return tmin <= tmax;
        }
        public void Intersects(ref BoundingBox box, out float? result) => result = Intersects(box);
        public float? Intersects(BoundingFrustum frustum)
        {
            if (frustum == null) throw new ArgumentNullException(nameof(frustum));
            float tmin = 0, tmax = float.MaxValue;
            foreach (var plane in frustum.Planes)
            {
                float dn = plane.DotNormal(Direction), dc = plane.DotCoordinate(Position);
                if (Math.Abs(dn) < 1e-6f) { if (dc > 0) return null; continue; }
                float t = -dc / dn;
                if (dn < 0) tmin = Math.Max(tmin, t); else tmax = Math.Min(tmax, t);
                if (tmin > tmax) return null;
            }
            return tmin;
        }
        public float? Intersects(Plane plane)
        {
            float dn = plane.DotNormal(Direction);
            if (Math.Abs(dn) < 1e-5f) return null;
            float t = -plane.DotCoordinate(Position) / dn;
            if (t < 0) { if (t < -1e-5f) return null; t = 0; }
            return t;
        }
        public void Intersects(ref Plane plane, out float? result) => result = Intersects(plane);
        public float? Intersects(BoundingSphere sphere)
        {
            var m = sphere.Center - Position;
            float r2 = sphere.Radius * sphere.Radius, mm = m.LengthSquared();
            if (mm <= r2) return 0f;
            float b = Vector3.Dot(m, Direction);
            if (b < 0) return null;
            float dd = Direction.LengthSquared();
            float disc = b * b - dd * (mm - r2);
            if (disc < 0) return null;
            return (b - (float)Math.Sqrt(disc)) / dd;
        }
        public void Intersects(ref BoundingSphere sphere, out float? result) => result = Intersects(sphere);
    }

    public partial class BoundingFrustum : IEquatable<BoundingFrustum>
    {
        public const int CornerCount = 8;
        Matrix matrix;
        readonly Plane[] planes = new Plane[6];   // near, far, left, right, top, bottom; their normals point out
        readonly Vector3[] corners = new Vector3[8];

        public BoundingFrustum(Matrix value) { Matrix = value; }

        public Plane Near => planes[0];
        public Plane Far => planes[1];
        public Plane Left => planes[2];
        public Plane Right => planes[3];
        public Plane Top => planes[4];
        public Plane Bottom => planes[5];
        internal Plane[] Planes => planes;

        public Matrix Matrix
        {
            get => matrix;
            set
            {
                matrix = value; var m = value;
                planes[0] = new Plane(-m.M13, -m.M23, -m.M33, -m.M43);
                planes[1] = new Plane(m.M13 - m.M14, m.M23 - m.M24, m.M33 - m.M34, m.M43 - m.M44);
                planes[2] = new Plane(-m.M14 - m.M11, -m.M24 - m.M21, -m.M34 - m.M31, -m.M44 - m.M41);
                planes[3] = new Plane(m.M11 - m.M14, m.M21 - m.M24, m.M31 - m.M34, m.M41 - m.M44);
                planes[4] = new Plane(m.M12 - m.M14, m.M22 - m.M24, m.M32 - m.M34, m.M42 - m.M44);
                planes[5] = new Plane(-m.M14 - m.M12, -m.M24 - m.M22, -m.M34 - m.M32, -m.M44 - m.M42);
                for (int i = 0; i < 6; i++) planes[i].Normalize();
                corners[0] = Meet(planes[0], planes[2], planes[4]); corners[1] = Meet(planes[0], planes[3], planes[4]);
                corners[2] = Meet(planes[0], planes[3], planes[5]); corners[3] = Meet(planes[0], planes[2], planes[5]);
                corners[4] = Meet(planes[1], planes[2], planes[4]); corners[5] = Meet(planes[1], planes[3], planes[4]);
                corners[6] = Meet(planes[1], planes[3], planes[5]); corners[7] = Meet(planes[1], planes[2], planes[5]);
            }
        }

        static Vector3 Meet(Plane a, Plane b, Plane c)
        {
            var bc = Vector3.Cross(b.Normal, c.Normal);
            float det = Vector3.Dot(a.Normal, bc);
            if (Math.Abs(det) < 1e-12f) return Vector3.Zero;
            return (bc * -a.D + Vector3.Cross(c.Normal, a.Normal) * -b.D + Vector3.Cross(a.Normal, b.Normal) * -c.D) / det;
        }

        public Vector3[] GetCorners() => (Vector3[])corners.Clone();
        public void GetCorners(Vector3[] corners)
        {
            if (corners == null) throw new ArgumentNullException(nameof(corners));
            if (corners.Length < 8) throw new ArgumentOutOfRangeException(nameof(corners));
            this.corners.CopyTo(corners, 0);
        }

        public bool Equals(BoundingFrustum other) => !(other is null) && matrix == other.matrix;
        public override bool Equals(object obj) => obj is BoundingFrustum f && Equals(f);
        public override int GetHashCode() => matrix.GetHashCode();
        public override string ToString() => string.Format(CultureInfo.CurrentCulture, "{{Near:{0} Far:{1} Left:{2} Right:{3} Top:{4} Bottom:{5}}}", Near, Far, Left, Right, Top, Bottom);
        public static bool operator ==(BoundingFrustum a, BoundingFrustum b) => a is null ? b is null : a.Equals(b);
        public static bool operator !=(BoundingFrustum a, BoundingFrustum b) => !(a == b);

        public ContainmentType Contains(BoundingBox box)
        {
            bool cut = false;
            foreach (var p in planes)
            {
                var t = p.Intersects(box);
                if (t == PlaneIntersectionType.Front) return ContainmentType.Disjoint;
                if (t == PlaneIntersectionType.Intersecting) cut = true;
            }
            return cut ? ContainmentType.Intersects : ContainmentType.Contains;
        }
        public void Contains(ref BoundingBox box, out ContainmentType result) => result = Contains(box);
        public ContainmentType Contains(BoundingFrustum frustum)
        {
            if (frustum == null) throw new ArgumentNullException(nameof(frustum));
            if (frustum == this) return ContainmentType.Contains;
            bool cut = false;
            foreach (var p in planes)
            {
                var t = p.Intersects(frustum);
                if (t == PlaneIntersectionType.Front) return ContainmentType.Disjoint;
                if (t == PlaneIntersectionType.Intersecting) cut = true;
            }
            return cut ? ContainmentType.Intersects : ContainmentType.Contains;
        }
        public ContainmentType Contains(Vector3 point)
        {
            foreach (var p in planes) if (p.DotCoordinate(point) > 1e-5f) return ContainmentType.Disjoint;
            return ContainmentType.Contains;
        }
        public void Contains(ref Vector3 point, out ContainmentType result) => result = Contains(point);
        public ContainmentType Contains(BoundingSphere sphere)
        {
            bool cut = false;
            foreach (var p in planes)
            {
                var t = p.Intersects(sphere);
                if (t == PlaneIntersectionType.Front) return ContainmentType.Disjoint;
                if (t == PlaneIntersectionType.Intersecting) cut = true;
            }
            return cut ? ContainmentType.Intersects : ContainmentType.Contains;
        }
        public void Contains(ref BoundingSphere sphere, out ContainmentType result) => result = Contains(sphere);

        public bool Intersects(BoundingBox box) => Contains(box) != ContainmentType.Disjoint;
        public void Intersects(ref BoundingBox box, out bool result) => result = Intersects(box);
        public bool Intersects(BoundingFrustum frustum) => Contains(frustum) != ContainmentType.Disjoint;
        public PlaneIntersectionType Intersects(Plane plane) => plane.Intersects(this);
        public void Intersects(ref Plane plane, out PlaneIntersectionType result) => result = plane.Intersects(this);
        public float? Intersects(Ray ray) => ray.Intersects(this);
        public void Intersects(ref Ray ray, out float? result) => result = ray.Intersects(this);
        public bool Intersects(BoundingSphere sphere) => Contains(sphere) != ContainmentType.Disjoint;
        public void Intersects(ref BoundingSphere sphere, out bool result) => result = Intersects(sphere);
    }
}
