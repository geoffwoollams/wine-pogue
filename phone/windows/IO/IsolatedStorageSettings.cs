// An app's settings, kept in its isolated storage as the phone keeps them: a file "__ApplicationSettings" with the
// value types' names on its first line and the dictionary as DataContract XML after it.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using WinePogue.Phone;

namespace System.IO.IsolatedStorage
{
    public sealed partial class IsolatedStorageSettings : IDictionary<string, object>, IDictionary
    {
        const string FileName = "__ApplicationSettings";
        static IsolatedStorageSettings application, site;
        readonly Dictionary<string, object> values = new Dictionary<string, object>();

        IsolatedStorageSettings() { Load(); }
        public static IsolatedStorageSettings ApplicationSettings => application ??= new IsolatedStorageSettings();
        public static IsolatedStorageSettings SiteSettings => site ??= ApplicationSettings;

        static IsolatedStorageFile Store => IsolatedStorageFile.GetUserStoreForApplication();

        void Load()
        {
            try
            {
                using var store = Store;
                if (!store.FileExists(FileName)) return;
                using var s = store.OpenFile(FileName, FileMode.Open, FileAccess.Read);
                using var r = new StreamReader(s);
                var types = new List<Type>();
                string first = r.ReadLine() ?? "";
                foreach (var name in first.Split('\0'))
                {
                    if (name.Length == 0) continue;
                    var t = FindType(name);
                    if (t != null) types.Add(t);
                }
                var xml = r.ReadToEnd();
                var ser = new DataContractSerializer(typeof(Dictionary<string, object>), types);
                using var x = System.Xml.XmlReader.Create(new StringReader(xml));
                if (ser.ReadObject(x) is Dictionary<string, object> d)
                    foreach (var kv in d) values[kv.Key] = kv.Value;
            }
            catch (Exception e) { Log.Write("IsolatedStorageSettings: could not read the settings: " + e.Message); }
        }

        static Type FindType(string name)
        {
            var t = Type.GetType(name, false);
            if (t != null) return t;
            var simple = name.Split(',')[0].Trim();
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                if ((t = a.GetType(simple)) != null) return t;
            return null;
        }

        public void Save()
        {
            try
            {
                var types = new HashSet<Type>();
                foreach (var v in values.Values) if (v != null) types.Add(v.GetType());
                var ser = new DataContractSerializer(typeof(Dictionary<string, object>), types);
                var sw = new StringWriter();
                using (var x = System.Xml.XmlWriter.Create(sw)) ser.WriteObject(x, values);
                using var store = Store;
                using var s = store.OpenFile(FileName, FileMode.Create, FileAccess.Write);
                using var w = new StreamWriter(s);
                foreach (var t in types) { w.Write(t.AssemblyQualifiedName); w.Write('\0'); }
                w.Write('\n');
                w.Write(sw.ToString());
            }
            catch (Exception e) { Log.Write("IsolatedStorageSettings.Save: " + e); throw new IsolatedStorageException("The settings could not be saved.", e); }
        }

        public int Count => values.Count;
        public ICollection Keys => values.Keys;
        public ICollection Values => values.Values;
        public object this[string key]
        {
            get => values.TryGetValue(key ?? throw new ArgumentNullException(nameof(key)), out var v) ? v : throw new KeyNotFoundException(key);
            set => values[key ?? throw new ArgumentNullException(nameof(key))] = value;
        }
        public void Add(string key, object value) { if (key == null) throw new ArgumentNullException(nameof(key)); values.Add(key, value); }
        public void Clear() => values.Clear();
        public bool Contains(string key) => values.ContainsKey(key ?? throw new ArgumentNullException(nameof(key)));
        public bool Remove(string key) => values.Remove(key ?? throw new ArgumentNullException(nameof(key)));
        public bool TryGetValue<T>(string key, out T value)
        {
            if (values.TryGetValue(key ?? throw new ArgumentNullException(nameof(key)), out var v) && (v is T || v == null))
            {
                value = (T)v;
                return true;
            }
            value = default;
            return false;
        }

        // the dictionary interfaces
        ICollection<string> IDictionary<string, object>.Keys => values.Keys;
        ICollection<object> IDictionary<string, object>.Values => values.Values;
        bool IDictionary<string, object>.ContainsKey(string key) => Contains(key);
        bool IDictionary<string, object>.TryGetValue(string key, out object value) => values.TryGetValue(key, out value);
        void ICollection<KeyValuePair<string, object>>.Add(KeyValuePair<string, object> item) => Add(item.Key, item.Value);
        bool ICollection<KeyValuePair<string, object>>.Contains(KeyValuePair<string, object> item) => ((ICollection<KeyValuePair<string, object>>)values).Contains(item);
        void ICollection<KeyValuePair<string, object>>.CopyTo(KeyValuePair<string, object>[] array, int arrayIndex) => ((ICollection<KeyValuePair<string, object>>)values).CopyTo(array, arrayIndex);
        bool ICollection<KeyValuePair<string, object>>.Remove(KeyValuePair<string, object> item) => ((ICollection<KeyValuePair<string, object>>)values).Remove(item);
        bool ICollection<KeyValuePair<string, object>>.IsReadOnly => false;
        IEnumerator<KeyValuePair<string, object>> IEnumerable<KeyValuePair<string, object>>.GetEnumerator() => values.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => values.GetEnumerator();
        void IDictionary.Add(object key, object value) => Add((string)key, value);
        bool IDictionary.Contains(object key) => key is string s && Contains(s);
        IDictionaryEnumerator IDictionary.GetEnumerator() => ((IDictionary)values).GetEnumerator();
        void IDictionary.Remove(object key) { if (key is string s) Remove(s); }
        object IDictionary.this[object key] { get => this[(string)key]; set => this[(string)key] = value; }
        bool IDictionary.IsFixedSize => false;
        bool IDictionary.IsReadOnly => false;
        void ICollection.CopyTo(Array array, int index) => ((ICollection)values).CopyTo(array, index);
        bool ICollection.IsSynchronized => false;
        object ICollection.SyncRoot => this;
    }
}
