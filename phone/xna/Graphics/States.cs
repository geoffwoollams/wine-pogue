using System;
using WinePogue.Phone.Native;
using static WinePogue.Phone.Native.D3D11;

namespace Microsoft.Xna.Framework.Graphics
{
    /* each state object makes its Direct3D 11 state when first used, again after a change */
    public partial class BlendState : GraphicsResource
    {
        public static readonly BlendState Opaque = Named("BlendState.Opaque", Blend.One, Blend.Zero);
        public static readonly BlendState AlphaBlend = Named("BlendState.AlphaBlend", Blend.One, Blend.InverseSourceAlpha);
        public static readonly BlendState Additive = Named("BlendState.Additive", Blend.SourceAlpha, Blend.One);
        public static readonly BlendState NonPremultiplied = Named("BlendState.NonPremultiplied", Blend.SourceAlpha, Blend.InverseSourceAlpha);
        static BlendState Named(string name, Blend src, Blend dst)
            => new BlendState { Name = name, ColorSourceBlend = src, AlphaSourceBlend = src, ColorDestinationBlend = dst, AlphaDestinationBlend = dst };

        Blend cs = Blend.One, cd = Blend.Zero, asrc = Blend.One, ad = Blend.Zero;
        BlendFunction cf, af;
        ColorWriteChannels w0 = ColorWriteChannels.All, w1 = ColorWriteChannels.All, w2 = ColorWriteChannels.All, w3 = ColorWriteChannels.All;
        IntPtr state;
        public BlendState() { }
        void Changed() { Com.SafeRelease(ref state); GraphicsDevice.Current?.MarkStates(); }
        public Blend ColorSourceBlend { get => cs; set { cs = value; Changed(); } }
        public Blend ColorDestinationBlend { get => cd; set { cd = value; Changed(); } }
        public BlendFunction ColorBlendFunction { get => cf; set { cf = value; Changed(); } }
        public Blend AlphaSourceBlend { get => asrc; set { asrc = value; Changed(); } }
        public Blend AlphaDestinationBlend { get => ad; set { ad = value; Changed(); } }
        public BlendFunction AlphaBlendFunction { get => af; set { af = value; Changed(); } }
        public ColorWriteChannels ColorWriteChannels { get => w0; set { w0 = value; Changed(); } }
        public ColorWriteChannels ColorWriteChannels1 { get => w1; set { w1 = value; Changed(); } }
        public ColorWriteChannels ColorWriteChannels2 { get => w2; set { w2 = value; Changed(); } }
        public ColorWriteChannels ColorWriteChannels3 { get => w3; set { w3 = value; Changed(); } }
        public Color BlendFactor { get; set; } = Color.White;
        public int MultiSampleMask { get; set; } = -1;

        static uint B(Blend b, bool alpha)
            => b switch
            {
                Blend.Zero => 1, Blend.One => 2,
                Blend.SourceColor => alpha ? 5u : 3u, Blend.InverseSourceColor => alpha ? 6u : 4u,
                Blend.SourceAlpha => 5, Blend.InverseSourceAlpha => 6, Blend.DestinationAlpha => 7, Blend.InverseDestinationAlpha => 8,
                Blend.DestinationColor => alpha ? 7u : 9u, Blend.InverseDestinationColor => alpha ? 8u : 10u,
                Blend.SourceAlphaSaturation => 11, Blend.BlendFactor => 14, Blend.InverseBlendFactor => 15, _ => 2,
            };
        static uint F(BlendFunction f) => f switch { BlendFunction.Subtract => 2, BlendFunction.ReverseSubtract => 3, BlendFunction.Min => 4, BlendFunction.Max => 5, _ => 1 };

        internal unsafe IntPtr Get(GraphicsDevice device)
        {
            if (state != IntPtr.Zero) return state;
            bool on = !(cs == Blend.One && cd == Blend.Zero && asrc == Blend.One && ad == Blend.Zero && cf == BlendFunction.Add && af == BlendFunction.Add);
            D3D11_RENDER_TARGET_BLEND_DESC T(ColorWriteChannels w) => new D3D11_RENDER_TARGET_BLEND_DESC
            {
                BlendEnable = on ? 1 : 0, SrcBlend = B(cs, false), DestBlend = B(cd, false), BlendOp = F(cf),
                SrcBlendAlpha = B(asrc, true), DestBlendAlpha = B(ad, true), BlendOpAlpha = F(af), RenderTargetWriteMask = (byte)w,
            };
            var d = new D3D11_BLEND_DESC { IndependentBlendEnable = 1, RT0 = T(w0), RT1 = T(w1), RT2 = T(w2), RT3 = T(w3) };
            d.RT4 = d.RT5 = d.RT6 = d.RT7 = T(ColorWriteChannels.All);
            IntPtr s;
            Com.Check(CreateBlendState(device.Device, &d, &s), "CreateBlendState");
            return state = s;
        }
        protected override void Dispose(bool disposing) { Com.SafeRelease(ref state); base.Dispose(disposing); }
    }

