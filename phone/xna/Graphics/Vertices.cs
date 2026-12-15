using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using WinePogue.Phone;
using WinePogue.Phone.Native;
using static WinePogue.Phone.Native.D3D11;
using static WinePogue.Phone.Native.D3DConst;

namespace Microsoft.Xna.Framework.Graphics
{
    public partial struct VertexElement
    {
        public VertexElement(int offset, VertexElementFormat elementFormat, VertexElementUsage elementUsage, int usageIndex)
        {
            Offset = offset; VertexElementFormat = elementFormat; VertexElementUsage = elementUsage; UsageIndex = usageIndex;
        }
        public int Offset { get; set; }
        public VertexElementFormat VertexElementFormat { get; set; }
        public VertexElementUsage VertexElementUsage { get; set; }
        public int UsageIndex { get; set; }
        public override int GetHashCode() => HashCode.Combine(Offset, VertexElementFormat, VertexElementUsage, UsageIndex);
        public override string ToString() => $"{{Offset:{Offset} Format:{VertexElementFormat} Usage:{VertexElementUsage} UsageIndex:{UsageIndex}}}";
        public override bool Equals(object obj) => obj is VertexElement e && this == e;
        public static bool operator ==(VertexElement left, VertexElement right)
            => left.Offset == right.Offset && left.VertexElementFormat == right.VertexElementFormat && left.VertexElementUsage == right.VertexElementUsage && left.UsageIndex == right.UsageIndex;
        public static bool operator !=(VertexElement left, VertexElement right) => !(left == right);
    }

    public partial class VertexDeclaration : GraphicsResource
    {
        readonly VertexElement[] elements;
        internal readonly string Key;

        public VertexDeclaration(params VertexElement[] elements) : this(Stride(elements), elements) { }
        public VertexDeclaration(int vertexStride, params VertexElement[] elements)
        {
            if (elements == null || elements.Length == 0) throw new ArgumentNullException(nameof(elements));
            this.elements = (VertexElement[])elements.Clone();
            VertexStride = vertexStride;
            var sb = new StringBuilder().Append(vertexStride);
            foreach (var e in elements) sb.Append(';').Append(e.Offset).Append(',').Append((int)e.VertexElementFormat).Append(',').Append((int)e.VertexElementUsage).Append(',').Append(e.UsageIndex);
            Key = sb.ToString();
        }
        public int VertexStride { get; }
        public VertexElement[] GetVertexElements() => (VertexElement[])elements.Clone();
        internal VertexElement[] Elements => elements;
        public override string ToString() => Key;

        static int Stride(VertexElement[] elements)
        {
            int max = 0;
            foreach (var e in elements) max = Math.Max(max, e.Offset + Size(e.VertexElementFormat));
            return max;
        }
        internal static int Size(VertexElementFormat f)
            => f switch
            {
                VertexElementFormat.Single => 4, VertexElementFormat.Vector2 => 8, VertexElementFormat.Vector3 => 12, VertexElementFormat.Vector4 => 16,
                VertexElementFormat.Color => 4, VertexElementFormat.Byte4 => 4, VertexElementFormat.Short2 => 4, VertexElementFormat.Short4 => 8,
                VertexElementFormat.NormalizedShort2 => 4, VertexElementFormat.NormalizedShort4 => 8, VertexElementFormat.HalfVector2 => 4,
                VertexElementFormat.HalfVector4 => 8, _ => 4,
            };
        internal static uint Format(VertexElementFormat f)
            => f switch
            {
                VertexElementFormat.Single => R32_FLOAT, VertexElementFormat.Vector2 => R32G32_FLOAT, VertexElementFormat.Vector3 => R32G32B32_FLOAT,
                VertexElementFormat.Vector4 => R32G32B32A32_FLOAT, VertexElementFormat.Color => R8G8B8A8_UNORM, VertexElementFormat.Byte4 => R8G8B8A8_UINT,
                VertexElementFormat.Short2 => R16G16_SINT, VertexElementFormat.Short4 => R16G16B16A16_SINT,
                VertexElementFormat.NormalizedShort2 => R16G16_SNORM, VertexElementFormat.NormalizedShort4 => R16G16B16A16_SNORM,
                VertexElementFormat.HalfVector2 => R16G16_FLOAT, VertexElementFormat.HalfVector4 => R16G16B16A16_FLOAT, _ => R32_FLOAT,
            };
        internal static string Semantic(VertexElementUsage u)
            => u switch
            {
                VertexElementUsage.Position => "POSITION", VertexElementUsage.Color => "COLOR", VertexElementUsage.TextureCoordinate => "TEXCOORD",
                VertexElementUsage.Normal => "NORMAL", VertexElementUsage.Binormal => "BINORMAL", VertexElementUsage.Tangent => "TANGENT",
                VertexElementUsage.BlendIndices => "BLENDINDICES", VertexElementUsage.BlendWeight => "BLENDWEIGHT", VertexElementUsage.Depth => "DEPTH",
                VertexElementUsage.Fog => "FOG", VertexElementUsage.PointSize => "PSIZE", VertexElementUsage.Sample => "SAMPLE",
                VertexElementUsage.TessellateFactor => "TESSFACTOR", _ => "TEXCOORD",
            };

