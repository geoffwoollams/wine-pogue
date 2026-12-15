using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Microsoft.Xna.Framework.Graphics
{
    public abstract partial class GraphicsResource : IDisposable
    {
        internal GraphicsResource() { }
        ~GraphicsResource() { Dispose(false); }

        public string Name { get; set; }
        public object Tag { get; set; }
        public GraphicsDevice GraphicsDevice { get; internal set; }
        public bool IsDisposed { get; private set; }
        public event EventHandler<EventArgs> Disposing;

        public override string ToString() => string.IsNullOrEmpty(Name) ? base.ToString() : Name;
        public void Dispose()
        {
            if (IsDisposed) return;
            Disposing?.Invoke(this, EventArgs.Empty);
            Dispose(true);
            GC.SuppressFinalize(this);
        }
        protected virtual void Dispose(bool disposing) { IsDisposed = true; }
    }

    /* pinning helpers for the T[] of SetData/GetData */
    internal unsafe struct Pin : IDisposable
    {
        GCHandle handle;
        public byte* Ptr;
        public static Pin Of<T>(T[] data, int startIndex) where T : struct
        {
            var p = new Pin { handle = GCHandle.Alloc(data, GCHandleType.Pinned) };
            p.Ptr = (byte*)p.handle.AddrOfPinnedObject() + (long)startIndex * Unsafe.SizeOf<T>();
            return p;
        }
        public void Dispose() { if (handle.IsAllocated) handle.Free(); }
    }
}
