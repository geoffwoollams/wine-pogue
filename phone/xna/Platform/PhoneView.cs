// The phone's screen for an XNA game: a CoreWindow (wine-pogue shows a Windows Phone app's window on its phone stage),
// its message loop calling Game.Tick, and its pointer, keyboard and back-button events for XNA's input classes.
using System;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework.Input.Touch;
using Windows.ApplicationModel.Core;
using Windows.Graphics.Display;
using Windows.UI.Core;
using WinePogue.Phone;

namespace Microsoft.Xna.Framework
{
    internal sealed class PhoneView : IFrameworkViewSource, IFrameworkView
    {
        static PhoneView current;
        static bool quit;
        readonly Game game;
        CoreWindow window;
        bool visible = true;

        public static CoreWindow Window => current?.window;
        public static float Scale { get; private set; } = 1f;      // pixels per view pixel
        public static event Action SizeChanged;

        PhoneView(Game game) { this.game = game; }

        public static void Run(Game game)
        {
            current = new PhoneView(game);
            CoreApplication.Run(current);
        }
        public static void Quit()
        {
            quit = true;
            try { CoreApplication.Exit(); } catch (Exception e) { Log.Write("CoreApplication.Exit: " + e.Message); }
        }

        public IFrameworkView CreateView() => this;

        public void Initialize(CoreApplicationView applicationView)
        {
            applicationView.Activated += (s, e) => CoreWindow.GetForCurrentThread()?.Activate();
            CoreApplication.Suspending += (s, e) => game.SetActive(false);
            CoreApplication.Resuming += (s, e) => game.SetActive(true);
        }

        public void SetWindow(CoreWindow w)
        {
            window = w;
            try { Scale = (float)DisplayInformation.GetForCurrentView().RawPixelsPerViewPixel; } catch { Scale = 1f; }
            if (Scale <= 0) Scale = 1f;
            w.SizeChanged += (s, e) => SizeChanged?.Invoke();
            w.VisibilityChanged += (s, e) => { visible = e.Visible; game.SetActive(e.Visible); };
            w.Activated += (s, e) => game.SetActive(e.WindowActivationState != CoreWindowActivationState.Deactivated || visible);
            w.Closed += (s, e) => quit = true;
            w.PointerPressed += (s, e) => Pointer(e, TouchLocationState.Pressed);
            w.PointerMoved += (s, e) => Pointer(e, TouchLocationState.Moved);
            w.PointerReleased += (s, e) => Pointer(e, TouchLocationState.Released);
            w.PointerCaptureLost += (s, e) => Pointer(e, TouchLocationState.Released);
            w.PointerWheelChanged += (s, e) => Mouse.Wheel(e.CurrentPoint.Properties.MouseWheelDelta);
            w.KeyDown += (s, e) => { Keyboard.Set((Keys)(int)e.VirtualKey, true); if (IsBack(e.VirtualKey)) GamePad.BackKey(true); };
            w.KeyUp += (s, e) => { Keyboard.Set((Keys)(int)e.VirtualKey, false); if (IsBack(e.VirtualKey)) GamePad.BackKey(false); };
            try
            {
                Windows.UI.Core.SystemNavigationManager.GetForCurrentView().BackRequested += (s, e) => { e.Handled = true; GamePad.BackPressedOnce(); };
            }
            catch (Exception e) { Log.Write("no back button events: " + e.Message); }
        }

        static bool IsBack(Windows.System.VirtualKey k)
            => k == Windows.System.VirtualKey.Escape || k == Windows.System.VirtualKey.Back || k == Windows.System.VirtualKey.GoBack;

        void Pointer(PointerEventArgs e, TouchLocationState state)
        {
            var p = e.CurrentPoint;
            var pos = new Vector2((float)p.Position.X * Scale, (float)p.Position.Y * Scale);
            bool mouse = p.PointerDevice?.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse;
            if (mouse)
            {
                Mouse.Set((int)pos.X, (int)pos.Y, p.Properties.IsLeftButtonPressed, p.Properties.IsRightButtonPressed, p.Properties.IsMiddleButtonPressed);
                // the mouse touches the screen while its left button is down
                if (state == TouchLocationState.Moved && !p.IsInContact) return;
                if (state == TouchLocationState.Pressed && !p.Properties.IsLeftButtonPressed) return;
            }
            e.Handled = true;
            TouchPanel.AddEvent((int)p.PointerId + 1, state, Graphics.GraphicsDevice.WindowToBackBuffer(pos));
        }

        public void Load(string entryPoint) { }

        public void Run()
        {
            Log.Write("XNA game started: " + game.GetType().FullName);
            window.Activate();
            game.StartUp();
            while (!quit && !game.IsExiting)
            {
                window.Dispatcher.ProcessEvents(visible ? CoreProcessEventsOption.ProcessAllIfPresent : CoreProcessEventsOption.ProcessOneAndAllPending);
                if (quit) break;
                game.Tick();
            }
            game.Shutdown();
            Log.Write("XNA game ended");
        }

        public void Uninitialize() { }
    }

    /* the game's window: the phone's screen */
    internal sealed class PhoneGameWindow : GameWindow
    {
        readonly Game game;
        DisplayOrientation orientation = DisplayOrientation.LandscapeLeft;
        string title = "";

        public PhoneGameWindow(Game game)
        {
            this.game = game;
            PhoneView.SizeChanged += () => { OnClientSizeChanged(); Graphics.GraphicsDevice.Current?.WindowResized(); };
        }

        internal void SetOrientation(DisplayOrientation o)
        {
            if (o == DisplayOrientation.Default) o = DisplayOrientation.LandscapeLeft;
            bool changed = orientation != o;
            orientation = o;
            try
            {
                DisplayInformation.AutoRotationPreferences = o == DisplayOrientation.Portrait ? DisplayOrientations.Portrait
                    : DisplayOrientations.Landscape | DisplayOrientations.LandscapeFlipped;
            }
            catch (Exception e) { Log.Write("AutoRotationPreferences: " + e.Message); }
            if (changed) OnOrientationChanged();
        }

        public override IntPtr Handle => IntPtr.Zero;
        public override bool AllowUserResizing { get => false; set { } }
        public override Rectangle ClientBounds
        {
            get
            {
                var pp = Graphics.GraphicsDevice.Current?.PresentationParameters;
                return pp != null ? new Rectangle(0, 0, pp.BackBufferWidth, pp.BackBufferHeight) : new Rectangle(0, 0, 800, 480);
            }
        }
        public override string ScreenDeviceName => "phone";
        public override DisplayOrientation CurrentOrientation => orientation;
        public override void BeginScreenDeviceChange(bool willBeFullScreen) { }
        public override void EndScreenDeviceChange(string screenDeviceName, int clientWidth, int clientHeight) { }
        protected override void SetTitle(string title) { this.title = title; }
        protected internal override void SetSupportedOrientations(DisplayOrientation orientations) { }
    }
}
