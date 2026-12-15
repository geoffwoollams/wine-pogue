// A page's native Direct3D content (DrawingSurfaceBackgroundGrid, as Unity's phone games use): the provider the app
// gave is connected to our device (IDrawingSurfaceBackgroundContentProviderNative) and draws into the back buffer each
// frame, under the page; the touches on the page reach its manipulation handler (IDrawingSurfaceManipulationHandler)
// through a DrawingSurfaceManipulationHost of ours, as pointer events.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;
using WinePogue.Phone;
using WinePogue.Phone.Native;

namespace Microsoft.Xna.Framework
{
    internal static unsafe class NativeBackground
    {
        static readonly Guid IID_ProviderNative = new Guid("262C1892-975A-45AA-8FE7-F25C2C4088E3");
        static readonly Guid IID_RuntimeHostNative = new Guid("2E61C499-57CD-48db-AFF8-8D1FBC480DB7");
        static readonly Guid IID_SyncTexture = new Guid("D29557C5-5B0F-485A-B8A0-7C187052A19D");
        static readonly Guid IID_ID3D11Device1 = new Guid("a04bfb29-08ef-43d6-a49c-a9bdbdcbe686");
        static readonly Guid IID_ID3D11DeviceContext1 = new Guid("bb2c6faa-b5fb-4082-8e6b-388b8cfa90e1");
        static readonly Guid IID_IUnknown = new Guid("00000000-0000-0000-C000-000000000046");
        static readonly Guid IID_IInspectable = new Guid("AF86E2E0-B12D-4c6a-9C5A-D7AA65101E90");
        static readonly Guid IID_IAgileObject = new Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90");

        static object connectedTo;
        static IntPtr provider, device1, context1, host;
        static readonly Stopwatch clock = Stopwatch.StartNew();
        static bool failed;
        internal static bool Active => NativeSurfaces.Background != null && !failed;

        /* the host object the provider calls back: RequestAdditionalFrame, CreateSynchronizedTexture */
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int QIFn(IntPtr self, Guid* iid, IntPtr* result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate uint RefFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int NoArgFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SyncFn(IntPtr self, IntPtr texture, IntPtr* sync);
        static readonly List<Delegate> keep = new List<Delegate>();

        internal static IntPtr MakeObject(Guid[] iids, params Delegate[] methods)
        {
            // [vtable pointer][refcount]; the table: QueryInterface, AddRef, Release, then the methods
            IntPtr* table = (IntPtr*)Marshal.AllocHGlobal(IntPtr.Size * (3 + methods.Length));
            QIFn qi = (IntPtr self, Guid* iid, IntPtr* result) =>
            {
                foreach (var g in iids)
                    if (*iid == g || *iid == IID_IUnknown || *iid == IID_IAgileObject) { *result = self; return 0; }
                *result = IntPtr.Zero;
                return unchecked((int)0x80004002);
            };
            RefFn addRef = self => 1, release = self => 1;   // they live as long as the app
            keep.Add(qi); keep.Add(addRef); keep.Add(release);
            table[0] = Marshal.GetFunctionPointerForDelegate(qi);
            table[1] = Marshal.GetFunctionPointerForDelegate(addRef);
            table[2] = Marshal.GetFunctionPointerForDelegate(release);
            for (int i = 0; i < methods.Length; i++) { keep.Add(methods[i]); table[3 + i] = Marshal.GetFunctionPointerForDelegate(methods[i]); }
            IntPtr obj = Marshal.AllocHGlobal(IntPtr.Size * 2);
            *(IntPtr**)obj = table;
            return obj;
        }

        static IntPtr MakeHost()
        {
            NoArgFn more = self => { Layout.Redraw(); return 0; };
            NoArgFn begin = self => 0, end = self => 0;
            SyncFn sync = (self, texture, result) =>
            {
                *result = MakeObject(new[] { IID_SyncTexture }, begin, end);
                return 0;
            };
            return MakeObject(new[] { IID_RuntimeHostNative }, more, sync);
        }

        static bool Connect(GraphicsDevice device)
        {
            var given = NativeSurfaces.Background;
            if (given == connectedTo && provider != IntPtr.Zero) return true;
            Disconnect();
            connectedTo = given;
            IntPtr unk = Marshal.GetIUnknownForObject(given);
            int hr = Com.QueryInterface(unk, IID_ProviderNative, out provider);
            Marshal.Release(unk);
            if (hr < 0) { Log.Write($"native background: no IDrawingSurfaceBackgroundContentProviderNative (0x{hr:x8})"); failed = true; return false; }
            if (device1 == IntPtr.Zero)
            {
                Com.Check(Com.QueryInterface(device.Device, IID_ID3D11Device1, out device1), "ID3D11Device1");
                Com.Check(Com.QueryInterface(device.Context, IID_ID3D11DeviceContext1, out context1), "ID3D11DeviceContext1");
                host = MakeHost();
            }
            hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, int>)Com.Vt(provider)[3])(provider, host, device1);
            Log.Write($"native background connected: 0x{hr:x8}");
            if (hr < 0) { failed = true; return false; }
            Manipulation.Connect(NativeSurfaces.BackgroundHandler);
            return true;
        }

