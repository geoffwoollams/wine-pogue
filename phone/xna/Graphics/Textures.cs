using System;
using System.IO;
using System.Runtime.CompilerServices;
using WinePogue.Phone;
using WinePogue.Phone.Native;
using static WinePogue.Phone.Native.D3D11;
using static WinePogue.Phone.Native.D3DConst;

namespace Microsoft.Xna.Framework.Graphics
{
    internal static class Formats
    {
        public static uint Dxgi(SurfaceFormat f)
            => f switch
            {
                SurfaceFormat.Color => R8G8B8A8_UNORM, SurfaceFormat.Dxt1 => BC1_UNORM, SurfaceFormat.Dxt3 => BC2_UNORM,
                SurfaceFormat.Dxt5 => BC3_UNORM, SurfaceFormat.NormalizedByte2 => R8G8_SNORM, SurfaceFormat.NormalizedByte4 => R8G8B8A8_SNORM,
                SurfaceFormat.Rgba1010102 => R10G10B10A2_UNORM, SurfaceFormat.Rg32 => R16G16_UNORM, SurfaceFormat.Rgba64 => R16G16B16A16_UNORM,
                SurfaceFormat.Alpha8 => A8_UNORM, SurfaceFormat.Single => R32_FLOAT, SurfaceFormat.Vector2 => R32G32_FLOAT,
                SurfaceFormat.Vector4 => R32G32B32A32_FLOAT, SurfaceFormat.HalfSingle => R16_FLOAT, SurfaceFormat.HalfVector2 => R16G16_FLOAT,
                SurfaceFormat.HalfVector4 => R16G16B16A16_FLOAT, SurfaceFormat.HdrBlendable => R16G16B16A16_FLOAT, _ => R8G8B8A8_UNORM,
            };
        public static bool Compressed(SurfaceFormat f) => f == SurfaceFormat.Dxt1 || f == SurfaceFormat.Dxt3 || f == SurfaceFormat.Dxt5;
        /* bytes of a pixel, or of a 4x4 block for the compressed formats */
        public static int Size(SurfaceFormat f)
            => f switch
            {
                SurfaceFormat.Dxt1 => 8, SurfaceFormat.Dxt3 => 16, SurfaceFormat.Dxt5 => 16,
                SurfaceFormat.Bgr565 or SurfaceFormat.Bgra5551 or SurfaceFormat.Bgra4444 or SurfaceFormat.NormalizedByte2 or SurfaceFormat.HalfSingle => 2,
                SurfaceFormat.Alpha8 => 1,
                SurfaceFormat.Rgba64 or SurfaceFormat.Vector2 or SurfaceFormat.HalfVector4 or SurfaceFormat.HdrBlendable => 8,
                SurfaceFormat.Vector4 => 16, _ => 4,
            };
        public static int Pitch(SurfaceFormat f, int width) => Compressed(f) ? Math.Max(1, (width + 3) / 4) * Size(f) : width * Size(f);
        public static int Rows(SurfaceFormat f, int height) => Compressed(f) ? Math.Max(1, (height + 3) / 4) : height;
        /* 16-bit formats kept as RGBA8 on the GPU (not every driver has them) */
        public static bool Packed16(SurfaceFormat f) => f == SurfaceFormat.Bgr565 || f == SurfaceFormat.Bgra5551 || f == SurfaceFormat.Bgra4444;
        public static unsafe byte[] Unpack16(SurfaceFormat f, byte* src, int count)
        {
            var o = new byte[count * 4];
            ushort* p = (ushort*)src;
            for (int i = 0; i < count; i++)
            {
                uint v = p[i], r, g, b, a;
                switch (f)
                {
                    case SurfaceFormat.Bgr565: r = (v >> 11) & 31; g = (v >> 5) & 63; b = v & 31; r = r * 255 / 31; g = g * 255 / 63; b = b * 255 / 31; a = 255; break;
                    case SurfaceFormat.Bgra5551: a = (v >> 15) != 0 ? 255u : 0; r = ((v >> 10) & 31) * 255 / 31; g = ((v >> 5) & 31) * 255 / 31; b = (v & 31) * 255 / 31; break;
                    default: a = ((v >> 12) & 15) * 17; r = ((v >> 8) & 15) * 17; g = ((v >> 4) & 15) * 17; b = (v & 15) * 17; break;
                }
                o[i * 4] = (byte)r; o[i * 4 + 1] = (byte)g; o[i * 4 + 2] = (byte)b; o[i * 4 + 3] = (byte)a;
            }
            return o;
        }
        public static uint Depth(DepthFormat f) => f == DepthFormat.Depth16 ? D16_UNORM : D24_UNORM_S8_UINT;
    }

