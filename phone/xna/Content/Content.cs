// XNA's content pipeline at run time: .xnb files ("XNBm" version 5) read with the type readers they name.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using WinePogue.Phone;

namespace Microsoft.Xna.Framework
{
    public static partial class TitleContainer
    {
        static string root;
        internal static string Root
        {
            get
            {
                if (root == null)
                {
                    var exe = Assembly.GetEntryAssembly()?.Location;
                    root = Environment.GetEnvironmentVariable("POGUE_PHONE_APPDIR") ?? (exe != null ? Path.GetDirectoryName(exe) : AppContext.BaseDirectory);
                }
                return root;
            }
        }
        internal static string Normalize(string name) => name.Replace('/', '\\').TrimStart('\\');
        public static Stream OpenStream(string name)
        {
            Deep.Check();
            if (name == null) throw new ArgumentNullException(nameof(name));
            if (Path.IsPathRooted(name)) throw new ArgumentException("Invalid filename. TitleContainer.OpenStream requires a relative path.", nameof(name));
            var path = Path.Combine(Root, Normalize(name));
            try { return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read); }
            catch (FileNotFoundException) { throw; }
            catch (DirectoryNotFoundException e) { throw new FileNotFoundException(e.Message, name, e); }
        }
    }

    public static partial class FrameworkDispatcher
    {
        internal static event Action Updating;
        public static void Update()
        {
            try { Updating?.Invoke(); }
            catch (Exception e) { Log.Write("FrameworkDispatcher.Update: " + e); }
        }
    }
}

namespace Microsoft.Xna.Framework.Content
{
    public partial class ContentManager : IDisposable
    {
        readonly Dictionary<string, object> loaded = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        readonly List<IDisposable> disposables = new List<IDisposable>();
        string rootDirectory = "";
        bool disposed;

        public ContentManager(IServiceProvider serviceProvider) : this(serviceProvider, "") { }
        public ContentManager(IServiceProvider serviceProvider, string rootDirectory)
        {
            ServiceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
            RootDirectory = rootDirectory ?? throw new ArgumentNullException(nameof(rootDirectory));
        }
        public IServiceProvider ServiceProvider { get; }
        public string RootDirectory { get => rootDirectory; set { rootDirectory = value ?? throw new ArgumentNullException(nameof(value)); } }

        public virtual T Load<T>(string assetName)
        {
            Deep.Check();
            if (disposed) throw new ObjectDisposedException(nameof(ContentManager));
            if (string.IsNullOrEmpty(assetName)) throw new ArgumentNullException(nameof(assetName));
            var key = Clean(assetName);
            if (loaded.TryGetValue(key, out var asset))
            {
                if (asset is T t) return t;
                throw new ContentLoadException($"\"{assetName}\" was loaded as {asset?.GetType()}, not {typeof(T)}.");
            }
            var result = ReadAsset<T>(assetName, d => disposables.Add(d));
            loaded[key] = result;
            return result;
        }

        static string Clean(string name)
        {
            var parts = new List<string>();
            foreach (var p in TitleContainer.Normalize(name).Split('\\'))
            {
                if (p == "." || p.Length == 0) continue;
                if (p == ".." && parts.Count > 0 && parts[parts.Count - 1] != "..") parts.RemoveAt(parts.Count - 1);
                else parts.Add(p);
            }
            return string.Join("\\", parts);
        }

        protected T ReadAsset<T>(string assetName, Action<IDisposable> recordDisposableObject)
        {
            if (string.IsNullOrEmpty(assetName)) throw new ArgumentNullException(nameof(assetName));
            Stream stream;
            try { stream = OpenStream(assetName); }
            catch (ContentLoadException) { throw; }
            catch (Exception e) { throw new ContentLoadException($"Error loading \"{assetName}\". File not found.", e); }
            using (stream)
            {
                try
                {
                    using var reader = ContentReader.Create(this, stream, assetName, recordDisposableObject);
                    return reader.ReadAsset<T>();
                }
                catch (ContentLoadException) { throw; }
                catch (Exception e)
                {
                    Log.Write($"content: {assetName} ({typeof(T).Name}): {e}");
                    throw new ContentLoadException($"Error loading \"{assetName}\": {e.Message}", e);
                }
            }
        }

        protected virtual Stream OpenStream(string assetName)
        {
            var path = Path.Combine(TitleContainer.Normalize(rootDirectory), Clean(assetName) + ".xnb");
            try { return TitleContainer.OpenStream(path); }
            catch (FileNotFoundException e) { Log.Write("content: no file " + path); throw new ContentLoadException($"Error loading \"{assetName}\". File not found.", e); }
        }

