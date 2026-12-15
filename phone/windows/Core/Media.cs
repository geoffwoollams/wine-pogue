// Brushes, transforms and pictures (BitmapImage, WriteableBitmap): what the renderer draws with.
using System;
using System.IO;
using WinePogue.Phone;

namespace System.Windows.Media
{
    public abstract partial class Brush : DependencyObject
    {
        protected Brush() { }
        /* the one colour drawn for this brush (a gradient: the colour half way), premultiplied */
        internal virtual uint Solid(double opacity) => 0;
    }

    public sealed partial class SolidColorBrush : Brush
    {
        public SolidColorBrush() { }
        public SolidColorBrush(Color color) { Color = color; }
        internal override uint Solid(double opacity) => Color.Premultiplied(Opacity * opacity);
    }

    public sealed partial class LinearGradientBrush : GradientBrush
    {
        public LinearGradientBrush() { }
        public LinearGradientBrush(GradientStopCollection gradientStopCollection, double angle)
        {
            GradientStops = gradientStopCollection;
            double r = angle * Math.PI / 180;
            EndPoint = new Point(Math.Cos(r), Math.Sin(r));
        }
    }

    public abstract partial class GradientBrush : Brush
    {
        protected GradientBrush() { }
        internal override uint Solid(double opacity)
        {
            var stops = GradientStops;
            if (stops == null || stops.Count == 0) return 0;
            // the average of the stops' colours
            double a = 0, r = 0, g = 0, b = 0;
            foreach (var s in stops) { a += s.Color.A; r += s.Color.R; g += s.Color.G; b += s.Color.B; }
            int n = stops.Count;
            return Color.FromArgb((byte)(a / n), (byte)(r / n), (byte)(g / n), (byte)(b / n)).Premultiplied(Opacity * opacity);
        }
        /* the colour at offset t (0..1) along the gradient, premultiplied */
        internal uint At(double t, double opacity)
        {
            var stops = GradientStops;
            if (stops == null || stops.Count == 0) return 0;
            GradientStop lo = null, hi = null;
            foreach (var s in stops)
            {
                if (s.Offset <= t && (lo == null || s.Offset >= lo.Offset)) lo = s;
                if (s.Offset >= t && (hi == null || s.Offset <= hi.Offset)) hi = s;
            }
            lo ??= hi; hi ??= lo;
            double f = hi.Offset > lo.Offset ? (t - lo.Offset) / (hi.Offset - lo.Offset) : 0;
            byte L(byte x, byte y) => (byte)(x + (y - x) * f);
            return Color.FromArgb(L(lo.Color.A, hi.Color.A), L(lo.Color.R, hi.Color.R), L(lo.Color.G, hi.Color.G), L(lo.Color.B, hi.Color.B)).Premultiplied(Opacity * opacity);
        }
    }

    public sealed partial class ImageBrush : TileBrush
    {
        public ImageBrush() { }
    }

    public abstract partial class GeneralTransform : DependencyObject
    {
        protected GeneralTransform() { }
        public Point Transform(Point point) => TryTransform(point, out var p) ? p : throw new InvalidOperationException("the transform cannot be applied");
    }

    public abstract partial class Transform : GeneralTransform
    {
        internal Transform() { }
        /* the transform's matrix */
        internal abstract Matrix Mat { get; }
        public override GeneralTransform Inverse => Mat.TryInvert(out var m) ? new MatrixTransform { Matrix = m } : null;
        public override bool TryTransform(Point inPoint, out Point outPoint) { outPoint = Mat.Transform(inPoint); return true; }
        public override Rect TransformBounds(Rect rect) => Bounds(Mat, rect);
        internal static Rect Bounds(Matrix m, Rect rect)
        {
            if (rect.IsEmpty) return rect;
            var r = new Rect(m.Transform(new Point(rect.Left, rect.Top)), m.Transform(new Point(rect.Right, rect.Bottom)));
            r.Union(m.Transform(new Point(rect.Right, rect.Top)));
            r.Union(m.Transform(new Point(rect.Left, rect.Bottom)));
            return r;
        }
        static Matrix About(double cx, double cy, Matrix m) => Matrix.Translation(-cx, -cy).Then(m).Then(Matrix.Translation(cx, cy));
        internal static Matrix Scale(double sx, double sy, double cx, double cy) => About(cx, cy, new Matrix(sx, 0, 0, sy, 0, 0));
        internal static Matrix Rotate(double deg, double cx, double cy)
        {
            double r = deg * Math.PI / 180, c = Math.Cos(r), s = Math.Sin(r);
            return About(cx, cy, new Matrix(c, s, -s, c, 0, 0));
        }
        internal static Matrix Skew(double ax, double ay, double cx, double cy)
            => About(cx, cy, new Matrix(1, Math.Tan(ay * Math.PI / 180), Math.Tan(ax * Math.PI / 180), 1, 0, 0));
    }