    public abstract partial class Texture : GraphicsResource
    {
        internal IntPtr Resource, Srv;
        internal Texture() { }
        public SurfaceFormat Format { get; internal set; }
        public int LevelCount { get; internal set; }
        protected override void Dispose(bool disposing)
        {
            Com.SafeRelease(ref Srv);
            Com.SafeRelease(ref Resource);
            base.Dispose(disposing);
        }
    }

    public partial class Texture2D : Texture
    {
        public Texture2D(GraphicsDevice graphicsDevice, int width, int height) : this(graphicsDevice, width, height, false, SurfaceFormat.Color) { }
        public Texture2D(GraphicsDevice graphicsDevice, int width, int height, bool mipMap, SurfaceFormat format)
            : this(graphicsDevice, width, height, mipMap, format, 0) { }

        internal unsafe Texture2D(GraphicsDevice graphicsDevice, int width, int height, bool mipMap, SurfaceFormat format, uint extraBind)
        {
            GraphicsDevice = graphicsDevice ?? throw new ArgumentNullException(nameof(graphicsDevice));
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            Width = width; Height = height; Format = format;
            int levels = 1;
            if (mipMap) for (int s = Math.Max(width, height); s > 1; s >>= 1) levels++;
            LevelCount = levels;
            var desc = new D3D11_TEXTURE2D_DESC
            {
                Width = (uint)width, Height = (uint)height, MipLevels = (uint)levels, ArraySize = 1, Format = Formats.Dxgi(format),
                SampleCount = 1, Usage = USAGE_DEFAULT, BindFlags = BIND_SHADER_RESOURCE | extraBind,
            };
            IntPtr tex, srv;
            int hr = CreateTexture2D(graphicsDevice.Device, &desc, null, &tex);
            if (hr < 0 && format != SurfaceFormat.Color && !Formats.Compressed(format))
            {
                Log.Write($"no {format} textures here (0x{hr:x8})");
            }
            Com.Check(hr, $"CreateTexture2D {width}x{height} {format}");
            Resource = tex;
            Com.Check(CreateShaderResourceView(graphicsDevice.Device, tex, null, &srv), "CreateShaderResourceView");
            Srv = srv;
        }

        public int Width { get; }
        public int Height { get; }
        protected override void Dispose(bool disposing) { base.Dispose(disposing); }
        public Rectangle Bounds => new Rectangle(0, 0, Width, Height);

