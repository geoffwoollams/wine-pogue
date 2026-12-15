using System;
using System.Collections.Generic;
using WinePogue.Phone;

namespace Microsoft.Xna.Framework.Graphics
{
    public partial class Effect : GraphicsResource
    {
        internal Constants Constants;
        internal readonly List<EffectParameter> parameterList = new List<EffectParameter>();
        EffectTechnique current;

        internal Effect(GraphicsDevice device, string technique)
        {
            GraphicsDevice = device ?? throw new ArgumentNullException(nameof(device));
            Constants = new Constants(device);
            Parameters = new EffectParameterCollection(parameterList);
            var t = new EffectTechnique(technique, this);
            Techniques = new EffectTechniqueCollection(new List<EffectTechnique> { t });
            current = t;
        }
        /* Windows Phone runs only its built-in effects: a compiled effect of a game's own draws as a plain one */
        public Effect(GraphicsDevice graphicsDevice, byte[] effectCode) : this(graphicsDevice, "Effect")
        {
            Stub.Missing("Effect(byte[]) (custom effects)");
        }
        protected Effect(Effect cloneSource) : this(cloneSource.GraphicsDevice, cloneSource.CurrentTechnique?.Name ?? "Effect") { }

        public EffectTechniqueCollection Techniques { get; }
        public EffectParameterCollection Parameters { get; }
        public EffectTechnique CurrentTechnique { get => current; set => current = value; }
        public virtual Effect Clone() => new Effect(this);

        internal EffectParameter Param(string name, EffectParameterClass cls, EffectParameterType type, int rows, int cols, Action<EffectParameter> onSet)
        {
            var p = new EffectParameter(name, cls, type, rows, cols, onSet);
            parameterList.Add(p);
            return p;
        }

        /* what EffectPass.Apply does: the effect's constants, textures and shaders on the device */
        internal virtual void OnApply()
        {
            GraphicsDevice.SetProgram(ShaderProgram.Get(GraphicsDevice, ShaderFeatures.VertexColor | ShaderFeatures.Texture), Constants.Upload());
        }

        protected override void Dispose(bool disposing) { Constants?.Dispose(); base.Dispose(disposing); }
    }

    public sealed partial class EffectPass
    {
        readonly Effect effect;
        internal EffectPass(string name, Effect effect) { Name = name; this.effect = effect; Annotations = new EffectAnnotationCollection(); }
        public EffectAnnotationCollection Annotations { get; }
        public string Name { get; }
        public void Apply() => effect.OnApply();
    }

    public sealed partial class EffectTechnique
    {
        internal EffectTechnique(string name, Effect effect)
        {
            Name = name;
            Passes = new EffectPassCollection(new List<EffectPass> { new EffectPass("Pass", effect) });
            Annotations = new EffectAnnotationCollection();
        }
        public EffectPassCollection Passes { get; }
        public EffectAnnotationCollection Annotations { get; }
        public string Name { get; }
    }

    public sealed partial class EffectAnnotationCollection : IEnumerable<EffectAnnotation>
    {
        readonly List<EffectAnnotation> items = new List<EffectAnnotation>();
        internal EffectAnnotationCollection() { }
        public int Count => items.Count;
        public EffectAnnotation this[int index] => items[index];
        public EffectAnnotation this[string name] => items.Find(a => a.Name == name);
        public List<EffectAnnotation>.Enumerator GetEnumerator() => items.GetEnumerator();
        IEnumerator<EffectAnnotation> IEnumerable<EffectAnnotation>.GetEnumerator() => items.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => items.GetEnumerator();
    }

    public sealed partial class EffectPassCollection : IEnumerable<EffectPass>
    {
        readonly List<EffectPass> items;
        internal EffectPassCollection(List<EffectPass> items) { this.items = items; }
        public int Count => items.Count;
        public EffectPass this[int index] => items[index];
        public EffectPass this[string name] => items.Find(a => a.Name == name);
        public List<EffectPass>.Enumerator GetEnumerator() => items.GetEnumerator();
        IEnumerator<EffectPass> IEnumerable<EffectPass>.GetEnumerator() => items.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => items.GetEnumerator();
    }

