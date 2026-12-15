// XNA's GraphicsDevice on Direct3D 11. The game draws into a back buffer of its own size (the phone's 800x480 or
// 480x800); Present scales it, keeping its shape, onto the window's swap chain.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WinePogue.Phone;
using WinePogue.Phone.Native;
using static WinePogue.Phone.Native.D3D11;
using static WinePogue.Phone.Native.D3DConst;

namespace Microsoft.Xna.Framework.Graphics
{
    public partial class GraphicsDevice : IDisposable
    {
        internal static GraphicsDevice Current;
        /* the immediate context is used by one thread at a time: games load (and fill) textures on other threads */
        internal static readonly object Sync = new object();
        internal IntPtr Device, Context;
        IntPtr factory, swap, swapRtv;
        uint swapW, swapH;
        RenderTarget2D backBuffer;
        readonly RenderTargetBinding[] targets = new RenderTargetBinding[4];
        int targetCount;
        static RectangleF presentRect;
        int presents;        // where the back buffer was last shown in the window, in pixels
        static Vector2 backBufferSize = new Vector2(800, 480);

        BlendState blend = BlendState.Opaque;
        DepthStencilState depth = DepthStencilState.Default;
        RasterizerState raster = RasterizerState.CullCounterClockwise;
        Color blendFactor = Color.White;
        int referenceStencil, multiSampleMask = -1;
        Viewport viewport;
        Rectangle scissor;
        bool stateDirty = true, viewportDirty = true, scissorDirty = true;
        IndexBuffer indices;
        readonly VertexBufferBinding[] vertexBuffers = new VertexBufferBinding[16];
        int vertexBufferCount;
        bool vertexBuffersDirty = true;
        internal ShaderProgram Program;
        IntPtr constants;
        bool shadersDirty = true;
        readonly Dictionary<(VertexDeclaration, ShaderProgram), IntPtr> layouts = new Dictionary<(VertexDeclaration, ShaderProgram), IntPtr>();
        IntPtr defaultsBuffer;
        DynamicBuffer userVertices, userIndices;
        bool disposed;

        public GraphicsDevice(GraphicsAdapter adapter, GraphicsProfile graphicsProfile, PresentationParameters presentationParameters)
        {
            Adapter = adapter ?? GraphicsAdapter.DefaultAdapter;
            GraphicsProfile = graphicsProfile;
            PresentationParameters = presentationParameters ?? throw new ArgumentNullException(nameof(presentationParameters));
            Textures = new TextureCollection(this, 16, false);
            VertexTextures = new TextureCollection(this, 4, true);
            SamplerStates = new SamplerStateCollection(this, 16, false);
            VertexSamplerStates = new SamplerStateCollection(this, 4, true);
            CreateDevice();
            Current = this;
            CreateBackBuffer();
        }

