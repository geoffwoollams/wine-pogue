// the media library's collections (an empty library: the phone's music and pictures are not shared with games)
using System;
using System.Collections.Generic;

namespace Microsoft.Xna.Framework.Media
{
    public sealed partial class AlbumCollection : IEnumerable<Album>, IDisposable
    {
        readonly List<Album> items;
        internal AlbumCollection(List<Album> items) { this.items = items ?? new List<Album>(); }
        public bool IsDisposed { get; private set; }
        public Album this[int index] => items[index];
        public int Count => items.Count;
        public void Dispose() { IsDisposed = true; }
        public IEnumerator<Album> GetEnumerator() => items.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => items.GetEnumerator();
    }

    public sealed partial class ArtistCollection : IEnumerable<Artist>, IDisposable
    {
        readonly List<Artist> items;
        internal ArtistCollection(List<Artist> items) { this.items = items ?? new List<Artist>(); }
        public bool IsDisposed { get; private set; }
        public Artist this[int index] => items[index];
        public int Count => items.Count;
        public void Dispose() { IsDisposed = true; }
        public IEnumerator<Artist> GetEnumerator() => items.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => items.GetEnumerator();
    }

    public sealed partial class GenreCollection : IEnumerable<Genre>, IDisposable
    {
        readonly List<Genre> items;
        internal GenreCollection(List<Genre> items) { this.items = items ?? new List<Genre>(); }
        public bool IsDisposed { get; private set; }
        public Genre this[int index] => items[index];
        public int Count => items.Count;
        public void Dispose() { IsDisposed = true; }
        public IEnumerator<Genre> GetEnumerator() => items.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => items.GetEnumerator();
    }

    public sealed partial class PlaylistCollection : IEnumerable<Playlist>, IDisposable
    {
        readonly List<Playlist> items;
        internal PlaylistCollection(List<Playlist> items) { this.items = items ?? new List<Playlist>(); }
        public bool IsDisposed { get; private set; }
        public Playlist this[int index] => items[index];
        public int Count => items.Count;
        public void Dispose() { IsDisposed = true; }
        public IEnumerator<Playlist> GetEnumerator() => items.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => items.GetEnumerator();
    }

    public sealed partial class PictureCollection : IEnumerable<Picture>, IDisposable
    {
        readonly List<Picture> items;
        internal PictureCollection(List<Picture> items) { this.items = items ?? new List<Picture>(); }
        public bool IsDisposed { get; private set; }
        public Picture this[int index] => items[index];
        public int Count => items.Count;
        public void Dispose() { IsDisposed = true; }
        public IEnumerator<Picture> GetEnumerator() => items.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => items.GetEnumerator();
    }

    public sealed partial class PictureAlbumCollection : IEnumerable<PictureAlbum>, IDisposable
    {
        readonly List<PictureAlbum> items;
        internal PictureAlbumCollection(List<PictureAlbum> items) { this.items = items ?? new List<PictureAlbum>(); }
        public bool IsDisposed { get; private set; }
        public PictureAlbum this[int index] => items[index];
        public int Count => items.Count;
        public void Dispose() { IsDisposed = true; }
        public IEnumerator<PictureAlbum> GetEnumerator() => items.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => items.GetEnumerator();
    }

    public sealed partial class SongCollection : IEnumerable<Song>, IDisposable
    {
        readonly List<Song> items;
        internal SongCollection(List<Song> items) { this.items = items ?? new List<Song>(); }
        public bool IsDisposed { get; private set; }
        public Song this[int index] => items[index];
        public int Count => items.Count;
        public void Dispose() { IsDisposed = true; }
        public IEnumerator<Song> GetEnumerator() => items.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => items.GetEnumerator();
    }
}

namespace Microsoft.Xna.Framework.Media
{
    // the phone's own music library: the one source there is
    public sealed partial class MediaSource
    {
        static System.Collections.Generic.IList<MediaSource> all;
        internal MediaSource(string name, MediaSourceType type) { Name = name; MediaSourceType = type; }
        public MediaSourceType MediaSourceType { get; }
        public string Name { get; }
        public override string ToString() => Name;
        public static System.Collections.Generic.IList<MediaSource> GetAvailableMediaSources() =>
            all ?? (all = new System.Collections.ObjectModel.ReadOnlyCollection<MediaSource>(new[] { new MediaSource(System.Environment.MachineName, MediaSourceType.LocalDevice) }));
    }
}