    public sealed partial class EffectTechniqueCollection : IEnumerable<EffectTechnique>
    {
        readonly List<EffectTechnique> items;
        internal EffectTechniqueCollection(List<EffectTechnique> items) { this.items = items; }
        public int Count => items.Count;
        public EffectTechnique this[int index] => items[index];
        public EffectTechnique this[string name] => items.Find(a => a.Name == name);
        public List<EffectTechnique>.Enumerator GetEnumerator() => items.GetEnumerator();
        IEnumerator<EffectTechnique> IEnumerable<EffectTechnique>.GetEnumerator() => items.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => items.GetEnumerator();
    }

    public sealed partial class EffectParameterCollection : IEnumerable<EffectParameter>
    {
        readonly List<EffectParameter> items;
        internal EffectParameterCollection(List<EffectParameter> items) { this.items = items; }
        public int Count => items.Count;
        public EffectParameter this[int index] => items[index];
        public EffectParameter this[string name] => items.Find(a => a.Name == name);
        public EffectParameter GetParameterBySemantic(string semantic) => items.Find(a => a.Semantic == semantic);
        public List<EffectParameter>.Enumerator GetEnumerator() => items.GetEnumerator();
        IEnumerator<EffectParameter> IEnumerable<EffectParameter>.GetEnumerator() => items.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => items.GetEnumerator();
    }

    /* a parameter keeps its value; the built-in effects' parameters pass a set value on to the effect's property */
    public sealed partial class EffectParameter
    {
        object value;
        readonly Action<EffectParameter> onSet;
        internal EffectParameter(string name, EffectParameterClass cls, EffectParameterType type, int rows, int cols, Action<EffectParameter> onSet)
        {
            Name = name; ParameterClass = cls; ParameterType = type; RowCount = rows; ColumnCount = cols; this.onSet = onSet;
            Annotations = new EffectAnnotationCollection();
            StructureMembers = new EffectParameterCollection(new List<EffectParameter>());
            Elements = new EffectParameterCollection(new List<EffectParameter>());
        }
        public EffectAnnotationCollection Annotations { get; }
        public string Name { get; }
        public string Semantic => null;
        public int ColumnCount { get; }
        public int RowCount { get; }
        public EffectParameterClass ParameterClass { get; }
        public EffectParameterType ParameterType { get; }
        public EffectParameterCollection StructureMembers { get; }
        public EffectParameterCollection Elements { get; }

