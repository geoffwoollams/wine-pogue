// Silverlight apps (and Silverlight + XNA games) in the phone's window: the UI thread's loop runs the dispatcher,
// layout, input and the GameTimers, and draws the pages with Direct3D, unless the game has taken the screen
// (SetSharingMode(true)): then its GameTimer.Draw draws it, as on the phone.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework.Input.Touch;
using WinePogue.Phone;
using SW = System.Windows;
using XColor = Microsoft.Xna.Framework.Color;
using Rect = System.Windows.Rect;

namespace Microsoft.Xna.Framework
{
    internal sealed class SilverlightLoop : IPhoneLoop
    {
        readonly Func<SW.Application> start;
        SW.Application app;
        bool exiting;
        GraphicsDevice ownDevice;
        D3DRenderer renderer;
        readonly Stopwatch clock = Stopwatch.StartNew();
        TimeSpan lastFrame;
        internal static bool Sharing;
        internal static SilverlightLoop Current;
        readonly Dictionary<int, bool> down = new Dictionary<int, bool>();

        public SilverlightLoop(Func<SW.Application> start) { this.start = start; Current = this; }
        public string Name => "Silverlight app " + (app?.GetType().FullName ?? "");
        public bool Exiting => exiting;
        public void SetActive(bool active) { }

        public void Start()
        {
            UiThread.Claim();
            VideoCopier.Install();
            AppHost.Quit = () => { exiting = true; PhoneView.Quit(); };
            // the phone turns with the page: Windows hears of it (full screen, the phone's screen in the middle turns)
            WinePogue.Phone.Screen.Changed += Turned;
            try { app = start(); }
            catch (Exception e)
            {
                var x = e is System.Reflection.TargetInvocationException t && t.InnerException != null ? t.InnerException : e;
                Log.Write("the app could not start: " + x);
                if (!AppHost.Unhandled(x)) { exiting = true; }
            }
        }

        static bool? turnedLandscape;
        static void Turned()
        {
            bool landscape = WinePogue.Phone.Screen.Landscape;
            if (turnedLandscape == landscape) return;
            turnedLandscape = landscape;
            try
            {
                Windows.Graphics.Display.DisplayInformation.AutoRotationPreferences = landscape
                    ? Windows.Graphics.Display.DisplayOrientations.Landscape | Windows.Graphics.Display.DisplayOrientations.LandscapeFlipped
                    : Windows.Graphics.Display.DisplayOrientations.Portrait;
            }
            catch (Exception e) { Log.Write("AutoRotationPreferences: " + e.Message); }
        }

        GraphicsDevice Device
        {
            get
            {
                var d = SharedGraphicsDeviceManager.Current?.GraphicsDevice ?? GraphicsDevice.Current;
                if (d != null && !d.IsDisposed) return d;
                if (ownDevice == null)
                {
                    var pp = new PresentationParameters { BackBufferWidth = (int)Layout.Screen.Width, BackBufferHeight = (int)Layout.Screen.Height, DepthStencilFormat = DepthFormat.Depth24Stencil8 };
                    ownDevice = new GraphicsDevice(GraphicsAdapter.DefaultAdapter, GraphicsProfile.Reach, pp);
                }
                return ownDevice;
            }
        }

        static readonly bool trace = Environment.GetEnvironmentVariable("POGUE_PHONE_TRACE") == "1";
        int frames;
        void T(string s) { if (trace && frames < 5) Log.Write("frame " + frames + ": " + s); }

