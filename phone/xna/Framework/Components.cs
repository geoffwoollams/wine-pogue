using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Microsoft.Xna.Framework.Graphics;

namespace Microsoft.Xna.Framework
{
    public partial class GameComponent : IGameComponent, IUpdateable, IDisposable
    {
        bool enabled = true;
        int updateOrder;

        public GameComponent(Game game) { Game = game; }
        ~GameComponent() { Dispose(false); }

        public Game Game { get; }
        public bool Enabled
        {
            get => enabled;
            set { if (enabled != value) { enabled = value; OnEnabledChanged(this, EventArgs.Empty); } }
        }
        public int UpdateOrder
        {
            get => updateOrder;
            set { if (updateOrder != value) { updateOrder = value; OnUpdateOrderChanged(this, EventArgs.Empty); } }
        }
        public event EventHandler<EventArgs> EnabledChanged;
        public event EventHandler<EventArgs> UpdateOrderChanged;
        public event EventHandler<EventArgs> Disposed;

        public virtual void Initialize() { }
        public virtual void Update(GameTime gameTime) { }
        public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }
        protected virtual void Dispose(bool disposing)
        {
            if (disposing)
            {
                Game?.Components.Remove(this);
                Disposed?.Invoke(this, EventArgs.Empty);
            }
        }
        protected virtual void OnUpdateOrderChanged(object sender, EventArgs args) { UpdateOrderChanged?.Invoke(this, args); }
        protected virtual void OnEnabledChanged(object sender, EventArgs args) { EnabledChanged?.Invoke(this, args); }
    }

    public partial class DrawableGameComponent : GameComponent, IDrawable
    {
        bool visible = true, initialized;
        int drawOrder;

        public DrawableGameComponent(Game game) : base(game) { }

        public bool Visible
        {
            get => visible;
            set { if (visible != value) { visible = value; OnVisibleChanged(this, EventArgs.Empty); } }
        }
        public int DrawOrder
        {
            get => drawOrder;
            set { if (drawOrder != value) { drawOrder = value; OnDrawOrderChanged(this, EventArgs.Empty); } }
        }
        public GraphicsDevice GraphicsDevice => Game.GraphicsDevice;
        public event EventHandler<EventArgs> VisibleChanged;
        public event EventHandler<EventArgs> DrawOrderChanged;

        public override void Initialize()
        {
            if (!initialized)
            {
                initialized = true;
                var gs = (IGraphicsDeviceService)Game.Services.GetService(typeof(IGraphicsDeviceService));
                if (gs != null)
                {
                    gs.DeviceCreated += (s, e) => LoadContent();
                    gs.DeviceDisposing += (s, e) => UnloadContent();
                    if (gs.GraphicsDevice != null) LoadContent();
                }
            }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) UnloadContent();
            base.Dispose(disposing);
        }
        public virtual void Draw(GameTime gameTime) { }
        protected virtual void LoadContent() { }
        protected virtual void UnloadContent() { }
        protected virtual void OnDrawOrderChanged(object sender, EventArgs args) { DrawOrderChanged?.Invoke(this, args); }
        protected virtual void OnVisibleChanged(object sender, EventArgs args) { VisibleChanged?.Invoke(this, args); }
    }

    public sealed partial class GameComponentCollection : Collection<IGameComponent>
    {
        public GameComponentCollection() { }
        public event EventHandler<GameComponentCollectionEventArgs> ComponentAdded;
        public event EventHandler<GameComponentCollectionEventArgs> ComponentRemoved;
        protected override void InsertItem(int index, IGameComponent item)
        {
            if (IndexOf(item) != -1) throw new ArgumentException("the component is already in the collection");
            base.InsertItem(index, item);
            if (item != null) ComponentAdded?.Invoke(this, new GameComponentCollectionEventArgs(item));
        }
        protected override void RemoveItem(int index)
        {
            var item = this[index];
            base.RemoveItem(index);
            if (item != null) ComponentRemoved?.Invoke(this, new GameComponentCollectionEventArgs(item));
        }
        protected override void SetItem(int index, IGameComponent item) => throw new NotSupportedException();
        protected override void ClearItems()
        {
            var old = new List<IGameComponent>(this);
            base.ClearItems();
            foreach (var c in old) if (c != null) ComponentRemoved?.Invoke(this, new GameComponentCollectionEventArgs(c));
        }
    }

    public partial class GameComponentCollectionEventArgs : EventArgs
    {
        public GameComponentCollectionEventArgs(IGameComponent gameComponent) { GameComponent = gameComponent; }
        public IGameComponent GameComponent { get; }
    }

    public partial class GameServiceContainer : IServiceProvider
    {
        readonly Dictionary<Type, object> map = new Dictionary<Type, object>();
        public GameServiceContainer() { }
        public void AddService(Type type, object provider)
        {
            if (type == null) throw new ArgumentNullException(nameof(type));
            if (provider == null) throw new ArgumentNullException(nameof(provider));
            if (map.ContainsKey(type)) throw new ArgumentException("a service of this type is already there");
            map[type] = provider;
        }
        public void RemoveService(Type type) { map.Remove(type); }
        public object GetService(Type type)
        {
            if (type == null) throw new ArgumentNullException(nameof(type));
            return map.TryGetValue(type, out var p) ? p : null;
        }
    }

    public partial class GameTime
    {
        public GameTime() { }
        public GameTime(TimeSpan totalGameTime, TimeSpan elapsedGameTime, bool isRunningSlowly)
        {
            TotalGameTime = totalGameTime; ElapsedGameTime = elapsedGameTime; IsRunningSlowly = isRunningSlowly;
        }
        public GameTime(TimeSpan totalGameTime, TimeSpan elapsedGameTime) : this(totalGameTime, elapsedGameTime, false) { }
        public TimeSpan TotalGameTime { get; internal set; }
        public TimeSpan ElapsedGameTime { get; internal set; }
        public bool IsRunningSlowly { get; internal set; }
        internal void Set(TimeSpan total, TimeSpan elapsed, bool slow) { TotalGameTime = total; ElapsedGameTime = elapsed; IsRunningSlowly = slow; }
    }

    public partial class LaunchParameters : Dictionary<string, string>
    {
        public LaunchParameters() { }
    }

    public partial class PreparingDeviceSettingsEventArgs : EventArgs
    {
        public PreparingDeviceSettingsEventArgs(GraphicsDeviceInformation graphicsDeviceInformation) { GraphicsDeviceInformation = graphicsDeviceInformation; }
        public GraphicsDeviceInformation GraphicsDeviceInformation { get; }
    }

    public partial class GraphicsDeviceInformation
    {
        public GraphicsDeviceInformation() { }
        public GraphicsAdapter Adapter { get; set; } = GraphicsAdapter.DefaultAdapter;
        public GraphicsProfile GraphicsProfile { get; set; } = GraphicsProfile.Reach;
        public PresentationParameters PresentationParameters { get; set; } = new PresentationParameters();
        public GraphicsDeviceInformation Clone()
            => new GraphicsDeviceInformation { Adapter = Adapter, GraphicsProfile = GraphicsProfile, PresentationParameters = PresentationParameters.Clone() };
        public override bool Equals(object obj)
            => obj is GraphicsDeviceInformation o && o.Adapter == Adapter && o.GraphicsProfile == GraphicsProfile;
        public override int GetHashCode() => GraphicsProfile.GetHashCode();
    }
}