    public partial class DepthStencilState : GraphicsResource
    {
        public static readonly DepthStencilState None = new DepthStencilState { Name = "DepthStencilState.None", DepthBufferEnable = false, DepthBufferWriteEnable = false };
        public static readonly DepthStencilState Default = new DepthStencilState { Name = "DepthStencilState.Default" };
        public static readonly DepthStencilState DepthRead = new DepthStencilState { Name = "DepthStencilState.DepthRead", DepthBufferWriteEnable = false };

        bool depthOn = true, depthWrite = true, stencilOn, twoSided;
        CompareFunction depthFunc = CompareFunction.LessEqual, stencilFunc = CompareFunction.Always, ccwFunc = CompareFunction.Always;
        StencilOperation pass, fail, zfail, ccwPass, ccwFail, ccwZfail;
        int mask = -1, writeMask = -1;
        IntPtr state;
        public DepthStencilState() { }
        void Changed() { Com.SafeRelease(ref state); GraphicsDevice.Current?.MarkStates(); }
        public bool DepthBufferEnable { get => depthOn; set { depthOn = value; Changed(); } }
        public bool DepthBufferWriteEnable { get => depthWrite; set { depthWrite = value; Changed(); } }
        public CompareFunction DepthBufferFunction { get => depthFunc; set { depthFunc = value; Changed(); } }
        public bool StencilEnable { get => stencilOn; set { stencilOn = value; Changed(); } }
        public CompareFunction StencilFunction { get => stencilFunc; set { stencilFunc = value; Changed(); } }
        public StencilOperation StencilPass { get => pass; set { pass = value; Changed(); } }
        public StencilOperation StencilFail { get => fail; set { fail = value; Changed(); } }
        public StencilOperation StencilDepthBufferFail { get => zfail; set { zfail = value; Changed(); } }
        public bool TwoSidedStencilMode { get => twoSided; set { twoSided = value; Changed(); } }
        public CompareFunction CounterClockwiseStencilFunction { get => ccwFunc; set { ccwFunc = value; Changed(); } }
        public StencilOperation CounterClockwiseStencilPass { get => ccwPass; set { ccwPass = value; Changed(); } }
        public StencilOperation CounterClockwiseStencilFail { get => ccwFail; set { ccwFail = value; Changed(); } }
        public StencilOperation CounterClockwiseStencilDepthBufferFail { get => ccwZfail; set { ccwZfail = value; Changed(); } }
        public int StencilMask { get => mask; set { mask = value; Changed(); } }
        public int StencilWriteMask { get => writeMask; set { writeMask = value; Changed(); } }
        public int ReferenceStencil { get; set; }

        internal static uint Cmp(CompareFunction f)
            => f switch
            {
                CompareFunction.Never => 1, CompareFunction.Less => 2, CompareFunction.Equal => 3, CompareFunction.LessEqual => 4,
                CompareFunction.Greater => 5, CompareFunction.NotEqual => 6, CompareFunction.GreaterEqual => 7, _ => 8,
            };
        static uint Op(StencilOperation o)
            => o switch
            {
                StencilOperation.Zero => 2, StencilOperation.Replace => 3, StencilOperation.IncrementSaturation => 4,
                StencilOperation.DecrementSaturation => 5, StencilOperation.Invert => 6, StencilOperation.Increment => 7,
                StencilOperation.Decrement => 8, _ => 1,
            };
        internal unsafe IntPtr Get(GraphicsDevice device)
        {
            if (state != IntPtr.Zero) return state;
            var front = new D3D11_DEPTH_STENCILOP_DESC { StencilFailOp = Op(fail), StencilDepthFailOp = Op(zfail), StencilPassOp = Op(pass), StencilFunc = Cmp(stencilFunc) };
            var back = twoSided ? new D3D11_DEPTH_STENCILOP_DESC { StencilFailOp = Op(ccwFail), StencilDepthFailOp = Op(ccwZfail), StencilPassOp = Op(ccwPass), StencilFunc = Cmp(ccwFunc) } : front;
            var d = new D3D11_DEPTH_STENCIL_DESC
            {
                DepthEnable = depthOn ? 1 : 0, DepthWriteMask = depthWrite ? 1u : 0u, DepthFunc = Cmp(depthFunc), StencilEnable = stencilOn ? 1 : 0,
                StencilReadMask = (byte)mask, StencilWriteMask = (byte)writeMask, FrontFace = front, BackFace = back,
            };
            IntPtr s;
            Com.Check(CreateDepthStencilState(device.Device, &d, &s), "CreateDepthStencilState");
            return state = s;
        }
        protected override void Dispose(bool disposing) { Com.SafeRelease(ref state); base.Dispose(disposing); }
    }

