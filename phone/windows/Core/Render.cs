// Drawing the visual tree: each element draws itself through a DrawingContext onto the renderer the host gives
// (Direct3D, by the XNA runtime), or the software one of WriteableBitmap.Render. Text is drawn by GDI.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;

namespace WinePogue.Phone
{
    /* what draws: rectangles of one colour and pictures, each placed by a matrix, inside an axis-aligned clip */
    public abstract class Renderer
    {
        /* colours are premultiplied 0xAARRGGBB */
        public abstract void Fill(Matrix m, Rect r, uint color);
        public abstract void Image(Matrix m, Rect dest, Bitmap b, Rect src, double opacity);
        public abstract void Clip(Rect? screen);

        /* the whole tree: the application's root, then the open popups */
        public void DrawTree()
        {
            var root = Application.Current?.RootVisual;
            var dc = new DrawingContext(this);
            if (root != null) Draw(root, Matrix.Identity, 1, null, dc);
            foreach (var p in System.Windows.Controls.Primitives.Popup.Open)
                if (p.Child != null) Draw(p.Child, p.PlacementMatrix(), 1, null, dc);
            Clip(null);
            Layout.Drawn();
        }

        /* one element and what it holds, at the target's origin (UIElementRenderer) */
        public void DrawElement(UIElement e)
        {
            var dc = new DrawingContext(this);
            var m = e.LocalMatrix();
            Matrix back = m.TryInvert(out var inv) ? inv : Matrix.Identity;
            Draw(e, back, 1, null, dc);
            Clip(null);
        }

        internal static void Draw(UIElement e, Matrix parent, double opacity, Rect? clip, DrawingContext dc)
        {
            if (e.Visibility != Visibility.Visible) return;
            double op = opacity * e.Opacity;
            if (op <= 0.002) return;
            var m = e.LocalMatrix().Then(parent);
            if (e.Clip is RectangleGeometry rg)
            {
                var r = System.Windows.Media.Transform.Bounds(m, rg.Rect);
                if (clip.HasValue) r.Intersect(clip.Value);
                clip = r;
                if (r.IsEmpty) return;
            }
            dc.Set(m, op, clip);
            try { e.Render(dc); }
            catch (Exception x) { Log.Write("drawing " + e.GetType().Name + ": " + x.Message); }
            var kids = e.VisualChildren;
            if (e is System.Windows.Controls.Panel)
            {
                var list = new List<UIElement>(kids);
                if (list.Exists(c => System.Windows.Controls.Canvas.GetZIndex(c) != 0))
                {
                    var order = new List<(int z, int i, UIElement c)>();
                    for (int i = 0; i < list.Count; i++) order.Add((System.Windows.Controls.Canvas.GetZIndex(list[i]), i, list[i]));
                    order.Sort((a, b) => a.z != b.z ? a.z.CompareTo(b.z) : a.i.CompareTo(b.i));
                    kids = order.ConvertAll(o => o.c);
                }
            }
            foreach (var c in kids) Draw(c, m, op, clip, dc);
        }
    }

    /* an element's drawing: its matrix to the screen, its opacity and clip */
    public sealed class DrawingContext
    {
        readonly Renderer r;
        Matrix m; double opacity; Rect? clip, set; bool clipSet;
        internal DrawingContext(Renderer r) { this.r = r; }
        internal void Set(Matrix m, double opacity, Rect? clip) { this.m = m; this.opacity = opacity; this.clip = clip; }
        void ApplyClip()
        {
            if (clipSet && set == clip) return;
            r.Clip(clip);
            set = clip; clipSet = true;
        }
        public double Opacity => opacity;