        public void SetData<T>(T[] data) where T : struct => SetData(0, null, data, 0, data.Length);
        public void SetData<T>(T[] data, int startIndex, int elementCount) where T : struct => SetData(0, null, data, startIndex, elementCount);
        public unsafe void SetData<T>(int level, Rectangle? rect, T[] data, int startIndex, int elementCount) where T : struct
        { lock (GraphicsDevice.Sync) {
            if (data == null) throw new ArgumentNullException(nameof(data));
            int w = Math.Max(1, Width >> level), h = Math.Max(1, Height >> level);
            var r = rect ?? new Rectangle(0, 0, w, h);
            int bytes = elementCount * Unsafe.SizeOf<T>(), pitch = Formats.Pitch(Format, r.Width), rows = Formats.Rows(Format, r.Height);
            if (bytes < pitch * rows) throw new ArgumentException($"{bytes} bytes are too few for {r.Width}x{r.Height} of {Format}");
            var box = new D3D11_BOX { left = (uint)r.X, top = (uint)r.Y, front = 0, right = (uint)(r.X + r.Width), bottom = (uint)(r.Y + r.Height), back = 1 };
            if (Formats.Compressed(Format))
            {
                box.right = (uint)Math.Min(w, (int)(r.X + ((r.Width + 3) & ~3)));
                box.bottom = (uint)Math.Min(h, (int)(r.Y + ((r.Height + 3) & ~3)));
                if (box.right <= box.left) box.right = box.left + (uint)r.Width;
            }
            using (var pin = Pin.Of(data, startIndex))
            {
                if (Formats.Packed16(Format))
                {
                    var rgba = Formats.Unpack16(Format, pin.Ptr, r.Width * r.Height);
                    fixed (byte* q = rgba)
                        UpdateSubresource(GraphicsDevice.Context, Resource, (uint)level, rect.HasValue ? &box : null, q, (uint)(r.Width * 4), 0);
                }
                else
                    UpdateSubresource(GraphicsDevice.Context, Resource, (uint)level, rect.HasValue ? &box : null, pin.Ptr, (uint)pitch, 0);
            }
        } }

        public void GetData<T>(T[] data) where T : struct => GetData(0, null, data, 0, data.Length);
        public void GetData<T>(T[] data, int startIndex, int elementCount) where T : struct => GetData(0, null, data, startIndex, elementCount);
        public unsafe void GetData<T>(int level, Rectangle? rect, T[] data, int startIndex, int elementCount) where T : struct
        { lock (GraphicsDevice.Sync) {
            if (data == null) throw new ArgumentNullException(nameof(data));
            int w = Math.Max(1, Width >> level), h = Math.Max(1, Height >> level);
            var r = rect ?? new Rectangle(0, 0, w, h);
            var desc = new D3D11_TEXTURE2D_DESC
            {
                Width = (uint)w, Height = (uint)h, MipLevels = 1, ArraySize = 1, Format = Formats.Dxgi(Format), SampleCount = 1,
                Usage = USAGE_STAGING, CPUAccessFlags = CPU_ACCESS_READ,
            };
            IntPtr staging;
            Com.Check(CreateTexture2D(GraphicsDevice.Device, &desc, null, &staging), "CreateTexture2D (staging)");
            try
            {
                CopySubresourceRegion(GraphicsDevice.Context, staging, 0, 0, 0, 0, Resource, (uint)level, null);
                D3D11_MAPPED_SUBRESOURCE m;
                Com.Check(Map(GraphicsDevice.Context, staging, 0, MAP_READ, 0, &m), "Map (staging)");
                var gpuFormat = Formats.Packed16(Format) ? SurfaceFormat.Color : Format;
                if (gpuFormat != Format) Stub.Missing("Texture2D.GetData of " + Format);
                int pitch = Formats.Pitch(gpuFormat, r.Width), rows = Formats.Rows(gpuFormat, r.Height), size = Formats.Size(gpuFormat);
                int max = elementCount * Unsafe.SizeOf<T>();
                using (var pin = Pin.Of(data, startIndex))
                {
                    int done = 0;
                    int y0 = Formats.Compressed(gpuFormat) ? r.Y / 4 : r.Y, x0 = Formats.Compressed(gpuFormat) ? r.X / 4 * size : r.X * size;
                    for (int y = 0; y < rows && done < max; y++)
                    {
                        int n = Math.Min(pitch, max - done);
                        Buffer.MemoryCopy((byte*)m.pData + (y0 + y) * m.RowPitch + x0, pin.Ptr + done, n, n);
                        done += n;
                    }
                }
                Unmap(GraphicsDevice.Context, staging, 0);
            }
            finally { Com.Release(staging); }
        } }