    public partial class RasterizerState : GraphicsResource
    {
        public static readonly RasterizerState CullNone = new RasterizerState { Name = "RasterizerState.CullNone", CullMode = CullMode.None };
        public static readonly RasterizerState CullClockwise = new RasterizerState { Name = "RasterizerState.CullClockwise", CullMode = CullMode.CullClockwiseFace };
        public static readonly RasterizerState CullCounterClockwise = new RasterizerState { Name = "RasterizerState.CullCounterClockwise" };

        CullMode cull = CullMode.CullCounterClockwiseFace;
        FillMode fill;
        bool scissor, msaa = true;
        float bias, slope;
        IntPtr state;
        public RasterizerState() { }
        void Changed() { Com.SafeRelease(ref state); GraphicsDevice.Current?.MarkStates(); }
        public CullMode CullMode { get => cull; set { cull = value; Changed(); } }
        public FillMode FillMode { get => fill; set { fill = value; Changed(); } }
        public bool ScissorTestEnable { get => scissor; set { scissor = value; Changed(); } }
        public bool MultiSampleAntiAlias { get => msaa; set { msaa = value; Changed(); } }
        public float DepthBias { get => bias; set { bias = value; Changed(); } }
        public float SlopeScaleDepthBias { get => slope; set { slope = value; Changed(); } }
        internal unsafe IntPtr Get(GraphicsDevice device)
        {
            if (state != IntPtr.Zero) return state;
            var d = new D3D11_RASTERIZER_DESC
            {
                FillMode = fill == FillMode.WireFrame ? 2u : 3u,
                CullMode = cull == CullMode.None ? 1u : cull == CullMode.CullClockwiseFace ? 2u : 3u,
                DepthBias = (int)(bias * 16777215f), SlopeScaledDepthBias = slope, DepthClipEnable = 1, ScissorEnable = scissor ? 1 : 0,
                MultisampleEnable = msaa ? 1 : 0,
            };
            IntPtr s;
            Com.Check(CreateRasterizerState(device.Device, &d, &s), "CreateRasterizerState");
            return state = s;
        }
        protected override void Dispose(bool disposing) { Com.SafeRelease(ref state); base.Dispose(disposing); }
    }

    public partial class SamplerState : GraphicsResource
    {
        public static readonly SamplerState PointWrap = Named("SamplerState.PointWrap", TextureFilter.Point, TextureAddressMode.Wrap);
        public static readonly SamplerState PointClamp = Named("SamplerState.PointClamp", TextureFilter.Point, TextureAddressMode.Clamp);
        public static readonly SamplerState LinearWrap = Named("SamplerState.LinearWrap", TextureFilter.Linear, TextureAddressMode.Wrap);
        public static readonly SamplerState LinearClamp = Named("SamplerState.LinearClamp", TextureFilter.Linear, TextureAddressMode.Clamp);
        public static readonly SamplerState AnisotropicWrap = Named("SamplerState.AnisotropicWrap", TextureFilter.Anisotropic, TextureAddressMode.Wrap);
        public static readonly SamplerState AnisotropicClamp = Named("SamplerState.AnisotropicClamp", TextureFilter.Anisotropic, TextureAddressMode.Clamp);
        static SamplerState Named(string name, TextureFilter f, TextureAddressMode a)
            => new SamplerState { Name = name, Filter = f, AddressU = a, AddressV = a, AddressW = a };