        void Set(object v) { value = v; onSet?.Invoke(this); }
        internal object Value { get => value; set => this.value = value; }
        public void SetValue(string value) => Set(value);
        public void SetValue(Texture value) => Set(value);
        public void SetValue(Vector3 value) => Set(value);
        public void SetValue(Vector2 value) => Set(value);
        public void SetValue(bool[] value) => Set(value?.Clone());
        public void SetValue(bool value) => Set(value);
        public void SetValue(float value) => Set(value);
        public void SetValue(float[] value) => Set(value?.Clone());
        public void SetValue(int value) => Set(value);
        public void SetValue(int[] value) => Set(value?.Clone());
        public void SetValue(Matrix value) => Set(value);
        public void SetValue(Matrix[] value) => Set(value?.Clone());
        public void SetValue(Quaternion value) => Set(value);
        public void SetValue(Quaternion[] value) => Set(value?.Clone());
        public void SetValue(Vector2[] value) => Set(value?.Clone());
        public void SetValue(Vector3[] value) => Set(value?.Clone());
        public void SetValue(Vector4 value) => Set(value);
        public void SetValue(Vector4[] value) => Set(value?.Clone());
        public void SetValueTranspose(Matrix value) => Set(Matrix.Transpose(value));
        public void SetValueTranspose(Matrix[] value)
        {
            var t = new Matrix[value.Length];
            for (int i = 0; i < t.Length; i++) t[i] = Matrix.Transpose(value[i]);
            Set(t);
        }
        T Get<T>() => value is T t ? t : default;
        T[] GetArray<T>(int count)
        {
            var r = new T[count];
            if (value is T[] a) Array.Copy(a, r, Math.Min(count, a.Length));
            return r;
        }
        public bool GetValueBoolean() => Get<bool>();
        public bool[] GetValueBooleanArray(int count) => GetArray<bool>(count);
        public int GetValueInt32() => Get<int>();
        public int[] GetValueInt32Array(int count) => GetArray<int>(count);
        public Matrix GetValueMatrix() => value is Matrix m ? m : Matrix.Identity;
        public Matrix[] GetValueMatrixArray(int count) => GetArray<Matrix>(count);
        public Matrix GetValueMatrixTranspose() => Matrix.Transpose(GetValueMatrix());
        public Matrix[] GetValueMatrixTransposeArray(int count)
        {
            var a = GetArray<Matrix>(count);
            for (int i = 0; i < a.Length; i++) a[i] = Matrix.Transpose(a[i]);
            return a;
        }
        public Quaternion GetValueQuaternion() => Get<Quaternion>();
        public Quaternion[] GetValueQuaternionArray(int count) => GetArray<Quaternion>(count);
        public float GetValueSingle() => Get<float>();
        public float[] GetValueSingleArray(int count) => GetArray<float>(count);
        public Vector2 GetValueVector2() => Get<Vector2>();
        public Vector2[] GetValueVector2Array(int count) => GetArray<Vector2>(count);
        public Vector3 GetValueVector3() => Get<Vector3>();
        public Vector3[] GetValueVector3Array(int count) => GetArray<Vector3>(count);
        public Vector4 GetValueVector4() => Get<Vector4>();
        public Vector4[] GetValueVector4Array(int count) => GetArray<Vector4>(count);
        public string GetValueString() => Get<string>();
        public Texture2D GetValueTexture2D() => Get<Texture2D>();
        public Texture3D GetValueTexture3D() => Get<Texture3D>();
        public TextureCube GetValueTextureCube() => Get<TextureCube>();
    }

    public sealed partial class DirectionalLight
    {
        bool enabled;
        Vector3 direction = Vector3.Down, diffuse, specular;
        readonly EffectParameter directionParameter, diffuseParameter, specularParameter;
        internal Action Changed;

        public DirectionalLight(EffectParameter directionParameter, EffectParameter diffuseColorParameter, EffectParameter specularColorParameter, DirectionalLight cloneSource)
        {
            this.directionParameter = directionParameter; diffuseParameter = diffuseColorParameter; specularParameter = specularColorParameter;
            if (cloneSource != null) { enabled = cloneSource.enabled; direction = cloneSource.direction; diffuse = cloneSource.diffuse; specular = cloneSource.specular; }
            else { diffuse = Vector3.One; }
            Push();
        }
        internal DirectionalLight(Action changed) { Changed = changed; diffuse = Vector3.One; }
        void Push()
        {
            directionParameter?.SetValue(direction);
            diffuseParameter?.SetValue(enabled ? diffuse : Vector3.Zero);
            specularParameter?.SetValue(enabled ? specular : Vector3.Zero);
            Changed?.Invoke();
        }
        public bool Enabled { get => enabled; set { enabled = value; Push(); } }
        public Vector3 Direction { get => direction; set { direction = value; Push(); } }
        public Vector3 DiffuseColor { get => diffuse; set { diffuse = value; Push(); } }
        public Vector3 SpecularColor { get => specular; set { specular = value; Push(); } }
        internal void CopyFrom(DirectionalLight o) { enabled = o.enabled; direction = o.direction; diffuse = o.diffuse; specular = o.specular; Push(); }
    }

    /* what the built-in effects share: matrices, material, lights and fog */
    public partial class Effect
    {
        internal Matrix world = Matrix.Identity, view = Matrix.Identity, projection = Matrix.Identity;
        internal Vector3 diffuseColor = Vector3.One, emissiveColor, specularColor = Vector3.One, ambientLightColor, fogColor;
        internal float alpha = 1, specularPower = 16, fogStart, fogEnd = 1;
        internal bool lightingEnabled, fogEnabled, vertexColorEnabled, textureEnabled;
        internal Texture2D texture;
        internal DirectionalLight light0, light1, light2;