        static void Disconnect()
        {
            if (provider == IntPtr.Zero) return;
            try { ((delegate* unmanaged[Stdcall]<IntPtr, void>)Com.Vt(provider)[4])(provider); } catch { }
            Com.SafeRelease(ref provider);
        }

        /* the native content into its layer: the phone's own portrait screen, whatever the page's orientation (the
         * content turns itself for a landscape page, as on the phone); the page is drawn over it */
        static RenderTarget2D layer;
        static bool sizeLogged;
        /* the depth-stencil view the content drew with: cleared before each of its frames, as the phones' tiled GPUs
         * start each frame's depth. Unity never clears its own (its cameras clear nothing, the background covering
         * the screen); kept from frame to frame, the depth of its first frames hid whatever the menu camera's later
         * moves put behind it: Bad Piggies' menu lost its sky, ground and title in one start of four */
        static IntPtr contentDepth;
        static int wantW, wantH;
        internal static RenderTarget2D Draw(GraphicsDevice device)
        {
            if (!Connect(device)) return null;
            // until the content says what it wants: the page's own size (a landscape page offers a landscape surface)
            int w = wantW > 0 ? wantW : (int)Layout.Screen.Width, h = wantH > 0 ? wantH : (int)Layout.Screen.Height;
            if (layer == null || layer.IsDisposed || layer.Width != w || layer.Height != h)
            {
                layer?.Dispose();
                layer = new RenderTarget2D(device, w, h, false, SurfaceFormat.Color, DepthFormat.Depth24Stencil8, 0, RenderTargetUsage.PreserveContents);
            }
            var saved = device.GetRenderTargets();
            device.SetRenderTarget(layer);
            device.Clear(Color.Black);
            if (contentDepth != IntPtr.Zero) D3D11.ClearDepthStencilView(context1, contentDepth, 3 /* depth, stencil */, 1f, 0);
            long t = clock.Elapsed.Ticks;
            var size = new DrawingSurfaceSizeF { width = w, height = h };
            int hr = ((delegate* unmanaged[Stdcall]<IntPtr, long*, DrawingSurfaceSizeF*, int>)Com.Vt(provider)[5])(provider, &t, &size);
            if (hr < 0) Log.Write($"native background PrepareResources: 0x{hr:x8}");
            else if (((int)size.width != w || (int)size.height != h) && size.width >= 1 && size.height >= 1 && size.width <= 4096 && size.height <= 4096)
            {
                // the content's own resolution (the phone's pixels), from the next frame on
                if (!sizeLogged) { sizeLogged = true; Log.Write($"native background wants {size.width}x{size.height} (given {w}x{h})"); }
                wantW = (int)size.width; wantH = (int)size.height;
            }
            if (hr >= 0)
            {
                hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, IntPtr, int>)Com.Vt(provider)[6])(provider, device1, context1, layer.Rtv);
                if (hr < 0) Log.Write($"native background Draw: 0x{hr:x8}");
                IntPtr rtv, dsv;
                ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, IntPtr*, void>)Com.Vt(context1)[89])(context1, 1, &rtv, &dsv);
                Com.Release(rtv);
                if (dsv != IntPtr.Zero) { Com.Release(contentDepth); contentDepth = dsv; }
            }
            device.ForgetState();
            device.SetRenderTargets(saved);
            return layer;
        }

        /* the layer (portrait, the phone's own) onto the page: a landscape page is the phone held with its top to the left */
        /* always, whatever the layer's shape: the content draws for the phone's portrait panel, turning its picture
         * itself, even when it asks for a landscape-shaped surface (Assassin's Creed Pirates asks for 800x480) */
        static bool Turned => WinePogue.Phone.Screen.Landscape;
        internal static System.Windows.Rect PageRect => Turned || !WinePogue.Phone.Screen.Landscape
            ? new System.Windows.Rect(0, 0, Math.Min(Layout.Screen.Width, Layout.Screen.Height), Math.Max(Layout.Screen.Width, Layout.Screen.Height))
            : new System.Windows.Rect(0, 0, Math.Max(Layout.Screen.Width, Layout.Screen.Height), Math.Min(Layout.Screen.Width, Layout.Screen.Height));
        internal static System.Windows.Media.Matrix ToPage()
        {
            if (!Turned) return System.Windows.Media.Matrix.Identity;
            double w = Math.Min(Layout.Screen.Width, Layout.Screen.Height);
            return new System.Windows.Media.Matrix(0, -1, 1, 0, 0, w);   // (x, y) -> (y, w - x)
        }
        /* a point of the page in the layer's (the phone's own) coordinates */
        internal static System.Windows.Point FromPage(System.Windows.Point p)
        {
            if (!Turned) return p;
            double w = Math.Min(Layout.Screen.Width, Layout.Screen.Height);
            return new System.Windows.Point(w - p.Y, p.X);
        }

        [StructLayout(LayoutKind.Sequential)] struct DrawingSurfaceSizeF { public float width, height; }
    }

    /* the page's touches for the native content's manipulation handler: pointer events of a DrawingSurfaceManipulationHost */
    internal static unsafe class Manipulation
    {
        static readonly Guid IID_Handler = new Guid("171b7ef7-a96f-4e37-b936-7a0b10f35163");
        static readonly Guid IID_Host = new Guid("e7ace4b9-c4e0-48ac-bcb7-42c5d4bc896d");
        static readonly Guid IID_IInspectable = new Guid("AF86E2E0-B12D-4c6a-9C5A-D7AA65101E90");
        static IntPtr hostObject;
        static readonly List<IntPtr>[] handlers = { new List<IntPtr>(), new List<IntPtr>(), new List<IntPtr>() };   // moved, pressed, released
        static long nextToken = 1;
        static readonly Dictionary<long, (int kind, IntPtr handler)> tokens = new Dictionary<long, (int, IntPtr)>();

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int IidsFn(IntPtr self, uint* count, Guid** iids);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int NameFn(IntPtr self, IntPtr* name);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int TrustFn(IntPtr self, int* level);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int AddFn(IntPtr self, IntPtr handler, long* token);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int RemoveFn(IntPtr self, long token);
        [DllImport("combase.dll")] static extern int WindowsCreateString([MarshalAs(UnmanagedType.LPWStr)] string s, uint len, IntPtr* hs);

        static Delegate Add(int kind) => (AddFn)((self, handler, token) =>
        {
            Com.AddRef(handler);
            lock (tokens) { handlers[kind].Add(handler); *token = nextToken; tokens[nextToken++] = (kind, handler); }
            return 0;
        });
        static Delegate Remove() => (RemoveFn)((self, token) =>
        {
            lock (tokens)
                if (tokens.Remove(token, out var h)) { handlers[h.kind].Remove(h.handler); Com.Release(h.handler); }
            return 0;
        });

        internal static void Connect(object handler)
        {
            if (handler == null) return;
            if (hostObject == IntPtr.Zero)
            {
                IidsFn iids = (IntPtr self, uint* count, Guid** list) =>
                {
                    var p = (Guid*)Marshal.AllocCoTaskMem(sizeof(Guid));
                    *p = IID_Host; *count = 1; *list = p;
                    return 0;
                };
                NameFn name = (IntPtr self, IntPtr* hs) => WindowsCreateString("Windows.Phone.Input.Interop.DrawingSurfaceManipulationHost", 58, hs);
                TrustFn trust = (IntPtr self, int* level) => { *level = 0; return 0; };
                hostObject = NativeBackground.MakeObject(new[] { IID_Host, IID_IInspectable }, iids, name, trust,
                    Add(0), Remove(), Add(1), Remove(), Add(2), Remove());
            }
            IntPtr unk = Marshal.GetIUnknownForObject(handler);
            int hr = Com.QueryInterface(unk, IID_Handler, out var h);
            Marshal.Release(unk);
            if (hr < 0) { Log.Write($"native background: no manipulation handler (0x{hr:x8})"); return; }
            hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Com.Vt(h)[6])(h, hostObject);
            Com.Release(h);
            Log.Write($"native background: manipulation host given (0x{hr:x8})");
        }

        internal static bool Wanted { get { lock (tokens) return tokens.Count > 0; } }

        /* a contact on the page (its pixels): pressed 1, moved 0, released 2 */
        internal static void Raise(int kind, uint id, float x, float y, bool contact)
        {
            IntPtr[] list;
            lock (tokens) list = handlers[kind].ToArray();
            if (list.Length == 0) return;
            IntPtr args = PointerArgs.Make(id, x, y, contact);
            foreach (var h in list)
            {
                // TypedEventHandler<DrawingSurfaceManipulationHost, PointerEventArgs>.Invoke(sender, args)
                int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, int>)Com.Vt(h)[3])(h, hostObject, args);
                if (hr < 0) Log.Write($"native background pointer handler: 0x{hr:x8}");
            }
            PointerArgs.Release(args);
        }
    }
}

