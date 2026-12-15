// The phone's content type readers, under the names .xnb files give them.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Media;
using WinePogue.Phone;

namespace Microsoft.Xna.Framework.Content
{
    internal static class Builtin
    {
        static readonly Dictionary<Type, Type> simple = new Dictionary<Type, Type>
        {
            [typeof(bool)] = typeof(BooleanReader), [typeof(byte)] = typeof(ByteReader), [typeof(sbyte)] = typeof(SByteReader),
            [typeof(short)] = typeof(Int16Reader), [typeof(ushort)] = typeof(UInt16Reader), [typeof(int)] = typeof(Int32Reader),
            [typeof(uint)] = typeof(UInt32Reader), [typeof(long)] = typeof(Int64Reader), [typeof(ulong)] = typeof(UInt64Reader),
            [typeof(float)] = typeof(SingleReader), [typeof(double)] = typeof(DoubleReader), [typeof(decimal)] = typeof(DecimalReader),
            [typeof(char)] = typeof(CharReader), [typeof(string)] = typeof(StringReader), [typeof(TimeSpan)] = typeof(TimeSpanReader),
            [typeof(DateTime)] = typeof(DateTimeReader), [typeof(Vector2)] = typeof(Vector2Reader), [typeof(Vector3)] = typeof(Vector3Reader),
            [typeof(Vector4)] = typeof(Vector4Reader), [typeof(Matrix)] = typeof(MatrixReader), [typeof(Quaternion)] = typeof(QuaternionReader),
            [typeof(Color)] = typeof(ColorReader), [typeof(Rectangle)] = typeof(RectangleReader), [typeof(Point)] = typeof(PointReader),
            [typeof(BoundingBox)] = typeof(BoundingBoxReader), [typeof(BoundingSphere)] = typeof(BoundingSphereReader),
            [typeof(Plane)] = typeof(PlaneReader), [typeof(Ray)] = typeof(RayReader), [typeof(Curve)] = typeof(CurveReader),
            [typeof(Texture2D)] = typeof(Texture2DReader), [typeof(Texture)] = typeof(Texture2DReader), [typeof(SpriteFont)] = typeof(SpriteFontReader),
            [typeof(SoundEffect)] = typeof(SoundEffectReader), [typeof(Song)] = typeof(SongReader), [typeof(Video)] = typeof(VideoReader),
            [typeof(VertexDeclaration)] = typeof(VertexDeclarationReader), [typeof(VertexBuffer)] = typeof(VertexBufferReader),
            [typeof(IndexBuffer)] = typeof(IndexBufferReader), [typeof(Model)] = typeof(ModelReader), [typeof(BasicEffect)] = typeof(BasicEffectReader),
        };

