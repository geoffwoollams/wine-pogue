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
    /* what runs in the phone's window: an XNA game, or a Silverlight app's pages */
    internal interface IPhoneLoop
    {
        string Name { get; }
        void SetActive(bool active);
        void Start();
        void Tick();
        bool Exiting { get; }
        void End();
        /* a contact or the mouse, in back buffer pixels (contact: touching, or the left button down) */
        void Pointer(int id, TouchLocationState state, Vector2 pos, bool contact);
        void Key(Windows.System.VirtualKey key, bool down);
        void Character(char c);
        void Back();
        void Wheel(Vector2 pos, int delta);
    }

    /* an XNA game's loop */
    internal sealed class GameLoop : IPhoneLoop
    {
        readonly Game game;
        public GameLoop(Game g) { game = g; }
        public string Name => "XNA game " + game.GetType().FullName;
        public void SetActive(bool active) => game.SetActive(active);
        public void Start() => game.StartUp();
        public void Tick() => game.Tick();
        public bool Exiting => game.IsExiting;
        public void End() => game.Shutdown();
        public void Pointer(int id, TouchLocationState state, Vector2 pos, bool contact) { }
        public void Key(Windows.System.VirtualKey key, bool down) { if (PhoneView.IsBack(key)) GamePad.BackKey(down); }
        public void Character(char c) { }
        public void Back() => GamePad.BackPressedOnce();
        public void Wheel(Vector2 pos, int delta) { }
    }

    internal sealed class PhoneView : IFrameworkViewSource, IFrameworkView
    {
        static PhoneView current;
        static bool quit;
        readonly IPhoneLoop game;
        CoreWindow window;
        bool visible = true;

        public static CoreWindow Window => current?.window;
        public static float Scale { get; private set; } = 1f;      // pixels per view pixel
        public static event Action SizeChanged;

        PhoneView(IPhoneLoop loop) { game = loop; }

        public static void Run(Game game) => Run(new GameLoop(game));
        public static void Run(IPhoneLoop loop)
        {
            current = new PhoneView(loop);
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
            w.PointerWheelChanged += (s, e) =>
            {
                Mouse.Wheel(e.CurrentPoint.Properties.MouseWheelDelta);
                var p = e.CurrentPoint.Position;
                game.Wheel(Graphics.GraphicsDevice.WindowToBackBuffer(new Vector2((float)p.X * Scale, (float)p.Y * Scale)), e.CurrentPoint.Properties.MouseWheelDelta);
            };
            w.KeyDown += (s, e) => { Keyboard.Set((Keys)(int)e.VirtualKey, true); game.Key(e.VirtualKey, true); };
            w.KeyUp += (s, e) => { Keyboard.Set((Keys)(int)e.VirtualKey, false); game.Key(e.VirtualKey, false); };
            w.CharacterReceived += (s, e) => { if (e.KeyCode >= 32 && e.KeyCode < 0xFFFF) game.Character((char)e.KeyCode); };
            try
            {
                Windows.UI.Core.SystemNavigationManager.GetForCurrentView().BackRequested += (s, e) => { e.Handled = true; game.Back(); };
            }
            catch (Exception e) { Log.Write("no back button events: " + e.Message); }
        }

        internal static bool IsBack(Windows.System.VirtualKey k)
            => k == Windows.System.VirtualKey.Escape || k == Windows.System.VirtualKey.Back || k == Windows.System.VirtualKey.GoBack;

        void Pointer(PointerEventArgs e, TouchLocationState state)
        {
            var p = e.CurrentPoint;
            var pos = new Vector2((float)p.Position.X * Scale, (float)p.Position.Y * Scale);
            bool mouse = p.PointerDevice?.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse;
            var bb = Graphics.GraphicsDevice.WindowToBackBuffer(pos);
            if (state != TouchLocationState.Moved) Log.Trace($"pointer {p.PointerId} {state} at {pos} -> {bb} (mouse {mouse}, left {p.Properties.IsLeftButtonPressed})");
            if (mouse)
            {
                Mouse.Set((int)pos.X, (int)pos.Y, p.Properties.IsLeftButtonPressed, p.Properties.IsRightButtonPressed, p.Properties.IsMiddleButtonPressed);
                // the mouse touches the screen while its left button is down
                if (state == TouchLocationState.Moved && !p.IsInContact) { game.Pointer((int)p.PointerId + 1, state, bb, false); return; }
                if (state == TouchLocationState.Pressed && !p.Properties.IsLeftButtonPressed) return;
            }
            e.Handled = true;
            TouchPanel.AddEvent((int)p.PointerId + 1, state, bb);
            game.Pointer((int)p.PointerId + 1, state, bb, true);
        }

        public void Load(string entryPoint) { }

        public void Run()
        {
            Log.Write(game.Name + " started");
            window.Activate();
            game.Start();
            while (!quit && !game.Exiting)
            {
                window.Dispatcher.ProcessEvents(visible ? CoreProcessEventsOption.ProcessAllIfPresent : CoreProcessEventsOption.ProcessOneAndAllPending);
                if (quit) break;
                game.Tick();
            }
            game.End();
            Log.Write(game.Name + " ended");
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