        internal void InitCommon(bool lights)
        {
            Param("World", EffectParameterClass.Matrix, EffectParameterType.Single, 4, 4, p => world = p.GetValueMatrix());
            Param("View", EffectParameterClass.Matrix, EffectParameterType.Single, 4, 4, p => view = p.GetValueMatrix());
            Param("Projection", EffectParameterClass.Matrix, EffectParameterType.Single, 4, 4, p => projection = p.GetValueMatrix());
            Param("Texture", EffectParameterClass.Object, EffectParameterType.Texture2D, 0, 0, p => texture = p.GetValueTexture2D());
            Param("DiffuseColor", EffectParameterClass.Vector, EffectParameterType.Single, 1, 4, p => { var v = p.GetValueVector4(); diffuseColor = new Vector3(v.X, v.Y, v.Z); alpha = v.W; });
            if (lights)
            {
                light0 = new DirectionalLight(null) { };
                light1 = new DirectionalLight(null);
                light2 = new DirectionalLight(null);
                light0.Enabled = false;
            }
        }

        internal void CommonConstants(bool lighting)
        {
            var c = Constants;
            var wv = world * view;
            c.Set(ShaderProgram.RegWorldViewProj, wv * projection);
            if (lighting)
            {
                c.Set(ShaderProgram.RegWorld, world);
                Matrix.Invert(ref world, out var inv);
                c.Set(ShaderProgram.RegWorldInvTrans, Matrix.Transpose(inv));
                Matrix.Invert(ref view, out var viewInv);
                c.Set(ShaderProgram.RegEye, viewInv.Translation, 0);
                c.Set(ShaderProgram.RegDiffuse, diffuseColor * alpha, alpha);
                c.Set(ShaderProgram.RegEmissive, (emissiveColor + ambientLightColor * diffuseColor) * alpha, specularPower);
                c.Set(ShaderProgram.RegSpecular, specularColor, 0);
                var lights = new[] { light0, light1, light2 };
                for (int i = 0; i < 3; i++)
                {
                    var l = lights[i];
                    bool on = l != null && l.Enabled;
                    c.Set(ShaderProgram.RegLightDir + i, on ? l.Direction : Vector3.Down, 0);
                    c.Set(ShaderProgram.RegLightDiffuse + i, on ? l.DiffuseColor : Vector3.Zero, 0);
                    c.Set(ShaderProgram.RegLightSpecular + i, on ? l.SpecularColor : Vector3.Zero, 0);
                }
            }
            else
            {
                c.Set(ShaderProgram.RegDiffuse, (diffuseColor + emissiveColor) * alpha, alpha);
                c.Set(ShaderProgram.RegEmissive, Vector3.Zero, 1);
            }
            if (fogEnabled)
            {
                if (fogStart == fogEnd) c.Set(ShaderProgram.RegFogVector, 0, 0, 0, 1);
                else
                {
                    float scale = 1f / (fogStart - fogEnd);
                    c.Set(ShaderProgram.RegFogVector, wv.M13 * scale, wv.M23 * scale, wv.M33 * scale, (wv.M43 + fogStart) * scale);
                }
                c.Set(ShaderProgram.RegFogColor, fogColor, 1);
            }
        }

        internal static void DefaultLighting(DirectionalLight l0, DirectionalLight l1, DirectionalLight l2, Action<Vector3> ambient)
        {
            ambient(new Vector3(0.05333332f, 0.09882354f, 0.1819608f));
            l0.Direction = new Vector3(-0.5265408f, -0.5735765f, -0.6275069f);
            l0.DiffuseColor = new Vector3(1, 0.9607844f, 0.8078432f);
            l0.SpecularColor = new Vector3(1, 0.9607844f, 0.8078432f);
            l0.Enabled = true;
            l1.Direction = new Vector3(0.7198464f, 0.3420201f, 0.6040227f);
            l1.DiffuseColor = new Vector3(0.9647059f, 0.7607844f, 0.4078432f);
            l1.SpecularColor = Vector3.Zero;
            l1.Enabled = true;
            l2.Direction = new Vector3(0.4545195f, -0.7660444f, 0.4545195f);
            l2.DiffuseColor = new Vector3(0.3231373f, 0.3607844f, 0.3937255f);
            l2.SpecularColor = new Vector3(0.3231373f, 0.3607844f, 0.3937255f);
            l2.Enabled = true;
        }
    }

