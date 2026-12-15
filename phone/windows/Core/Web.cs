// System.Net.HttpUtility and System.Windows.Markup.XmlLanguage of Silverlight for Windows Phone
using System;
using System.Globalization;

namespace System.Net
{
    public static partial class HttpUtility
    {
        public static string HtmlDecode(string html) => html == null ? null : WebUtility.HtmlDecode(html);
        public static string HtmlEncode(string html) => html == null ? null : WebUtility.HtmlEncode(html);
        // Silverlight's UrlEncode is form encoding: spaces become '+'
        public static string UrlEncode(string url) => url == null ? null : WebUtility.UrlEncode(url);
        public static string UrlDecode(string url) => url == null ? null : WebUtility.UrlDecode(url);
    }
}

namespace System.Windows.Markup
{
    public sealed partial class XmlLanguage
    {
        readonly string tag;
        XmlLanguage(string tag) { this.tag = tag; }
        public string IetfLanguageTag => tag;
        public static XmlLanguage GetLanguage(string ietfLanguageTag)
        {
            if (ietfLanguageTag == null) throw new ArgumentNullException(nameof(ietfLanguageTag));
            return new XmlLanguage(ietfLanguageTag.ToLowerInvariant() == "" ? "" : ietfLanguageTag);
        }
        public static bool operator ==(XmlLanguage a, XmlLanguage b) => ReferenceEquals(a, b) || (!(a is null) && !(b is null) && string.Equals(a.tag, b.tag, StringComparison.OrdinalIgnoreCase));
        public static bool operator !=(XmlLanguage a, XmlLanguage b) => !(a == b);
        public override bool Equals(object obj) => obj is XmlLanguage l && this == l;
        public override int GetHashCode() => tag.ToLowerInvariant().GetHashCode();
    }
}
