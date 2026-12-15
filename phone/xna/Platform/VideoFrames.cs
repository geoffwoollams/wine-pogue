// A page's video pictures: the Windows Runtime's MediaPlayer (frame server mode) copies each one into a Direct3D
// texture of ours, read back into the MediaElement's bitmap (two, one filled while the other is drawn).
using System;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;
using WinePogue.Phone;
using WinePogue.Phone.Native;
using static WinePogue.Phone.Native.D3D11;
using static WinePogue.Phone.Native.D3DConst;

namespace Microsoft.Xna.Framework
{
    internal static unsafe class VideoCopier
    {
        static readonly Guid IID_IDXGISurface = new Guid("cafcb56c-6ac3-4889-bf47-9e23bbd260ec");
        [DllImport("d3d11.dll")] static extern int CreateDirect3D11SurfaceFromDXGISurface(IntPtr dxgiSurface, out IntPtr inspectable);

        sealed class Target
        {
            public int W, H;
            public IntPtr Texture, Staging;
            public Windows.Graphics.DirectX.Direct3D11.IDirect3DSurface Surface;
            public readonly Bitmap[] Bitmaps = new Bitmap[2];
            public int Next;
        }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<System.Windows.Controls.MediaElement, Target> targets = new();
        static bool failed;

        public static void Install() => VideoFrames.Copy = Copy;

        static void Copy(object o, System.Windows.Controls.MediaElement element)
        {
            if (failed || !(o is Windows.Media.Playback.MediaPlayer player)) return;
            var device = SharedGraphicsDeviceManager.Current?.GraphicsDevice ?? GraphicsDevice.Current;
            if (device == null) return;
            try
            {
                var s = player.PlaybackSession;
                int w = (int)s.NaturalVideoWidth, h = (int)s.NaturalVideoHeight;
                if (w <= 0 || h <= 0) return;
                lock (GraphicsDevice.Sync)
                {
                    var t = targets.GetValue(element, _ => new Target());
                    if (t.W != w || t.H != h) Make(device, t, w, h);
                    player.CopyFrameToVideoSurface(t.Surface);
                    CopyResource(device.Context, t.Staging, t.Texture);
                    D3D11_MAPPED_SUBRESOURCE m;
                    if (Map(device.Context, t.Staging, 0, MAP_READ, 0, &m) < 0) return;
                    var b = t.Bitmaps[t.Next];
                    t.Next ^= 1;
                    fixed (int* dst = b.Pixels)
                        for (int y = 0; y < h; y++)
                        {
                            uint* src = (uint*)((byte*)m.pData + y * m.RowPitch);
                            uint* row = (uint*)dst + y * w;
                            for (int x = 0; x < w; x++) row[x] = src[x] | 0xFF000000;   // B8G8R8A8 is our ARGB; video is opaque
                        }
                    Unmap(device.Context, t.Staging, 0);
                    b.Version++;
                    VideoFrames.Deliver(element, b);
                }
            }
            catch (Exception e)
            {
                failed = true;
                Log.Write("video pictures cannot be copied: " + e.Message);
            }
        }

        static void Make(GraphicsDevice device, Target t, int w, int h)
        {
            Com.SafeRelease(ref t.Texture);
            Com.SafeRelease(ref t.Staging);
            var desc = new D3D11_TEXTURE2D_DESC { Width = (uint)w, Height = (uint)h, MipLevels = 1, ArraySize = 1, Format = B8G8R8A8_UNORM, SampleCount = 1, Usage = USAGE_DEFAULT, BindFlags = BIND_RENDER_TARGET | BIND_SHADER_RESOURCE };
            IntPtr tex, staging;
            Com.Check(CreateTexture2D(device.Device, &desc, null, &tex), "CreateTexture2D (video)");
            desc.Usage = USAGE_STAGING; desc.BindFlags = 0; desc.CPUAccessFlags = CPU_ACCESS_READ;
            Com.Check(CreateTexture2D(device.Device, &desc, null, &staging), "CreateTexture2D (video staging)");
            t.Texture = tex; t.Staging = staging; t.W = w; t.H = h;
            Com.Check(Com.QueryInterface(tex, IID_IDXGISurface, out var dxgi), "IDXGISurface");
            int hr = CreateDirect3D11SurfaceFromDXGISurface(dxgi, out var insp);
            Com.Release(dxgi);
            Com.Check(hr, "CreateDirect3D11SurfaceFromDXGISurface");
            t.Surface = (Windows.Graphics.DirectX.Direct3D11.IDirect3DSurface)Marshal.GetObjectForIUnknown(insp);
            Marshal.Release(insp);
            t.Bitmaps[0] = new Bitmap(w, h);
            t.Bitmaps[1] = new Bitmap(w, h);
            Log.Write($"video pictures {w}x{h}");
        }
    }
}