        public static Texture2D FromStream(GraphicsDevice graphicsDevice, Stream stream)
        {
            var (pixels, w, h) = Images.Decode(stream);
            var t = new Texture2D(graphicsDevice, w, h);
            t.SetData(pixels);
            return t;
        }
        public static Texture2D FromStream(GraphicsDevice graphicsDevice, Stream stream, int width, int height, bool zoom)
        {
            var (pixels, w, h) = Images.Decode(stream);
            var (scaled, sw, sh) = Images.Scale(pixels, w, h, width, height, zoom);
            var t = new Texture2D(graphicsDevice, sw, sh);
            t.SetData(scaled);
            return t;
        }
        public void SaveAsJpeg(Stream stream, int width, int height) => Save(stream, width, height, false);
        public void SaveAsPng(Stream stream, int width, int height) => Save(stream, width, height, true);
        void Save(Stream stream, int width, int height, bool png)
        {
            var px = new byte[Width * Height * 4];
            if (Format == SurfaceFormat.Color) GetData(px);
            var (scaled, w, h) = Images.Scale(px, Width, Height, width, height, false);
            Images.Encode(stream, scaled, w, h, png);
        }
    }

    public partial class RenderTarget2D : Texture2D
    {
        internal IntPtr Rtv, Dsv, DepthTexture;

        public RenderTarget2D(GraphicsDevice graphicsDevice, int width, int height)
            : this(graphicsDevice, width, height, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.DiscardContents) { }
        public RenderTarget2D(GraphicsDevice graphicsDevice, int width, int height, bool mipMap, SurfaceFormat preferredFormat, DepthFormat preferredDepthFormat)
            : this(graphicsDevice, width, height, mipMap, preferredFormat, preferredDepthFormat, 0, RenderTargetUsage.DiscardContents) { }
        public unsafe RenderTarget2D(GraphicsDevice graphicsDevice, int width, int height, bool mipMap, SurfaceFormat preferredFormat,
                                     DepthFormat preferredDepthFormat, int preferredMultiSampleCount, RenderTargetUsage usage)
            : base(graphicsDevice, width, height, mipMap, Renderable(preferredFormat), BIND_RENDER_TARGET)
        {
            DepthStencilFormat = preferredDepthFormat;
            MultiSampleCount = 0;
            RenderTargetUsage = usage;
            IntPtr rtv;
            Com.Check(CreateRenderTargetView(graphicsDevice.Device, Resource, null, &rtv), "CreateRenderTargetView");
            Rtv = rtv;
            if (preferredDepthFormat != DepthFormat.None)
            {
                var desc = new D3D11_TEXTURE2D_DESC
                {
                    Width = (uint)width, Height = (uint)height, MipLevels = 1, ArraySize = 1, Format = Formats.Depth(preferredDepthFormat),
                    SampleCount = 1, Usage = USAGE_DEFAULT, BindFlags = BIND_DEPTH_STENCIL,
                };
                IntPtr tex, dsv;
                Com.Check(CreateTexture2D(graphicsDevice.Device, &desc, null, &tex), "CreateTexture2D (depth)");
                DepthTexture = tex;
                Com.Check(CreateDepthStencilView(graphicsDevice.Device, tex, null, &dsv), "CreateDepthStencilView");
                Dsv = dsv;
            }
        }
        /* the formats the phone could draw into; others become Color */
        static SurfaceFormat Renderable(SurfaceFormat f) => Formats.Compressed(f) || f == SurfaceFormat.Bgra4444 || f == SurfaceFormat.Bgra5551 || f == SurfaceFormat.Alpha8 ? SurfaceFormat.Color : f;

        public DepthFormat DepthStencilFormat { get; }
        public int MultiSampleCount { get; }
        public RenderTargetUsage RenderTargetUsage { get; }
        public bool IsContentLost => false;
        public event EventHandler<EventArgs> ContentLost;
        protected override void Dispose(bool disposing)
        {
            Com.SafeRelease(ref Rtv);
            Com.SafeRelease(ref Dsv);
            Com.SafeRelease(ref DepthTexture);
            base.Dispose(disposing);
        }
    }