        public void Tick()
        {
            var now = clock.Elapsed;
            try
            {
                T("pump");
                UiThread.Pump();
                T("input");
                Input.GamePad.PollControllers();
                TouchPanel.NextFrame();
                FrameworkDispatcher.Update();
                PointerInput.Tick();
                T("layout");
                Layout.Update();
                T("timers");
                GameTimer.RunAll(now);
                T("draw");
                if (exiting) return;
                var device = Device;
                FitBackBuffer(device);
                if (!Sharing)
                {
                    bool native = NativeBackground.Active;
                    if (native || Layout.NeedsDrawing || GameTimer.Drew)
                    {
                        lock (GraphicsDevice.Sync)
                        {
                            device.SetRenderTarget(null);
                            device.Clear(new XColor(0, 0, 0, 255));
                            var layer = native ? NativeBackground.Draw(device) : null;
                            renderer ??= new D3DRenderer(device);
                            renderer.Begin(device.PresentationParameters.BackBufferWidth, device.PresentationParameters.BackBufferHeight, Layout.Screen);
                            if (layer != null) renderer.Texture(NativeBackground.ToPage(), NativeBackground.PageRect, layer);
                            renderer.DrawTree();
                            renderer.End();
                        }
                        device.Present();
                    }
                }
                else if (GameTimer.Drew) device.Present();
                GameTimer.Drew = false;
            }
            catch (Exception e)
            {
                if (!AppHost.Unhandled(e)) { Log.Write("the app stopped: " + e); exiting = true; return; }
            }
            T("done"); frames++;
            // about 60 frames a second
            var spent = clock.Elapsed - now;
            int wait = 16 - (int)spent.TotalMilliseconds;
            if (wait > 1) System.Threading.Thread.Sleep(wait);
            lastFrame = now;
        }

        /* the pages' screen is the back buffer when the app has no device of its own size */
        void FitBackBuffer(GraphicsDevice d)
        {
            if (d != ownDevice && SharedGraphicsDeviceManager.Current != null) return;
            var pp = d.PresentationParameters;
            int w = (int)Layout.Screen.Width, h = (int)Layout.Screen.Height;
            if (pp.BackBufferWidth == w && pp.BackBufferHeight == h) return;
            pp.BackBufferWidth = w; pp.BackBufferHeight = h;
            d.Reset(pp);
        }

        public void End()
        {
            try { if (app != null) AppHost.Exiting(app); } catch (Exception e) { Log.Write("closing: " + e.Message); }
        }

        /* back buffer pixels to the pages' screen */
        SW.Point ToScreen(Vector2 p)
        {
            var d = SharedGraphicsDeviceManager.Current?.GraphicsDevice ?? ownDevice ?? GraphicsDevice.Current;
            if (d == null) return new SW.Point(p.X, p.Y);
            var pp = d.PresentationParameters;
            return new SW.Point(p.X * Layout.Screen.Width / Math.Max(1, pp.BackBufferWidth), p.Y * Layout.Screen.Height / Math.Max(1, pp.BackBufferHeight));
        }

        public void Pointer(int id, TouchLocationState state, Vector2 pos, bool contact)
        {
            var p = ToScreen(pos);
            if (NativeBackground.Active && contact)
            {
                uint pid = (uint)id;
                if (state == TouchLocationState.Pressed && down.Count == 0) PointerArgs.Primary = pid;
                var n = NativeBackground.FromPage(p);
                if (state != TouchLocationState.Moved) Log.Trace($"native background pointer {state}: page {p.X:0},{p.Y:0} -> {n.X:0},{n.Y:0}");
                try { Manipulation.Raise(state == TouchLocationState.Pressed ? 1 : state == TouchLocationState.Released ? 2 : 0, pid, (float)n.X, (float)n.Y, state != TouchLocationState.Released); }
                catch (Exception e) { Log.Write("native background pointer: " + e.Message); }
            }
            try
            {
                switch (state)
                {
                    case TouchLocationState.Pressed: down[id] = true; PointerInput.Down(id, p.X, p.Y); break;
                    case TouchLocationState.Moved:
                        if (contact && down.ContainsKey(id)) PointerInput.Move(id, p.X, p.Y);
                        else PointerInput.Hover(p.X, p.Y);
                        break;
                    case TouchLocationState.Released: if (down.Remove(id)) PointerInput.Up(id, p.X, p.Y); break;
                }
            }
            catch (Exception e) { if (!AppHost.Unhandled(e)) throw; }
        }
        public void Key(Windows.System.VirtualKey key, bool isDown)
        {
            if (PhoneView.IsBack(key)) { Input.GamePad.BackKey(isDown); if (isDown) Back(); return; }
            try { PointerInput.KeyChanged((int)key, isDown); } catch (Exception e) { if (!AppHost.Unhandled(e)) throw; }
        }
        public void Character(char c) { try { PointerInput.Character(c); } catch (Exception e) { if (!AppHost.Unhandled(e)) throw; } }
        public void Back()
        {
            bool taken;
            try { taken = WinePogue.Phone.Screen.Back?.Invoke() ?? false; }
            catch (Exception e) { taken = AppHost.Unhandled(e); }
            if (!taken) { Log.Write("back key: the app ends"); exiting = true; PhoneView.Quit(); }
        }
        public void Wheel(Vector2 pos, int delta) { var p = ToScreen(pos); PointerInput.Wheel(p.X, p.Y, delta); }
    }

