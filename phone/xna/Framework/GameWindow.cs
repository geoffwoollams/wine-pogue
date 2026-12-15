using System;

namespace Microsoft.Xna.Framework
{
    public abstract partial class GameWindow
    {
        string title = "";
        public string Title { get => title; set { title = value ?? ""; SetTitle(title); } }
        public event EventHandler<EventArgs> ScreenDeviceNameChanged;
        public event EventHandler<EventArgs> ClientSizeChanged;
        public event EventHandler<EventArgs> OrientationChanged;
        internal event EventHandler<EventArgs> Activated, Deactivated, Paint;
        public void EndScreenDeviceChange(string screenDeviceName)
            => EndScreenDeviceChange(screenDeviceName, ClientBounds.Width, ClientBounds.Height);
        protected void OnActivated() { Activated?.Invoke(this, EventArgs.Empty); }
        protected void OnDeactivated() { Deactivated?.Invoke(this, EventArgs.Empty); }
        protected void OnPaint() { Paint?.Invoke(this, EventArgs.Empty); }
        protected void OnScreenDeviceNameChanged() { ScreenDeviceNameChanged?.Invoke(this, EventArgs.Empty); }
        protected void OnClientSizeChanged() { ClientSizeChanged?.Invoke(this, EventArgs.Empty); }
        protected void OnOrientationChanged() { OrientationChanged?.Invoke(this, EventArgs.Empty); }
    }
}
