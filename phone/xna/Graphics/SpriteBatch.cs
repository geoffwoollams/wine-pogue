using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text;
using WinePogue.Phone;

namespace Microsoft.Xna.Framework.Graphics
{
    public partial class SpriteBatch : GraphicsResource
    {
        struct Sprite
        {
            public Texture2D Texture;
            public float Depth;
            public int Order;
            public VertexPositionColorTexture TL, TR, BL, BR;
        }

        const int MaxSprites = 2048;
        static short[] quadIndices;
        Sprite[] sprites = new Sprite[256];
        int count;
        bool begun;
        SpriteSortMode sortMode;
        BlendState blend;
        SamplerState sampler;
        DepthStencilState depth;
        RasterizerState raster;
        Effect effect;
        Matrix transform;
        readonly Constants constants;
        readonly VertexPositionColorTexture[] vertices = new VertexPositionColorTexture[MaxSprites * 4];

        public SpriteBatch(GraphicsDevice graphicsDevice)
        {
            GraphicsDevice = graphicsDevice ?? throw new ArgumentNullException(nameof(graphicsDevice));
            constants = new Constants(graphicsDevice);
            if (quadIndices == null)
            {
                var q = new short[MaxSprites * 6];
                for (int i = 0; i < MaxSprites; i++)
                {
                    q[i * 6] = (short)(i * 4); q[i * 6 + 1] = (short)(i * 4 + 1); q[i * 6 + 2] = (short)(i * 4 + 2);
                    q[i * 6 + 3] = (short)(i * 4 + 1); q[i * 6 + 4] = (short)(i * 4 + 3); q[i * 6 + 5] = (short)(i * 4 + 2);
                }
                quadIndices = q;
            }
        }

        public void Begin() => Begin(SpriteSortMode.Deferred, null, null, null, null, null, Matrix.Identity);
        public void Begin(SpriteSortMode sortMode, BlendState blendState) => Begin(sortMode, blendState, null, null, null, null, Matrix.Identity);
        public void Begin(SpriteSortMode sortMode, BlendState blendState, SamplerState samplerState, DepthStencilState depthStencilState, RasterizerState rasterizerState)
            => Begin(sortMode, blendState, samplerState, depthStencilState, rasterizerState, null, Matrix.Identity);
        public void Begin(SpriteSortMode sortMode, BlendState blendState, SamplerState samplerState, DepthStencilState depthStencilState, RasterizerState rasterizerState, Effect effect)
            => Begin(sortMode, blendState, samplerState, depthStencilState, rasterizerState, effect, Matrix.Identity);
        public void Begin(SpriteSortMode sortMode, BlendState blendState, SamplerState samplerState, DepthStencilState depthStencilState, RasterizerState rasterizerState, Effect effect, Matrix transformMatrix)
        {
            if (begun) throw new InvalidOperationException("End must be called before Begin can be called again.");
            this.sortMode = sortMode;
            blend = blendState ?? BlendState.AlphaBlend;
            sampler = samplerState ?? SamplerState.LinearClamp;
            depth = depthStencilState ?? DepthStencilState.None;
            raster = rasterizerState ?? RasterizerState.CullCounterClockwise;
            this.effect = effect;
            transform = transformMatrix;
            begun = true;
            count = 0;
            if (sortMode == SpriteSortMode.Immediate) Setup();
        }

        public void End()
        {
            if (!begun) throw new InvalidOperationException("Begin must be called before End.");
            begun = false;
            if (sortMode != SpriteSortMode.Immediate) { Setup(); Flush(); }
            count = 0;
            effect = null;
        }

