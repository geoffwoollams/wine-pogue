using System;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using WinePogue.Phone;

namespace Microsoft.Xna.Framework
{
    public partial class Game : IDisposable
    {
        readonly GameComponentCollection components = new GameComponentCollection();
        readonly GameServiceContainer services = new GameServiceContainer();
        readonly List<IUpdateable> updateables = new List<IUpdateable>();
        readonly List<IDrawable> drawables = new List<IDrawable>();
        readonly Stopwatch clock = new Stopwatch();
        readonly GameTime gameTime = new GameTime();
        TimeSpan accumulated, total, lastTicks;
        IGraphicsDeviceManager graphicsManager;
        IGraphicsDeviceService graphicsService;
        ContentManager content;
        bool initialized, exiting, suppressDraw, disposed, active, windowActive = true;
        int updatesSinceDraw;

        internal static Game Instance;
        internal PhoneGameWindow PhoneWindow;

        public Game()
        {
            Instance = this;
            content = new ContentManager(services);
            PhoneWindow = new PhoneGameWindow(this);
            components.ComponentAdded += (s, e) => Added(e.GameComponent);
            components.ComponentRemoved += (s, e) => Removed(e.GameComponent);
            TargetElapsedTime = TimeSpan.FromTicks(333333);   // the phone's default: 30 frames a second
            IsFixedTimeStep = true;
            InactiveSleepTime = TimeSpan.FromSeconds(1);
        }

        ~Game() { Dispose(false); }

        public LaunchParameters LaunchParameters { get; } = new LaunchParameters();
        public GameComponentCollection Components => components;
        public GameServiceContainer Services => services;
        public TimeSpan InactiveSleepTime { get; set; }
        public bool IsMouseVisible { get; set; }
        public TimeSpan TargetElapsedTime { get; set; }
        public bool IsFixedTimeStep { get; set; }
        public GameWindow Window => PhoneWindow;
        public bool IsActive => active;
        public GraphicsDevice GraphicsDevice
        {
            get
            {
                if (graphicsService == null)
                    graphicsService = (IGraphicsDeviceService)services.GetService(typeof(IGraphicsDeviceService));
                return graphicsService?.GraphicsDevice;
            }
        }
        public ContentManager Content
        {
            get => content;
            set => content = value ?? throw new ArgumentNullException(nameof(value));
        }

        public event EventHandler<EventArgs> Activated;
        public event EventHandler<EventArgs> Deactivated;
        public event EventHandler<EventArgs> Exiting;
        public event EventHandler<EventArgs> Disposed;

        void Added(IGameComponent c)
        {
            if (initialized) c.Initialize();
            if (c is IUpdateable u) { updateables.Add(u); u.UpdateOrderChanged += (s, e) => SortUpdates(); SortUpdates(); }
            if (c is IDrawable d) { drawables.Add(d); d.DrawOrderChanged += (s, e) => SortDraws(); SortDraws(); }
        }
        void Removed(IGameComponent c)
        {
            if (c is IUpdateable u) updateables.Remove(u);
            if (c is IDrawable d) drawables.Remove(d);
        }
        void SortUpdates() => StableSort(updateables, (a, b) => a.UpdateOrder.CompareTo(b.UpdateOrder));
        void SortDraws() => StableSort(drawables, (a, b) => a.DrawOrder.CompareTo(b.DrawOrder));
        static void StableSort<T>(List<T> list, Comparison<T> cmp)
        {
            var copy = new List<KeyValuePair<int, T>>();
            for (int i = 0; i < list.Count; i++) copy.Add(new KeyValuePair<int, T>(i, list[i]));
            copy.Sort((a, b) => { int c = cmp(a.Value, b.Value); return c != 0 ? c : a.Key.CompareTo(b.Key); });
            for (int i = 0; i < list.Count; i++) list[i] = copy[i].Value;
        }

        /* the phone's window and its message loop (Platform/PhoneView.cs) call Tick until the game exits */
        public void Run()
        {
            PhoneView.Run(this);
        }

        internal void StartUp()
        {
            graphicsManager = (IGraphicsDeviceManager)services.GetService(typeof(IGraphicsDeviceManager));
            graphicsManager?.CreateDevice();
            Initialize();
            initialized = true;
            BeginRun();
            SetActive(windowActive);   // as XNA does: games wait for Activated (Angry Birds Rio only draws after it)
            gameTime.Set(TimeSpan.Zero, TimeSpan.Zero, false);
            Update(gameTime);
            clock.Start();
        }

        public void RunOneFrame()
        {
            if (!initialized) StartUp();
            Tick();
        }

