using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework.Graphics;

namespace Microsoft.Xna.Framework
{
    public partial class GraphicsDeviceManager : IGraphicsDeviceService, IDisposable, IGraphicsDeviceManager
    {
        public static readonly int DefaultBackBufferWidth = 800;
        public static readonly int DefaultBackBufferHeight = 480;

        readonly Game game;
        GraphicsDevice device;
        int width = DefaultBackBufferWidth, height = DefaultBackBufferHeight;
        bool widthSet, heightSet, disposed;
        DisplayOrientation orientations = DisplayOrientation.Default;

        public GraphicsDeviceManager(Game game)
        {
            this.game = game ?? throw new ArgumentNullException(nameof(game));
            if (game.Services.GetService(typeof(IGraphicsDeviceManager)) != null)
                throw new ArgumentException("the game already has a graphics device manager");
            game.Services.AddService(typeof(IGraphicsDeviceManager), this);
            game.Services.AddService(typeof(IGraphicsDeviceService), this);
            SynchronizeWithVerticalRetrace = true;
            PreferredBackBufferFormat = SurfaceFormat.Color;
            PreferredDepthStencilFormat = DepthFormat.Depth24;
            IsFullScreen = true;
        }

        public GraphicsProfile GraphicsProfile { get; set; } = GraphicsProfile.Reach;
        public DepthFormat PreferredDepthStencilFormat { get; set; }
        public SurfaceFormat PreferredBackBufferFormat { get; set; }
        public int PreferredBackBufferWidth { get => width; set { width = value; widthSet = true; } }
        public int PreferredBackBufferHeight { get => height; set { height = value; heightSet = true; } }
        public bool IsFullScreen { get; set; }
        public bool SynchronizeWithVerticalRetrace { get; set; }
        public bool PreferMultiSampling { get; set; }
        public DisplayOrientation SupportedOrientations { get => orientations; set { orientations = value; if (device != null) ApplyChanges(); } }
        public GraphicsDevice GraphicsDevice => device;

        public event EventHandler<EventArgs> DeviceCreated;
        public event EventHandler<EventArgs> DeviceResetting;
        public event EventHandler<EventArgs> DeviceReset;
        public event EventHandler<EventArgs> DeviceDisposing;
        public event EventHandler<PreparingDeviceSettingsEventArgs> PreparingDeviceSettings;
        public event EventHandler<EventArgs> Disposed;

        /* the back buffer's shape says the orientation: wider than high is landscape (the phone's XNA default) */
        internal DisplayOrientation Orientation
        {
            get
            {
                bool portrait = height > width;
                if (!widthSet && !heightSet)
                    portrait = (orientations & (DisplayOrientation.LandscapeLeft | DisplayOrientation.LandscapeRight)) == 0
                               && (orientations & DisplayOrientation.Portrait) != 0;
                return portrait ? DisplayOrientation.Portrait : DisplayOrientation.LandscapeLeft;
            }
        }

        PresentationParameters Parameters()
        {
            int w = width, h = height;
            if (!widthSet && !heightSet && Orientation == DisplayOrientation.Portrait) { w = DefaultBackBufferHeight; h = DefaultBackBufferWidth; }
            var pp = new PresentationParameters
            {
                BackBufferWidth = w, BackBufferHeight = h, BackBufferFormat = PreferredBackBufferFormat,
                DepthStencilFormat = PreferredDepthStencilFormat, IsFullScreen = IsFullScreen,
                PresentationInterval = SynchronizeWithVerticalRetrace ? PresentInterval.One : PresentInterval.Immediate,
                DisplayOrientation = Orientation, RenderTargetUsage = RenderTargetUsage.DiscardContents,
            };
            var info = new GraphicsDeviceInformation { Adapter = GraphicsAdapter.DefaultAdapter, GraphicsProfile = GraphicsProfile, PresentationParameters = pp };
            OnPreparingDeviceSettings(this, new PreparingDeviceSettingsEventArgs(info));
            return info.PresentationParameters;
        }

        void IGraphicsDeviceManager.CreateDevice() => CreateDevice();
        internal void CreateDevice()
        {
            if (device != null) return;
            device = new GraphicsDevice(GraphicsAdapter.DefaultAdapter, GraphicsProfile, Parameters());
            game.PhoneWindow.SetOrientation(device.PresentationParameters.DisplayOrientation);
            device.DeviceResetting += (s, e) => OnDeviceResetting(this, e);
            device.DeviceReset += (s, e) => OnDeviceReset(this, e);
            device.Disposing += (s, e) => OnDeviceDisposing(this, e);
            OnDeviceCreated(this, EventArgs.Empty);
        }

        public void ApplyChanges()
        {
            if (device == null) return;
            var pp = Parameters();
            device.Reset(pp);
            game.PhoneWindow.SetOrientation(pp.DisplayOrientation);
        }
        public void ToggleFullScreen() { IsFullScreen = !IsFullScreen; }

        bool IGraphicsDeviceManager.BeginDraw() => device != null && !device.IsDisposed;
        void IGraphicsDeviceManager.EndDraw() { device?.Present(); }

        protected virtual GraphicsDeviceInformation FindBestDevice(bool anySuitableDevice)
            => new GraphicsDeviceInformation { PresentationParameters = Parameters() };
        protected virtual bool CanResetDevice(GraphicsDeviceInformation newDeviceInfo) => true;
        protected virtual void RankDevices(List<GraphicsDeviceInformation> foundDevices) { }
        protected virtual void OnDeviceCreated(object sender, EventArgs args) { DeviceCreated?.Invoke(sender, args); }
        protected virtual void OnDeviceDisposing(object sender, EventArgs args) { DeviceDisposing?.Invoke(sender, args); }
        protected virtual void OnDeviceReset(object sender, EventArgs args) { DeviceReset?.Invoke(sender, args); }
        protected virtual void OnDeviceResetting(object sender, EventArgs args) { DeviceResetting?.Invoke(sender, args); }
        protected virtual void OnPreparingDeviceSettings(object sender, PreparingDeviceSettingsEventArgs args) { PreparingDeviceSettings?.Invoke(sender, args); }

        void IDisposable.Dispose() { Dispose(true); GC.SuppressFinalize(this); }
        protected virtual void Dispose(bool disposing)
        {
            if (disposed) return;
            disposed = true;
            if (disposing)
            {
                device?.Dispose();
                device = null;
                Disposed?.Invoke(this, EventArgs.Empty);
            }
        }
    }
}