        public void Fill(Rect rect, Brush brush)
        {
            if (brush == null || rect.Width <= 0 || rect.Height <= 0) return;
            ApplyClip();
            switch (brush)
            {
                case SolidColorBrush s: { uint c = s.Solid(opacity); if ((c >> 24) != 0) r.Fill(m, rect, c); break; }
                case ImageBrush ib:
                    {
                        var b = ib.ImageSource?.Pixels;
                        if (b != null) Picture(b, rect, ib.Stretch, ib.AlignmentX, ib.AlignmentY, ib.Opacity);
                        break;
                    }
                case LinearGradientBrush lg:
                    {
                        // strips across the gradient's direction (mostly up-down or left-right in apps)
                        var sp = lg.StartPoint; var ep = lg.EndPoint;
                        if (lg.MappingMode == BrushMappingMode.Absolute) { sp = new Point(sp.X / rect.Width, sp.Y / rect.Height); ep = new Point(ep.X / rect.Width, ep.Y / rect.Height); }
                        bool vertical = Math.Abs(ep.Y - sp.Y) >= Math.Abs(ep.X - sp.X);
                        const int n = 24;
                        for (int i = 0; i < n; i++)
                        {
                            double f0 = (double)i / n, f1 = (double)(i + 1) / n, mid = (f0 + f1) / 2;
                            double t = vertical ? (mid - sp.Y) / (ep.Y - sp.Y) : (mid - sp.X) / (ep.X - sp.X);
                            if (double.IsNaN(t) || double.IsInfinity(t)) t = 0;
                            uint c = lg.At(Math.Clamp(t, 0, 1), opacity);
                            var part = vertical ? new Rect(rect.X, rect.Y + rect.Height * f0, rect.Width, rect.Height * (f1 - f0) + 0.5)
                                                : new Rect(rect.X + rect.Width * f0, rect.Y, rect.Width * (f1 - f0) + 0.5, rect.Height);
                            if ((c >> 24) != 0) r.Fill(m, part, c);
                        }
                        break;
                    }
                default: { uint c = brush.Solid(opacity); if ((c >> 24) != 0) r.Fill(m, rect, c); break; }
            }
        }

        public void Picture(Bitmap b, Rect area, Stretch stretch, AlignmentX ax = AlignmentX.Center, AlignmentY ay = AlignmentY.Center, double extraOpacity = 1)
        {
            if (b == null || b.Width == 0 || b.Height == 0 || area.Width <= 0 || area.Height <= 0) return;
            ApplyClip();
            var dest = Place(b.Width, b.Height, area, stretch, ax, ay, out var src);
            r.Image(m, dest, b, src, opacity * extraOpacity);
        }
        /* where a picture of w x h goes in area when stretched so (and the part of it shown) */
        internal static Rect Place(double w, double h, Rect area, Stretch stretch, AlignmentX ax, AlignmentY ay, out Rect src)
        {
            src = new Rect(0, 0, w, h);
            double dw = w, dh = h;
            switch (stretch)
            {
                case Stretch.Fill: dw = area.Width; dh = area.Height; break;
                case Stretch.Uniform: { double s = Math.Min(area.Width / w, area.Height / h); dw = w * s; dh = h * s; break; }
                case Stretch.UniformToFill: { double s = Math.Max(area.Width / w, area.Height / h); dw = w * s; dh = h * s; break; }
            }
            double x = area.X + (ax == AlignmentX.Left ? 0 : ax == AlignmentX.Right ? area.Width - dw : (area.Width - dw) / 2);
            double y = area.Y + (ay == AlignmentY.Top ? 0 : ay == AlignmentY.Bottom ? area.Height - dh : (area.Height - dh) / 2);
            var dest = new Rect(x, y, dw, dh);
            // cut what falls outside the area (UniformToFill, a picture larger than its place)
            var shown = dest; shown.Intersect(area);
            if (shown.IsEmpty) { src = new Rect(0, 0, 0, 0); return new Rect(0, 0, 0, 0); }
            if (shown != dest)
            {
                double sx = w / dw, sy = h / dh;
                src = new Rect((shown.X - dest.X) * sx, (shown.Y - dest.Y) * sy, shown.Width * sx, shown.Height * sy);
                dest = shown;
            }
            return dest;
        }