    public partial class BasicEffect : Effect, IEffectMatrices, IEffectLights, IEffectFog
    {
        bool perPixel;
        public BasicEffect(GraphicsDevice device) : base(device, "BasicEffect") { InitCommon(true); }
        protected BasicEffect(BasicEffect cloneSource) : base(cloneSource.GraphicsDevice, "BasicEffect")
        {
            InitCommon(true);
            CopyFrom(cloneSource);
            perPixel = cloneSource.perPixel;
        }
        internal void CopyFrom(Effect s)
        {
            world = s.world; view = s.view; projection = s.projection; diffuseColor = s.diffuseColor; emissiveColor = s.emissiveColor;
            specularColor = s.specularColor; ambientLightColor = s.ambientLightColor; fogColor = s.fogColor; alpha = s.alpha;
            specularPower = s.specularPower; fogStart = s.fogStart; fogEnd = s.fogEnd; lightingEnabled = s.lightingEnabled;
            fogEnabled = s.fogEnabled; vertexColorEnabled = s.vertexColorEnabled; textureEnabled = s.textureEnabled; texture = s.texture;
            if (s.light0 != null) { light0.CopyFrom(s.light0); light1.CopyFrom(s.light1); light2.CopyFrom(s.light2); }
        }
        public override Effect Clone() => new BasicEffect(this);

        public Matrix World { get => world; set => world = value; }
        public Matrix View { get => view; set => view = value; }
        public Matrix Projection { get => projection; set => projection = value; }
        public Vector3 DiffuseColor { get => diffuseColor; set => diffuseColor = value; }
        public Vector3 EmissiveColor { get => emissiveColor; set => emissiveColor = value; }
        public Vector3 SpecularColor { get => specularColor; set => specularColor = value; }
        public float SpecularPower { get => specularPower; set => specularPower = value; }
        public float Alpha { get => alpha; set => alpha = value; }
        public bool LightingEnabled { get => lightingEnabled; set => lightingEnabled = value; }
        public bool PreferPerPixelLighting { get => perPixel; set => perPixel = value; }
        public Vector3 AmbientLightColor { get => ambientLightColor; set => ambientLightColor = value; }
        public DirectionalLight DirectionalLight0 => light0;
        public DirectionalLight DirectionalLight1 => light1;
        public DirectionalLight DirectionalLight2 => light2;
        public bool FogEnabled { get => fogEnabled; set => fogEnabled = value; }
        public float FogStart { get => fogStart; set => fogStart = value; }
        public float FogEnd { get => fogEnd; set => fogEnd = value; }
        public Vector3 FogColor { get => fogColor; set => fogColor = value; }
        public bool TextureEnabled { get => textureEnabled; set => textureEnabled = value; }
        public Texture2D Texture { get => texture; set => texture = value; }
        public bool VertexColorEnabled { get => vertexColorEnabled; set => vertexColorEnabled = value; }
        public void EnableDefaultLighting()
        {
            LightingEnabled = true;
            DefaultLighting(light0, light1, light2, a => ambientLightColor = a);
        }

        internal override void OnApply()
        {
            var f = ShaderFeatures.None;
            if (textureEnabled) f |= ShaderFeatures.Texture;
            if (vertexColorEnabled) f |= ShaderFeatures.VertexColor;
            if (lightingEnabled) f |= ShaderFeatures.Lighting;
            if (fogEnabled) f |= ShaderFeatures.Fog;
            CommonConstants(lightingEnabled);
            if (textureEnabled) GraphicsDevice.Textures[0] = texture;
            GraphicsDevice.SetProgram(ShaderProgram.Get(GraphicsDevice, f), Constants.Upload());
        }
    }