        unsafe void CreateDevice()
        {
            uint* levels = stackalloc uint[] { 0xb000, 0xa100, 0xa000, 0x9300 };
            IntPtr dev, ctx;
            uint level;
            int hr = D3D11CreateDevice(IntPtr.Zero, 1 /* hardware */, IntPtr.Zero, 0x20 /* BGRA support */, levels, 4, 7, &dev, &level, &ctx);
            Com.Check(hr, "D3D11CreateDevice");
            Device = dev; Context = ctx;
            Log.Write($"Direct3D 11 device, feature level {level >> 12}.{(level >> 8) & 0xf}");
            Com.Check(Com.QueryInterface(dev, IID_IDXGIDevice, out var dxgiDevice), "IDXGIDevice");
            Com.Check(GetAdapter(dxgiDevice, out var dxgiAdapter), "IDXGIDevice.GetAdapter");
            Com.Check(GetParent(dxgiAdapter, IID_IDXGIFactory2, out factory), "IDXGIFactory2");
            Com.Release(dxgiAdapter);
            Com.Release(dxgiDevice);
            // a vertex buffer of default values (white, zero) for what a shader reads and the vertices lack
            float* defaults = stackalloc float[16] { 1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
            var desc = new D3D11_BUFFER_DESC { ByteWidth = 64, Usage = USAGE_IMMUTABLE, BindFlags = BIND_VERTEX_BUFFER };
            var init = new D3D11_SUBRESOURCE_DATA { pSysMem = (IntPtr)defaults };
            IntPtr buf;
            Com.Check(CreateBuffer(dev, &desc, &init, &buf), "CreateBuffer");
            defaultsBuffer = buf;
            userVertices = new DynamicBuffer(this, BIND_VERTEX_BUFFER, 1 << 20);
            userIndices = new DynamicBuffer(this, BIND_INDEX_BUFFER, 1 << 18);
        }

        void CreateBackBuffer()
        {
            var pp = PresentationParameters;
            if (pp.BackBufferWidth <= 0) pp.BackBufferWidth = 800;
            if (pp.BackBufferHeight <= 0) pp.BackBufferHeight = 480;
            backBuffer?.Dispose();
            backBuffer = new RenderTarget2D(this, pp.BackBufferWidth, pp.BackBufferHeight, false, SurfaceFormat.Color, pp.DepthStencilFormat, 0, RenderTargetUsage.PreserveContents);
            backBufferSize = new Vector2(pp.BackBufferWidth, pp.BackBufferHeight);
            SetRenderTarget(null);
        }

        public PresentationParameters PresentationParameters { get; private set; }
        public GraphicsAdapter Adapter { get; }
        public GraphicsProfile GraphicsProfile { get; }
        public GraphicsDeviceStatus GraphicsDeviceStatus => GraphicsDeviceStatus.Normal;
        public DisplayMode DisplayMode => Adapter.CurrentDisplayMode;
        public TextureCollection Textures { get; }
        public TextureCollection VertexTextures { get; }
        public SamplerStateCollection SamplerStates { get; }
        public SamplerStateCollection VertexSamplerStates { get; }
        public bool IsDisposed => disposed;

        public IndexBuffer Indices { get => indices; set { indices = value; } }
        public Rectangle ScissorRectangle { get => scissor; set { scissor = value; scissorDirty = true; } }
        public Viewport Viewport { get => viewport; set { viewport = value; viewportDirty = true; } }
        public BlendState BlendState { get => blend; set { blend = value ?? throw new ArgumentNullException(nameof(value)); stateDirty = true; } }
        public Color BlendFactor { get => blendFactor; set { blendFactor = value; stateDirty = true; } }
        public int MultiSampleMask { get => multiSampleMask; set { multiSampleMask = value; stateDirty = true; } }
        public DepthStencilState DepthStencilState { get => depth; set { depth = value ?? throw new ArgumentNullException(nameof(value)); stateDirty = true; } }
        public int ReferenceStencil { get => referenceStencil; set { referenceStencil = value; stateDirty = true; } }
        public RasterizerState RasterizerState { get => raster; set { raster = value ?? throw new ArgumentNullException(nameof(value)); stateDirty = true; } }

        public event EventHandler<EventArgs> DeviceLost;
        public event EventHandler<EventArgs> DeviceReset;
        public event EventHandler<EventArgs> DeviceResetting;
        public event EventHandler<ResourceCreatedEventArgs> ResourceCreated;
        public event EventHandler<ResourceDestroyedEventArgs> ResourceDestroyed;
        public event EventHandler<EventArgs> Disposing;

        internal void MarkStates() { stateDirty = true; }
        internal void MarkTextures() { texturesDirty = true; }
        bool texturesDirty = true;

        // ---- render targets ----
        public RenderTargetBinding[] GetRenderTargets()
        {
            if (targets[0].RenderTarget == backBuffer) return new RenderTargetBinding[0];
            var r = new RenderTargetBinding[targetCount];
            Array.Copy(targets, r, targetCount);
            return r;
        }
        public void SetRenderTarget(RenderTarget2D renderTarget)
        {
            if (renderTarget == null) SetRenderTargets(null);
            else SetRenderTargets(new RenderTargetBinding(renderTarget));
        }
        public void SetRenderTarget(RenderTargetCube renderTarget, CubeMapFace cubeMapFace)
        {
            Stub.Missing("GraphicsDevice.SetRenderTarget(RenderTargetCube)");
            SetRenderTargets(null);
        }
        public unsafe void SetRenderTargets(params RenderTargetBinding[] renderTargets)
        { lock (GraphicsDevice.Sync) {
            // a texture now drawn into may not also be read
            Textures.Unbind(renderTargets);
            if (renderTargets == null || renderTargets.Length == 0)
            {
                targets[0] = new RenderTargetBinding(backBuffer);
                targetCount = 1;
            }
            else
            {
                targetCount = Math.Min(renderTargets.Length, 4);
                Array.Copy(renderTargets, targets, targetCount);
            }
            IntPtr* rtvs = stackalloc IntPtr[4];
            for (int i = 0; i < targetCount; i++) rtvs[i] = ((RenderTarget2D)targets[i].RenderTarget).Rtv;
            var first = (RenderTarget2D)targets[0].RenderTarget;
            OMSetRenderTargets(Context, (uint)targetCount, rtvs, first.Dsv);
            Viewport = new Viewport(0, 0, first.Width, first.Height);
            ScissorRectangle = new Rectangle(0, 0, first.Width, first.Height);
        } }
        internal RenderTarget2D CurrentTarget => (RenderTarget2D)targets[0].RenderTarget;
        internal RenderTarget2D BackBufferTarget => backBuffer;

        // ---- clearing ----
        public void Clear(Color color) => Clear(ClearOptions.Target | ClearOptions.DepthBuffer | ClearOptions.Stencil, color.ToVector4(), 1f, 0);
        public void Clear(ClearOptions options, Color color, float depth, int stencil) => Clear(options, color.ToVector4(), depth, stencil);
        public unsafe void Clear(ClearOptions options, Vector4 color, float depth, int stencil)
        { lock (GraphicsDevice.Sync) {
            float* c = stackalloc float[4] { color.X, color.Y, color.Z, color.W };
            if ((options & ClearOptions.Target) != 0)
                for (int i = 0; i < targetCount; i++) ClearRenderTargetView(Context, ((RenderTarget2D)targets[i].RenderTarget).Rtv, c);
            var dsv = CurrentTarget.Dsv;
            uint flags = ((options & ClearOptions.DepthBuffer) != 0 ? CLEAR_DEPTH : 0) | ((options & ClearOptions.Stencil) != 0 ? CLEAR_STENCIL : 0);
            if (dsv != IntPtr.Zero && flags != 0) ClearDepthStencilView(Context, dsv, flags, depth, (byte)stencil);
        } }

        // ---- vertex and index buffers ----
        public VertexBufferBinding[] GetVertexBuffers()
        {
            var r = new VertexBufferBinding[vertexBufferCount];
            Array.Copy(vertexBuffers, r, vertexBufferCount);
            return r;
        }
        public void SetVertexBuffer(VertexBuffer vertexBuffer) => SetVertexBuffer(vertexBuffer, 0);
        public void SetVertexBuffer(VertexBuffer vertexBuffer, int vertexOffset)
        {
            if (vertexBuffer == null) { vertexBufferCount = 0; vertexBuffersDirty = true; return; }
            vertexBuffers[0] = new VertexBufferBinding(vertexBuffer, vertexOffset);
            vertexBufferCount = 1;
            vertexBuffersDirty = true;
        }
        public void SetVertexBuffers(params VertexBufferBinding[] vertexBuffers)
        {
            vertexBufferCount = vertexBuffers == null ? 0 : Math.Min(vertexBuffers.Length, 16);
            if (vertexBufferCount > 0) Array.Copy(vertexBuffers, this.vertexBuffers, vertexBufferCount);
            vertexBuffersDirty = true;
        }

        // ---- shaders (set by EffectPass.Apply) ----
        internal void SetProgram(ShaderProgram program, IntPtr constantBuffer)
        {
            if (Program != program || constants != constantBuffer) shadersDirty = true;
            Program = program;
            constants = constantBuffer;
        }

        unsafe void Flush(VertexDeclaration decl, IntPtr vb, uint stride, uint offset, bool user)
        {
            if (stateDirty)
            {
                float* f = stackalloc float[4];
                var v = blendFactor.ToVector4();
                f[0] = v.X; f[1] = v.Y; f[2] = v.Z; f[3] = v.W;
                OMSetBlendState(Context, blend.Get(this), f, (uint)multiSampleMask);
                OMSetDepthStencilState(Context, depth.Get(this), (uint)referenceStencil);
                RSSetState(Context, raster.Get(this));
                stateDirty = false;
            }
            if (viewportDirty)
            {
                var vp = new D3D11_VIEWPORT { TopLeftX = viewport.X, TopLeftY = viewport.Y, Width = viewport.Width, Height = viewport.Height, MinDepth = viewport.MinDepth, MaxDepth = viewport.MaxDepth };
                RSSetViewports(Context, 1, &vp);
                viewportDirty = false;
            }
            if (scissorDirty)
            {
                var r = new D3D11_RECT { left = scissor.X, top = scissor.Y, right = scissor.Right, bottom = scissor.Bottom };
                RSSetScissorRects(Context, 1, &r);
                scissorDirty = false;
            }
            Textures.Apply();
            SamplerStates.Apply();
            if (Program == null) Program = ShaderProgram.Fallback(this);
            if (shadersDirty)
            {
                VSSetShader(Context, Program.Vs);
                PSSetShader(Context, Program.Ps);
                IntPtr cb = constants;
                VSSetConstantBuffers(Context, 0, 1, &cb);
                PSSetConstantBuffers(Context, 0, 1, &cb);
                shadersDirty = false;
            }
            IASetInputLayout(Context, !user && vertexBufferCount > 1 ? MultiStreamLayout(Program) : Layout(decl, Program));
            IntPtr d = defaultsBuffer;
            uint zero = 0;
            IASetVertexBuffers(Context, 15, 1, &d, &zero, &zero);
            if (user)
            {
                IASetVertexBuffers(Context, 0, 1, &vb, &stride, &offset);
                vertexBuffersDirty = true;
            }
            else if (vertexBuffersDirty)
            {
                IntPtr* bufs = stackalloc IntPtr[16];
                uint* strides = stackalloc uint[16];
                uint* offsets = stackalloc uint[16];
                for (int i = 0; i < vertexBufferCount; i++)
                {
                    var b = vertexBuffers[i];
                    bufs[i] = b.VertexBuffer.Buffer;
                    strides[i] = (uint)b.VertexBuffer.VertexDeclaration.VertexStride;
                    offsets[i] = (uint)(b.VertexOffset * b.VertexBuffer.VertexDeclaration.VertexStride);
                }
                IASetVertexBuffers(Context, 0, (uint)Math.Max(vertexBufferCount, 1), bufs, strides, offsets);
                vertexBuffersDirty = false;
            }
        }

        IntPtr Layout(VertexDeclaration decl, ShaderProgram program)
        {
            if (layouts.TryGetValue((decl, program), out var layout)) return layout;
            layout = BuildLayout(new[] { decl }, program);
            layouts[(decl, program)] = layout;
            return layout;
        }

        // vertices from several buffers at once (SetVertexBuffers), each of its own declaration: Angry Birds Rio's
        // engine keeps positions, colours and texture coordinates apart
        readonly List<(VertexDeclaration[] decls, ShaderProgram program, IntPtr layout)> multiLayouts = new List<(VertexDeclaration[], ShaderProgram, IntPtr)>();
        IntPtr MultiStreamLayout(ShaderProgram program)
        {
            foreach (var (decls, p, l) in multiLayouts)
            {
                if (p != program || decls.Length != vertexBufferCount) continue;
                int i = 0;
                while (i < decls.Length && decls[i] == vertexBuffers[i].VertexBuffer.VertexDeclaration) i++;
                if (i == decls.Length) return l;
            }
            var key = new VertexDeclaration[vertexBufferCount];
            for (int i = 0; i < key.Length; i++) key[i] = vertexBuffers[i].VertexBuffer.VertexDeclaration;
            var layout = BuildLayout(key, program);
            multiLayouts.Add((key, program, layout));
            return layout;
        }

        unsafe IntPtr BuildLayout(VertexDeclaration[] decls, ShaderProgram program)
        {
            IntPtr layout;
            var elems = new List<D3D11_INPUT_ELEMENT_DESC>();
            var names = new List<IntPtr>();
            var have = new HashSet<(string, int)>();
            void Add(string semantic, int index, uint format, uint slot, uint offset)
            {
                var n = Marshal.StringToHGlobalAnsi(semantic);
                names.Add(n);
                elems.Add(new D3D11_INPUT_ELEMENT_DESC { SemanticName = n, SemanticIndex = (uint)index, Format = format, InputSlot = slot, AlignedByteOffset = offset });
            }
            for (int slot = 0; slot < decls.Length; slot++)
                foreach (var e in decls[slot].GetVertexElements())
                {
                    string sem = VertexDeclaration.Semantic(e.VertexElementUsage);
                    if (!have.Add((sem, e.UsageIndex))) continue;
                    Add(sem, e.UsageIndex, VertexDeclaration.Format(e.VertexElementFormat), (uint)slot, (uint)e.Offset);
                }
            // a semantic the shader reads that the vertices lack: from the buffer of defaults (white colour, zeros)
            foreach (var (sem, idx) in program.Inputs)
                if (!have.Contains((sem, idx)))
                    Add(sem, idx, sem == "BLENDINDICES" ? R8G8B8A8_UINT : R32G32B32A32_FLOAT, 15, sem == "COLOR" ? 0u : 16u);
            var arr = elems.ToArray();
            fixed (D3D11_INPUT_ELEMENT_DESC* p = arr)
            fixed (byte* code = program.VsCode)
            {
                IntPtr l;
                int hr = CreateInputLayout(Device, p, (uint)arr.Length, code, (IntPtr)program.VsCode.Length, &l);
                if (hr < 0) Log.Write($"CreateInputLayout failed: 0x{hr:x8} for {string.Join<VertexDeclaration>(", ", decls)}");
                layout = hr < 0 ? IntPtr.Zero : l;
            }
            foreach (var n in names) Marshal.FreeHGlobal(n);
            return layout;
        }

        static int VertexCount(PrimitiveType type, int primitives)
            => type switch
            {
                PrimitiveType.TriangleList => primitives * 3,
                PrimitiveType.TriangleStrip => primitives + 2,
                PrimitiveType.LineList => primitives * 2,
                PrimitiveType.LineStrip => primitives + 1,
                _ => primitives * 3,
            };
        static uint Topology(PrimitiveType type)
            => type switch
            {
                PrimitiveType.TriangleList => TOPOLOGY_TRIANGLELIST,
                PrimitiveType.TriangleStrip => TOPOLOGY_TRIANGLESTRIP,
                PrimitiveType.LineList => TOPOLOGY_LINELIST,
                PrimitiveType.LineStrip => TOPOLOGY_LINESTRIP,
                _ => TOPOLOGY_TRIANGLELIST,
            };

        // ---- drawing ----
        public void DrawIndexedPrimitives(PrimitiveType primitiveType, int baseVertex, int minVertexIndex, int numVertices, int startIndex, int primitiveCount)
        { lock (GraphicsDevice.Sync) {
            if (vertexBufferCount == 0 || indices == null || primitiveCount <= 0) return;
            Flush(vertexBuffers[0].VertexBuffer.VertexDeclaration, IntPtr.Zero, 0, 0, false);
            IASetIndexBuffer(Context, indices.Buffer, indices.IndexElementSize == IndexElementSize.SixteenBits ? R16_UINT : R32_UINT, 0);
            IASetPrimitiveTopology(Context, Topology(primitiveType));
            D3D11.DrawIndexed(Context, (uint)VertexCount(primitiveType, primitiveCount), (uint)startIndex, baseVertex);
        } }
        public void DrawPrimitives(PrimitiveType primitiveType, int startVertex, int primitiveCount)
        { lock (GraphicsDevice.Sync) {
            if (vertexBufferCount == 0 || primitiveCount <= 0) return;
            Flush(vertexBuffers[0].VertexBuffer.VertexDeclaration, IntPtr.Zero, 0, 0, false);
            IASetPrimitiveTopology(Context, Topology(primitiveType));
            D3D11.Draw(Context, (uint)VertexCount(primitiveType, primitiveCount), (uint)startVertex);
        } }
        public void DrawInstancedPrimitives(PrimitiveType primitiveType, int baseVertex, int minVertexIndex, int numVertices, int startIndex, int primitiveCount, int instanceCount)
        { lock (GraphicsDevice.Sync) {
            if (vertexBufferCount == 0 || indices == null) return;
            Flush(vertexBuffers[0].VertexBuffer.VertexDeclaration, IntPtr.Zero, 0, 0, false);
            IASetIndexBuffer(Context, indices.Buffer, indices.IndexElementSize == IndexElementSize.SixteenBits ? R16_UINT : R32_UINT, 0);
            IASetPrimitiveTopology(Context, Topology(primitiveType));
            DrawIndexedInstanced(Context, (uint)VertexCount(primitiveType, primitiveCount), (uint)instanceCount, (uint)startIndex, baseVertex, 0);
        } }

        public void DrawUserPrimitives<T>(PrimitiveType primitiveType, T[] vertexData, int vertexOffset, int primitiveCount) where T : struct, IVertexType
            => DrawUserPrimitives(primitiveType, vertexData, vertexOffset, primitiveCount, VertexDeclaration.Of<T>());
        public unsafe void DrawUserPrimitives<T>(PrimitiveType primitiveType, T[] vertexData, int vertexOffset, int primitiveCount, VertexDeclaration vertexDeclaration) where T : struct
        { lock (GraphicsDevice.Sync) {
            if (primitiveCount <= 0) return;
            int count = VertexCount(primitiveType, primitiveCount), stride = vertexDeclaration.VertexStride;
            using (var pin = Pin.Of(vertexData, vertexOffset))
            {
                uint offset = userVertices.Write(pin.Ptr, count * stride, stride);
                Flush(vertexDeclaration, userVertices.Buffer, (uint)stride, 0, true);
                IASetPrimitiveTopology(Context, Topology(primitiveType));
                D3D11.Draw(Context, (uint)count, offset / (uint)stride);
            }
        } }
        public void DrawUserIndexedPrimitives<T>(PrimitiveType primitiveType, T[] vertexData, int vertexOffset, int numVertices, short[] indexData, int indexOffset, int primitiveCount) where T : struct, IVertexType
            => DrawUserIndexed(primitiveType, vertexData, vertexOffset, numVertices, indexData, indexOffset, primitiveCount, VertexDeclaration.Of<T>(), 2);
        public void DrawUserIndexedPrimitives<T>(PrimitiveType primitiveType, T[] vertexData, int vertexOffset, int numVertices, int[] indexData, int indexOffset, int primitiveCount) where T : struct, IVertexType
            => DrawUserIndexed(primitiveType, vertexData, vertexOffset, numVertices, indexData, indexOffset, primitiveCount, VertexDeclaration.Of<T>(), 4);
        public void DrawUserIndexedPrimitives<T>(PrimitiveType primitiveType, T[] vertexData, int vertexOffset, int numVertices, short[] indexData, int indexOffset, int primitiveCount, VertexDeclaration vertexDeclaration) where T : struct
            => DrawUserIndexed(primitiveType, vertexData, vertexOffset, numVertices, indexData, indexOffset, primitiveCount, vertexDeclaration, 2);
        public void DrawUserIndexedPrimitives<T>(PrimitiveType primitiveType, T[] vertexData, int vertexOffset, int numVertices, int[] indexData, int indexOffset, int primitiveCount, VertexDeclaration vertexDeclaration) where T : struct
            => DrawUserIndexed(primitiveType, vertexData, vertexOffset, numVertices, indexData, indexOffset, primitiveCount, vertexDeclaration, 4);

        unsafe void DrawUserIndexed<T, I>(PrimitiveType primitiveType, T[] vertexData, int vertexOffset, int numVertices, I[] indexData, int indexOffset, int primitiveCount, VertexDeclaration decl, int indexSize)
            where T : struct where I : struct
        { lock (GraphicsDevice.Sync) {
            if (primitiveCount <= 0) return;
            int count = VertexCount(primitiveType, primitiveCount), stride = decl.VertexStride;
            using (var pv = Pin.Of(vertexData, vertexOffset))
            using (var pi = Pin.Of(indexData, indexOffset))
            {
                uint voff = userVertices.Write(pv.Ptr, numVertices * stride, stride);
                uint ioff = userIndices.Write(pi.Ptr, count * indexSize, indexSize);
                Flush(decl, userVertices.Buffer, (uint)stride, 0, true);
                IASetIndexBuffer(Context, userIndices.Buffer, indexSize == 2 ? R16_UINT : R32_UINT, 0);
                IASetPrimitiveTopology(Context, Topology(primitiveType));
                D3D11.DrawIndexed(Context, (uint)count, ioff / (uint)indexSize, (int)(voff / (uint)stride));
            }
        } }

        // ---- presenting ----
        public void Present() => Present(null, null, IntPtr.Zero);
        public unsafe void Present(Rectangle? sourceRectangle, Rectangle? destinationRectangle, IntPtr overrideWindowHandle)
        { lock (GraphicsDevice.Sync) {
            if (!EnsureSwapChain()) return;
            // the stage turns the window when the game's orientation is set: follow its size
            if ((++presents & 15) == 0) WindowResized();
            var saved = (targets[0], targetCount);
            // the back buffer onto the window, keeping its shape (black bars where they differ)
            float bw = backBuffer.Width, bh = backBuffer.Height, s = Math.Min(swapW / bw, swapH / bh);
            float w = bw * s, h = bh * s, x = (swapW - w) / 2, y = (swapH - h) / 2;
            presentRect = new RectangleF(x, y, w, h);
            float* black = stackalloc float[4] { 0, 0, 0, 1 };
            IntPtr rtv = swapRtv;
            OMSetRenderTargets(Context, 1, &rtv, IntPtr.Zero);
            ClearRenderTargetView(Context, rtv, black);
            Blitter.Draw(this, backBuffer, new D3D11_VIEWPORT { TopLeftX = x, TopLeftY = y, Width = w, Height = h, MaxDepth = 1 });
            int hr = D3D11.Present(swap, PresentationParameters.PresentationInterval == PresentInterval.Immediate ? 0u : 1u, 0);
            if (hr < 0) Log.Write($"Present failed: 0x{hr:x8}");
            // the game's targets again
            if (saved.Item1.RenderTarget == backBuffer) SetRenderTarget(null);
            else { var t = new RenderTargetBinding[saved.Item2]; Array.Copy(targets, t, saved.Item2); SetRenderTargets(t); }
            stateDirty = shadersDirty = vertexBuffersDirty = texturesDirty = true;
            Textures.Dirty(); SamplerStates.Dirty();
        } }

        /* native code drew with the device (a page's DrawingSurface): everything is set again before the next draw */
        internal void ForgetState()
        { lock (GraphicsDevice.Sync) {
            stateDirty = shadersDirty = vertexBuffersDirty = texturesDirty = viewportDirty = scissorDirty = true;
            Textures.Dirty(); SamplerStates.Dirty(); VertexTextures.Dirty(); VertexSamplerStates.Dirty();
            SetRenderTargets(GetRenderTargets());
        } }

        unsafe bool EnsureSwapChain()
        {
            if (swap != IntPtr.Zero) return true;
            var window = PhoneView.Window;
            if (window == null) return false;
            var b = window.Bounds;
            swapW = (uint)Math.Max(1, Math.Round(b.Width * PhoneView.Scale));
            swapH = (uint)Math.Max(1, Math.Round(b.Height * PhoneView.Scale));
            var desc = new DXGI_SWAP_CHAIN_DESC1 { Width = swapW, Height = swapH, Format = B8G8R8A8_UNORM, SampleCount = 1, BufferUsage = 0x20, BufferCount = 2, Scaling = 0, SwapEffect = 3 /* flip sequential */ };
            IntPtr unk = Marshal.GetIUnknownForObject(window), sc;
            int hr = CreateSwapChainForCoreWindow(factory, Device, unk, &desc, IntPtr.Zero, &sc);
            Marshal.Release(unk);
            if (hr < 0) { Log.Write($"CreateSwapChainForCoreWindow failed: 0x{hr:x8}"); return false; }
            swap = sc;
            Log.Write($"swap chain {swapW}x{swapH}, back buffer {backBuffer.Width}x{backBuffer.Height}");
            return SwapTarget();
        }
        unsafe bool SwapTarget()
        {
            Com.Check(GetBuffer(swap, 0, IID_ID3D11Texture2D, out var tex), "GetBuffer");
            IntPtr rtv;
            int hr = CreateRenderTargetView(Device, tex, null, &rtv);
            Com.Release(tex);
            if (hr < 0) return false;
            swapRtv = rtv;
            return true;
        }
        internal unsafe void WindowResized()
        { lock (GraphicsDevice.Sync) {
            if (swap == IntPtr.Zero) return;
            var window = PhoneView.Window;
            if (window == null) return;
            var b = window.Bounds;
            uint w = (uint)Math.Max(1, Math.Round(b.Width * PhoneView.Scale)), h = (uint)Math.Max(1, Math.Round(b.Height * PhoneView.Scale));
            if (w == swapW && h == swapH) return;
            Com.SafeRelease(ref swapRtv);
            OMSetRenderTargets(Context, 0, null, IntPtr.Zero);
            int hr = ResizeBuffers(swap, 0, w, h, 0, 0);
            if (hr < 0) Log.Write($"ResizeBuffers failed: 0x{hr:x8}");
            swapW = w; swapH = h;
            Log.Write($"swap chain now {w}x{h}");
            SwapTarget();
            SetRenderTargets(GetRenderTargets());
        } }

        /* a point in the window (pixels) on the back buffer, for touch */
        internal static Vector2 WindowToBackBuffer(Vector2 p)
        {
            if (presentRect.Width <= 0) return p;
            return new Vector2((p.X - presentRect.X) * backBufferSize.X / presentRect.Width, (p.Y - presentRect.Y) * backBufferSize.Y / presentRect.Height);
        }

        public void GetBackBufferData<T>(T[] data) where T : struct => backBuffer.GetData(data);
        public void GetBackBufferData<T>(T[] data, int startIndex, int elementCount) where T : struct => backBuffer.GetData(data, startIndex, elementCount);
        public void GetBackBufferData<T>(Rectangle? rect, T[] data, int startIndex, int elementCount) where T : struct => backBuffer.GetData(0, rect, data, startIndex, elementCount);

        public void Reset() => Reset(PresentationParameters);
        public void Reset(PresentationParameters presentationParameters) => Reset(presentationParameters, Adapter);
        public void Reset(PresentationParameters presentationParameters, GraphicsAdapter graphicsAdapter)
        {
            DeviceResetting?.Invoke(this, EventArgs.Empty);
            PresentationParameters = presentationParameters ?? throw new ArgumentNullException(nameof(presentationParameters));
            if (backBuffer == null || backBuffer.Width != presentationParameters.BackBufferWidth || backBuffer.Height != presentationParameters.BackBufferHeight)
                CreateBackBuffer();
            DeviceReset?.Invoke(this, EventArgs.Empty);
        }

        ~GraphicsDevice() { Dispose(false); }
        public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }
        protected virtual void Dispose(bool disposing)
        {
            if (disposed) return;
            disposed = true;
            if (disposing) Disposing?.Invoke(this, EventArgs.Empty);
            Com.SafeRelease(ref swapRtv);
            Com.SafeRelease(ref swap);
            if (Current == this) Current = null;
        }
    }