    public partial struct RenderTargetBinding
    {
        readonly Texture target;
        readonly int face;
        public RenderTargetBinding(RenderTarget2D renderTarget) { target = renderTarget ?? throw new ArgumentNullException(nameof(renderTarget)); face = 0; }
        public RenderTargetBinding(RenderTargetCube renderTarget, CubeMapFace cubeMapFace) { target = renderTarget; face = (int)cubeMapFace; }
        public Texture RenderTarget => target;
        public CubeMapFace CubeMapFace => (CubeMapFace)face;
        public static implicit operator RenderTargetBinding(RenderTarget2D renderTarget) => new RenderTargetBinding(renderTarget);
    }

    /* decoding and encoding pictures (Texture2D.FromStream, SaveAsPng/Jpeg) with the Windows Runtime's codecs */
    internal static class Images
    {
        public static (byte[] pixels, int w, int h) Decode(Stream stream)
        {
            try { return DecodeCore(stream); }
            catch (Exception e) { Log.Write("picture could not be read: " + e.Message); throw; }
        }
        static (byte[] pixels, int w, int h) DecodeCore(Stream stream)
        {
            var ms = new MemoryStream();
            stream.CopyTo(ms);
            ms.Position = 0;
            var ras = System.IO.WindowsRuntimeStreamExtensions.AsRandomAccessStream(ms);
            var dec = System.WindowsRuntimeSystemExtensions.AsTask(Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(ras)).GetAwaiter().GetResult();
            var data = System.WindowsRuntimeSystemExtensions.AsTask(dec.GetPixelDataAsync(Windows.Graphics.Imaging.BitmapPixelFormat.Rgba8,
                Windows.Graphics.Imaging.BitmapAlphaMode.Straight, new Windows.Graphics.Imaging.BitmapTransform(),
                Windows.Graphics.Imaging.ExifOrientationMode.IgnoreExifOrientation, Windows.Graphics.Imaging.ColorManagementMode.DoNotColorManage)).GetAwaiter().GetResult();
            return (data.DetachPixelData(), (int)dec.PixelWidth, (int)dec.PixelHeight);
        }
        public static void Encode(Stream stream, byte[] rgba, int w, int h, bool png)
        {
            var mem = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            var id = png ? Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId : Windows.Graphics.Imaging.BitmapEncoder.JpegEncoderId;
            var enc = System.WindowsRuntimeSystemExtensions.AsTask(Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(id, mem)).GetAwaiter().GetResult();
            enc.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Rgba8, Windows.Graphics.Imaging.BitmapAlphaMode.Straight, (uint)w, (uint)h, 96, 96, rgba);
            System.WindowsRuntimeSystemExtensions.AsTask(enc.FlushAsync()).GetAwaiter().GetResult();
            mem.Seek(0);
            System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(mem).CopyTo(stream);
        }
        /* to width x height keeping the shape: inside it, or (zoom) filling it and cut */
        public static (byte[], int, int) Scale(byte[] px, int w, int h, int width, int height, bool zoom)
        {
            if (width <= 0 || height <= 0 || (width == w && height == h)) return (px, w, h);
            float s = zoom ? Math.Max((float)width / w, (float)height / h) : Math.Min((float)width / w, (float)height / h);
            int nw = zoom ? width : Math.Max(1, (int)(w * s)), nh = zoom ? height : Math.Max(1, (int)(h * s));
            var o = new byte[nw * nh * 4];
            float ox = zoom ? (w * s - nw) / 2 : 0, oy = zoom ? (h * s - nh) / 2 : 0;
            for (int y = 0; y < nh; y++)
                for (int x = 0; x < nw; x++)
                {
                    int sx = Math.Clamp((int)((x + ox) / s), 0, w - 1), sy = Math.Clamp((int)((y + oy) / s), 0, h - 1);
                    Buffer.BlockCopy(px, (sy * w + sx) * 4, o, (y * nw + x) * 4, 4);
                }
            return (o, nw, nh);
        }
    }
}