namespace Microsoft.Xna.Framework
{
    /* the PointerEventArgs (with its PointerPoint, properties and device) of one contact, made for native code: one
     * block holds them all, one interface pointer each, with one reference count */
    internal static unsafe class PointerArgs
    {
        static readonly Guid IID_IUnknown = new Guid("00000000-0000-0000-C000-000000000046");
        static readonly Guid IID_IInspectable = new Guid("AF86E2E0-B12D-4c6a-9C5A-D7AA65101E90");
        static readonly Guid IID_IAgileObject = new Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90");
        static readonly Guid[] iids =
        {
            new Guid("920d9cb1-a5fc-4a21-8c09-49dfe6ffe25f"),   // IPointerEventArgs
            new Guid("272b1ef3-c633-4da5-a26c-c6d0f56b29da"),   // ICoreWindowEventArgs
            new Guid("e995317d-7296-42d9-8233-c5be73b74a4a"),   // IPointerPoint
            new Guid("c79d8a4b-c163-4ee7-803f-67ce79f9972d"),   // IPointerPointProperties
            new Guid("93c9bafc-ebcb-467e-82c6-276feae36b5a"),   // IPointerDevice
        };
        static readonly string[] names = { "Windows.UI.Core.PointerEventArgs", "Windows.UI.Core.PointerEventArgs", "Windows.UI.Input.PointerPoint", "Windows.UI.Input.PointerPointProperties", "Windows.Devices.Input.PointerDevice" };
        const int Slots = 5;
        static int Count => Slots * IntPtr.Size;            // the reference count's offset
        static int DataAt => Count + 8;                     // then the contact
        [StructLayout(LayoutKind.Sequential)] struct Contact { public uint Id; public float X, Y; public int InContact; public ulong Time; public int Handled; public uint Frame; }