    /* the pages drawn with Direct3D: textured, coloured quads in batches, premultiplied alpha, scissor clips */
    internal sealed class D3DRenderer : Renderer
    {
        readonly GraphicsDevice device;
        readonly BasicEffect effect;
        readonly Texture2D white;
        readonly List<VertexPositionColorTexture> quads = new List<VertexPositionColorTexture>();
        Texture2D texture;
        float sx = 1, sy = 1;
        int width, height;
        Rect? clip;
        static readonly RasterizerState scissor = new RasterizerState { CullMode = CullMode.None, ScissorTestEnable = true };

        public D3DRenderer(GraphicsDevice d)
        {
            device = d;
            effect = new BasicEffect(d) { VertexColorEnabled = true, TextureEnabled = true, LightingEnabled = false };
            white = new Texture2D(d, 1, 1);
            white.SetData(new[] { XColor.White });
        }

        /* drawing a w x h target of the pages' screen size */
        public void Begin(int w, int h, SW.Size screen)
        {
            width = w; height = h;
            sx = (float)(w / screen.Width); sy = (float)(h / screen.Height);
            effect.World = Matrix.Identity; effect.View = Matrix.Identity;
            effect.Projection = Matrix.CreateOrthographicOffCenter(0, w, h, 0, 0, 1);
            device.BlendState = BlendState.AlphaBlend;
            device.DepthStencilState = DepthStencilState.None;
            device.RasterizerState = RasterizerState.CullNone;
            device.SamplerStates[0] = SamplerState.LinearClamp;
            clip = null;
            texture = null;
        }
        public void End() { Flush(); device.ScissorRectangle = new Rectangle(0, 0, width, height); device.RasterizerState = RasterizerState.CullCounterClockwise; }

