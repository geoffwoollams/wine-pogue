// Silverlight's collections of dependency objects: children of panels, transforms of a group, gradient stops, rows...
using System;
using System.Collections;
using System.Collections.Generic;

namespace System.Windows
{
    public abstract partial class PresentationFrameworkCollection<T> : DependencyObject, IList<T>, IList
    {
        internal readonly List<T> Items = new List<T>();
        internal PresentationFrameworkCollection() { }

        /* the runtime's own collections hear what is added and taken away (panels give their children a parent) */
        internal virtual void Added(T item) { }
        internal virtual void Removed(T item) { }
        internal virtual void Changed() { }

        public bool IsFixedSize => false;
        public bool IsReadOnly => false;
        public int Count => Items.Count;
        public bool IsSynchronized => false;
        public object SyncRoot => Items;

        public T this[int index]
        {
            get => Items[index];
            set { var old = Items[index]; Check(value); Removed(old); Items[index] = value; Added(value); Changed(); }
        }
        object IList.this[int index] { get => this[index]; set => this[index] = (T)value; }

        void Check(T v) { if (v == null && default(T) == null) throw new ArgumentNullException("value"); }

        public void Add(T value) { Check(value); Items.Add(value); Added(value); Changed(); }
        int IList.Add(object value) { Add((T)value); return Items.Count - 1; }
        public void Clear() { var old = Items.ToArray(); Items.Clear(); foreach (var o in old) Removed(o); Changed(); }
        public bool Contains(T value) => Items.Contains(value);
        bool IList.Contains(object value) => value is T t && Items.Contains(t);
        public int IndexOf(T value) => Items.IndexOf(value);
        int IList.IndexOf(object value) => value is T t ? Items.IndexOf(t) : -1;
        public void Insert(int index, T value) { Check(value); Items.Insert(index, value); Added(value); Changed(); }
        void IList.Insert(int index, object value) => Insert(index, (T)value);
        public bool Remove(T value) { if (!Items.Remove(value)) return false; Removed(value); Changed(); return true; }
        void IList.Remove(object value) { if (value is T t) Remove(t); }
        public void RemoveAt(int index) { var old = Items[index]; Items.RemoveAt(index); Removed(old); Changed(); }
        public void CopyTo(T[] array, int index) => Items.CopyTo(array, index);
        public void CopyTo(Array array, int index) => ((ICollection)Items).CopyTo(array, index);
        public IEnumerator<T> GetEnumerator() => Items.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => Items.GetEnumerator();
    }

    /* a collection the runtime makes for itself (a dictionary's merged dictionaries ...) */
    internal sealed class PlainCollection<T> : PresentationFrameworkCollection<T> { }

    public sealed partial class SetterBaseCollection : PresentationFrameworkCollection<SetterBase>
    {
        public SetterBaseCollection() { }
        public bool IsSealed => false;
    }
}

namespace System.Windows.Media
{
    public sealed partial class TransformCollection : PresentationFrameworkCollection<Transform> { public TransformCollection() { } }
    public sealed partial class GradientStopCollection : PresentationFrameworkCollection<GradientStop> { public GradientStopCollection() { } }
}

namespace System.Windows.Controls
{
    public sealed partial class UIElementCollection : PresentationFrameworkCollection<UIElement>
    {
        readonly UIElement owner;
        internal UIElementCollection(UIElement owner) { this.owner = owner; }
        internal override void Added(UIElement item)
        {
            if (item.VisualParent != null && item.VisualParent != owner)
                throw new InvalidOperationException("Element is already the child of another element.");
            item.SetVisualParent(owner);
        }
        internal override void Removed(UIElement item) { if (item.VisualParent == owner) item.SetVisualParent(null); }
        internal override void Changed() => owner.InvalidateMeasure();
    }

    public sealed partial class RowDefinitionCollection : PresentationFrameworkCollection<RowDefinition>
    {
        internal Grid Owner;
        internal RowDefinitionCollection() { }
        internal override void Changed() => Owner?.InvalidateMeasure();
    }
    public sealed partial class ColumnDefinitionCollection : PresentationFrameworkCollection<ColumnDefinition>
    {
        internal Grid Owner;
        internal ColumnDefinitionCollection() { }
        internal override void Changed() => Owner?.InvalidateMeasure();
    }
}