        static readonly Dictionary<Type, VertexDeclaration> ofType = new Dictionary<Type, VertexDeclaration>();
        internal static VertexDeclaration Of<T>() where T : struct => Of(typeof(T));
        internal static VertexDeclaration Of(Type t)
        {
            lock (ofType)
            {
                if (ofType.TryGetValue(t, out var d)) return d;
                if (!(Activator.CreateInstance(t) is IVertexType v)) throw new ArgumentException($"{t} is not an IVertexType");
                return ofType[t] = v.VertexDeclaration;
            }
        }
    }

    public partial struct VertexBufferBinding
    {
        public VertexBufferBinding(VertexBuffer vertexBuffer) : this(vertexBuffer, 0, 0) { }
        public VertexBufferBinding(VertexBuffer vertexBuffer, int vertexOffset) : this(vertexBuffer, vertexOffset, 0) { }
        public VertexBufferBinding(VertexBuffer vertexBuffer, int vertexOffset, int instanceFrequency)
        {
            VertexBuffer = vertexBuffer; VertexOffset = vertexOffset; InstanceFrequency = instanceFrequency;
        }
        public VertexBuffer VertexBuffer { get; }
        public int VertexOffset { get; }
        public int InstanceFrequency { get; }
        public static implicit operator VertexBufferBinding(VertexBuffer vertexBuffer) => new VertexBufferBinding(vertexBuffer);
    }

    /* GPU buffers: a default buffer updated with UpdateSubresource, or (dynamic) one mapped for writing */
    internal static unsafe class Buffers
    {
        public static IntPtr Create(GraphicsDevice device, int bytes, uint bind, bool dynamic)
        {
            var desc = new D3D11_BUFFER_DESC
            {
                ByteWidth = (uint)Math.Max(16, (bytes + 15) & ~15), Usage = dynamic ? USAGE_DYNAMIC : USAGE_DEFAULT, BindFlags = bind,
                CPUAccessFlags = dynamic ? CPU_ACCESS_WRITE : 0,
            };
            IntPtr b;
            Com.Check(CreateBuffer(device.Device, &desc, null, &b), "CreateBuffer");
            return b;
        }
        public static void Write(GraphicsDevice device, IntPtr buffer, bool dynamic, byte[] shadow, int offset, byte* data, int bytes, SetDataOptions options)
        { lock (GraphicsDevice.Sync) {
            fixed (byte* s = shadow) Buffer.MemoryCopy(data, s + offset, shadow.Length - offset, bytes);
            if (dynamic)
            {
                // keep the whole buffer's contents in step (a discard drops what the GPU had)
                D3D11_MAPPED_SUBRESOURCE m;
                uint mode = options == SetDataOptions.NoOverwrite ? MAP_WRITE_NO_OVERWRITE : MAP_WRITE_DISCARD;
                Com.Check(Map(device.Context, buffer, 0, mode, 0, &m), "Map");
                fixed (byte* s = shadow)
                {
                    if (mode == MAP_WRITE_DISCARD) Buffer.MemoryCopy(s, (byte*)m.pData, shadow.Length, shadow.Length);
                    else Buffer.MemoryCopy(s + offset, (byte*)m.pData + offset, bytes, bytes);
                }
                Unmap(device.Context, buffer, 0);
            }
            else
            {
                var box = new D3D11_BOX { left = (uint)offset, right = (uint)(offset + bytes), bottom = 1, back = 1 };
                UpdateSubresource(device.Context, buffer, 0, &box, data, 0, 0);
            }
        } }
    }