    public sealed partial class MatrixTransform : Transform { public MatrixTransform() { } internal override Matrix Mat => Matrix; }
    public sealed partial class TranslateTransform : Transform { public TranslateTransform() { } internal override Matrix Mat => Matrix.Translation(X, Y); }
    public sealed partial class ScaleTransform : Transform { public ScaleTransform() { } internal override Matrix Mat => Scale(ScaleX, ScaleY, CenterX, CenterY); }
    public sealed partial class RotateTransform : Transform { public RotateTransform() { } internal override Matrix Mat => Rotate(Angle, CenterX, CenterY); }
    public sealed partial class SkewTransform : Transform { public SkewTransform() { } internal override Matrix Mat => Skew(AngleX, AngleY, CenterX, CenterY); }
    public sealed partial class CompositeTransform : Transform
    {
        public CompositeTransform() { }
        // scale, skew, rotate, then translate, about the centre
        internal override Matrix Mat
            => Scale(ScaleX, ScaleY, CenterX, CenterY).Then(Skew(SkewX, SkewY, CenterX, CenterY)).Then(Rotate(Rotation, CenterX, CenterY))
               .Then(Matrix.Translation(TranslateX, TranslateY));
    }
    public sealed partial class TransformGroup : Transform
    {
        public TransformGroup() { Children = new TransformCollection(); }
        Matrix Combined()
        {
            var m = Matrix.Identity;
            if (Children != null) foreach (var t in Children) m = m.Then(t.Mat);
            return m;
        }
        public Matrix Value => Combined();
        internal override Matrix Mat => Combined();
    }

    public abstract partial class ImageSource : DependencyObject
    {
        internal ImageSource() { }
        /* its pixels, once known */
        internal virtual Bitmap Pixels => null;
    }
}

namespace System.Windows.Media.Imaging
{
    public abstract partial class BitmapSource : ImageSource
    {
        internal Bitmap Bitmap;
        protected BitmapSource() { }
        internal override Bitmap Pixels => Bitmap;
        public int PixelWidth => Bitmap?.Width ?? 0;
        public int PixelHeight => Bitmap?.Height ?? 0;
        public void SetSource(Stream streamSource)
        {
            if (streamSource == null) throw new ArgumentNullException(nameof(streamSource));
            Bitmap = WinePogue.Phone.Imaging.Decode(streamSource);
            Opened();
        }
        internal virtual void Opened() { }
    }

    public sealed partial class BitmapImage : BitmapSource
    {
        public BitmapImage() { }
        public BitmapImage(Uri uriSource) { UriSource = uriSource; }

        internal override void OnPropertyChanged(DependencyProperty dp, object oldValue, object newValue)
        {
            if (dp == UriSourceProperty) Load(newValue as Uri);
        }
        void Load(Uri uri)
        {
            if (uri == null) { Bitmap = null; return; }
            try
            {
                using var s = WinePogue.Phone.Resources.Open(uri);
                if (s == null)
                {
                    Log.Write("picture " + uri + " not found");
                    Events.Raise(this, "ImageFailed", this, new ExceptionRoutedEventArgs(new FileNotFoundException(uri.ToString())));
                    return;
                }
                Bitmap = WinePogue.Phone.Imaging.Decode(s);
            }
            catch (Exception e)
            {
                Log.Write("picture " + uri + ": " + e.Message);
                Events.Raise(this, "ImageFailed", this, new ExceptionRoutedEventArgs(e));
                return;
            }
            // the app hears of it after it has had the chance to listen
            System.Windows.Threading.Dispatcher.Main.BeginInvoke(() => Events.Raise(this, "ImageOpened", this, new RoutedEventArgs()));
        }
        internal override void Opened() => System.Windows.Threading.Dispatcher.Main.BeginInvoke(() => Events.Raise(this, "ImageOpened", this, new RoutedEventArgs()));
    }

