using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Microsoft.Xna.Framework.Graphics
{
    public sealed partial class Model
    {
        internal Model(List<ModelBone> bones, List<ModelMesh> meshes, ModelBone root)
        {
            Bones = new ModelBoneCollection(bones);
            Meshes = new ModelMeshCollection(meshes);
            Root = root;
        }
        public ModelBone Root { get; }
        public ModelBoneCollection Bones { get; }
        public object Tag { get; set; }
        public ModelMeshCollection Meshes { get; }

        public void CopyBoneTransformsTo(Matrix[] destinationBoneTransforms)
        {
            if (destinationBoneTransforms == null) throw new ArgumentNullException(nameof(destinationBoneTransforms));
            if (destinationBoneTransforms.Length < Bones.Count) throw new ArgumentOutOfRangeException(nameof(destinationBoneTransforms));
            for (int i = 0; i < Bones.Count; i++) destinationBoneTransforms[i] = Bones[i].Transform;
        }
        public void CopyAbsoluteBoneTransformsTo(Matrix[] destinationBoneTransforms)
        {
            if (destinationBoneTransforms == null) throw new ArgumentNullException(nameof(destinationBoneTransforms));
            if (destinationBoneTransforms.Length < Bones.Count) throw new ArgumentOutOfRangeException(nameof(destinationBoneTransforms));
            // bones come parents first
            for (int i = 0; i < Bones.Count; i++)
            {
                var b = Bones[i];
                destinationBoneTransforms[i] = b.Parent == null ? b.Transform : b.Transform * destinationBoneTransforms[b.Parent.Index];
            }
        }
        public void CopyBoneTransformsFrom(Matrix[] sourceBoneTransforms)
        {
            if (sourceBoneTransforms == null) throw new ArgumentNullException(nameof(sourceBoneTransforms));
            if (sourceBoneTransforms.Length < Bones.Count) throw new ArgumentOutOfRangeException(nameof(sourceBoneTransforms));
            for (int i = 0; i < Bones.Count; i++) Bones[i].Transform = sourceBoneTransforms[i];
        }
        public void Draw(Matrix world, Matrix view, Matrix projection)
        {
            var transforms = new Matrix[Bones.Count];
            CopyAbsoluteBoneTransformsTo(transforms);
            foreach (var mesh in Meshes)
            {
                foreach (var effect in mesh.Effects)
                {
                    if (effect is IEffectMatrices m)
                    {
                        m.World = transforms[mesh.ParentBone.Index] * world;
                        m.View = view;
                        m.Projection = projection;
                    }
                }
                mesh.Draw();
            }
        }
    }

    public sealed partial class ModelBone
    {
        internal readonly List<ModelBone> children = new List<ModelBone>();
        internal ModelBone(string name, int index, Matrix transform)
        {
            Name = name; Index = index; Transform = transform;
            Children = new ModelBoneCollection(children);
        }
        public string Name { get; }
        public int Index { get; }
        public Matrix Transform { get; set; }
        public ModelBone Parent { get; internal set; }
        public ModelBoneCollection Children { get; }
    }

    public sealed partial class ModelMesh
    {
        internal readonly List<Effect> effects = new List<Effect>();
        internal ModelMesh(string name, ModelBone parentBone, BoundingSphere boundingSphere, object tag, List<ModelMeshPart> parts)
        {
            Name = name; ParentBone = parentBone; BoundingSphere = boundingSphere; Tag = tag;
            MeshParts = new ModelMeshPartCollection(parts);
            Effects = new ModelEffectCollection(effects);
            foreach (var p in parts) p.Mesh = this;
        }
        public string Name { get; }
        public ModelBone ParentBone { get; }
        public BoundingSphere BoundingSphere { get; }
        public object Tag { get; set; }
        public ModelMeshPartCollection MeshParts { get; }
        public ModelEffectCollection Effects { get; }
        internal void EffectChanged(Effect oldEffect, Effect newEffect)
        {
            if (oldEffect != null)
            {
                bool still = false;
                foreach (var p in MeshParts) if (p.Effect == oldEffect) still = true;
                if (!still) effects.Remove(oldEffect);
            }
            if (newEffect != null && !effects.Contains(newEffect)) effects.Add(newEffect);
        }
        public void Draw()
        {
            foreach (var part in MeshParts)
            {
                if (part.PrimitiveCount == 0 || part.Effect == null) continue;
                var device = part.VertexBuffer.GraphicsDevice;
                device.SetVertexBuffer(part.VertexBuffer, part.VertexOffset);
                device.Indices = part.IndexBuffer;
                foreach (var pass in part.Effect.CurrentTechnique.Passes)
                {
                    pass.Apply();
                    device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, part.NumVertices, part.StartIndex, part.PrimitiveCount);
                }
            }
        }
    }

    public sealed partial class ModelMeshPart
    {
        Effect effect;
        internal ModelMesh Mesh;
        internal ModelMeshPart() { }
        public int StartIndex { get; internal set; }
        public int PrimitiveCount { get; internal set; }
        public int VertexOffset { get; internal set; }
        public int NumVertices { get; internal set; }
        public IndexBuffer IndexBuffer { get; internal set; }
        public VertexBuffer VertexBuffer { get; internal set; }
        public Effect Effect
        {
            get => effect;
            set
            {
                if (value == effect) return;
                var old = effect;
                effect = value;
                Mesh?.EffectChanged(old, value);
            }
        }
        public object Tag { get; set; }
    }

    public sealed partial class ModelBoneCollection : ReadOnlyCollection<ModelBone>
    {
        internal ModelBoneCollection(IList<ModelBone> list) : base(list) { }
        public ModelBone this[string boneName] => TryGetValue(boneName, out var b) ? b : throw new KeyNotFoundException(boneName);
        public bool TryGetValue(string boneName, out ModelBone value)
        {
            foreach (var b in Items) if (b.Name == boneName) { value = b; return true; }
            value = null;
            return false;
        }
        public new Enumerator GetEnumerator() => new Enumerator(this);
        public partial struct Enumerator : IEnumerator<ModelBone>
        {
            readonly ModelBoneCollection c; int i;
            internal Enumerator(ModelBoneCollection c) { this.c = c; i = -1; }
            public ModelBone Current => c[i];
            object IEnumerator.Current => Current;
            public bool MoveNext() => ++i < c.Count;
            void IEnumerator.Reset() { i = -1; }
            public void Dispose() { }
        }
    }

    public sealed partial class ModelMeshCollection : ReadOnlyCollection<ModelMesh>
    {
        internal ModelMeshCollection(IList<ModelMesh> list) : base(list) { }
        public ModelMesh this[string meshName] => TryGetValue(meshName, out var m) ? m : throw new KeyNotFoundException(meshName);
        public bool TryGetValue(string meshName, out ModelMesh value)
        {
            foreach (var m in Items) if (m.Name == meshName) { value = m; return true; }
            value = null;
            return false;
        }
        public new Enumerator GetEnumerator() => new Enumerator(this);
        public partial struct Enumerator : IEnumerator<ModelMesh>
        {
            readonly ModelMeshCollection c; int i;
            internal Enumerator(ModelMeshCollection c) { this.c = c; i = -1; }
            public ModelMesh Current => c[i];
            object IEnumerator.Current => Current;
            public bool MoveNext() => ++i < c.Count;
            void IEnumerator.Reset() { i = -1; }
            public void Dispose() { }
        }
    }

    public sealed partial class ModelMeshPartCollection : ReadOnlyCollection<ModelMeshPart>
    {
        internal ModelMeshPartCollection(IList<ModelMeshPart> list) : base(list) { }
        public new Enumerator GetEnumerator() => new Enumerator(this);
        public partial struct Enumerator : IEnumerator<ModelMeshPart>
        {
            readonly ModelMeshPartCollection c; int i;
            internal Enumerator(ModelMeshPartCollection c) { this.c = c; i = -1; }
            public ModelMeshPart Current => c[i];
            object IEnumerator.Current => Current;
            public bool MoveNext() => ++i < c.Count;
            void IEnumerator.Reset() { i = -1; }
            public void Dispose() { }
        }
    }

    public sealed partial class ModelEffectCollection : ReadOnlyCollection<Effect>
    {
        internal ModelEffectCollection(IList<Effect> list) : base(list) { }
        public new Enumerator GetEnumerator() => new Enumerator(this);
        public partial struct Enumerator : IEnumerator<Effect>
        {
            readonly ModelEffectCollection c; int i;
            internal Enumerator(ModelEffectCollection c) { this.c = c; i = -1; }
            public Effect Current => c[i];
            object IEnumerator.Current => Current;
            public bool MoveNext() => ++i < c.Count;
            void IEnumerator.Reset() { i = -1; }
            public void Dispose() { }
        }
    }
}