        TextureFilter filter;
        TextureAddressMode u, v, w;
        int aniso = 4, maxMip;
        float lodBias;
        IntPtr state;
        public SamplerState() { }
        void Changed() { Com.SafeRelease(ref state); GraphicsDevice.Current?.SamplerStates.Dirty(); }
        public TextureFilter Filter { get => filter; set { filter = value; Changed(); } }
        public TextureAddressMode AddressU { get => u; set { u = value; Changed(); } }
        public TextureAddressMode AddressV { get => v; set { v = value; Changed(); } }
        public TextureAddressMode AddressW { get => w; set { w = value; Changed(); } }
        public int MaxAnisotropy { get => aniso; set { aniso = value; Changed(); } }
        public int MaxMipLevel { get => maxMip; set { maxMip = value; Changed(); } }
        public float MipMapLevelOfDetailBias { get => lodBias; set { lodBias = value; Changed(); } }
        static uint A(TextureAddressMode m) => m == TextureAddressMode.Clamp ? 3u : m == TextureAddressMode.Mirror ? 2u : 1u;
        internal unsafe IntPtr Get(GraphicsDevice device)
        {
            if (state != IntPtr.Zero) return state;
            uint f = filter switch
            {
                TextureFilter.Point => 0x00, TextureFilter.Linear => 0x15, TextureFilter.Anisotropic => 0x55,
                TextureFilter.LinearMipPoint => 0x14, TextureFilter.PointMipLinear => 0x01,
                TextureFilter.MinLinearMagPointMipLinear => 0x11, TextureFilter.MinLinearMagPointMipPoint => 0x10,
                TextureFilter.MinPointMagLinearMipLinear => 0x05, TextureFilter.MinPointMagLinearMipPoint => 0x04, _ => 0x15,
            };
            var d = new D3D11_SAMPLER_DESC
            {
                Filter = f, AddressU = A(u), AddressV = A(v), AddressW = A(w), MipLODBias = lodBias, MaxAnisotropy = (uint)Math.Clamp(aniso, 1, 16),
                ComparisonFunc = 1, MinLOD = maxMip, MaxLOD = float.MaxValue,
            };
            IntPtr s;
            Com.Check(CreateSamplerState(device.Device, &d, &s), "CreateSamplerState");
            return state = s;
        }
        protected override void Dispose(bool disposing) { Com.SafeRelease(ref state); base.Dispose(disposing); }
    }

    public sealed partial class SamplerStateCollection
    {
        readonly SamplerState[] states;
        readonly GraphicsDevice device;
        readonly bool vertex;
        bool dirty = true;
        internal SamplerStateCollection(GraphicsDevice device, int count, bool vertex)
        {
            this.device = device; this.vertex = vertex;
            states = new SamplerState[count];
            for (int i = 0; i < count; i++) states[i] = SamplerState.LinearWrap;
        }
        public SamplerState this[int index]
        {
            get => states[index];
            set { states[index] = value ?? throw new ArgumentNullException(nameof(value)); dirty = true; }
        }
        internal void Dirty() { dirty = true; }
        internal unsafe void Apply()
        {
            if (!dirty) return;
            IntPtr* s = stackalloc IntPtr[16];
            for (int i = 0; i < states.Length; i++) s[i] = states[i].Get(device);
            if (vertex) VSSetSamplers(device.Context, 0, (uint)states.Length, s);
            else PSSetSamplers(device.Context, 0, (uint)states.Length, s);
            dirty = false;
        }
    }

    public sealed partial class TextureCollection
    {
        readonly Texture[] textures;
        readonly GraphicsDevice device;
        readonly bool vertex;
        bool dirty = true;
        internal TextureCollection(GraphicsDevice device, int count, bool vertex)
        {
            this.device = device; this.vertex = vertex;
            textures = new Texture[count];
        }
        public Texture this[int index]
        {
            get => textures[index];
            set { if (textures[index] != value) { textures[index] = value; dirty = true; } }
        }
        internal void Dirty() { dirty = true; }
        internal void Unbind(RenderTargetBinding[] targets)
        {
            if (targets == null) return;
            foreach (var t in targets)
                for (int i = 0; i < textures.Length; i++)
                    if (textures[i] == t.RenderTarget) { textures[i] = null; dirty = true; }
            Apply();
        }
        internal unsafe void Apply()
        {
            if (!dirty) return;
            IntPtr* v = stackalloc IntPtr[16];
            for (int i = 0; i < textures.Length; i++) v[i] = textures[i]?.Srv ?? IntPtr.Zero;
            if (vertex) VSSetShaderResources(device.Context, 0, (uint)textures.Length, v);
            else PSSetShaderResources(device.Context, 0, (uint)textures.Length, v);
            dirty = false;
        }
    }
}