        public void Bitmap(Bitmap b, Rect dest)
        {
            if (b == null) return;
            ApplyClip();
            r.Image(m, dest, b, new Rect(0, 0, b.Width, b.Height), opacity);
        }

        /* a border of thickness t around rect */
        public void Frame(Rect rect, Thickness t, Brush brush)
        {
            if (brush == null) return;
            if (t.Top > 0) Fill(new Rect(rect.X, rect.Y, rect.Width, Math.Min(t.Top, rect.Height)), brush);
            if (t.Bottom > 0) Fill(new Rect(rect.X, Math.Max(rect.Y, rect.Bottom - t.Bottom), rect.Width, Math.Min(t.Bottom, rect.Height)), brush);
            double y = rect.Y + t.Top, h = Math.Max(0, rect.Height - t.Top - t.Bottom);
            if (t.Left > 0) Fill(new Rect(rect.X, y, Math.Min(t.Left, rect.Width), h), brush);
            if (t.Right > 0) Fill(new Rect(Math.Max(rect.X, rect.Right - t.Right), y, Math.Min(t.Right, rect.Width), h), brush);
        }
    }

    /* text: measured and drawn by GDI into a picture of its coverage, coloured */
    public static class Text
    {
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct BITMAPINFOHEADER { public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant; }
        [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32", CharSet = CharSet.Unicode)] static extern IntPtr CreateFontW(int h, int w, int esc, int orient, int weight, uint italic, uint underline, uint strike, uint charset, uint outPrec, uint clipPrec, uint quality, uint pitch, string face);
        [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32")] static extern uint SetTextColor(IntPtr hdc, uint c);
        [DllImport("gdi32")] static extern int SetBkMode(IntPtr hdc, int mode);
        [DllImport("gdi32")] static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32", CharSet = CharSet.Unicode)] static extern int AddFontResourceExW(string name, uint fl, IntPtr res);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int DrawTextW(IntPtr hdc, string s, int n, ref RECT r, uint format);
        const uint DT_CENTER = 1, DT_RIGHT = 2, DT_WORDBREAK = 0x10, DT_CALCRECT = 0x400, DT_NOPREFIX = 0x800, DT_EXPANDTABS = 0x40, DT_EDITCONTROL = 0x2000;

        static readonly object gdi = new object();
        static readonly Dictionary<string, IntPtr> fonts = new Dictionary<string, IntPtr>();
        static readonly HashSet<string> loaded = new HashSet<string>();
        static IntPtr dc;

        /* the GDI face for a Silverlight font family ("Segoe WP Semibold", "/Fonts/x.ttf#Name", "Arial, Segoe WP") */
        static (string face, int weight) Face(FontFamily family, int weight)
        {
            string src = family?.Source ?? "Segoe WP";
            src = src.Split(',')[0].Trim();
            int hash = src.IndexOf('#');
            if (hash >= 0)
            {
                string file = src.Substring(0, hash), name = src.Substring(hash + 1);
                lock (loaded)
                    if (file.Length > 0 && loaded.Add(file))
                    {
                        try
                        {
                            string path = Resources.FilePath(new Uri(file, UriKind.RelativeOrAbsolute));
                            if (path != null) AddFontResourceExW(path, 0x10 /* FR_PRIVATE */, IntPtr.Zero);
                            else Log.Write("font " + file + " not found");
                        }
                        catch (Exception e) { Log.Write("font " + file + ": " + e.Message); }
                    }
                return (name, weight);
            }
            if (src.StartsWith("Segoe WP", StringComparison.OrdinalIgnoreCase) || src.StartsWith("Segoe UI", StringComparison.OrdinalIgnoreCase) || src == "Portable User Interface")
            {
                string rest = src.Length > 8 ? src.Substring(8).Trim().ToLowerInvariant() : "";
                if (rest == "light") weight = Math.Min(weight, 300);
                else if (rest == "semilight") weight = 350;
                else if (rest == "semibold") weight = Math.Max(weight, 600);
                else if (rest == "bold") weight = Math.Max(weight, 700);
                else if (rest == "black") weight = 900;
                return ("Segoe UI", weight);
            }
            return (src, weight);
        }

        static IntPtr Font(FontFamily family, double size, FontWeight weight, FontStyle style)
        {
            var (face, w) = Face(family, ((FontWeight)weight).Value);
            int px = Math.Max(1, (int)Math.Round(size));
            string key = face + "|" + px + "|" + w + "|" + style.Italic;
            if (!fonts.TryGetValue(key, out var f))
                fonts[key] = f = CreateFontW(-px, 0, 0, 0, w, style.Italic ? 1u : 0u, 0, 0, 1 /* DEFAULT_CHARSET */, 4 /* OUT_TT_PRECIS */, 0, 4 /* ANTIALIASED_QUALITY */, 0, face);
            return f;
        }

        static uint Format(TextWrapping wrap, TextAlignment align)
            => DT_NOPREFIX | DT_EXPANDTABS | (wrap != TextWrapping.NoWrap ? DT_WORDBREAK | DT_EDITCONTROL : 0)
               | (align == TextAlignment.Center ? DT_CENTER : align == TextAlignment.Right ? DT_RIGHT : 0);

        public static Size Measure(string text, FontFamily family, double size, FontWeight weight, FontStyle style, double wrapWidth, TextWrapping wrap)
        {
            if (string.IsNullOrEmpty(text)) return new Size(0, Math.Ceiling(size * 1.33));
            lock (gdi)
            {
                if (dc == IntPtr.Zero) dc = CreateCompatibleDC(IntPtr.Zero);
                SelectObject(dc, Font(family, size, weight, style));
                var r = new RECT { Right = wrap != TextWrapping.NoWrap && !double.IsInfinity(wrapWidth) ? Math.Max(1, (int)wrapWidth) : 0 };
                DrawTextW(dc, text, text.Length, ref r, Format(wrap, TextAlignment.Left) | DT_CALCRECT);
                return new Size(r.Right - r.Left, r.Bottom - r.Top);
            }
        }

        /* the text in color (premultiplied ARGB) on a w x h picture, wrapped and aligned within it */
        public static Bitmap Draw(string text, FontFamily family, double size, FontWeight weight, FontStyle style, int w, int h, TextWrapping wrap, TextAlignment align, Color color)
        {
            w = Math.Max(1, Math.Min(w, 4096)); h = Math.Max(1, Math.Min(h, 4096));
            var b = new Bitmap(w, h);
            if (string.IsNullOrEmpty(text)) return b;
            lock (gdi)
            {
                if (dc == IntPtr.Zero) dc = CreateCompatibleDC(IntPtr.Zero);
                var bmi = new BITMAPINFOHEADER { biSize = Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
                var dib = CreateDIBSection(dc, ref bmi, 0, out var bits, IntPtr.Zero, 0);
                if (dib == IntPtr.Zero) return b;
                var old = SelectObject(dc, dib);
                SelectObject(dc, Font(family, size, weight, style));
                SetTextColor(dc, 0xFFFFFF);
                SetBkMode(dc, 1 /* TRANSPARENT */);
                var r = new RECT { Right = w, Bottom = h };
                DrawTextW(dc, text, text.Length, ref r, Format(wrap, align));
                var px = new int[w * h];
                Marshal.Copy(bits, px, 0, px.Length);
                SelectObject(dc, old);
                DeleteObject(dib);
                for (int i = 0; i < px.Length; i++)
                {
                    int v = px[i];
                    int cov = Math.Max((v >> 16) & 255, Math.Max((v >> 8) & 255, v & 255));
                    if (cov == 0) continue;
                    int a = cov * color.A / 255;
                    b.Pixels[i] = (a << 24) | ((color.R * a / 255) << 16) | ((color.G * a / 255) << 8) | (color.B * a / 255);
                }
            }
            return b;
        }
    }

    /* the renderer of WriteableBitmap.Render: draws into the bitmap's own pixels */
    internal sealed class SoftwareRenderer : Renderer
    {
        readonly Bitmap target;
        Rect? clip;
        SoftwareRenderer(Bitmap target) { this.target = target; }

        public static void Draw(UIElement e, Matrix m, Bitmap target)
        {
            Layout.Update();
            var r = new SoftwareRenderer(target);
            // the element where it is, less its own place in its parent: the transform given places it
            var local = e.LocalMatrix();
            var place = local.TryInvert(out var inv) ? inv : Matrix.Identity;
            Renderer.Draw(e, place.Then(m), 1, null, new DrawingContext(r));
            target.Version++;
        }

        public override void Clip(Rect? screen) { clip = screen; }

        public override void Fill(Matrix m, Rect rect, uint color)
        {
            var b = System.Windows.Media.Transform.Bounds(m, rect);
            if (clip.HasValue) b.Intersect(clip.Value);
            b.Intersect(new Rect(0, 0, target.Width, target.Height));
            if (b.IsEmpty) return;
            for (int y = (int)b.Top; y < (int)Math.Ceiling(b.Bottom); y++)
                for (int x = (int)b.Left; x < (int)Math.Ceiling(b.Right); x++)
                    Blend(y * target.Width + x, color);
        }

        public override void Image(Matrix m, Rect dest, Bitmap b, Rect src, double opacity)
        {
            if (!m.TryInvert(out var inv) || dest.Width <= 0 || dest.Height <= 0) return;
            var box = System.Windows.Media.Transform.Bounds(m, dest);
            if (clip.HasValue) box.Intersect(clip.Value);
            box.Intersect(new Rect(0, 0, target.Width, target.Height));
            if (box.IsEmpty) return;
            uint op = (uint)Math.Clamp(opacity * 256, 0, 256);
            for (int y = (int)box.Top; y < (int)Math.Ceiling(box.Bottom); y++)
                for (int x = (int)box.Left; x < (int)Math.Ceiling(box.Right); x++)
                {
                    var p = inv.Transform(new Point(x + 0.5, y + 0.5));
                    if (p.X < dest.X || p.Y < dest.Y || p.X >= dest.Right || p.Y >= dest.Bottom) continue;
                    int sx = (int)(src.X + (p.X - dest.X) / dest.Width * src.Width), sy = (int)(src.Y + (p.Y - dest.Y) / dest.Height * src.Height);
                    if (sx < 0 || sy < 0 || sx >= b.Width || sy >= b.Height) continue;
                    uint c = (uint)b.Pixels[sy * b.Width + sx];
                    if (op < 256) c = ((((c >> 24) * op) >> 8) << 24) | (((((c >> 16) & 255) * op) >> 8) << 16) | (((((c >> 8) & 255) * op) >> 8) << 8) | (((c & 255) * op) >> 8);
                    Blend(y * target.Width + x, c);
                }
        }

        void Blend(int i, uint c)
        {
            uint a = c >> 24;
            if (a == 0) return;
            if (a == 255) { target.Pixels[i] = (int)c; return; }
            uint d = (uint)target.Pixels[i], k = 255 - a;
            uint ra = a + (d >> 24) * k / 255, rr = ((c >> 16) & 255) + ((d >> 16) & 255) * k / 255,
                 rg = ((c >> 8) & 255) + ((d >> 8) & 255) * k / 255, rb = (c & 255) + (d & 255) * k / 255;
            target.Pixels[i] = (int)((Math.Min(ra, 255) << 24) | (Math.Min(rr, 255) << 16) | (Math.Min(rg, 255) << 8) | Math.Min(rb, 255));
        }
    }
}
