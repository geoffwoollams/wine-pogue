// XNA's music on the phone: songs from a game's content play through the Windows Runtime's MediaPlayer.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using WinePogue.Phone;

namespace Microsoft.Xna.Framework.Media
{
    public sealed partial class Song : IEquatable<Song>, IDisposable
    {
        internal readonly string Path;
        internal readonly Uri Uri;

        internal Song(string path, string name, TimeSpan duration) { Path = path; Name = name; Duration = duration; }
        Song(string name, Uri uri) { Name = name; Uri = uri; }
        public static Song FromUri(string name, Uri uri)
        {
            if (uri == null) throw new ArgumentNullException(nameof(uri));
            return new Song(name, uri);
        }
        ~Song() { }
        public bool IsDisposed { get; private set; }
        public string Name { get; }
        public Artist Artist => null;
        public Album Album => null;
        public Genre Genre => null;
        public TimeSpan Duration { get; }
        public bool IsRated => false;
        public int Rating => 0;
        public int PlayCount { get; internal set; }
        public int TrackNumber => 0;
        public bool IsProtected => false;
        public void Dispose() { IsDisposed = true; GC.SuppressFinalize(this); }
        public static bool operator ==(Song first, Song second) => ReferenceEquals(first, second) || (first is object && first.Equals(second));
        public static bool operator !=(Song first, Song second) => !(first == second);
        public override bool Equals(object obj) => Equals(obj as Song);
        public bool Equals(Song other) => other is object && other.Path == Path && other.Uri == Uri && other.Name == Name;
        public override string ToString() => Name ?? "";
        public override int GetHashCode() => (Path ?? Uri?.ToString() ?? Name ?? "").GetHashCode();

        internal Uri Source
        {
            get
            {
                if (Uri != null)
                    return Uri.IsAbsoluteUri ? Uri : new Uri(System.IO.Path.Combine(TitleContainer.Root, TitleContainer.Normalize(Uri.OriginalString)));
                var full = System.IO.Path.Combine(TitleContainer.Root, Path);
                if (!File.Exists(full))
                    foreach (var ext in new[] { ".wma", ".mp3", ".m4a", ".wav" })
                        if (File.Exists(full + ext)) { full += ext; break; }
                return new Uri(full);
            }
        }
    }

    public sealed partial class MediaQueue
    {
        internal readonly List<Song> songs = new List<Song>();
        int active = -1;
        internal MediaQueue() { }
        public int Count => songs.Count;
        public int ActiveSongIndex { get => active; set => active = value; }
        public Song ActiveSong => active >= 0 && active < songs.Count ? songs[active] : null;
        public Song this[int index] => songs[index];
    }

    public static partial class MediaPlayer
    {
        static readonly MediaQueue queue = new MediaQueue();
        static Windows.Media.Playback.MediaPlayer player;
        static MediaState state = MediaState.Stopped;
        static float volume = 1f;
        static bool muted, repeating, shuffled, hooked;
        static readonly Queue<Action> events = new Queue<Action>();
        static readonly Random random = new Random();

        public static bool IsShuffled { get => shuffled; set => shuffled = value; }
        public static bool IsRepeating { get => repeating; set => repeating = value; }
        public static MediaQueue Queue => queue;
        public static MediaState State => state;
        public static TimeSpan PlayPosition
        {
            get { try { return player?.PlaybackSession.Position ?? TimeSpan.Zero; } catch { return TimeSpan.Zero; } }
        }
        public static float Volume { get => volume; set { volume = MathHelper.Clamp(value, 0, 1); Apply(); } }
        public static bool IsMuted { get => muted; set { muted = value; Apply(); } }
        public static bool IsVisualizationEnabled { get => false; set { } }
        /* no other music plays on this "phone": the game always has control */
        public static bool GameHasControl => true;
        public static event EventHandler<EventArgs> ActiveSongChanged;
        public static event EventHandler<EventArgs> MediaStateChanged;

        static void Apply() { try { if (player != null) { player.Volume = muted ? 0 : volume; player.IsMuted = muted; } } catch { } }

        static Windows.Media.Playback.MediaPlayer Player
        {
            get
            {
                if (player != null) return player;
                player = new Windows.Media.Playback.MediaPlayer { AutoPlay = false };
                player.MediaEnded += (s, e) => { lock (events) events.Enqueue(SongEnded); };
                player.MediaFailed += (s, e) => { Log.Write($"music: {e.Error} {e.ErrorMessage}"); lock (events) events.Enqueue(SongEnded); };
                Apply();
                if (!hooked) { hooked = true; FrameworkDispatcher.Updating += Update; }
                return player;
            }
        }

        static void Update()
        {
            while (true)
            {
                Action a;
                lock (events) { if (events.Count == 0) return; a = events.Dequeue(); }
                a();
            }
        }

        static void SetState(MediaState s)
        {
            if (state == s) return;
            state = s;
            MediaStateChanged?.Invoke(null, EventArgs.Empty);
        }

        static void SongEnded()
        {
            if (state != MediaState.Playing) return;
            if (queue.Count == 1 && repeating) { Start(queue.ActiveSong); return; }
            int next = NextIndex(1);
            if (next < 0) { SetState(MediaState.Stopped); return; }
            PlayIndex(next);
        }
        static int NextIndex(int step)
        {
            if (queue.Count == 0) return -1;
            if (shuffled) return random.Next(queue.Count);
            int i = queue.ActiveSongIndex + step;
            if (i >= queue.Count) return repeating ? 0 : -1;
            if (i < 0) return repeating ? queue.Count - 1 : 0;
            return i;
        }