        public static ContentTypeReader ReaderFor(Type t)
        {
            Type r;
            if (simple.TryGetValue(t, out r)) { }
            else if (t.IsEnum) r = typeof(EnumReader<>).MakeGenericType(t);
            else if (t.IsArray && t.GetArrayRank() == 1) r = typeof(ArrayReader<>).MakeGenericType(t.GetElementType());
            else if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>)) r = typeof(ListReader<>).MakeGenericType(t.GetGenericArguments());
            else if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Dictionary<,>)) r = typeof(DictionaryReader<,>).MakeGenericType(t.GetGenericArguments());
            else if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Nullable<>)) r = typeof(NullableReader<>).MakeGenericType(t.GetGenericArguments());
            else r = typeof(ReflectiveReader<>).MakeGenericType(t);
            return (ContentTypeReader)Activator.CreateInstance(r, true);
        }
    }

    // ---- primitives ----
    internal sealed class BooleanReader : ContentTypeReader<bool> { protected internal override bool Read(ContentReader i, bool e) => i.ReadBoolean(); }
    internal sealed class ByteReader : ContentTypeReader<byte> { protected internal override byte Read(ContentReader i, byte e) => i.ReadByte(); }
    internal sealed class SByteReader : ContentTypeReader<sbyte> { protected internal override sbyte Read(ContentReader i, sbyte e) => i.ReadSByte(); }
    internal sealed class Int16Reader : ContentTypeReader<short> { protected internal override short Read(ContentReader i, short e) => i.ReadInt16(); }
    internal sealed class UInt16Reader : ContentTypeReader<ushort> { protected internal override ushort Read(ContentReader i, ushort e) => i.ReadUInt16(); }
    internal sealed class Int32Reader : ContentTypeReader<int> { protected internal override int Read(ContentReader i, int e) => i.ReadInt32(); }
    internal sealed class UInt32Reader : ContentTypeReader<uint> { protected internal override uint Read(ContentReader i, uint e) => i.ReadUInt32(); }
    internal sealed class Int64Reader : ContentTypeReader<long> { protected internal override long Read(ContentReader i, long e) => i.ReadInt64(); }
    internal sealed class UInt64Reader : ContentTypeReader<ulong> { protected internal override ulong Read(ContentReader i, ulong e) => i.ReadUInt64(); }
    internal sealed class SingleReader : ContentTypeReader<float> { protected internal override float Read(ContentReader i, float e) => i.ReadSingle(); }
    internal sealed class DoubleReader : ContentTypeReader<double> { protected internal override double Read(ContentReader i, double e) => i.ReadDouble(); }
    internal sealed class DecimalReader : ContentTypeReader<decimal> { protected internal override decimal Read(ContentReader i, decimal e) => i.ReadDecimal(); }
    internal sealed class CharReader : ContentTypeReader<char> { protected internal override char Read(ContentReader i, char e) => i.ReadChar(); }
    internal sealed class StringReader : ContentTypeReader<string> { protected internal override string Read(ContentReader i, string e) => i.ReadString(); }
    internal sealed class ObjectReader : ContentTypeReader
    {
        public ObjectReader() : base(typeof(object)) { }
        protected internal override object Read(ContentReader i, object e) => throw new NotSupportedException();
    }
    internal sealed class TimeSpanReader : ContentTypeReader<TimeSpan> { protected internal override TimeSpan Read(ContentReader i, TimeSpan e) => new TimeSpan(i.ReadInt64()); }
    internal sealed class DateTimeReader : ContentTypeReader<DateTime>
    {
        protected internal override DateTime Read(ContentReader i, DateTime e)
        {
            ulong v = i.ReadUInt64();
            return new DateTime((long)(v & ~(3UL << 62)), (DateTimeKind)(v >> 62));
        }
    }

    // ---- math ----
    internal sealed class Vector2Reader : ContentTypeReader<Vector2> { protected internal override Vector2 Read(ContentReader i, Vector2 e) => i.ReadVector2(); }
    internal sealed class Vector3Reader : ContentTypeReader<Vector3> { protected internal override Vector3 Read(ContentReader i, Vector3 e) => i.ReadVector3(); }
    internal sealed class Vector4Reader : ContentTypeReader<Vector4> { protected internal override Vector4 Read(ContentReader i, Vector4 e) => i.ReadVector4(); }
    internal sealed class MatrixReader : ContentTypeReader<Matrix> { protected internal override Matrix Read(ContentReader i, Matrix e) => i.ReadMatrix(); }
    internal sealed class QuaternionReader : ContentTypeReader<Quaternion> { protected internal override Quaternion Read(ContentReader i, Quaternion e) => i.ReadQuaternion(); }
    internal sealed class ColorReader : ContentTypeReader<Color> { protected internal override Color Read(ContentReader i, Color e) => i.ReadColor(); }
    internal sealed class RectangleReader : ContentTypeReader<Rectangle> { protected internal override Rectangle Read(ContentReader i, Rectangle e) => new Rectangle(i.ReadInt32(), i.ReadInt32(), i.ReadInt32(), i.ReadInt32()); }
    internal sealed class PointReader : ContentTypeReader<Point> { protected internal override Point Read(ContentReader i, Point e) => new Point(i.ReadInt32(), i.ReadInt32()); }
    internal sealed class BoundingBoxReader : ContentTypeReader<BoundingBox> { protected internal override BoundingBox Read(ContentReader i, BoundingBox e) => new BoundingBox(i.ReadVector3(), i.ReadVector3()); }
    internal sealed class BoundingSphereReader : ContentTypeReader<BoundingSphere> { protected internal override BoundingSphere Read(ContentReader i, BoundingSphere e) => new BoundingSphere(i.ReadVector3(), i.ReadSingle()); }
    internal sealed class PlaneReader : ContentTypeReader<Plane> { protected internal override Plane Read(ContentReader i, Plane e) => new Plane(i.ReadVector3(), i.ReadSingle()); }
    internal sealed class RayReader : ContentTypeReader<Ray> { protected internal override Ray Read(ContentReader i, Ray e) => new Ray(i.ReadVector3(), i.ReadVector3()); }
    internal sealed class BoundingFrustumReader : ContentTypeReader<BoundingFrustum> { protected internal override BoundingFrustum Read(ContentReader i, BoundingFrustum e) => new BoundingFrustum(i.ReadMatrix()); }
    internal sealed class CurveReader : ContentTypeReader<Curve>
    {
        protected internal override Curve Read(ContentReader i, Curve e)
        {
            var c = new Curve { PreLoop = (CurveLoopType)i.ReadInt32(), PostLoop = (CurveLoopType)i.ReadInt32() };
            int n = i.ReadInt32();
            for (int k = 0; k < n; k++)
            {
                float pos = i.ReadSingle(), val = i.ReadSingle(), tin = i.ReadSingle(), tout = i.ReadSingle();
                c.Keys.Add(new CurveKey(pos, val, tin, tout, (CurveContinuity)i.ReadInt32()));
            }
            return c;
        }
    }

    // ---- collections ----
    internal sealed class EnumReader<T> : ContentTypeReader<T>
    {
        ContentTypeReader underlying;
        protected internal override void Initialize(ContentTypeReaderManager manager) { underlying = manager.GetTypeReader(Enum.GetUnderlyingType(typeof(T))); }
        protected internal override T Read(ContentReader i, T e) => (T)Enum.ToObject(typeof(T), i.ReadRawObject<object>(underlying));
    }
    internal sealed class NullableReader<T> : ContentTypeReader<T?> where T : struct
    {
        ContentTypeReader reader;
        protected internal override void Initialize(ContentTypeReaderManager manager) { reader = manager.GetTypeReader(typeof(T)); }
        protected internal override T? Read(ContentReader i, T? e) => i.ReadBoolean() ? i.ReadObject<T>(reader) : (T?)null;
    }
    internal sealed class ArrayReader<T> : ContentTypeReader<T[]>
    {
        ContentTypeReader reader;
        protected internal override void Initialize(ContentTypeReaderManager manager) { reader = manager.GetTypeReader(typeof(T)); }
        protected internal override T[] Read(ContentReader i, T[] e)
        {
            int n = i.ReadInt32();
            var a = new T[n];
            for (int k = 0; k < n; k++) a[k] = i.ReadObject<T>(reader);
            return a;
        }
    }
    internal sealed class ListReader<T> : ContentTypeReader<List<T>>
    {
        ContentTypeReader reader;
        protected internal override void Initialize(ContentTypeReaderManager manager) { reader = manager.GetTypeReader(typeof(T)); }
        public override bool CanDeserializeIntoExistingObject => true;
        protected internal override List<T> Read(ContentReader i, List<T> e)
        {
            int n = i.ReadInt32();
            var l = e ?? new List<T>(n);
            for (int k = 0; k < n; k++) l.Add(i.ReadObject<T>(reader));
            return l;
        }
    }
    internal sealed class DictionaryReader<TKey, TValue> : ContentTypeReader<Dictionary<TKey, TValue>>
    {
        ContentTypeReader keys, values;
        protected internal override void Initialize(ContentTypeReaderManager manager) { keys = manager.GetTypeReader(typeof(TKey)); values = manager.GetTypeReader(typeof(TValue)); }
        public override bool CanDeserializeIntoExistingObject => true;
        protected internal override Dictionary<TKey, TValue> Read(ContentReader i, Dictionary<TKey, TValue> e)
        {
            int n = i.ReadInt32();
            var d = e ?? new Dictionary<TKey, TValue>(n);
            for (int k = 0; k < n; k++)
            {
                var key = i.ReadObject<TKey>(keys);
                d[key] = i.ReadObject<TValue>(values);
            }
            return d;
        }
    }
    internal sealed class ExternalReferenceReader : ContentTypeReader
    {
        public ExternalReferenceReader() : base(typeof(object)) { }
        protected internal override object Read(ContentReader i, object e) => i.ReadExternalReference<object>();
    }

    /* a game's own type read field by field, as the content pipeline wrote it */
    internal sealed class ReflectiveReader<T> : ContentTypeReader<T>
    {
        ContentTypeReader baseReader;
        readonly List<Action<ContentReader, object>> members = new List<Action<ContentReader, object>>();
        ConstructorInfo ctor;

        public override bool CanDeserializeIntoExistingObject => typeof(T).IsClass;

        protected internal override void Initialize(ContentTypeReaderManager manager)
        {
            var t = typeof(T);
            var b = t.BaseType;
            if (b != null && b != typeof(object) && b != typeof(ValueType)) baseReader = manager.GetTypeReader(b);
            ctor = t.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            foreach (var p in t.GetProperties(flags)) AddProperty(manager, p);
            foreach (var f in t.GetFields(flags)) AddField(manager, f);
        }

        static ContentSerializerAttribute Serializer(MemberInfo m) => m.GetCustomAttribute<ContentSerializerAttribute>();

        void AddProperty(ContentTypeReaderManager manager, PropertyInfo p)
        {
            if (p.GetIndexParameters().Length > 0 || p.IsDefined(typeof(ContentSerializerIgnoreAttribute))) return;
            var attr = Serializer(p);
            var get = p.GetGetMethod(true);
            var set = p.GetSetMethod(true);
            if (attr == null)
            {
                if (get == null || !get.IsPublic) return;
                if (set == null || !set.IsPublic)
                {
                    // a read-only collection property is filled in place
                    return;
                }
            }
            if (get == null) return;
            var type = p.PropertyType;
            bool shared = attr?.SharedResource ?? false;
            if (set == null)
            {
                if (attr == null || type.IsValueType) return;
                var reader = manager.GetTypeReader(type);
                members.Add((input, obj) => input.ReadObject(reader, p.GetValue(obj)));
                return;
            }
            if (shared)
            {
                members.Add((input, obj) => Shared(input, v => p.SetValue(obj, v)));
                return;
            }
            var r = manager.GetTypeReader(type);
            members.Add((input, obj) => p.SetValue(obj, ReadMember(input, r, type, p.GetValue(obj))));
        }

        void AddField(ContentTypeReaderManager manager, FieldInfo f)
        {
            if (f.IsDefined(typeof(ContentSerializerIgnoreAttribute)) || f.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute))) return;
            var attr = Serializer(f);
            if (attr == null && (!f.IsPublic || f.IsInitOnly)) return;
            if (f.IsLiteral) return;
            var type = f.FieldType;
            if (attr?.SharedResource ?? false)
            {
                members.Add((input, obj) => Shared(input, v => f.SetValue(obj, v)));
                return;
            }
            var r = manager.GetTypeReader(type);
            members.Add((input, obj) => f.SetValue(obj, ReadMember(input, r, type, f.GetValue(obj))));
        }

        static object ReadMember(ContentReader input, ContentTypeReader reader, Type type, object existing)
        {
            if (type.IsValueType) return reader.Read(input, existing);
            return input.ReadObject<object>(reader.CanDeserializeIntoExistingObject ? existing : null);
        }
        static void Shared(ContentReader input, Action<object> set) => input.ReadSharedResource<object>(set);

        protected internal override T Read(ContentReader input, T existingInstance)
        {
            object obj = existingInstance;
            if (obj == null) obj = ctor != null ? ctor.Invoke(null) : Activator.CreateInstance(typeof(T), true);
            if (baseReader != null) baseReader.Read(input, obj);
            foreach (var m in members) m(input, obj);
            return (T)obj;
        }
    }

    // ---- graphics ----
    internal sealed class Texture2DReader : ContentTypeReader<Texture2D>
    {
        protected internal override Texture2D Read(ContentReader i, Texture2D e)
        {
            var format = (SurfaceFormat)i.ReadInt32();
            int width = i.ReadInt32(), height = i.ReadInt32(), levels = i.ReadInt32();
            var tex = e ?? new Texture2D(i.GraphicsDevice, width, height, levels > 1, format);
            for (int l = 0; l < levels; l++)
            {
                int size = i.ReadInt32();
                var data = i.ReadBytes(size);
                if (l < tex.LevelCount) tex.SetData(l, null, data, 0, size);
            }
            return tex;
        }
    }
    internal sealed class SpriteFontReader : ContentTypeReader<SpriteFont>
    {
        protected internal override SpriteFont Read(ContentReader i, SpriteFont e)
        {
            var texture = i.ReadObject<Texture2D>();
            var glyphs = i.ReadObject<List<Rectangle>>();
            var cropping = i.ReadObject<List<Rectangle>>();
            var chars = i.ReadObject<List<char>>();
            int lineSpacing = i.ReadInt32();
            float spacing = i.ReadSingle();
            var kerning = i.ReadObject<List<Vector3>>();
            char? def = i.ReadBoolean() ? i.ReadChar() : (char?)null;
            return new SpriteFont(texture, glyphs, cropping, chars, lineSpacing, spacing, kerning, def);
        }
    }
    internal sealed class VertexDeclarationReader : ContentTypeReader<VertexDeclaration>
    {
        protected internal override VertexDeclaration Read(ContentReader i, VertexDeclaration e)
        {
            int stride = i.ReadInt32(), n = i.ReadInt32();
            var el = new VertexElement[n];
            for (int k = 0; k < n; k++)
                el[k] = new VertexElement(i.ReadInt32(), (VertexElementFormat)i.ReadInt32(), (VertexElementUsage)i.ReadInt32(), i.ReadInt32());
            return new VertexDeclaration(stride, el);
        }
    }
    internal sealed class VertexBufferReader : ContentTypeReader<VertexBuffer>
    {
        protected internal override VertexBuffer Read(ContentReader i, VertexBuffer e)
        {
            var decl = i.ReadRawObject<VertexDeclaration>(new VertexDeclarationReader());
            int count = i.ReadInt32();
            var data = i.ReadBytes(count * decl.VertexStride);
            var vb = new VertexBuffer(i.GraphicsDevice, decl, count, BufferUsage.None);
            vb.SetData(data);
            return vb;
        }
    }
    internal sealed class IndexBufferReader : ContentTypeReader<IndexBuffer>
    {
        protected internal override IndexBuffer Read(ContentReader i, IndexBuffer e)
        {
            bool sixteen = i.ReadBoolean();
            int size = i.ReadInt32();
            var data = i.ReadBytes(size);
            var ib = new IndexBuffer(i.GraphicsDevice, sixteen ? IndexElementSize.SixteenBits : IndexElementSize.ThirtyTwoBits, size / (sixteen ? 2 : 4), BufferUsage.None);
            ib.SetData(data);
            return ib;
        }
    }
    internal sealed class ModelReader : ContentTypeReader<Model>
    {
        static int BoneRef(ContentReader i, int bones) => (bones < 255 ? i.ReadByte() : i.ReadInt32()) - 1;
        protected internal override Model Read(ContentReader i, Model e)
        {
            int nb = i.ReadInt32();
            var bones = new List<ModelBone>(nb);
            for (int k = 0; k < nb; k++)
            {
                string name = i.ReadObject<string>();
                bones.Add(new ModelBone(name, k, i.ReadMatrix()));
            }
            for (int k = 0; k < nb; k++)
            {
                int parent = BoneRef(i, nb);
                if (parent >= 0) bones[k].Parent = bones[parent];
                int children = i.ReadInt32();
                for (int c = 0; c < children; c++)
                {
                    int child = BoneRef(i, nb);
                    if (child >= 0) bones[k].children.Add(bones[child]);
                }
            }
            int nm = i.ReadInt32();
            var meshes = new List<ModelMesh>(nm);
            for (int k = 0; k < nm; k++)
            {
                string name = i.ReadObject<string>();
                int parent = BoneRef(i, nb);
                var sphere = new BoundingSphere(i.ReadVector3(), i.ReadSingle());
                object tag = i.ReadObject<object>();
                int np = i.ReadInt32();
                var parts = new List<ModelMeshPart>(np);
                for (int p = 0; p < np; p++)
                {
                    var part = new ModelMeshPart
                    {
                        VertexOffset = i.ReadInt32(), NumVertices = i.ReadInt32(), StartIndex = i.ReadInt32(), PrimitiveCount = i.ReadInt32(),
                    };
                    part.Tag = i.ReadObject<object>();
                    i.ReadSharedResource<VertexBuffer>(v => part.VertexBuffer = v);
                    i.ReadSharedResource<IndexBuffer>(v => part.IndexBuffer = v);
                    i.ReadSharedResource<Effect>(v => part.Effect = v);
                    parts.Add(part);
                }
                meshes.Add(new ModelMesh(name, parent >= 0 ? bones[parent] : null, sphere, tag, parts));
            }
            int root = BoneRef(i, nb);
            var model = new Model(bones, meshes, root >= 0 ? bones[root] : null) { Tag = i.ReadObject<object>() };
            return model;
        }
    }
    internal sealed class BasicEffectReader : ContentTypeReader<BasicEffect>
    {
        protected internal override BasicEffect Read(ContentReader i, BasicEffect e)
        {
            var fx = new BasicEffect(i.GraphicsDevice);
            var tex = i.ReadExternalReference<Texture>() as Texture2D;
            if (tex != null) { fx.Texture = tex; fx.TextureEnabled = true; }
            fx.DiffuseColor = i.ReadVector3(); fx.EmissiveColor = i.ReadVector3(); fx.SpecularColor = i.ReadVector3();
            fx.SpecularPower = i.ReadSingle(); fx.Alpha = i.ReadSingle(); fx.VertexColorEnabled = i.ReadBoolean();
            return fx;
        }
    }
    internal sealed class AlphaTestEffectReader : ContentTypeReader<AlphaTestEffect>
    {
        protected internal override AlphaTestEffect Read(ContentReader i, AlphaTestEffect e)
        {
            var fx = new AlphaTestEffect(i.GraphicsDevice);
            fx.Texture = i.ReadExternalReference<Texture>() as Texture2D;
            fx.AlphaFunction = (CompareFunction)i.ReadInt32(); fx.ReferenceAlpha = i.ReadInt32();
            fx.DiffuseColor = i.ReadVector3(); fx.Alpha = i.ReadSingle(); fx.VertexColorEnabled = i.ReadBoolean();
            return fx;
        }
    }
    internal sealed class DualTextureEffectReader : ContentTypeReader<DualTextureEffect>
    {
        protected internal override DualTextureEffect Read(ContentReader i, DualTextureEffect e)
        {
            var fx = new DualTextureEffect(i.GraphicsDevice);
            fx.Texture = i.ReadExternalReference<Texture>() as Texture2D;
            fx.Texture2 = i.ReadExternalReference<Texture>() as Texture2D;
            fx.DiffuseColor = i.ReadVector3(); fx.Alpha = i.ReadSingle(); fx.VertexColorEnabled = i.ReadBoolean();
            return fx;
        }
    }
    internal sealed class SkinnedEffectReader : ContentTypeReader<SkinnedEffect>
    {
        protected internal override SkinnedEffect Read(ContentReader i, SkinnedEffect e)
        {
            var fx = new SkinnedEffect(i.GraphicsDevice);
            fx.Texture = i.ReadExternalReference<Texture>() as Texture2D;
            fx.WeightsPerVertex = i.ReadInt32();
            fx.DiffuseColor = i.ReadVector3(); fx.EmissiveColor = i.ReadVector3(); fx.SpecularColor = i.ReadVector3();
            fx.SpecularPower = i.ReadSingle(); fx.Alpha = i.ReadSingle();
            return fx;
        }
    }
    internal sealed class EnvironmentMapEffectReader : ContentTypeReader<EnvironmentMapEffect>
    {
        protected internal override EnvironmentMapEffect Read(ContentReader i, EnvironmentMapEffect e)
        {
            var fx = new EnvironmentMapEffect(i.GraphicsDevice);
            fx.Texture = i.ReadExternalReference<Texture>() as Texture2D;
            fx.EnvironmentMap = i.ReadExternalReference<TextureCube>();
            fx.EnvironmentMapAmount = i.ReadSingle(); fx.EnvironmentMapSpecular = i.ReadVector3(); fx.FresnelFactor = i.ReadSingle();
            fx.DiffuseColor = i.ReadVector3(); fx.EmissiveColor = i.ReadVector3(); fx.Alpha = i.ReadSingle();
            return fx;
        }
    }
    internal sealed class EffectMaterialReader : ContentTypeReader<EffectMaterial>
    {
        protected internal override EffectMaterial Read(ContentReader i, EffectMaterial e)
        {
            var fx = i.ReadExternalReference<Effect>();
            var parameters = i.ReadObject<Dictionary<string, object>>();
            Stub.Missing("EffectMaterialReader (custom effects)");
            return new EffectMaterial(fx ?? new BasicEffect(i.GraphicsDevice));
        }
    }

    // ---- sound and video ----
    internal sealed class SoundEffectReader : ContentTypeReader<SoundEffect>
    {
        protected internal override SoundEffect Read(ContentReader i, SoundEffect e)
        {
            var format = i.ReadBytes(i.ReadInt32());
            var data = i.ReadBytes(i.ReadInt32());
            int loopStart = i.ReadInt32(), loopLength = i.ReadInt32(), durationMs = i.ReadInt32();
            return new SoundEffect(format, data, loopStart, loopLength, TimeSpan.FromMilliseconds(durationMs)) { Name = i.AssetName };
        }
    }
    internal sealed class SongReader : ContentTypeReader<Song>
    {
        protected internal override Song Read(ContentReader i, Song e)
        {
            string file = i.ReadString();
            int duration = i.ReadObject<int>();
            var dir = Path.GetDirectoryName(Path.Combine(TitleContainer.Normalize(i.ContentManager.RootDirectory), TitleContainer.Normalize(i.AssetName))) ?? "";
            return new Song(Path.Combine(dir, TitleContainer.Normalize(file)), Path.GetFileNameWithoutExtension(i.AssetName), TimeSpan.FromMilliseconds(duration));
        }
    }
    internal sealed class VideoReader : ContentTypeReader<Video>
    {
        protected internal override Video Read(ContentReader i, Video e)
        {
            string file = i.ReadObject<string>();
            int duration = i.ReadObject<int>(), width = i.ReadObject<int>(), height = i.ReadObject<int>();
            float fps = i.ReadObject<float>();
            int soundtrack = i.ReadObject<int>();
            var dir = Path.GetDirectoryName(Path.Combine(TitleContainer.Normalize(i.ContentManager.RootDirectory), TitleContainer.Normalize(i.AssetName))) ?? "";
            return new Video(Path.Combine(dir, TitleContainer.Normalize(file)), TimeSpan.FromMilliseconds(duration), width, height, fps, (VideoSoundtrackType)soundtrack);
        }
    }

    /* LZX-compressed .xnb files: none of the phone games seen so far use them */
    internal static class Lzx
    {
        public static Stream Decompress(Stream input, int size, string asset)
            => throw new ContentLoadException($"\"{asset}\" is compressed (LZX), which this runtime cannot read yet.");
    }
}