        void Flush()
        {
            if (quads.Count == 0) return;
            effect.Texture = texture ?? white;
            if (clip.HasValue)
            {
                var c = clip.Value;
                int x0 = (int)Math.Floor(c.X * sx), y0 = (int)Math.Floor(c.Y * sy), x1 = (int)Math.Ceiling((c.X + c.Width) * sx), y1 = (int)Math.Ceiling((c.Y + c.Height) * sy);
                x0 = Math.Max(0, x0); y0 = Math.Max(0, y0); x1 = Math.Min(width, x1); y1 = Math.Min(height, y1);
                device.ScissorRectangle = new Rectangle(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
                device.RasterizerState = scissor;
            }
            else device.RasterizerState = RasterizerState.CullNone;
            foreach (var pass in effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                var arr = quads.ToArray();
                device.DrawUserPrimitives(PrimitiveType.TriangleList, arr, 0, arr.Length / 3);
            }
            quads.Clear();
        }

        Vector3 At(SW.Media.Matrix m, double x, double y)
            => new Vector3((float)((x * m.M11 + y * m.M21 + m.OffsetX) * sx), (float)((x * m.M12 + y * m.M22 + m.OffsetY) * sy), 0);

        void Quad(SW.Media.Matrix m, SW.Rect r, XColor c, Texture2D t, float u0, float v0, float u1, float v1)
        {
            if (t != texture) { Flush(); texture = t; }
            var a = new VertexPositionColorTexture(At(m, r.X, r.Y), c, new Vector2(u0, v0));
            var b = new VertexPositionColorTexture(At(m, r.X + r.Width, r.Y), c, new Vector2(u1, v0));
            var d = new VertexPositionColorTexture(At(m, r.X + r.Width, r.Y + r.Height), c, new Vector2(u1, v1));
            var e = new VertexPositionColorTexture(At(m, r.X, r.Y + r.Height), c, new Vector2(u0, v1));
            quads.Add(a); quads.Add(b); quads.Add(d);
            quads.Add(a); quads.Add(d); quads.Add(e);
        }

        public override void Fill(SW.Media.Matrix m, SW.Rect r, uint color)
        {
            if ((color >> 24) == 0 || r.IsEmpty) return;
            var c = new XColor((int)((color >> 16) & 255), (int)((color >> 8) & 255), (int)(color & 255), (int)(color >> 24));
            Quad(m, r, c, white, 0, 0, 1, 1);
        }

        public override void Image(SW.Media.Matrix m, SW.Rect dest, Bitmap b, SW.Rect src, double opacity)
        {
            if (b == null || b.Width == 0 || b.Height == 0 || dest.IsEmpty) return;
            var t = TextureOf(b);
            int o = (int)Math.Round(Math.Clamp(opacity, 0, 1) * 255);
            var c = new XColor(o, o, o, o);
            Quad(m, dest, c, t, (float)(src.X / b.Width), (float)(src.Y / b.Height), (float)((src.X + src.Width) / b.Width), (float)((src.Y + src.Height) / b.Height));
        }

        /* a texture of ours (the native content's layer), placed by a matrix */
        public void Texture(SW.Media.Matrix m, Rect dest, Texture2D t)
        {
            Quad(m, dest, new XColor(255, 255, 255, 255), t, 0, 0, 1, 1);
        }

        public override void Clip(Rect? screen)
        {
            if (Nullable.Equals(screen, clip)) return;
            Flush();
            clip = screen;
        }

        Texture2D TextureOf(Bitmap b)
        {
            if (b.Cache is Texture2D t && !t.IsDisposed && b.CacheVersion == b.Version) return t;
            if (!(b.Cache is Texture2D old) || old.IsDisposed || old.Width != b.Width || old.Height != b.Height)
            {
                (b.Cache as Texture2D)?.Dispose();
                t = new Texture2D(device, b.Width, b.Height);
            }
            else t = old;
            // premultiplied ARGB to the RGBA bytes of SurfaceFormat.Color
            var px = b.Pixels;
            var data = new uint[px.Length];
            for (int i = 0; i < px.Length; i++)
            {
                uint v = (uint)px[i];
                data[i] = (v & 0xFF00FF00) | ((v >> 16) & 0xFF) | ((v & 0xFF) << 16);
            }
            t.SetData(data);
            b.Cache = t;
            b.CacheVersion = b.Version;
            return t;
        }
    }

    public sealed partial class GameTimer : IDisposable
    {
        static readonly List<GameTimer> running = new List<GameTimer>();
        static bool suppress;
        internal static bool Drew;
        TimeSpan interval = TimeSpan.FromTicks(333333), total, next, last;
        bool started;
        int drawOrder, frameOrder, updateOrder;

        public GameTimer() { }
        public int DrawOrder { get => drawOrder; set => drawOrder = value; }
        public int FrameActionOrder { get => frameOrder; set => frameOrder = value; }
        public int UpdateOrder { get => updateOrder; set => updateOrder = value; }
        public TimeSpan UpdateInterval { get => interval; set => interval = value <= TimeSpan.Zero ? TimeSpan.FromTicks(1) : value; }
        public event EventHandler<GameTimerEventArgs> Draw;
        public event EventHandler<EventArgs> FrameAction;
        public event EventHandler<GameTimerEventArgs> Update;

        public static void SuppressFrame() { suppress = true; }
        public static void ResetElapsedTime() { lock (running) foreach (var t in running) t.next = TimeSpan.MinValue; }
        public void Start()
        {
            lock (running) { if (!running.Contains(this)) running.Add(this); }
            started = true;
            next = TimeSpan.MinValue;
        }
        public void Stop() { started = false; lock (running) running.Remove(this); }
        public void Dispose() => Stop();