        static IntPtr[] tables;
        static readonly List<Delegate> keep = new List<Delegate>();
        static uint frame;

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int QIFn(IntPtr self, Guid* iid, IntPtr* result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate uint RefFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int IidsFn(IntPtr self, uint* count, Guid** iids);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int NameFn(IntPtr self, IntPtr* name);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int IntFn(IntPtr self, int* value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int PtrFn(IntPtr self, IntPtr* value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int PointFn(IntPtr self, float* value);   // Point (2 floats)
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int RectFn(IntPtr self, float* value);    // Rect (4 floats)
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int LongFn(IntPtr self, ulong* value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int BoolFn(IntPtr self, byte* value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetBoolFn(IntPtr self, byte value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int FloatFn(IntPtr self, float* value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int UsageFn(IntPtr self, uint page, uint id, int* value);
        [DllImport("combase.dll")] static extern int WindowsCreateString([MarshalAs(UnmanagedType.LPWStr)] string s, uint len, IntPtr* hs);

        static IntPtr Base(IntPtr self, int slot) => self - slot * IntPtr.Size;
        static Contact* Data(IntPtr self, int slot) => (Contact*)(Base(self, slot) + DataAt);
        static IntPtr Iface(IntPtr b, int slot) => b + slot * IntPtr.Size;

        static IntPtr Table(int slot, params Delegate[] methods)
        {
            QIFn qi = (IntPtr self, Guid* iid, IntPtr* result) =>
            {
                var b = Base(self, slot);
                for (int i = 0; i < Slots; i++)
                    if (*iid == iids[i]) { *result = Iface(b, i); AddRef(b); return 0; }
                if (*iid == IID_IUnknown || *iid == IID_IInspectable || *iid == IID_IAgileObject) { *result = self; AddRef(b); return 0; }
                *result = IntPtr.Zero;
                return unchecked((int)0x80004002);
            };
            RefFn addRef = self => (uint)AddRef(Base(self, slot));
            RefFn release = self =>
            {
                var b = Base(self, slot);
                int n = System.Threading.Interlocked.Decrement(ref *(int*)(b + Count));
                if (n == 0) Marshal.FreeHGlobal(b);
                return (uint)n;
            };
            IidsFn getIids = (IntPtr self, uint* count, Guid** list) =>
            {
                var p = (Guid*)Marshal.AllocCoTaskMem(sizeof(Guid)); *p = iids[slot]; *count = 1; *list = p; return 0;
            };
            NameFn name = (IntPtr self, IntPtr* hs) => WindowsCreateString(names[slot], (uint)names[slot].Length, hs);
            IntFn trust = (IntPtr self, int* level) => { *level = 0; return 0; };
            var all = new List<Delegate> { qi, addRef, release, getIids, name, trust };
            all.AddRange(methods);
            keep.AddRange(all);
            var table = (IntPtr*)Marshal.AllocHGlobal(IntPtr.Size * all.Count);
            for (int i = 0; i < all.Count; i++) table[i] = Marshal.GetFunctionPointerForDelegate(all[i]);
            return (IntPtr)table;
        }
        static int AddRef(IntPtr b) => System.Threading.Interlocked.Increment(ref *(int*)(b + Count));

        static void Build()
        {
            if (tables != null) return;
            tables = new IntPtr[Slots];
            // IPointerEventArgs: CurrentPoint, KeyModifiers, GetIntermediatePoints
            tables[0] = Table(0,
                (PtrFn)((IntPtr self, IntPtr* v) => { var b = Base(self, 0); AddRef(b); *v = Iface(b, 2); return 0; }),
                (IntFn)((IntPtr self, int* v) => { *v = 0; return 0; }),
                (PtrFn)((IntPtr self, IntPtr* v) => { *v = IntPtr.Zero; return unchecked((int)0x80004001); }));
            // ICoreWindowEventArgs: Handled
            tables[1] = Table(1,
                (BoolFn)((IntPtr self, byte* v) => { *v = (byte)(Data(self, 1)->Handled != 0 ? 1 : 0); return 0; }),
                (SetBoolFn)((IntPtr self, byte v) => { Data(self, 1)->Handled = v; return 0; }));
            // IPointerPoint: PointerDevice, Position, RawPosition, PointerId, FrameId, Timestamp, IsInContact, Properties
            tables[2] = Table(2,
                (PtrFn)((IntPtr self, IntPtr* v) => { var b = Base(self, 2); AddRef(b); *v = Iface(b, 4); return 0; }),
                (PointFn)((IntPtr self, float* v) => { var d = Data(self, 2); v[0] = d->X; v[1] = d->Y; return 0; }),
                (PointFn)((IntPtr self, float* v) => { var d = Data(self, 2); v[0] = d->X; v[1] = d->Y; return 0; }),
                (IntFn)((IntPtr self, int* v) => { *v = (int)Data(self, 2)->Id; return 0; }),
                (IntFn)((IntPtr self, int* v) => { *v = (int)Data(self, 2)->Frame; return 0; }),
                (LongFn)((IntPtr self, ulong* v) => { *v = Data(self, 2)->Time; return 0; }),
                (BoolFn)((IntPtr self, byte* v) => { *v = (byte)(Data(self, 2)->InContact != 0 ? 1 : 0); return 0; }),
                (PtrFn)((IntPtr self, IntPtr* v) => { var b = Base(self, 2); AddRef(b); *v = Iface(b, 3); return 0; }));
            // IPointerPointProperties
            BoolFn no = (IntPtr self, byte* v) => { *v = 0; return 0; };
            BoolFn yes = (IntPtr self, byte* v) => { *v = 1; return 0; };
            BoolFn contact = (IntPtr self, byte* v) => { *v = (byte)(Data(self, 3)->InContact != 0 ? 1 : 0); return 0; };
            FloatFn zero = (IntPtr self, float* v) => { *v = 0; return 0; };
            RectFn rect = (IntPtr self, float* v) => { var d = Data(self, 3); v[0] = d->X - 4; v[1] = d->Y - 4; v[2] = 8; v[3] = 8; return 0; };
            tables[3] = Table(3,
                (FloatFn)((IntPtr self, float* v) => { *v = Data(self, 3)->InContact != 0 ? 0.5f : 0; return 0; }),   // Pressure
                no, no, zero, zero, zero, zero,          // IsInverted, IsEraser, Orientation, XTilt, YTilt, Twist
                rect, rect, yes,                         // ContactRect, ContactRectRaw, TouchConfidence
                contact, no, no,                         // IsLeft/Right/MiddleButtonPressed
                (IntFn)((IntPtr self, int* v) => { *v = 0; return 0; }), no,   // MouseWheelDelta, IsHorizontalMouseWheel
                (BoolFn)((IntPtr self, byte* v) => { *v = (byte)(Data(self, 3)->Id == Primary ? 1 : 0); return 0; }),   // IsPrimary
                yes, no, no, no, no,                     // IsInRange, IsCanceled, IsBarrelButtonPressed, IsXButton1/2Pressed
                (IntFn)((IntPtr self, int* v) => { *v = 0; return 0; }),   // PointerUpdateKind
                (UsageFn)((IntPtr self, uint p, uint i, int* v) => { *v = 0; return 0; }),
                (UsageFn)((IntPtr self, uint p, uint i, int* v) => { *v = 0; return 0; }));
            // IPointerDevice: a touch screen
            tables[4] = Table(4,
                (IntFn)((IntPtr self, int* v) => { *v = 0; return 0; }),   // PointerDeviceType.Touch
                yes,
                (IntFn)((IntPtr self, int* v) => { *v = 10; return 0; }),
                (RectFn)((IntPtr self, float* v) => { v[0] = 0; v[1] = 0; v[2] = (float)Layout.Screen.Width; v[3] = (float)Layout.Screen.Height; return 0; }),
                (RectFn)((IntPtr self, float* v) => { v[0] = 0; v[1] = 0; v[2] = (float)Layout.Screen.Width; v[3] = (float)Layout.Screen.Height; return 0; }),
                (PtrFn)((IntPtr self, IntPtr* v) => { *v = IntPtr.Zero; return unchecked((int)0x80004001); }));
        }

        internal static uint Primary;

        /* a new PointerEventArgs (one reference, for the caller to release) */
        internal static IntPtr Make(uint id, float x, float y, bool contact)
        {
            lock (keep) Build();
            IntPtr b = Marshal.AllocHGlobal(DataAt + sizeof(Contact));
            for (int i = 0; i < Slots; i++) *(IntPtr*)(b + i * IntPtr.Size) = tables[i];
            *(int*)(b + Count) = 1;
            var d = (Contact*)(b + DataAt);
            *d = new Contact { Id = id, X = x, Y = y, InContact = contact ? 1 : 0, Time = (ulong)(Stopwatch.GetTimestamp() * 1000000.0 / Stopwatch.Frequency), Frame = ++frame };
            return b;
        }
        internal static void Release(IntPtr args) => Com.Release(args);
    }
}