        void Setup()
        {
            var d = GraphicsDevice;
            d.BlendState = blend;
            d.DepthStencilState = depth;
            d.RasterizerState = raster;
            d.SamplerStates[0] = sampler;
            var vp = d.Viewport;
            var proj = Matrix.CreateOrthographicOffCenter(0, vp.Width, vp.Height, 0, 0, -1);
            constants.Set(ShaderProgram.RegWorldViewProj, transform * proj);
            constants.Set(ShaderProgram.RegDiffuse, 1, 1, 1, 1);
            constants.Set(ShaderProgram.RegEmissive, 0, 0, 0, 1);
        }

        void ApplyShaders()
        {
            GraphicsDevice.SetProgram(ShaderProgram.Get(GraphicsDevice, ShaderFeatures.Texture | ShaderFeatures.VertexColor), constants.Upload());
        }

        void Flush()
        {
            if (count == 0) return;
            switch (sortMode)
            {
                case SpriteSortMode.Texture: Array.Sort(sprites, 0, count, Comparer<Sprite>.Create((a, b) => { int c = RuntimeHash(a.Texture).CompareTo(RuntimeHash(b.Texture)); return c != 0 ? c : a.Order.CompareTo(b.Order); })); break;
                case SpriteSortMode.BackToFront: Array.Sort(sprites, 0, count, Comparer<Sprite>.Create((a, b) => { int c = b.Depth.CompareTo(a.Depth); return c != 0 ? c : a.Order.CompareTo(b.Order); })); break;
                case SpriteSortMode.FrontToBack: Array.Sort(sprites, 0, count, Comparer<Sprite>.Create((a, b) => { int c = a.Depth.CompareTo(b.Depth); return c != 0 ? c : a.Order.CompareTo(b.Order); })); break;
            }
            int start = 0;
            while (start < count)
            {
                var tex = sprites[start].Texture;
                int end = start + 1;
                while (end < count && sprites[end].Texture == tex && end - start < MaxSprites) end++;
                DrawRun(start, end - start);
                start = end;
            }
        }
        static int RuntimeHash(object o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);