    internal struct RectangleF
    {
        public float X, Y, Width, Height;
        public RectangleF(float x, float y, float w, float h) { X = x; Y = y; Width = w; Height = h; }
    }

    /* a ring buffer for DrawUser*Primitives and SpriteBatch: written without waiting for the GPU (no-overwrite),
     * started again (discard) when full */
    internal sealed unsafe class DynamicBuffer
    {
        readonly GraphicsDevice device;
        public IntPtr Buffer;
        int size, position;
        readonly uint bind;
        public DynamicBuffer(GraphicsDevice device, uint bind, int size) { this.device = device; this.bind = bind; Create(size); }
        void Create(int bytes)
        {
            Com.SafeRelease(ref Buffer);
            size = bytes;
            position = 0;
            var desc = new D3D11_BUFFER_DESC { ByteWidth = (uint)size, Usage = USAGE_DYNAMIC, BindFlags = bind, CPUAccessFlags = CPU_ACCESS_WRITE };
            IntPtr b;
            Com.Check(CreateBuffer(device.Device, &desc, null, &b), "CreateBuffer (dynamic)");
            Buffer = b;
        }
        /* the bytes copied in; returns their offset (a multiple of align) */
        public uint Write(byte* data, int bytes, int align)
        {
            if (bytes > size) Create(Math.Max(bytes, size * 2));
            int pos = (position + align - 1) / align * align;
            uint mode = MAP_WRITE_NO_OVERWRITE;
            if (pos + bytes > size) { pos = 0; mode = MAP_WRITE_DISCARD; }
            D3D11_MAPPED_SUBRESOURCE m;
            Com.Check(Map(device.Context, Buffer, 0, mode, 0, &m), "Map (dynamic)");
            System.Buffer.MemoryCopy(data, (byte*)m.pData + pos, size - pos, bytes);
            Unmap(device.Context, Buffer, 0);
            position = pos + bytes;
            return (uint)pos;
        }
    }
}