    public partial class AlphaTestEffect : Effect, IEffectMatrices, IEffectFog
    {
        CompareFunction function = CompareFunction.Greater;
        int reference;
        public AlphaTestEffect(GraphicsDevice device) : base(device, "AlphaTestEffect") { InitCommon(false); }
        protected AlphaTestEffect(AlphaTestEffect s) : base(s.GraphicsDevice, "AlphaTestEffect")
        {
            InitCommon(false);
            world = s.world; view = s.view; projection = s.projection; diffuseColor = s.diffuseColor; alpha = s.alpha; fogEnabled = s.fogEnabled;
            fogStart = s.fogStart; fogEnd = s.fogEnd; fogColor = s.fogColor; texture = s.texture; vertexColorEnabled = s.vertexColorEnabled;
            function = s.function; reference = s.reference;
        }
        public override Effect Clone() => new AlphaTestEffect(this);
        public Matrix World { get => world; set => world = value; }
        public Matrix View { get => view; set => view = value; }
        public Matrix Projection { get => projection; set => projection = value; }
        public Vector3 DiffuseColor { get => diffuseColor; set => diffuseColor = value; }
        public float Alpha { get => alpha; set => alpha = value; }
        public bool FogEnabled { get => fogEnabled; set => fogEnabled = value; }
        public float FogStart { get => fogStart; set => fogStart = value; }
        public float FogEnd { get => fogEnd; set => fogEnd = value; }
        public Vector3 FogColor { get => fogColor; set => fogColor = value; }
        public Texture2D Texture { get => texture; set => texture = value; }
        public bool VertexColorEnabled { get => vertexColorEnabled; set => vertexColorEnabled = value; }
        public CompareFunction AlphaFunction { get => function; set => function = value; }
        public int ReferenceAlpha { get => reference; set => reference = value; }
        internal override void OnApply()
        {
            var f = ShaderFeatures.Texture | ShaderFeatures.AlphaTest;
            if (vertexColorEnabled) f |= ShaderFeatures.VertexColor;
            if (fogEnabled) f |= ShaderFeatures.Fog;
            CommonConstants(false);
            Constants.Set(ShaderProgram.RegAlphaTest, reference / 255f, (int)function, 0, 0);
            GraphicsDevice.Textures[0] = texture;
            GraphicsDevice.SetProgram(ShaderProgram.Get(GraphicsDevice, f), Constants.Upload());
        }
    }

    public partial class DualTextureEffect : Effect, IEffectMatrices, IEffectFog
    {
        Texture2D texture2;
        public DualTextureEffect(GraphicsDevice device) : base(device, "DualTextureEffect") { InitCommon(false); }
        protected DualTextureEffect(DualTextureEffect s) : base(s.GraphicsDevice, "DualTextureEffect")
        {
            InitCommon(false);
            world = s.world; view = s.view; projection = s.projection; diffuseColor = s.diffuseColor; alpha = s.alpha; fogEnabled = s.fogEnabled;
            fogStart = s.fogStart; fogEnd = s.fogEnd; fogColor = s.fogColor; texture = s.texture; texture2 = s.texture2; vertexColorEnabled = s.vertexColorEnabled;
        }
        public override Effect Clone() => new DualTextureEffect(this);
        public Matrix World { get => world; set => world = value; }
        public Matrix View { get => view; set => view = value; }
        public Matrix Projection { get => projection; set => projection = value; }
        public Vector3 DiffuseColor { get => diffuseColor; set => diffuseColor = value; }
        public float Alpha { get => alpha; set => alpha = value; }
        public bool FogEnabled { get => fogEnabled; set => fogEnabled = value; }
        public float FogStart { get => fogStart; set => fogStart = value; }
        public float FogEnd { get => fogEnd; set => fogEnd = value; }
        public Vector3 FogColor { get => fogColor; set => fogColor = value; }
        public Texture2D Texture { get => texture; set => texture = value; }
        public Texture2D Texture2 { get => texture2; set => texture2 = value; }
        public bool VertexColorEnabled { get => vertexColorEnabled; set => vertexColorEnabled = value; }
        internal override void OnApply()
        {
            var f = ShaderFeatures.DualTexture | ShaderFeatures.Texture;
            if (vertexColorEnabled) f |= ShaderFeatures.VertexColor;
            if (fogEnabled) f |= ShaderFeatures.Fog;
            CommonConstants(false);
            GraphicsDevice.Textures[0] = texture;
            GraphicsDevice.Textures[1] = texture2;
            GraphicsDevice.SetProgram(ShaderProgram.Get(GraphicsDevice, f), Constants.Upload());
        }
    }