        void DrawRun(int start, int n)
        {
            for (int i = 0; i < n; i++)
            {
                ref var s = ref sprites[start + i];
                vertices[i * 4] = s.TL; vertices[i * 4 + 1] = s.TR; vertices[i * 4 + 2] = s.BL; vertices[i * 4 + 3] = s.BR;
            }
            var d = GraphicsDevice;
            ApplyShaders();
            d.Textures[0] = sprites[start].Texture;
            if (effect == null)
                d.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, vertices, 0, n * 4, quadIndices, 0, n * 2);
            else
                foreach (var pass in effect.CurrentTechnique.Passes)
                {
                    pass.Apply();
                    d.Textures[0] = sprites[start].Texture;
                    d.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, vertices, 0, n * 4, quadIndices, 0, n * 2);
                }
        }

        void Add(Texture2D texture, float x, float y, float w, float h, float ox, float oy, float sin, float cos,
                 float u0, float v0, float u1, float v1, Color color, SpriteEffects effects, float layerDepth)
        {
            Deep.Check();
            if (!begun) throw new InvalidOperationException("Begin must be called before Draw.");
            if (texture == null) throw new ArgumentNullException(nameof(texture));
            if ((effects & SpriteEffects.FlipHorizontally) != 0) (u0, u1) = (u1, u0);
            if ((effects & SpriteEffects.FlipVertically) != 0) (v0, v1) = (v1, v0);
            if (count == sprites.Length) Array.Resize(ref sprites, sprites.Length * 2);
            ref var s = ref sprites[count];
            s.Texture = texture;
            s.Depth = layerDepth;
            s.Order = count;
            VertexPositionColorTexture V(float px, float py, float u, float v)
            {
                float lx = px - ox, ly = py - oy;
                return new VertexPositionColorTexture(new Vector3(x + lx * cos - ly * sin, y + lx * sin + ly * cos, layerDepth), color, new Vector2(u, v));
            }
            s.TL = V(0, 0, u0, v0);
            s.TR = V(w, 0, u1, v0);
            s.BL = V(0, h, u0, v1);
            s.BR = V(w, h, u1, v1);
            count++;
            if (sortMode == SpriteSortMode.Immediate) { DrawRun(0, 1); count = 0; }
        }

        void DrawCore(Texture2D texture, Vector2 position, Rectangle? sourceRectangle, Color color, float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects, float layerDepth)
        {
            if (texture == null) throw new ArgumentNullException(nameof(texture));
            var src = sourceRectangle ?? new Rectangle(0, 0, texture.Width, texture.Height);
            float tw = texture.Width, th = texture.Height;
            float sin = rotation == 0 ? 0 : (float)Math.Sin(rotation), cos = rotation == 0 ? 1 : (float)Math.Cos(rotation);
            Add(texture, position.X, position.Y, src.Width * scale.X, src.Height * scale.Y, origin.X * scale.X, origin.Y * scale.Y, sin, cos,
                src.X / tw, src.Y / th, (src.X + src.Width) / tw, (src.Y + src.Height) / th, color, effects, layerDepth);
        }

        public void Draw(Texture2D texture, Vector2 position, Color color)
            => DrawCore(texture, position, null, color, 0, Vector2.Zero, Vector2.One, SpriteEffects.None, 0);
        public void Draw(Texture2D texture, Vector2 position, Rectangle? sourceRectangle, Color color)
            => DrawCore(texture, position, sourceRectangle, color, 0, Vector2.Zero, Vector2.One, SpriteEffects.None, 0);
        public void Draw(Texture2D texture, Vector2 position, Rectangle? sourceRectangle, Color color, float rotation, Vector2 origin, float scale, SpriteEffects effects, float layerDepth)
            => DrawCore(texture, position, sourceRectangle, color, rotation, origin, new Vector2(scale, scale), effects, layerDepth);
        public void Draw(Texture2D texture, Vector2 position, Rectangle? sourceRectangle, Color color, float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects, float layerDepth)
            => DrawCore(texture, position, sourceRectangle, color, rotation, origin, scale, effects, layerDepth);
        public void Draw(Texture2D texture, Rectangle destinationRectangle, Color color)
            => Draw(texture, destinationRectangle, null, color, 0, Vector2.Zero, SpriteEffects.None, 0);
        public void Draw(Texture2D texture, Rectangle destinationRectangle, Rectangle? sourceRectangle, Color color)
            => Draw(texture, destinationRectangle, sourceRectangle, color, 0, Vector2.Zero, SpriteEffects.None, 0);
        public void Draw(Texture2D texture, Rectangle destinationRectangle, Rectangle? sourceRectangle, Color color, float rotation, Vector2 origin, SpriteEffects effects, float layerDepth)
        {
            if (texture == null) throw new ArgumentNullException(nameof(texture));
            var src = sourceRectangle ?? new Rectangle(0, 0, texture.Width, texture.Height);
            var scale = new Vector2(src.Width == 0 ? 0 : (float)destinationRectangle.Width / src.Width, src.Height == 0 ? 0 : (float)destinationRectangle.Height / src.Height);
            if (src.Width == 0 || src.Height == 0)
            {
                // an empty source: the destination's size straight
                float tw = texture.Width, th = texture.Height;
                float sin = (float)Math.Sin(rotation), cos = (float)Math.Cos(rotation);
                Add(texture, destinationRectangle.X, destinationRectangle.Y, destinationRectangle.Width, destinationRectangle.Height, origin.X, origin.Y, sin, cos,
                    src.X / tw, src.Y / th, (src.X + src.Width) / tw, (src.Y + src.Height) / th, color, effects, layerDepth);
                return;
            }
            DrawCore(texture, new Vector2(destinationRectangle.X, destinationRectangle.Y), src, color, rotation, origin, scale, effects, layerDepth);
        }

        public void DrawString(SpriteFont spriteFont, string text, Vector2 position, Color color)
            => DrawString(spriteFont, new SpriteFont.CharSource(text), position, color, 0, Vector2.Zero, Vector2.One, SpriteEffects.None, 0);
        public void DrawString(SpriteFont spriteFont, StringBuilder text, Vector2 position, Color color)
            => DrawString(spriteFont, new SpriteFont.CharSource(text), position, color, 0, Vector2.Zero, Vector2.One, SpriteEffects.None, 0);
        public void DrawString(SpriteFont spriteFont, string text, Vector2 position, Color color, float rotation, Vector2 origin, float scale, SpriteEffects effects, float layerDepth)
            => DrawString(spriteFont, new SpriteFont.CharSource(text), position, color, rotation, origin, new Vector2(scale, scale), effects, layerDepth);
        public void DrawString(SpriteFont spriteFont, StringBuilder text, Vector2 position, Color color, float rotation, Vector2 origin, float scale, SpriteEffects effects, float layerDepth)
            => DrawString(spriteFont, new SpriteFont.CharSource(text), position, color, rotation, origin, new Vector2(scale, scale), effects, layerDepth);
        public void DrawString(SpriteFont spriteFont, string text, Vector2 position, Color color, float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects, float layerDepth)
            => DrawString(spriteFont, new SpriteFont.CharSource(text), position, color, rotation, origin, scale, effects, layerDepth);
        public void DrawString(SpriteFont spriteFont, StringBuilder text, Vector2 position, Color color, float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects, float layerDepth)
            => DrawString(spriteFont, new SpriteFont.CharSource(text), position, color, rotation, origin, scale, effects, layerDepth);

        void DrawString(SpriteFont font, SpriteFont.CharSource text, Vector2 position, Color color, float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects, float layerDepth)
        {
            if (font == null) throw new ArgumentNullException(nameof(font));
            if (text.IsNull) throw new ArgumentNullException(nameof(text));
            float sin = rotation == 0 ? 0 : (float)Math.Sin(rotation), cos = rotation == 0 ? 1 : (float)Math.Cos(rotation);
            Vector2 size = (effects & (SpriteEffects.FlipHorizontally | SpriteEffects.FlipVertically)) != 0 ? font.Measure(text) : Vector2.Zero;
            var tex = font.Texture;
            float tw = tex.Width, th = tex.Height;
            font.Layout(text, (glyph, at) =>
            {
                float gx = at.X, gy = at.Y;
                if ((effects & SpriteEffects.FlipHorizontally) != 0) gx = size.X - gx - glyph.Width;
                if ((effects & SpriteEffects.FlipVertically) != 0) gy = size.Y - gy - glyph.Height;
                // the glyph's corner relative to the string's origin, scaled and turned
                float lx = (gx - origin.X) * scale.X, ly = (gy - origin.Y) * scale.Y;
                float x = position.X + lx * cos - ly * sin, y = position.Y + lx * sin + ly * cos;
                Add(tex, x, y, glyph.Width * scale.X, glyph.Height * scale.Y, 0, 0, sin, cos,
                    glyph.X / tw, glyph.Y / th, (glyph.X + glyph.Width) / tw, (glyph.Y + glyph.Height) / th, color, effects & ~(SpriteEffects.FlipHorizontally | SpriteEffects.FlipVertically), layerDepth);
                if ((effects & SpriteEffects.FlipHorizontally) != 0 || (effects & SpriteEffects.FlipVertically) != 0)
                {
                    // the glyph itself mirrored as well
                    ref var s = ref sprites[count - 1];
                    if ((effects & SpriteEffects.FlipHorizontally) != 0) { (s.TL.TextureCoordinate, s.TR.TextureCoordinate) = (s.TR.TextureCoordinate, s.TL.TextureCoordinate); (s.BL.TextureCoordinate, s.BR.TextureCoordinate) = (s.BR.TextureCoordinate, s.BL.TextureCoordinate); }
                    if ((effects & SpriteEffects.FlipVertically) != 0) { (s.TL.TextureCoordinate, s.BL.TextureCoordinate) = (s.BL.TextureCoordinate, s.TL.TextureCoordinate); (s.TR.TextureCoordinate, s.BR.TextureCoordinate) = (s.BR.TextureCoordinate, s.TR.TextureCoordinate); }
                }
            });
        }

        protected override void Dispose(bool disposing) { constants.Dispose(); base.Dispose(disposing); }
    }

    public sealed partial class SpriteFont
    {
        internal readonly Texture2D Texture;
        readonly List<Rectangle> glyphs, cropping;
        readonly List<char> characters;
        readonly List<Vector3> kerning;
        readonly Dictionary<char, int> index = new Dictionary<char, int>();

        internal SpriteFont(Texture2D texture, List<Rectangle> glyphs, List<Rectangle> cropping, List<char> characters, int lineSpacing, float spacing, List<Vector3> kerning, char? defaultCharacter)
        {
            Texture = texture; this.glyphs = glyphs; this.cropping = cropping; this.characters = characters; this.kerning = kerning;
            LineSpacing = lineSpacing; Spacing = spacing; DefaultCharacter = defaultCharacter;
            for (int i = 0; i < characters.Count; i++) index[characters[i]] = i;
            Characters = new ReadOnlyCollection<char>(characters);
        }

        public int LineSpacing { get; set; }
        public float Spacing { get; set; }
        public char? DefaultCharacter { get; set; }
        public ReadOnlyCollection<char> Characters { get; }

        internal readonly struct CharSource
        {
            readonly string s; readonly StringBuilder b;
            public CharSource(string s) { this.s = s; b = null; }
            public CharSource(StringBuilder b) { s = null; this.b = b; }
            public bool IsNull => s == null && b == null;
            public int Length => s?.Length ?? b.Length;
            public char this[int i] => s != null ? s[i] : b[i];
        }

        int Index(char c)
        {
            if (index.TryGetValue(c, out int i)) return i;
            if (DefaultCharacter.HasValue && index.TryGetValue(DefaultCharacter.Value, out i)) return i;
            throw new ArgumentException($"The character '{c}' (0x{(int)c:x4}) is not in this SpriteFont.", "text");
        }

        /* each glyph of the text: its part of the font's texture and where it goes */
        internal void Layout(CharSource text, Action<Rectangle, Vector2> glyph)
        {
            var offset = Vector2.Zero;
            bool first = true;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\r') continue;
                if (c == '\n') { offset.X = 0; offset.Y += LineSpacing; first = true; continue; }
                int n = Index(c);
                var k = kerning[n];
                if (first) { offset.X = Math.Max(k.X, 0); first = false; }
                else offset.X += Spacing + k.X;
                var crop = cropping[n];
                glyph?.Invoke(glyphs[n], new Vector2(offset.X + crop.X, offset.Y + crop.Y));
                offset.X += k.Y + k.Z;
            }
        }

        internal Vector2 Measure(CharSource text)
        {
            if (text.Length == 0) return Vector2.Zero;
            float width = 0, x = 0, height = LineSpacing, lineHeight = 0;
            bool first = true;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\r') continue;
                if (c == '\n') { width = Math.Max(width, x); x = 0; height += LineSpacing; first = true; lineHeight = 0; continue; }
                int n = Index(c);
                var k = kerning[n];
                if (first) { x = Math.Max(k.X, 0); first = false; }
                else x += Spacing + k.X;
                x += k.Y + k.Z;
                lineHeight = Math.Max(lineHeight, cropping[n].Height);
            }
            width = Math.Max(width, x);
            return new Vector2(width, height - LineSpacing + Math.Max(LineSpacing, lineHeight));
        }

        public Vector2 MeasureString(string text)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            return Measure(new CharSource(text));
        }
        public Vector2 MeasureString(StringBuilder text)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            return Measure(new CharSource(text));
        }
    }
}