        /* each frame: FrameAction, then the updates that are due (at most a few to catch up), then Draw */
        internal static void RunAll(TimeSpan now)
        {
            GameTimer[] list;
            lock (running) { if (running.Count == 0) return; list = running.ToArray(); }
            foreach (var t in Sorted(list, x => x.frameOrder)) t.FrameAction?.Invoke(t, EventArgs.Empty);
            bool updated = false;
            foreach (var t in Sorted(list, x => x.updateOrder))
            {
                if (!t.started) continue;
                if (t.next == TimeSpan.MinValue) { t.next = now; t.last = now; }
                int n = 0;
                while (now >= t.next && n < 4 && t.started)
                {
                    t.total += t.interval;
                    t.Update?.Invoke(t, new GameTimerEventArgs(t.total, t.interval));
                    t.next += t.interval;
                    n++; updated = true;
                }
                if (now - t.next > TimeSpan.FromTicks(t.interval.Ticks * 4)) t.next = now;   // too far behind: skip
            }
            if (!updated) return;
            if (suppress) { suppress = false; return; }
            foreach (var t in Sorted(list, x => x.drawOrder))
            {
                if (!t.started || t.Draw == null) continue;
                lock (GraphicsDevice.Sync) t.Draw(t, new GameTimerEventArgs(t.total, now - t.last));
                t.last = now;
                Drew = true;
            }
        }
        static List<GameTimer> Sorted(GameTimer[] list, Func<GameTimer, int> key)
        {
            var l = new List<GameTimer>(list);
            l.Sort((a, b) => key(a).CompareTo(key(b)));
            return l;
        }
    }

    public sealed partial class GameTimerEventArgs : EventArgs
    {
        TimeSpan total, elapsed;
        public GameTimerEventArgs() { }
        public GameTimerEventArgs(TimeSpan totalTime, TimeSpan elapsedTime) { total = totalTime; elapsed = elapsedTime; }
        public TimeSpan ElapsedTime => elapsed;
        public TimeSpan TotalTime => total;
    }

    /* the one graphics device of a Silverlight + XNA app, made when the app's services start (App.xaml lists it) */
    public partial class SharedGraphicsDeviceManager : Graphics.IGraphicsDeviceService, IDisposable, SW.IApplicationService, SW.IApplicationLifetimeAware
    {
        public static readonly int DefaultBackBufferWidth = 480;
        public static readonly int DefaultBackBufferHeight = 800;
        static SharedGraphicsDeviceManager current;
        GraphicsDevice device;

        public SharedGraphicsDeviceManager()
        {
            if (current != null) throw new InvalidOperationException("there is already a SharedGraphicsDeviceManager");
            current = this;
            PreferredBackBufferWidth = DefaultBackBufferWidth;
            PreferredBackBufferHeight = DefaultBackBufferHeight;
            PreferredBackBufferFormat = SurfaceFormat.Color;
            PreferredDepthStencilFormat = DepthFormat.Depth24Stencil8;
            GraphicsProfile = GraphicsProfile.Reach;
            PresentationInterval = PresentInterval.One;
            SynchronizeWithVerticalRetrace = true;
            RenderTargetUsage = RenderTargetUsage.DiscardContents;
        }
        public static SharedGraphicsDeviceManager Current => current;
        public GraphicsProfile GraphicsProfile { get; set; }
        public DepthFormat PreferredDepthStencilFormat { get; set; }
        public SurfaceFormat PreferredBackBufferFormat { get; set; }
        public int PreferredBackBufferWidth { get; set; }
        public int PreferredBackBufferHeight { get; set; }
        public bool SynchronizeWithVerticalRetrace { get; set; }
        public PresentInterval PresentationInterval { get; set; }
        public int MultiSampleCount { get; set; }
        public RenderTargetUsage RenderTargetUsage { get; set; }
        public GraphicsDevice GraphicsDevice => device;
        public event EventHandler<EventArgs> DeviceCreated;
        public event EventHandler<EventArgs> DeviceResetting;
        public event EventHandler<EventArgs> DeviceReset;
        public event EventHandler<EventArgs> DeviceDisposing;
        public event EventHandler<EventArgs> Disposed;