    public partial class VertexBuffer : GraphicsResource
    {
        internal IntPtr Buffer;
        byte[] shadow;
        readonly bool dynamic;

        public VertexBuffer(GraphicsDevice graphicsDevice, VertexDeclaration vertexDeclaration, int vertexCount, BufferUsage usage)
            : this(graphicsDevice, vertexDeclaration, vertexCount, usage, false) { }
        public VertexBuffer(GraphicsDevice graphicsDevice, Type vertexType, int vertexCount, BufferUsage usage)
            : this(graphicsDevice, VertexDeclaration.Of(vertexType), vertexCount, usage, false) { }
        internal VertexBuffer(GraphicsDevice graphicsDevice, VertexDeclaration vertexDeclaration, int vertexCount, BufferUsage usage, bool dynamic)
        {
            GraphicsDevice = graphicsDevice ?? throw new ArgumentNullException(nameof(graphicsDevice));
            VertexDeclaration = vertexDeclaration;
            VertexCount = vertexCount;
            BufferUsage = usage;
            this.dynamic = dynamic;
            int bytes = vertexCount * vertexDeclaration.VertexStride;
            shadow = new byte[bytes];
            Buffer = Buffers.Create(graphicsDevice, bytes, BIND_VERTEX_BUFFER, dynamic);
        }

        public BufferUsage BufferUsage { get; }
        public int VertexCount { get; }
        public VertexDeclaration VertexDeclaration { get; }

        public void SetData<T>(T[] data) where T : struct => SetData(0, data, 0, data.Length, Unsafe.SizeOf<T>(), SetDataOptions.None);
        public void SetData<T>(T[] data, int startIndex, int elementCount) where T : struct => SetData(0, data, startIndex, elementCount, Unsafe.SizeOf<T>(), SetDataOptions.None);
        public void SetData<T>(int offsetInBytes, T[] data, int startIndex, int elementCount, int vertexStride) where T : struct
            => SetData(offsetInBytes, data, startIndex, elementCount, vertexStride, SetDataOptions.None);
        internal unsafe void SetData<T>(int offsetInBytes, T[] data, int startIndex, int elementCount, int vertexStride, SetDataOptions options) where T : struct
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            int size = Unsafe.SizeOf<T>();
            if (vertexStride == 0) vertexStride = size;
            using var pin = Pin.Of(data, startIndex);
            if (vertexStride == size)
            {
                int bytes = Math.Min(elementCount * size, shadow.Length - offsetInBytes);
                if (bytes > 0) Buffers.Write(GraphicsDevice, Buffer, dynamic, shadow, offsetInBytes, pin.Ptr, bytes, options);
            }
            else
            {
                // elements spread out by the stride
                var tmp = new byte[shadow.Length];
                System.Buffer.BlockCopy(shadow, 0, tmp, 0, shadow.Length);
                for (int i = 0; i < elementCount; i++)
                {
                    int at = offsetInBytes + i * vertexStride;
                    if (at + size > tmp.Length) break;
                    Marshal.Copy((IntPtr)(pin.Ptr + i * size), tmp, at, size);
                }
                fixed (byte* t = tmp) Buffers.Write(GraphicsDevice, Buffer, dynamic, shadow, 0, t, tmp.Length, SetDataOptions.Discard);
            }
        }

        public void GetData<T>(T[] data) where T : struct => GetData(0, data, 0, data.Length, Unsafe.SizeOf<T>());
        public void GetData<T>(T[] data, int startIndex, int elementCount) where T : struct => GetData(0, data, startIndex, elementCount, Unsafe.SizeOf<T>());
        public unsafe void GetData<T>(int offsetInBytes, T[] data, int startIndex, int elementCount, int vertexStride) where T : struct
        {
            int size = Unsafe.SizeOf<T>();
            if (vertexStride == 0) vertexStride = size;
            using var pin = Pin.Of(data, startIndex);
            for (int i = 0; i < elementCount; i++)
            {
                int at = offsetInBytes + i * vertexStride;
                if (at + size > shadow.Length) break;
                Marshal.Copy(shadow, at, (IntPtr)(pin.Ptr + i * size), size);
            }
        }