    public partial class SkinnedEffect : Effect, IEffectMatrices, IEffectLights, IEffectFog
    {
        public const int MaxBones = 72;
        int weights = 4;
        bool perPixel;
        readonly Matrix[] bones = new Matrix[MaxBones];
        public SkinnedEffect(GraphicsDevice device) : base(device, "SkinnedEffect")
        {
            InitCommon(true);
            lightingEnabled = true;
            textureEnabled = true;
            for (int i = 0; i < MaxBones; i++) bones[i] = Matrix.Identity;
            DefaultLightingOff();
        }
        void DefaultLightingOff() { light0.Enabled = true; }
        protected SkinnedEffect(SkinnedEffect s) : base(s.GraphicsDevice, "SkinnedEffect")
        {
            InitCommon(true);
            world = s.world; view = s.view; projection = s.projection; diffuseColor = s.diffuseColor; emissiveColor = s.emissiveColor;
            specularColor = s.specularColor; specularPower = s.specularPower; alpha = s.alpha; ambientLightColor = s.ambientLightColor;
            fogEnabled = s.fogEnabled; fogStart = s.fogStart; fogEnd = s.fogEnd; fogColor = s.fogColor; texture = s.texture;
            lightingEnabled = true; weights = s.weights; perPixel = s.perPixel;
            light0.CopyFrom(s.light0); light1.CopyFrom(s.light1); light2.CopyFrom(s.light2);
            Array.Copy(s.bones, bones, MaxBones);
        }
        public override Effect Clone() => new SkinnedEffect(this);
        public Matrix World { get => world; set => world = value; }
        public Matrix View { get => view; set => view = value; }
        public Matrix Projection { get => projection; set => projection = value; }
        public Vector3 DiffuseColor { get => diffuseColor; set => diffuseColor = value; }
        public Vector3 EmissiveColor { get => emissiveColor; set => emissiveColor = value; }
        public Vector3 SpecularColor { get => specularColor; set => specularColor = value; }
        public float SpecularPower { get => specularPower; set => specularPower = value; }
        public float Alpha { get => alpha; set => alpha = value; }
        public bool PreferPerPixelLighting { get => perPixel; set => perPixel = value; }
        public Vector3 AmbientLightColor { get => ambientLightColor; set => ambientLightColor = value; }
        public DirectionalLight DirectionalLight0 => light0;
        public DirectionalLight DirectionalLight1 => light1;
        public DirectionalLight DirectionalLight2 => light2;
        bool IEffectLights.LightingEnabled { get => true; set { if (!value) throw new NotSupportedException("SkinnedEffect always has lighting."); } }
        public bool FogEnabled { get => fogEnabled; set => fogEnabled = value; }
        public float FogStart { get => fogStart; set => fogStart = value; }
        public float FogEnd { get => fogEnd; set => fogEnd = value; }
        public Vector3 FogColor { get => fogColor; set => fogColor = value; }
        public Texture2D Texture { get => texture; set => texture = value; }
        public int WeightsPerVertex
        {
            get => weights;
            set { if (value != 1 && value != 2 && value != 4) throw new ArgumentOutOfRangeException(nameof(value)); weights = value; }
        }
        public void SetBoneTransforms(Matrix[] boneTransforms)
        {
            if (boneTransforms == null || boneTransforms.Length > MaxBones) throw new ArgumentException(nameof(boneTransforms));
            Array.Copy(boneTransforms, bones, boneTransforms.Length);
            for (int i = 0; i < boneTransforms.Length; i++) Constants.SetBone(i, boneTransforms[i]);
        }
        public Matrix[] GetBoneTransforms(int count)
        {
            var r = new Matrix[count];
            Array.Copy(bones, r, Math.Min(count, MaxBones));
            return r;
        }
        public void EnableDefaultLighting() => DefaultLighting(light0, light1, light2, a => ambientLightColor = a);
        internal override void OnApply()
        {
            var f = ShaderFeatures.Texture | ShaderFeatures.Lighting | (weights == 1 ? ShaderFeatures.Skin1 : weights == 2 ? ShaderFeatures.Skin2 : ShaderFeatures.Skin4);
            if (fogEnabled) f |= ShaderFeatures.Fog;
            CommonConstants(true);
            GraphicsDevice.Textures[0] = texture;
            GraphicsDevice.SetProgram(ShaderProgram.Get(GraphicsDevice, f), Constants.Upload());
        }
    }

