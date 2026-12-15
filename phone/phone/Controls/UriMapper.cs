// UriMapper: the app's own short page addresses ("/Item/{id}" -> "/Pages/Item.xaml?id={id}")
using System;
using System.Collections.ObjectModel;
using System.Text.RegularExpressions;

namespace System.Windows.Navigation
{
    public abstract partial class UriMapperBase
    {
        protected UriMapperBase() { }
    }

    [System.Windows.Markup.ContentProperty("UriMappings")]
    public sealed partial class UriMapper : UriMapperBase
    {
        readonly Collection<UriMapping> mappings = new Collection<UriMapping>();
        public Collection<UriMapping> UriMappings => mappings;
        public UriMapper() { }
        public override Uri MapUri(Uri uri)
        {
            if (uri == null) throw new ArgumentNullException(nameof(uri));
            foreach (var m in mappings)
            {
                var mapped = m.MapUri(uri);
                if (mapped != null) return mapped;
            }
            return uri;
        }
    }

    public sealed partial class UriMapping
    {
        public Uri Uri { get; set; }
        public Uri MappedUri { get; set; }
        public UriMapping() { }

        /* Uri "/Item/{id}" matches "/Item/5", and MappedUri's {id} becomes 5; null when it doesn't match */
        public Uri MapUri(Uri uri)
        {
            if (Uri == null || MappedUri == null || uri == null) return null;
            string pattern = Uri.OriginalString, input = uri.OriginalString, query = "";
            int q = input.IndexOf('?');
            if (q >= 0 && pattern.IndexOf('?') < 0) { query = input.Substring(q + 1); input = input.Substring(0, q); }
            var names = new System.Collections.Generic.List<string>();
            var re = "^" + Regex.Replace(Regex.Escape(pattern).Replace(@"\{", "{"), @"\{([^}]*)}", m => { names.Add(m.Groups[1].Value); return "(.*?)"; }) + "$";
            var match = Regex.Match(input, re, RegexOptions.IgnoreCase);
            if (!match.Success) return null;
            string result = MappedUri.OriginalString;
            for (int i = 0; i < names.Count; i++) result = result.Replace("{" + names[i] + "}", match.Groups[i + 1].Value);
            if (query.Length > 0) result += (result.IndexOf('?') >= 0 ? "&" : "?") + query;
            return new Uri(result, UriKind.RelativeOrAbsolute);
        }
    }
}