        public virtual void Unload()
        {
            foreach (var d in disposables) { try { d.Dispose(); } catch { } }
            disposables.Clear();
            loaded.Clear();
        }
        public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }
        protected virtual void Dispose(bool disposing) { if (!disposed) { disposed = true; if (disposing) Unload(); } }

        internal object LoadAs(Type type, string assetName)
        {
            var m = typeof(ContentManager).GetMethod(nameof(Load))!.MakeGenericMethod(type);
            try { return m.Invoke(this, new object[] { assetName }); }
            catch (TargetInvocationException e) { throw e.InnerException ?? e; }
        }
    }

    public partial class ResourceContentManager : ContentManager
    {
        readonly System.Resources.ResourceManager resources;
        public ResourceContentManager(IServiceProvider serviceProvider, System.Resources.ResourceManager resourceManager) : base(serviceProvider)
        {
            resources = resourceManager ?? throw new ArgumentNullException(nameof(resourceManager));
        }
        protected override Stream OpenStream(string assetName)
        {
            var o = resources.GetObject(assetName);
            if (o is byte[] b) return new MemoryStream(b);
            throw new ContentLoadException($"Resource \"{assetName}\" was not found.");
        }
    }

    public partial class ContentLoadException : Exception
    {
        public ContentLoadException() { }
        public ContentLoadException(string message) : base(message) { }
        public ContentLoadException(string message, Exception innerException) : base(message, innerException) { }
    }

    public sealed partial class ContentReader : BinaryReader
    {
        ContentTypeReader[] readers;
        List<Action<object>>[] fixups;
        readonly Action<IDisposable> record;
        internal Graphics.GraphicsDevice GraphicsDevice;
        internal int Version;

        ContentReader(ContentManager manager, Stream stream, string assetName, Action<IDisposable> record)
            : base(stream, Encoding.UTF8, true)
        {
            ContentManager = manager; AssetName = assetName; this.record = record;
        }
        public ContentManager ContentManager { get; }
        public string AssetName { get; }

        internal static ContentReader Create(ContentManager manager, Stream stream, string assetName, Action<IDisposable> record)
        {
            // the header: "XNB", the platform, the version, flags and the size
            var magic = new byte[4];
            if (stream.Read(magic, 0, 4) != 4 || magic[0] != 'X' || magic[1] != 'N' || magic[2] != 'B')
                throw new ContentLoadException($"\"{assetName}\" is not an XNB file.");
            int version = stream.ReadByte(), flags = stream.ReadByte();
            var sizeBytes = new byte[4];
            stream.Read(sizeBytes, 0, 4);
            if (version != 5 && version != 4) throw new ContentLoadException($"\"{assetName}\" is XNB version {version}, not 4.0.");
            if ((flags & 0x80) != 0)
            {
                // compressed with LZX
                var decompressed = Lzx.Decompress(stream, BitConverter.ToInt32(sizeBytes, 0), assetName);
                stream = decompressed;
            }
            var reader = new ContentReader(manager, stream, assetName, record) { Version = version };
            var gds = manager.ServiceProvider.GetService(typeof(Graphics.IGraphicsDeviceService)) as Graphics.IGraphicsDeviceService;
            reader.GraphicsDevice = gds?.GraphicsDevice ?? Graphics.GraphicsDevice.Current;
            return reader;
        }

        internal T ReadAsset<T>()
        {
            int count = Read7BitEncodedInt();
            readers = new ContentTypeReader[count];
            for (int i = 0; i < count; i++)
            {
                string name = ReadString();
                ReadInt32();   // the reader's version
                readers[i] = ContentTypeReaderManager.Get(name);
            }
            foreach (var r in readers) ContentTypeReaderManager.Initialize(r);
            int shared = Read7BitEncodedInt();
            fixups = new List<Action<object>>[shared];
            var result = ReadObject<T>();
            for (int i = 0; i < shared; i++)
            {
                var o = ReadObject<object>();
                if (fixups[i] != null) foreach (var f in fixups[i]) f(o);
            }
            return result;
        }

        internal void Record(IDisposable d) => record?.Invoke(d);

        public T ReadObject<T>() => ReadObject<T>(default(T));
        public T ReadObject<T>(T existingInstance)
        {
            int id = Read7BitEncodedInt();
            if (id == 0) return default;
            if (id > readers.Length) throw new ContentLoadException($"\"{AssetName}\": bad type reader index {id}.");
            return Cast<T>(Run(readers[id - 1], existingInstance));
        }
        public T ReadObject<T>(ContentTypeReader typeReader) => ReadObject(typeReader, default(T));
        public T ReadObject<T>(ContentTypeReader typeReader, T existingInstance)
        {
            if (typeReader.TargetType.IsValueType) return ReadRawObject(typeReader, existingInstance);
            return ReadObject(existingInstance);
        }
        public T ReadRawObject<T>() => ReadRawObject(default(T));
        public T ReadRawObject<T>(T existingInstance) => ReadRawObject(ContentTypeReaderManager.For(typeof(T)), existingInstance);
        public T ReadRawObject<T>(ContentTypeReader typeReader) => ReadRawObject(typeReader, default(T));
        public T ReadRawObject<T>(ContentTypeReader typeReader, T existingInstance) => Cast<T>(Run(typeReader, existingInstance));

        object Run(ContentTypeReader reader, object existing)
        {
            var o = reader.Read(this, existing);
            if (o is IDisposable d) Record(d);
            return o;
        }
        static T Cast<T>(object o)
        {
            if (o == null) return default;
            if (o is T t) return t;
            throw new ContentLoadException($"Content of type {o.GetType()} cannot be read as {typeof(T)}.");
        }

        public void ReadSharedResource<T>(Action<T> fixup)
        {
            int id = Read7BitEncodedInt();
            if (id == 0) return;
            (fixups[id - 1] ??= new List<Action<object>>()).Add(o => fixup(Cast<T>(o)));
        }

        public T ReadExternalReference<T>()
        {
            string name = ReadString();
            if (string.IsNullOrEmpty(name)) return default;
            var dir = Path.GetDirectoryName(TitleContainer.Normalize(AssetName)) ?? "";
            return ContentManager.Load<T>(Path.Combine(dir, name));
        }

        public Vector2 ReadVector2() => new Vector2(ReadSingle(), ReadSingle());
        public Vector3 ReadVector3() => new Vector3(ReadSingle(), ReadSingle(), ReadSingle());
        public Vector4 ReadVector4() => new Vector4(ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle());
        public Matrix ReadMatrix()
            => new Matrix(ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle(),
                          ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle());
        public Quaternion ReadQuaternion() => new Quaternion(ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle());
        public Color ReadColor() { byte r = ReadByte(), g = ReadByte(), b = ReadByte(), a = ReadByte(); return new Color(r, g, b, a); }
        public override float ReadSingle() => base.ReadSingle();
        public override double ReadDouble() => base.ReadDouble();
        internal int Read7Bit() => Read7BitEncodedInt();
    }

    public abstract partial class ContentTypeReader
    {
        protected ContentTypeReader(Type targetType) { TargetType = targetType; }
        public Type TargetType { get; }
        public virtual int TypeVersion => 0;
        public virtual bool CanDeserializeIntoExistingObject => false;
        protected internal virtual void Initialize(ContentTypeReaderManager manager) { }
        protected internal abstract object Read(ContentReader input, object existingInstance);
    }

    public abstract partial class ContentTypeReader<T> : ContentTypeReader
    {
        protected ContentTypeReader() : base(typeof(T)) { }
        protected internal override object Read(ContentReader input, object existingInstance)
            => existingInstance == null ? Read(input, default(T)) : Read(input, (T)existingInstance);
        protected internal abstract T Read(ContentReader input, T existingInstance);
    }

    public sealed partial class ContentTypeReaderManager
    {
        static readonly ContentTypeReaderManager instance = new ContentTypeReaderManager();
        static readonly Dictionary<string, ContentTypeReader> byName = new Dictionary<string, ContentTypeReader>();
        static readonly Dictionary<Type, ContentTypeReader> byTarget = new Dictionary<Type, ContentTypeReader>();
        static readonly HashSet<ContentTypeReader> initialized = new HashSet<ContentTypeReader>();
        internal ContentTypeReaderManager() { }

        public ContentTypeReader GetTypeReader(Type targetType) => For(targetType);

        internal static void Initialize(ContentTypeReader r)
        {
            lock (initialized)
            {
                if (!initialized.Add(r)) return;
            }
            r.Initialize(instance);
        }

        /* a reader by its name in the file */
        internal static ContentTypeReader Get(string name)
        {
            lock (byName)
            {
                if (byName.TryGetValue(name, out var r)) return r;
                var type = Types.Resolve(name) ?? throw new ContentLoadException($"Could not find ContentTypeReader {name}.");
                r = Create(type);
                byName[name] = r;
                lock (byTarget) byTarget.TryAdd(r.TargetType, r);
                return r;
            }
        }
        static ContentTypeReader Create(Type type)
        {
            try { return (ContentTypeReader)Activator.CreateInstance(type, true); }
            catch (Exception e) { throw new ContentLoadException($"Could not create ContentTypeReader {type}: {e.Message}", e); }
        }

        /* the reader for a type a game reads (ReadRawObject<T>, a field of a reflected type) */
        internal static ContentTypeReader For(Type target)
        {
            lock (byTarget)
            {
                if (byTarget.TryGetValue(target, out var r)) { Initialize(r); return r; }
            }
            var reader = Builtin.ReaderFor(target);
            lock (byTarget) byTarget[target] = reader;
            Initialize(reader);
            return reader;
        }
    }

    /* type names in XNB files, as the phone writes them: assembly-qualified, generic arguments in [[ ]] */
    internal static class Types
    {
        static readonly Dictionary<string, string> renamed = new Dictionary<string, string>
        {
            // readers the content pipeline names that this runtime has under one name
            ["Microsoft.Xna.Framework.Content.TextureReader"] = "Microsoft.Xna.Framework.Content.Texture2DReader",
        };

        public static Type Resolve(string name)
        {
            var t = Type.GetType(name, false);
            if (t != null) return t;
            return Parse(name, out _);
        }

        /* "Ns.Type`2[[Arg1, Asm],[Arg2, Asm]], Asm" */
        static Type Parse(string s, out int consumed)
        {
            int i = 0, depth = 0;
            var sb = new StringBuilder();
            var args = new List<Type>();
            while (i < s.Length)
            {
                char c = s[i];
                if (c == '[' && depth == 0 && i + 1 < s.Length && s[i + 1] == '[')
                {
                    // the generic arguments
                    i++;
                    while (i < s.Length && s[i] == '[')
                    {
                        int start = ++i, d = 1;
                        while (i < s.Length && d > 0) { if (s[i] == '[') d++; else if (s[i] == ']') d--; i++; }
                        var arg = Parse(s.Substring(start, i - 1 - start), out _);
                        if (arg == null) { consumed = i; return null; }
                        args.Add(arg);
                        if (i < s.Length && s[i] == ',') i++;
                    }
                    if (i < s.Length && s[i] == ']') i++;
                    continue;
                }
                if (c == ',') break;
                sb.Append(c);
                i++;
            }
            consumed = i;
            string typeName = sb.ToString().Trim();
            bool isArray = typeName.EndsWith("[]");
            if (isArray) typeName = typeName.Substring(0, typeName.Length - 2);
            if (renamed.TryGetValue(typeName, out var r)) typeName = r;
            var type = Find(typeName);
            if (type == null) return null;
            if (args.Count > 0) type = type.MakeGenericType(args.ToArray());
            if (isArray) type = type.MakeArrayType();
            return type;
        }

        static readonly Dictionary<string, Type> found = new Dictionary<string, Type>();
        static Type Find(string fullName)
        {
            lock (found)
            {
                if (found.TryGetValue(fullName, out var t)) return t;
                t = typeof(Types).Assembly.GetType(fullName) ?? typeof(object).Assembly.GetType(fullName) ?? Type.GetType(fullName);
                if (t == null)
                    foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        t = a.GetType(fullName);
                        if (t != null) break;
                    }
                if (t == null) Log.Write("content: no type " + fullName);
                return found[fullName] = t;
            }
        }
    }
}

namespace Microsoft.Xna.Framework.Content
{
    public sealed partial class ContentSerializerAttribute : Attribute
    {
        string collectionItemName;
        public ContentSerializerAttribute() { }
        public string ElementName { get; set; }
        public bool FlattenContent { get; set; }
        public bool Optional { get; set; }
        public bool AllowNull { get; set; } = true;
        public bool SharedResource { get; set; }
        public string CollectionItemName
        {
            get => collectionItemName;
            set { if (string.IsNullOrEmpty(value)) throw new ArgumentNullException(nameof(value)); collectionItemName = value; }
        }
        public bool HasCollectionItemName => collectionItemName != null;
        public ContentSerializerAttribute Clone() => (ContentSerializerAttribute)MemberwiseClone();
    }
}