    public partial class EnvironmentMapEffect : Effect, IEffectMatrices, IEffectLights, IEffectFog
    {
        TextureCube environmentMap;
        float amount = 1, fresnel = 1;
        Vector3 envSpecular;
        public EnvironmentMapEffect(GraphicsDevice device) : base(device, "EnvironmentMapEffect")
        {
            InitCommon(true);
            lightingEnabled = true;
            light0.Enabled = true;
        }
        protected EnvironmentMapEffect(EnvironmentMapEffect s) : base(s.GraphicsDevice, "EnvironmentMapEffect")
        {
            InitCommon(true);
            world = s.world; view = s.view; projection = s.projection; diffuseColor = s.diffuseColor; emissiveColor = s.emissiveColor;
            alpha = s.alpha; ambientLightColor = s.ambientLightColor; fogEnabled = s.fogEnabled; fogStart = s.fogStart; fogEnd = s.fogEnd;
            fogColor = s.fogColor; texture = s.texture; environmentMap = s.environmentMap; amount = s.amount; fresnel = s.fresnel;
            envSpecular = s.envSpecular; lightingEnabled = true;
            light0.CopyFrom(s.light0); light1.CopyFrom(s.light1); light2.CopyFrom(s.light2);
        }
        public override Effect Clone() => new EnvironmentMapEffect(this);
        public Matrix World { get => world; set => world = value; }
        public Matrix View { get => view; set => view = value; }
        public Matrix Projection { get => projection; set => projection = value; }
        public Vector3 DiffuseColor { get => diffuseColor; set => diffuseColor = value; }
        public Vector3 EmissiveColor { get => emissiveColor; set => emissiveColor = value; }
        public float Alpha { get => alpha; set => alpha = value; }
        public Vector3 AmbientLightColor { get => ambientLightColor; set => ambientLightColor = value; }
        public DirectionalLight DirectionalLight0 => light0;
        public DirectionalLight DirectionalLight1 => light1;
        public DirectionalLight DirectionalLight2 => light2;
        bool IEffectLights.LightingEnabled { get => true; set { if (!value) throw new NotSupportedException("EnvironmentMapEffect always has lighting."); } }
        public bool FogEnabled { get => fogEnabled; set => fogEnabled = value; }
        public float FogStart { get => fogStart; set => fogStart = value; }
        public float FogEnd { get => fogEnd; set => fogEnd = value; }
        public Vector3 FogColor { get => fogColor; set => fogColor = value; }
        public Texture2D Texture { get => texture; set => texture = value; }
        public TextureCube EnvironmentMap { get => environmentMap; set => environmentMap = value; }
        public float EnvironmentMapAmount { get => amount; set => amount = value; }
        public Vector3 EnvironmentMapSpecular { get => envSpecular; set => envSpecular = value; }
        public float FresnelFactor { get => fresnel; set => fresnel = value; }
        public void EnableDefaultLighting() => DefaultLighting(light0, light1, light2, a => ambientLightColor = a);
        internal override void OnApply()
        {
            specularColor = Vector3.Zero;
            var f = ShaderFeatures.Texture | ShaderFeatures.Lighting;
            if (environmentMap != null) f |= ShaderFeatures.EnvironmentMap;
            if (fogEnabled) f |= ShaderFeatures.Fog;
            CommonConstants(true);
            Constants.Set(ShaderProgram.RegEnv, amount, fresnel, 0, 0);
            Constants.Set(ShaderProgram.RegEnvSpecular, envSpecular, 0);
            GraphicsDevice.Textures[0] = texture;
            if (environmentMap != null) GraphicsDevice.Textures[1] = environmentMap;
            GraphicsDevice.SetProgram(ShaderProgram.Get(GraphicsDevice, f), Constants.Upload());
        }
    }

    public partial class EffectMaterial : Effect
    {
        public EffectMaterial(Effect cloneSource) : base(cloneSource) { }
    }
}