        public void Tick()
        {
            if (exiting) return;
            TimeSpan now = clock.Elapsed, elapsed = now - lastTicks;
            lastTicks = now;
            if (elapsed > TimeSpan.FromMilliseconds(500)) elapsed = TargetElapsedTime;   // a pause (or a debugger)
            if (IsFixedTimeStep)
            {
                accumulated += elapsed;
                if (accumulated < TargetElapsedTime)
                {
                    var wait = TargetElapsedTime - accumulated;
                    if (wait.TotalMilliseconds >= 2) System.Threading.Thread.Sleep((int)wait.TotalMilliseconds - 1);
                    return;
                }
                int steps = 0;
                bool slow = accumulated > TargetElapsedTime + TargetElapsedTime;
                while (accumulated >= TargetElapsedTime && !exiting)
                {
                    accumulated -= TargetElapsedTime;
                    total += TargetElapsedTime;
                    gameTime.Set(total, TargetElapsedTime, slow);
                    Input.GamePad.PollControllers();
                    Input.Touch.TouchPanel.NextFrame();
                    FrameworkDispatcher.Update();
                    Update(gameTime);
                    if (++steps >= 5) { accumulated = TimeSpan.Zero; break; }
                }
                updatesSinceDraw += steps;
                gameTime.Set(total, TimeSpan.FromTicks(TargetElapsedTime.Ticks * Math.Max(1, steps)), slow);
            }
            else
            {
                total += elapsed;
                gameTime.Set(total, elapsed, false);
                Input.GamePad.PollControllers();
                Input.Touch.TouchPanel.NextFrame();
                FrameworkDispatcher.Update();
                Update(gameTime);
                updatesSinceDraw++;
            }
            if (exiting) return;
            if (suppressDraw) { suppressDraw = false; return; }
            if (BeginDraw())
            {
                Draw(gameTime);
                EndDraw();
            }
            updatesSinceDraw = 0;
        }

        public void SuppressDraw() { suppressDraw = true; }
        public void Exit()
        {
            if (exiting) return;
            exiting = true;
            OnExiting(this, EventArgs.Empty);
            PhoneView.Quit();
        }
        internal bool IsExiting => exiting;

        protected virtual void BeginRun() { }
        protected virtual void EndRun() { }
        protected virtual void Update(GameTime gameTime)
        {
            foreach (var u in updateables.ToArray())
                if (u.Enabled) u.Update(gameTime);
        }
        protected virtual bool BeginDraw()
        {
            var dm = graphicsManager;
            return dm == null || dm.BeginDraw();
        }
        protected virtual void Draw(GameTime gameTime)
        {
            foreach (var d in drawables.ToArray())
                if (d.Visible) d.Draw(gameTime);
        }
        protected virtual void EndDraw()
        {
            graphicsManager?.EndDraw();
        }
        protected virtual void Initialize()
        {
            foreach (var c in new List<IGameComponent>(components)) c.Initialize();
            if (graphicsService == null)
                graphicsService = (IGraphicsDeviceService)services.GetService(typeof(IGraphicsDeviceService));
            if (graphicsService?.GraphicsDevice != null) LoadContent();
        }
        public void ResetElapsedTime()
        {
            accumulated = TimeSpan.Zero;
            lastTicks = clock.Elapsed;
        }
        protected virtual void OnActivated(object sender, EventArgs args) { Activated?.Invoke(this, args); }
        protected virtual void OnDeactivated(object sender, EventArgs args) { Deactivated?.Invoke(this, args); }
        protected virtual void OnExiting(object sender, EventArgs args) { Exiting?.Invoke(this, args); }
        protected virtual void LoadContent() { }
        protected virtual void UnloadContent() { }
        protected virtual bool ShowMissingRequirementMessage(Exception exception)
        {
            Log.Write("missing requirement: " + exception);
            return true;
        }

        internal void SetActive(bool value)
        {
            windowActive = value;
            if (!initialized) return;   // raised once the game has started
            if (active == value) return;
            active = value;
            if (value) OnActivated(this, EventArgs.Empty); else OnDeactivated(this, EventArgs.Empty);
        }
        internal void Shutdown()
        {
            EndRun();
            UnloadContent();
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }
        protected virtual void Dispose(bool disposing)
        {
            if (disposed) return;
            disposed = true;
            if (disposing)
            {
                foreach (var c in new List<IGameComponent>(components))
                    (c as IDisposable)?.Dispose();
                (graphicsManager as IDisposable)?.Dispose();
                content?.Dispose();
                Disposed?.Invoke(this, EventArgs.Empty);
            }
        }
    }
}