        PresentationParameters Parameters()
        {
            // the back buffer has the pages' shape: portrait apps get a portrait one
            int w = PreferredBackBufferWidth, h = PreferredBackBufferHeight;
            bool landscape = WinePogue.Phone.Screen.Landscape;
            if (landscape != (w > h)) (w, h) = (h, w);
            return new PresentationParameters
            {
                BackBufferWidth = w, BackBufferHeight = h, BackBufferFormat = PreferredBackBufferFormat,
                DepthStencilFormat = PreferredDepthStencilFormat, MultiSampleCount = MultiSampleCount, RenderTargetUsage = RenderTargetUsage,
                PresentationInterval = PresentationInterval,
            };
        }

        void Create()
        {
            if (device != null) return;
            device = new GraphicsDevice(GraphicsAdapter.DefaultAdapter, GraphicsProfile, Parameters());
            device.DeviceResetting += (s, e) => DeviceResetting?.Invoke(this, e);
            device.DeviceReset += (s, e) => DeviceReset?.Invoke(this, e);
            device.Disposing += (s, e) => DeviceDisposing?.Invoke(this, e);
            WinePogue.Phone.Screen.Changed += ApplyChanges;
            DeviceCreated?.Invoke(this, EventArgs.Empty);
        }

        public void ApplyChanges()
        {
            if (device == null) { Create(); return; }
            var pp = Parameters();
            var now = device.PresentationParameters;
            if (now.BackBufferWidth != pp.BackBufferWidth || now.BackBufferHeight != pp.BackBufferHeight) device.Reset(pp);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (disposing) { device?.Dispose(); device = null; Disposed?.Invoke(this, EventArgs.Empty); }
            if (current == this) current = null;
        }
        void IDisposable.Dispose() { Dispose(true); GC.SuppressFinalize(this); }
        void SW.IApplicationService.StartService(SW.ApplicationServiceContext context) => Create();
        void SW.IApplicationService.StopService() { }
        void SW.IApplicationLifetimeAware.Starting() { }
        void SW.IApplicationLifetimeAware.Started() { }
        void SW.IApplicationLifetimeAware.Exiting() { }
        void SW.IApplicationLifetimeAware.Exited() { }
    }

}

namespace Microsoft.Xna.Framework.Graphics
{
    public static partial class GraphicsDeviceExtensions
    {
        /* true: the game draws the screen (GameTimer.Draw); false: the pages do */
        public static void SetSharingMode(this GraphicsDevice device, bool enabled)
        {
            if (Microsoft.Xna.Framework.SilverlightLoop.Sharing == enabled) return;
            Microsoft.Xna.Framework.SilverlightLoop.Sharing = enabled;
            Layout.Redraw();
            Log.Write("sharing mode " + (enabled ? "on: the game draws the screen" : "off: the pages draw the screen"));
        }
    }

    /* a part of the pages drawn into a texture the game draws */
    public partial class UIElementRenderer : IDisposable
    {
        readonly SW.UIElement element;
        RenderTarget2D target;
        D3DRenderer renderer;

        public UIElementRenderer(SW.UIElement rootElement, int textureWidth, int textureHeight)
        {
            element = rootElement ?? throw new ArgumentNullException(nameof(rootElement));
            var d = SharedGraphicsDeviceManager.Current?.GraphicsDevice ?? GraphicsDevice.Current ?? throw new InvalidOperationException("no graphics device");
            target = new RenderTarget2D(d, textureWidth, textureHeight, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
        }
        public SW.UIElement Element => element;
        public Texture2D Texture => target;
        public void Render()
        {
            var d = target.GraphicsDevice;
            lock (GraphicsDevice.Sync)
            {
                var saved = d.GetRenderTargets();
                d.SetRenderTarget(target);
                d.Clear(Color.Transparent);
                renderer ??= new D3DRenderer(d);
                renderer.Begin(target.Width, target.Height, new SW.Size(target.Width, target.Height));
                renderer.DrawElement(element);
                renderer.End();
                d.SetRenderTargets(saved);
            }
        }
        protected virtual void Dispose(bool disposing) { if (disposing) { target?.Dispose(); target = null; } }
        public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }
    }
}

namespace WinePogue.Phone
{
    /* for the app host: a Silverlight app in the phone's window */
    public static class PhoneHost
    {
        public static void RunSilverlight(Func<System.Windows.Application> start) => Microsoft.Xna.Framework.PhoneView.Run(new Microsoft.Xna.Framework.SilverlightLoop(start));
    }
}