    public sealed partial class WriteableBitmap : BitmapSource
    {
        public WriteableBitmap(int pixelWidth, int pixelHeight) { Bitmap = new Bitmap(Math.Max(0, pixelWidth), Math.Max(0, pixelHeight)); }
        public WriteableBitmap(BitmapSource source)
        {
            var b = source?.Bitmap ?? throw new ArgumentNullException(nameof(source));
            Bitmap = new Bitmap(b.Width, b.Height);
            Array.Copy(b.Pixels, Bitmap.Pixels, b.Pixels.Length);
        }
        public WriteableBitmap(UIElement element, Transform transform)
        {
            var size = element?.RenderSize ?? default;
            Bitmap = new Bitmap(Math.Max(1, (int)Math.Ceiling(size.Width)), Math.Max(1, (int)Math.Ceiling(size.Height)));
            Render(element, transform);
        }
        public int[] Pixels => Bitmap.Pixels;
        /* the element drawn into the picture: the renderer's software path */
        public void Render(UIElement element, Transform transform)
        {
            if (element == null) return;
            try { SoftwareRenderer.Draw(element, transform?.Mat ?? Matrix.Identity, Bitmap); }
            catch (Exception e) { Log.Write("WriteableBitmap.Render: " + e.Message); }
        }
        public void Invalidate() => Bitmap.Version++;
    }
}

namespace System.Windows
{
    public partial class ExceptionRoutedEventArgs : RoutedEventArgs
    {
        readonly Exception error;
        internal ExceptionRoutedEventArgs(Exception e) { error = e; }
        public Exception ErrorException => error;
    }
}

namespace WinePogue.Phone
{
    /* a picture's pixels: premultiplied 0xAARRGGBB, as WriteableBitmap.Pixels gives them */
    public sealed class Bitmap
    {
        public readonly int Width, Height;
        public readonly int[] Pixels;
        public int Version;          // raised when the pixels change: the renderer uploads them again
        public object Cache;         // the renderer's texture
        public int CacheVersion = -1;
        public Bitmap(int w, int h) { Width = w; Height = h; Pixels = new int[w * h]; }
    }

    public static class Imaging
    {
        public static Bitmap Decode(Stream stream)
        {
            var ms = new MemoryStream();
            stream.CopyTo(ms);
            ms.Position = 0;
            var ras = System.IO.WindowsRuntimeStreamExtensions.AsRandomAccessStream(ms);
            var dec = System.WindowsRuntimeSystemExtensions.AsTask(Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(ras)).GetAwaiter().GetResult();
            var data = System.WindowsRuntimeSystemExtensions.AsTask(dec.GetPixelDataAsync(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
                Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied, new Windows.Graphics.Imaging.BitmapTransform(),
                Windows.Graphics.Imaging.ExifOrientationMode.IgnoreExifOrientation, Windows.Graphics.Imaging.ColorManagementMode.DoNotColorManage)).GetAwaiter().GetResult();
            var px = data.DetachPixelData();
            var b = new Bitmap((int)dec.PixelWidth, (int)dec.PixelHeight);
            Buffer.BlockCopy(px, 0, b.Pixels, 0, Math.Min(px.Length, b.Pixels.Length * 4));
            return b;
        }
        /* JPEG (or PNG) of the pixels */
        public static void Encode(Stream stream, Bitmap b, int width, int height, bool png, int quality)
        {
            var src = b;
            if (width > 0 && height > 0 && (width != b.Width || height != b.Height))
            {
                src = new Bitmap(width, height);
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                        src.Pixels[y * width + x] = b.Pixels[Math.Min(b.Height - 1, y * b.Height / height) * b.Width + Math.Min(b.Width - 1, x * b.Width / width)];
            }
            var bytes = new byte[src.Pixels.Length * 4];
            Buffer.BlockCopy(src.Pixels, 0, bytes, 0, bytes.Length);
            var mem = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            var id = png ? Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId : Windows.Graphics.Imaging.BitmapEncoder.JpegEncoderId;
            var enc = System.WindowsRuntimeSystemExtensions.AsTask(Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(id, mem)).GetAwaiter().GetResult();
            enc.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied, (uint)src.Width, (uint)src.Height, 96, 96, bytes);
            System.WindowsRuntimeSystemExtensions.AsTask(enc.FlushAsync()).GetAwaiter().GetResult();
            mem.Seek(0);
            System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(mem).CopyTo(stream);
        }
    }
}