        protected override void Dispose(bool disposing) { Com.SafeRelease(ref Buffer); base.Dispose(disposing); }
    }

    public partial class DynamicVertexBuffer : VertexBuffer
    {
        public DynamicVertexBuffer(GraphicsDevice graphicsDevice, VertexDeclaration vertexDeclaration, int vertexCount, BufferUsage usage)
            : base(graphicsDevice, vertexDeclaration, vertexCount, usage, true) { }
        public DynamicVertexBuffer(GraphicsDevice graphicsDevice, Type vertexType, int vertexCount, BufferUsage usage)
            : base(graphicsDevice, VertexDeclaration.Of(vertexType), vertexCount, usage, true) { }
        public bool IsContentLost => false;
        public event EventHandler<EventArgs> ContentLost;
        public void SetData<T>(int offsetInBytes, T[] data, int startIndex, int elementCount, int vertexStride, SetDataOptions options) where T : struct
            => base.SetData(offsetInBytes, data, startIndex, elementCount, vertexStride, options);
        public void SetData<T>(T[] data, int startIndex, int elementCount, SetDataOptions options) where T : struct
            => base.SetData(0, data, startIndex, elementCount, Unsafe.SizeOf<T>(), options);
    }

    public partial class IndexBuffer : GraphicsResource
    {
        internal IntPtr Buffer;
        byte[] shadow;
        readonly bool dynamic;

        public IndexBuffer(GraphicsDevice graphicsDevice, IndexElementSize indexElementSize, int indexCount, BufferUsage usage)
            : this(graphicsDevice, indexElementSize, indexCount, usage, false) { }
        public IndexBuffer(GraphicsDevice graphicsDevice, Type indexType, int indexCount, BufferUsage usage)
            : this(graphicsDevice, SizeOf(indexType), indexCount, usage, false) { }
        internal IndexBuffer(GraphicsDevice graphicsDevice, IndexElementSize indexElementSize, int indexCount, BufferUsage usage, bool dynamic)
        {
            GraphicsDevice = graphicsDevice ?? throw new ArgumentNullException(nameof(graphicsDevice));
            IndexElementSize = indexElementSize;
            IndexCount = indexCount;
            BufferUsage = usage;
            this.dynamic = dynamic;
            int bytes = indexCount * (indexElementSize == IndexElementSize.SixteenBits ? 2 : 4);
            shadow = new byte[bytes];
            Buffer = Buffers.Create(graphicsDevice, bytes, BIND_INDEX_BUFFER, dynamic);
        }
        internal static IndexElementSize SizeOf(Type t)
            => t == typeof(short) || t == typeof(ushort) ? IndexElementSize.SixteenBits
             : t == typeof(int) || t == typeof(uint) ? IndexElementSize.ThirtyTwoBits
             : throw new ArgumentException($"{t} is not an index type");

        public IndexElementSize IndexElementSize { get; }
        public BufferUsage BufferUsage { get; }
        public int IndexCount { get; }

        public void SetData<T>(T[] data) where T : struct => SetData(0, data, 0, data.Length, SetDataOptions.None);
        public void SetData<T>(T[] data, int startIndex, int elementCount) where T : struct => SetData(0, data, startIndex, elementCount, SetDataOptions.None);
        public void SetData<T>(int offsetInBytes, T[] data, int startIndex, int elementCount) where T : struct => SetData(offsetInBytes, data, startIndex, elementCount, SetDataOptions.None);
        internal unsafe void SetData<T>(int offsetInBytes, T[] data, int startIndex, int elementCount, SetDataOptions options) where T : struct
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            int bytes = Math.Min(elementCount * Unsafe.SizeOf<T>(), shadow.Length - offsetInBytes);
            if (bytes <= 0) return;
            using var pin = Pin.Of(data, startIndex);
            Buffers.Write(GraphicsDevice, Buffer, dynamic, shadow, offsetInBytes, pin.Ptr, bytes, options);
        }
        public void GetData<T>(T[] data) where T : struct => GetData(0, data, 0, data.Length);
        public void GetData<T>(T[] data, int startIndex, int elementCount) where T : struct => GetData(0, data, startIndex, elementCount);
        public unsafe void GetData<T>(int offsetInBytes, T[] data, int startIndex, int elementCount) where T : struct
        {
            int bytes = Math.Min(elementCount * Unsafe.SizeOf<T>(), shadow.Length - offsetInBytes);
            if (bytes <= 0) return;
            using var pin = Pin.Of(data, startIndex);
            Marshal.Copy(shadow, offsetInBytes, (IntPtr)pin.Ptr, bytes);
        }
        protected override void Dispose(bool disposing) { Com.SafeRelease(ref Buffer); base.Dispose(disposing); }
    }

    public partial class DynamicIndexBuffer : IndexBuffer
    {
        public DynamicIndexBuffer(GraphicsDevice graphicsDevice, IndexElementSize indexElementSize, int indexCount, BufferUsage usage)
            : base(graphicsDevice, indexElementSize, indexCount, usage, true) { }
        public DynamicIndexBuffer(GraphicsDevice graphicsDevice, Type indexType, int indexCount, BufferUsage usage)
            : base(graphicsDevice, SizeOf(indexType), indexCount, usage, true) { }
        public bool IsContentLost => false;
        public event EventHandler<EventArgs> ContentLost;
        public void SetData<T>(int offsetInBytes, T[] data, int startIndex, int elementCount, SetDataOptions options) where T : struct
            => base.SetData(offsetInBytes, data, startIndex, elementCount, options);
        public void SetData<T>(T[] data, int startIndex, int elementCount, SetDataOptions options) where T : struct
            => base.SetData(0, data, startIndex, elementCount, options);
    }

    // ---- the vertex types ----
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public partial struct VertexPositionColor : IVertexType
    {
        public Vector3 Position;
        public Color Color;
        public static readonly VertexDeclaration VertexDeclaration = new VertexDeclaration(
            new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
            new VertexElement(12, VertexElementFormat.Color, VertexElementUsage.Color, 0));
        public VertexPositionColor(Vector3 position, Color color) { Position = position; Color = color; }
        VertexDeclaration IVertexType.VertexDeclaration => VertexDeclaration;
        public override int GetHashCode() => HashCode.Combine(Position, Color);
        public override string ToString() => $"{{Position:{Position} Color:{Color}}}";
        public override bool Equals(object obj) => obj is VertexPositionColor v && this == v;
        public static bool operator ==(VertexPositionColor left, VertexPositionColor right) => left.Position == right.Position && left.Color == right.Color;
        public static bool operator !=(VertexPositionColor left, VertexPositionColor right) => !(left == right);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public partial struct VertexPositionColorTexture : IVertexType
    {
        public Vector3 Position;
        public Color Color;
        public Vector2 TextureCoordinate;
        public static readonly VertexDeclaration VertexDeclaration = new VertexDeclaration(
            new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
            new VertexElement(12, VertexElementFormat.Color, VertexElementUsage.Color, 0),
            new VertexElement(16, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0));
        public VertexPositionColorTexture(Vector3 position, Color color, Vector2 textureCoordinate) { Position = position; Color = color; TextureCoordinate = textureCoordinate; }
        VertexDeclaration IVertexType.VertexDeclaration => VertexDeclaration;
        public override int GetHashCode() => HashCode.Combine(Position, Color, TextureCoordinate);
        public override string ToString() => $"{{Position:{Position} Color:{Color} TextureCoordinate:{TextureCoordinate}}}";
        public override bool Equals(object obj) => obj is VertexPositionColorTexture v && this == v;
        public static bool operator ==(VertexPositionColorTexture left, VertexPositionColorTexture right)
            => left.Position == right.Position && left.Color == right.Color && left.TextureCoordinate == right.TextureCoordinate;
        public static bool operator !=(VertexPositionColorTexture left, VertexPositionColorTexture right) => !(left == right);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public partial struct VertexPositionTexture : IVertexType
    {
        public Vector3 Position;
        public Vector2 TextureCoordinate;
        public static readonly VertexDeclaration VertexDeclaration = new VertexDeclaration(
            new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
            new VertexElement(12, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0));
        public VertexPositionTexture(Vector3 position, Vector2 textureCoordinate) { Position = position; TextureCoordinate = textureCoordinate; }
        VertexDeclaration IVertexType.VertexDeclaration => VertexDeclaration;
        public override int GetHashCode() => HashCode.Combine(Position, TextureCoordinate);
        public override string ToString() => $"{{Position:{Position} TextureCoordinate:{TextureCoordinate}}}";
        public override bool Equals(object obj) => obj is VertexPositionTexture v && this == v;
        public static bool operator ==(VertexPositionTexture left, VertexPositionTexture right) => left.Position == right.Position && left.TextureCoordinate == right.TextureCoordinate;
        public static bool operator !=(VertexPositionTexture left, VertexPositionTexture right) => !(left == right);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public partial struct VertexPositionNormalTexture : IVertexType
    {
        public Vector3 Position;
        public Vector3 Normal;
        public Vector2 TextureCoordinate;
        public static readonly VertexDeclaration VertexDeclaration = new VertexDeclaration(
            new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
            new VertexElement(12, VertexElementFormat.Vector3, VertexElementUsage.Normal, 0),
            new VertexElement(24, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0));
        public VertexPositionNormalTexture(Vector3 position, Vector3 normal, Vector2 textureCoordinate) { Position = position; Normal = normal; TextureCoordinate = textureCoordinate; }
        VertexDeclaration IVertexType.VertexDeclaration => VertexDeclaration;
        public override int GetHashCode() => HashCode.Combine(Position, Normal, TextureCoordinate);
        public override string ToString() => $"{{Position:{Position} Normal:{Normal} TextureCoordinate:{TextureCoordinate}}}";
        public override bool Equals(object obj) => obj is VertexPositionNormalTexture v && this == v;
        public static bool operator ==(VertexPositionNormalTexture left, VertexPositionNormalTexture right)
            => left.Position == right.Position && left.Normal == right.Normal && left.TextureCoordinate == right.TextureCoordinate;
        public static bool operator !=(VertexPositionNormalTexture left, VertexPositionNormalTexture right) => !(left == right);
    }

    public partial struct Viewport
    {
        public Viewport(int x, int y, int width, int height) { X = x; Y = y; Width = width; Height = height; MinDepth = 0; MaxDepth = 1; }
        public Viewport(Rectangle bounds) : this(bounds.X, bounds.Y, bounds.Width, bounds.Height) { }
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public float MinDepth { get; set; }
        public float MaxDepth { get; set; }
        public Rectangle Bounds { get => new Rectangle(X, Y, Width, Height); set { X = value.X; Y = value.Y; Width = value.Width; Height = value.Height; } }
        public float AspectRatio => Height == 0 || Width == 0 ? 0f : (float)Width / Height;
        public Rectangle TitleSafeArea => Bounds;
        public override string ToString() => $"{{X:{X} Y:{Y} Width:{Width} Height:{Height} MinDepth:{MinDepth} MaxDepth:{MaxDepth}}}";
        public Vector3 Project(Vector3 source, Matrix projection, Matrix view, Matrix world)
        {
            var m = Matrix.Multiply(Matrix.Multiply(world, view), projection);
            var v = Vector3.Transform(source, m);
            float w = source.X * m.M14 + source.Y * m.M24 + source.Z * m.M34 + m.M44;
            if (!WithinEpsilon(w, 1f)) v /= w;
            return new Vector3((v.X + 1f) * 0.5f * Width + X, (-v.Y + 1f) * 0.5f * Height + Y, v.Z * (MaxDepth - MinDepth) + MinDepth);
        }
        public Vector3 Unproject(Vector3 source, Matrix projection, Matrix view, Matrix world)
        {
            var m = Matrix.Invert(Matrix.Multiply(Matrix.Multiply(world, view), projection));
            source.X = (source.X - X) / Width * 2f - 1f;
            source.Y = -((source.Y - Y) / Height * 2f - 1f);
            source.Z = (source.Z - MinDepth) / (MaxDepth - MinDepth);
            var v = Vector3.Transform(source, m);
            float w = source.X * m.M14 + source.Y * m.M24 + source.Z * m.M34 + m.M44;
            if (!WithinEpsilon(w, 1f)) v /= w;
            return v;
        }
        static bool WithinEpsilon(float a, float b) => Math.Abs(a - b) <= float.Epsilon;
    }

    public partial class PresentationParameters
    {
        public PresentationParameters() { }
        public int BackBufferWidth { get; set; } = 800;
        public int BackBufferHeight { get; set; } = 480;
        public SurfaceFormat BackBufferFormat { get; set; } = SurfaceFormat.Color;
        public DepthFormat DepthStencilFormat { get; set; } = DepthFormat.Depth24;
        public int MultiSampleCount { get; set; }
        public DisplayOrientation DisplayOrientation { get; set; }
        public PresentInterval PresentationInterval { get; set; }
        public RenderTargetUsage RenderTargetUsage { get; set; }
        public IntPtr DeviceWindowHandle { get; set; }
        public bool IsFullScreen { get; set; } = true;
        public Rectangle Bounds => new Rectangle(0, 0, BackBufferWidth, BackBufferHeight);
        public PresentationParameters Clone() => (PresentationParameters)MemberwiseClone();
    }

    public partial class DisplayMode
    {
        internal DisplayMode(int width, int height, SurfaceFormat format) { Width = width; Height = height; Format = format; }
        public SurfaceFormat Format { get; }
        public int Height { get; }
        public int Width { get; }
        public float AspectRatio => (float)Width / Height;
        public Rectangle TitleSafeArea => new Rectangle(0, 0, Width, Height);
        public override string ToString() => $"{{Width:{Width} Height:{Height} Format:{Format} AspectRatio:{AspectRatio}}}";
    }

    public sealed partial class DisplayModeCollection : IEnumerable<DisplayMode>
    {
        readonly List<DisplayMode> modes;
        internal DisplayModeCollection(List<DisplayMode> modes) { this.modes = modes; }
        public IEnumerable<DisplayMode> this[SurfaceFormat format] { get { foreach (var m in modes) if (m.Format == format) yield return m; } }
        public IEnumerator<DisplayMode> GetEnumerator() => modes.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => modes.GetEnumerator();
    }

    public sealed partial class GraphicsAdapter
    {
        static GraphicsAdapter defaultAdapter;
        readonly DisplayMode mode;
        GraphicsAdapter() { mode = new DisplayMode(480, 800, SurfaceFormat.Color); }
        public static System.Collections.ObjectModel.ReadOnlyCollection<GraphicsAdapter> Adapters
            => new System.Collections.ObjectModel.ReadOnlyCollection<GraphicsAdapter>(new[] { DefaultAdapter });
        public static GraphicsAdapter DefaultAdapter => defaultAdapter ??= new GraphicsAdapter();
        public DisplayMode CurrentDisplayMode => mode;
        public bool IsWideScreen => true;
        public DisplayModeCollection SupportedDisplayModes => new DisplayModeCollection(new List<DisplayMode> { mode });
        public string Description => "Windows Phone";
        public string DeviceName => "phone";
        public bool IsDefaultAdapter => true;
        public IntPtr MonitorHandle => IntPtr.Zero;
        public int VendorId => 0;
        public int DeviceId => 0;
        public int SubSystemId => 0;
        public int Revision => 0;
        public static bool UseNullDevice { get; set; }
        public static bool UseReferenceDevice { get; set; }
        public bool IsProfileSupported(GraphicsProfile graphicsProfile) => graphicsProfile == GraphicsProfile.Reach;
        public bool QueryBackBufferFormat(GraphicsProfile graphicsProfile, SurfaceFormat format, DepthFormat depthFormat, int multiSampleCount,
                                          out SurfaceFormat selectedFormat, out DepthFormat selectedDepthFormat, out int selectedMultiSampleCount)
        {
            selectedFormat = format == SurfaceFormat.Bgr565 ? format : SurfaceFormat.Color;
            selectedDepthFormat = depthFormat;
            selectedMultiSampleCount = 0;
            return selectedFormat == format && multiSampleCount == 0;
        }
        public bool QueryRenderTargetFormat(GraphicsProfile graphicsProfile, SurfaceFormat format, DepthFormat depthFormat, int multiSampleCount,
                                            out SurfaceFormat selectedFormat, out DepthFormat selectedDepthFormat, out int selectedMultiSampleCount)
        {
            selectedFormat = format == SurfaceFormat.Bgr565 || format == SurfaceFormat.Color ? format : SurfaceFormat.Color;
            selectedDepthFormat = depthFormat;
            selectedMultiSampleCount = 0;
            return selectedFormat == format && multiSampleCount == 0;
        }
    }
}