        static void Start(Song song)
        {
            try
            {
                var p = Player;
                p.Source = Windows.Media.Core.MediaSource.CreateFromUri(song.Source);
                p.IsLoopingEnabled = repeating && queue.Count == 1;
                p.Play();
                song.PlayCount++;
            }
            catch (Exception e) { Log.Write($"music: {song.Name}: {e.Message}"); }
        }
        static void PlayIndex(int i)
        {
            queue.ActiveSongIndex = i;
            Start(queue.ActiveSong);
            ActiveSongChanged?.Invoke(null, EventArgs.Empty);
            SetState(MediaState.Playing);
        }

        public static void Play(Song song)
        {
            if (song == null) throw new ArgumentNullException(nameof(song));
            queue.songs.Clear();
            queue.songs.Add(song);
            PlayIndex(0);
        }
        public static void Play(SongCollection songs) => Play(songs, 0);
        public static void Play(SongCollection songs, int index)
        {
            if (songs == null) throw new ArgumentNullException(nameof(songs));
            queue.songs.Clear();
            foreach (var s in songs) queue.songs.Add(s);
            if (queue.Count == 0) return;
            PlayIndex(Math.Clamp(index, 0, queue.Count - 1));
        }
        public static void Pause()
        {
            if (state != MediaState.Playing) return;
            try { player?.Pause(); } catch { }
            SetState(MediaState.Paused);
        }
        public static void Resume()
        {
            if (state != MediaState.Paused) return;
            try { player?.Play(); } catch { }
            SetState(MediaState.Playing);
        }
        public static void Stop()
        {
            try { if (player != null) { player.Pause(); player.Source = null; } } catch { }
            SetState(MediaState.Stopped);
        }
        public static void MoveNext() { int i = NextIndex(1); if (i >= 0) PlayIndex(i); else Stop(); }
        public static void MovePrevious() { int i = NextIndex(-1); if (i >= 0) PlayIndex(i); }
        public static void GetVisualizationData(VisualizationData visualizationData) { }
    }

    public partial class VisualizationData
    {
        public VisualizationData() { }
        public ReadOnlyCollection<float> Frequencies { get; } = new ReadOnlyCollection<float>(new float[256]);
        public ReadOnlyCollection<float> Samples { get; } = new ReadOnlyCollection<float>(new float[256]);
    }

    public sealed partial class MediaLibrary : IDisposable
    {
        public MediaLibrary() { }
        public MediaLibrary(MediaSource mediaSource) { }
        ~MediaLibrary() { }
        public MediaSource MediaSource => null;
        public bool IsDisposed { get; private set; }
        public SongCollection Songs => new SongCollection(new List<Song>());
        public ArtistCollection Artists => new ArtistCollection(new List<Artist>());
        public AlbumCollection Albums => new AlbumCollection(new List<Album>());
        public PlaylistCollection Playlists => new PlaylistCollection(new List<Playlist>());
        public GenreCollection Genres => new GenreCollection(new List<Genre>());
        public PictureCollection Pictures => new PictureCollection(new List<Picture>());
        public PictureAlbum RootPictureAlbum => null;
        public PictureCollection SavedPictures => new PictureCollection(new List<Picture>());
        public void Dispose() { IsDisposed = true; GC.SuppressFinalize(this); }
        public Picture SavePictureToCameraRoll(string name, byte[] imageBuffer) => Save(name, new MemoryStream(imageBuffer));
        public Picture SavePictureToCameraRoll(string name, Stream source) => Save(name, source);
        public Picture SavePicture(string name, byte[] imageBuffer) => Save(name, new MemoryStream(imageBuffer));
        public Picture SavePicture(string name, Stream source) => Save(name, source);
        public Picture GetPictureFromToken(string token) => null;
        /* a game's screenshot goes into the player's Pictures folder */
        Picture Save(string name, Stream source)
        {
            try
            {
                var dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Windows Phone");
                Directory.CreateDirectory(dir);
                var file = System.IO.Path.Combine(dir, string.Join("_", (name ?? "picture").Split(System.IO.Path.GetInvalidFileNameChars())));
                if (!System.IO.Path.HasExtension(file)) file += ".jpg";
                using var f = File.Create(file);
                source.CopyTo(f);
                Log.Write("picture saved: " + file);
            }
            catch (Exception e) { Log.Write("SavePicture: " + e.Message); }
            return null;
        }
    }

    /* videos in phone content (no XNA type of the phone plays them) */
    internal sealed class Video
    {
        public Video(string path, TimeSpan duration, int width, int height, float fps, VideoSoundtrackType soundtrack)
        { Path = path; Duration = duration; Width = width; Height = height; FramesPerSecond = fps; Soundtrack = soundtrack; }
        public string Path { get; }
        public TimeSpan Duration { get; }
        public int Width { get; }
        public int Height { get; }
        public float FramesPerSecond { get; }
        public VideoSoundtrackType Soundtrack { get; }
    }
    internal enum VideoSoundtrackType { Music, Dialog, MusicAndDialog }
}
