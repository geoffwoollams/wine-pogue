// Xbox LIVE on the phone (Microsoft.Xna.Framework.GamerServices), offline: the player is signed in to Xbox LIVE as the
// same offline gamer wine-pogue's Store games see (WINE_UWP_GAMERTAG, else the first name of the account), achievements
// and leaderboards are kept on this computer, the game runs as the full version, and nothing talks to Microsoft's
// servers. The Guide's message boxes are Windows' MessageDialog, its keyboard input a small dialog of its own.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading;
using WinePogue.Phone;

namespace Microsoft.Xna.Framework.GamerServices
{
    public partial class GamerServicesComponent : GameComponent
    {
        public GamerServicesComponent(Game game) : base(game) { }
        public override void Initialize() { GamerServicesDispatcher.Initialize(Game?.Services); base.Initialize(); }
        public override void Update(GameTime gameTime) { GamerServicesDispatcher.Update(); base.Update(gameTime); }
    }

    public static partial class GamerServicesDispatcher
    {
        static bool initialized;
        public static IntPtr WindowHandle { get; set; }
        public static bool IsInitialized => initialized;
        public static event EventHandler<EventArgs> InstallingTitleUpdate { add { } remove { } }
        public static void Initialize(IServiceProvider serviceProvider) { initialized = true; Live.Start(); }
        public static void Update() { if (!initialized) Initialize(null); Live.Pump(); }
    }

    public abstract partial class Gamer
    {
        internal string tag = "";
        internal Gamer() { }
        public string Gamertag { get { Deep.Check(); return tag; } }
        public string DisplayName => tag;
        public object Tag { get; set; }
        public bool IsDisposed => false;
        public static SignedInGamerCollection SignedInGamers { get { Live.Start(); return Live.Gamers; } }
        public LeaderboardWriter LeaderboardWriter => this is SignedInGamer ? Live.Writer : null;
        public override string ToString() => tag;

        // any other gamer: a player with that gamertag and an empty profile
        public static Gamer GetFromGamertag(string gamertag) => new FriendGamer { tag = gamertag ?? "" };
        public static IAsyncResult BeginGetFromGamertag(string gamertag, AsyncCallback callback, object asyncState) =>
            LiveResult.Start(() => GetFromGamertag(gamertag), callback, asyncState);
        public static Gamer EndGetFromGamertag(IAsyncResult result) => (Gamer)LiveResult.End(result);
        // a token for a partner's web service: there is none offline
        public static string GetPartnerToken(string audienceUri) => throw new NetworkNotAvailableException();
        public static IAsyncResult BeginGetPartnerToken(string audienceUri, AsyncCallback callback, object asyncState) =>
            LiveResult.Start(() => GetPartnerToken(audienceUri), callback, asyncState);
        public static string EndGetPartnerToken(IAsyncResult result) => (string)LiveResult.End(result);

        public GamerProfile GetProfile() => new GamerProfile(this);
        public IAsyncResult BeginGetProfile(AsyncCallback callback, object asyncState) => LiveResult.Start(GetProfile, callback, asyncState);
        public GamerProfile EndGetProfile(IAsyncResult result) => (GamerProfile)LiveResult.End(result);
    }

    public sealed partial class SignedInGamer : Gamer
    {
        static EventHandler<SignedInEventArgs> signedIn;
        internal SignedInGamer() { }
        public PlayerIndex PlayerIndex => PlayerIndex.One;
        public bool IsSignedInToLive => true;
        public bool IsGuest => false;
        public GameDefaults GameDefaults { get; } = new GameDefaults();
        public GamerPrivileges Privileges { get; } = new GamerPrivileges();
        public int PartySize => 1;
        public GamerPresence Presence { get; } = new GamerPresence();
        // the phone's player is signed in from the start: a handler added is told so at the next GamerServicesDispatcher.Update
        public static event EventHandler<SignedInEventArgs> SignedIn
        {
            add { signedIn += value; if (value != null) Live.TellSignedIn(value); }
            remove { signedIn -= value; }
        }
        public static event EventHandler<SignedOutEventArgs> SignedOut { add { } remove { } }
        public bool IsFriend(Gamer gamer) => false;
        public FriendCollection GetFriends() => new FriendCollection(new List<FriendGamer>());
        public bool IsHeadset(Audio.Microphone microphone) => false;

        public void AwardAchievement(string achievementKey) => Live.Award(achievementKey);
        public IAsyncResult BeginAwardAchievement(string achievementKey, AsyncCallback callback, object state) =>
            LiveResult.Start(() => { Live.Award(achievementKey); return null; }, callback, state);
        public void EndAwardAchievement(IAsyncResult result) => LiveResult.End(result);
        public AchievementCollection GetAchievements() => Live.Achievements();
        public IAsyncResult BeginGetAchievements(AsyncCallback callback, object asyncState) => LiveResult.Start(GetAchievements, callback, asyncState);
        public AchievementCollection EndGetAchievements(IAsyncResult result) => (AchievementCollection)LiveResult.End(result);
    }

    public sealed partial class FriendGamer : Gamer
    {
        internal FriendGamer() { }
        public string Presence => "";
        public bool IsOnline => false;
        public bool IsPlaying => false;
        public bool IsJoinable => false;
        public bool IsAway => false;
        public bool IsBusy => false;
        public bool HasVoice => false;
        public bool FriendRequestReceivedFrom => false;
        public bool FriendRequestSentTo => false;
        public bool InviteReceivedFrom => false;
        public bool InviteSentTo => false;
        public bool InviteAccepted => false;
        public bool InviteRejected => false;
    }

    public partial class GamerCollection<T> where T : Gamer
    {
        internal GamerCollection(IList<T> list) : base(list) { }
        public GamerCollectionEnumerator GetEnumerator() => new GamerCollectionEnumerator(Items);
        IEnumerator<Gamer> IEnumerable<Gamer>.GetEnumerator() { foreach (var g in Items) yield return g; }

        public partial struct GamerCollectionEnumerator : IEnumerator<T>
        {
            readonly IList<T> list; int i;
            internal GamerCollectionEnumerator(IList<T> list) { this.list = list; i = -1; }
            public T Current => list[i];
            object IEnumerator.Current => list[i];
            public void Dispose() { }
            public bool MoveNext() => ++i < list.Count;
            void IEnumerator.Reset() => i = -1;
        }
    }

    public sealed partial class SignedInGamerCollection : GamerCollection<SignedInGamer>
    {
        internal SignedInGamerCollection(IList<SignedInGamer> list) : base(list) { }
        public SignedInGamer this[PlayerIndex index] => index == PlayerIndex.One && Count > 0 ? Items[0] : null;   /* not this[0]: 0 is a PlayerIndex too */
    }

    public sealed partial class FriendCollection : GamerCollection<FriendGamer>, IDisposable
    {
        internal FriendCollection(IList<FriendGamer> list) : base(list) { }
        public bool IsDisposed { get; private set; }
        public void Dispose() => IsDisposed = true;
    }

    public partial class SignedInEventArgs : EventArgs
    {
        public SignedInEventArgs(SignedInGamer gamer) { Gamer = gamer; }
        public SignedInGamer Gamer { get; }
    }

    public partial class SignedOutEventArgs : EventArgs
    {
        public SignedOutEventArgs(SignedInGamer gamer) { Gamer = gamer; }
        public SignedInGamer Gamer { get; }
    }

    public sealed partial class GameDefaults
    {
        internal GameDefaults() { }
        public GameDifficulty GameDifficulty => GameDifficulty.Normal;
        public ControllerSensitivity ControllerSensitivity => ControllerSensitivity.Medium;
        public Color? PrimaryColor => null;
        public Color? SecondaryColor => null;
        public bool AutoAim => false;
        public bool AutoCenter => false;
        public bool MoveWithRightThumbStick => false;
        public bool InvertYAxis => false;
        public bool ManualTransmission => false;
        public RacingCameraAngle RacingCameraAngle => RacingCameraAngle.Back;
        public bool AccelerateWithButtons => false;
        public bool BrakeWithButtons => false;
    }

    public sealed partial class GamerPrivileges
    {
        internal GamerPrivileges() { }
        public bool AllowOnlineSessions => true;
        public GamerPrivilegeSetting AllowCommunication => GamerPrivilegeSetting.Everyone;
        public GamerPrivilegeSetting AllowProfileViewing => GamerPrivilegeSetting.Everyone;
        public GamerPrivilegeSetting AllowUserCreatedContent => GamerPrivilegeSetting.Everyone;
        public bool AllowTradeContent => true;
        public bool AllowPurchaseContent => true;
        public bool AllowPremiumContent => true;
    }

    public sealed partial class GamerPresence
    {
        internal GamerPresence() { }
        public GamerPresenceMode PresenceMode { get; set; }
        public int PresenceValue { get; set; }
    }

    public sealed partial class GamerProfile : IDisposable
    {
        readonly Gamer gamer;
        internal GamerProfile(Gamer gamer) { this.gamer = gamer; }
        public bool IsDisposed { get; private set; }
        public string Motto => "";
        public float Reputation => 5f;
        public GamerZone GamerZone => GamerZone.Recreation;
        public System.Globalization.RegionInfo Region
        {
            get { try { return System.Globalization.RegionInfo.CurrentRegion; } catch { return new System.Globalization.RegionInfo("US"); } }
        }
        public int GamerScore => gamer is SignedInGamer ? Live.EarnedScore() : 0;
        public int TitlesPlayed => 1;
        public int TotalAchievements => gamer is SignedInGamer ? Live.EarnedCount() : 0;
        public void Dispose() => IsDisposed = true;
        public Stream GetGamerPicture() => new MemoryStream(Pictures.Gamer(gamer.Gamertag), false);
    }

    public sealed partial class Achievement
    {
        internal string key, name, description, howToEarn;
        internal int score;
        internal DateTime earned;
        public Achievement() { }
        public string Key => key;
        public string Name => name;
        public string Description => description;
        public string HowToEarn => howToEarn;
        public int GamerScore => score;
        public bool IsEarned => earned != default;
        public bool EarnedOnline => IsEarned;
        public bool DisplayBeforeEarned => true;
        public DateTime EarnedDateTime => earned;
        public Stream GetPicture() => new MemoryStream(Pictures.Achievement(key, IsEarned), false);
    }

    public sealed partial class AchievementCollection : IList<Achievement>, IDisposable
    {
        readonly List<Achievement> list;
        internal AchievementCollection(List<Achievement> list) { this.list = list; }
        public bool IsDisposed { get; private set; }
        public Achievement this[int index] { get { Deep.Check(); return list[index]; } }
        // a key the title doesn't list is an achievement not earned yet, as the game will award it
        public Achievement this[string achievementKey] => list.Find(a => a.key == achievementKey) ?? Live.Unknown(achievementKey);
        public int Count => list.Count;
        public void Dispose() => IsDisposed = true;
        public IEnumerator<Achievement> GetEnumerator() => list.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => list.GetEnumerator();
        Achievement IList<Achievement>.this[int index] { get => list[index]; set => throw new NotSupportedException(); }
        int IList<Achievement>.IndexOf(Achievement item) => list.IndexOf(item);
        void IList<Achievement>.Insert(int index, Achievement item) => throw new NotSupportedException();
        void IList<Achievement>.RemoveAt(int index) => throw new NotSupportedException();
        bool ICollection<Achievement>.IsReadOnly => true;
        void ICollection<Achievement>.Add(Achievement item) => throw new NotSupportedException();
        void ICollection<Achievement>.Clear() => throw new NotSupportedException();
        bool ICollection<Achievement>.Contains(Achievement item) => list.Contains(item);
        void ICollection<Achievement>.CopyTo(Achievement[] array, int arrayIndex) => list.CopyTo(array, arrayIndex);
        bool ICollection<Achievement>.Remove(Achievement item) => throw new NotSupportedException();
    }

    // ---- leaderboards: this player's own entries, kept on this computer ----

    public partial struct LeaderboardIdentity
    {
        public string Key { get; set; }
        public int GameMode { get; set; }
        public static LeaderboardIdentity Create(LeaderboardKey key) => Create(key, 0);
        public static LeaderboardIdentity Create(LeaderboardKey key, int gameMode) => new LeaderboardIdentity { Key = key.ToString(), GameMode = gameMode };
        internal string Id => (Key ?? "") + "." + GameMode;
    }

    public sealed partial class LeaderboardWriter
    {
        internal LeaderboardWriter() { }
        public LeaderboardEntry GetLeaderboard(LeaderboardIdentity leaderboardId) => Live.Entry(leaderboardId);
    }

    public sealed partial class LeaderboardEntry
    {
        internal LeaderboardIdentity board;
        long rating;
        internal LeaderboardEntry() { Columns = new PropertyDictionary(); }
        public Gamer Gamer { get; internal set; }
        public long Rating
        {
            get => rating;
            set
            {
                // a best score (or time) is kept only when it beats the one before, as Xbox LIVE did
                bool time = board.Key != null && board.Key.StartsWith("BestTime", StringComparison.Ordinal);
                if (rating == 0 || (time ? value < rating : value > rating)) { rating = value; Live.SaveBoards(); }
            }
        }
        public PropertyDictionary Columns { get; }
        internal void Load(long value) => rating = value;
    }

    public sealed partial class LeaderboardReader : IDisposable
    {
        readonly List<LeaderboardEntry> entries;
        internal LeaderboardReader(LeaderboardIdentity id, LeaderboardEntry mine)
        {
            LeaderboardIdentity = id;
            entries = new List<LeaderboardEntry>();
            if (mine != null && mine.Rating != 0) entries.Add(mine);
            Entries = new ReadOnlyCollection<LeaderboardEntry>(entries);
        }
        public LeaderboardIdentity LeaderboardIdentity { get; }
        public int TotalLeaderboardSize => entries.Count;
        public int PageStart => 0;
        public ReadOnlyCollection<LeaderboardEntry> Entries { get; }
        public bool IsDisposed { get; private set; }
        public bool CanPageUp => false;
        public bool CanPageDown => false;

        public static LeaderboardReader Read(LeaderboardIdentity leaderboardId, IEnumerable<Gamer> gamers, Gamer pivotGamer, int pageSize) => Read(leaderboardId, 0, pageSize);
        public static LeaderboardReader Read(LeaderboardIdentity leaderboardId, Gamer pivotGamer, int pageSize) => Read(leaderboardId, 0, pageSize);
        public static LeaderboardReader Read(LeaderboardIdentity leaderboardId, int pageStart, int pageSize) => new LeaderboardReader(leaderboardId, Live.Entry(leaderboardId));
        public static IAsyncResult BeginRead(LeaderboardIdentity leaderboardId, IEnumerable<Gamer> gamers, Gamer pivotGamer, int pageSize, AsyncCallback callback, object asyncState) =>
            LiveResult.Start(() => Read(leaderboardId, 0, pageSize), callback, asyncState);
        public static IAsyncResult BeginRead(LeaderboardIdentity leaderboardId, Gamer pivotGamer, int pageSize, AsyncCallback callback, object asyncState) =>
            LiveResult.Start(() => Read(leaderboardId, 0, pageSize), callback, asyncState);
        public static IAsyncResult BeginRead(LeaderboardIdentity leaderboardId, int pageStart, int pageSize, AsyncCallback callback, object asyncState) =>
            LiveResult.Start(() => Read(leaderboardId, pageStart, pageSize), callback, asyncState);
        public static LeaderboardReader EndRead(IAsyncResult result) => (LeaderboardReader)LiveResult.End(result);
        ~LeaderboardReader() { }
        public void Dispose() => IsDisposed = true;
        public void PageUp() => throw new InvalidOperationException("There is no page above.");
        public void PageDown() => throw new InvalidOperationException("There is no page below.");
        public IAsyncResult BeginPageUp(AsyncCallback callback, object asyncState) => LiveResult.Start(() => { PageUp(); return null; }, callback, asyncState);
        public IAsyncResult BeginPageDown(AsyncCallback callback, object asyncState) => LiveResult.Start(() => { PageDown(); return null; }, callback, asyncState);
        public void EndPageUp(IAsyncResult result) => LiveResult.End(result);
        public void EndPageDown(IAsyncResult result) => LiveResult.End(result);
    }

    public sealed partial class PropertyDictionary : IDictionary<string, object>
    {
        readonly Dictionary<string, object> d = new Dictionary<string, object>();
        internal PropertyDictionary() { }
        public int Count => d.Count;
        public object this[string key] { get => d[key]; set => d[key] = value; }
        T Get<T>(string key) => d.TryGetValue(key, out var v) && v is T t ? t : default;
        public int GetValueInt32(string key) => Get<int>(key);
        public long GetValueInt64(string key) => Get<long>(key);
        public float GetValueSingle(string key) => Get<float>(key);
        public double GetValueDouble(string key) => Get<double>(key);
        public string GetValueString(string key) => Get<string>(key);
        public LeaderboardOutcome GetValueOutcome(string key) => Get<LeaderboardOutcome>(key);
        public DateTime GetValueDateTime(string key) => Get<DateTime>(key);
        public TimeSpan GetValueTimeSpan(string key) => Get<TimeSpan>(key);
        public Stream GetValueStream(string key) => Get<byte[]>(key) is byte[] b ? new MemoryStream(b, false) : null;
        public void SetValue(string key, int value) => d[key] = value;
        public void SetValue(string key, long value) => d[key] = value;
        public void SetValue(string key, float value) => d[key] = value;
        public void SetValue(string key, double value) => d[key] = value;
        public void SetValue(string key, string value) => d[key] = value;
        public void SetValue(string key, LeaderboardOutcome value) => d[key] = value;
        public void SetValue(string key, DateTime value) => d[key] = value;
        public void SetValue(string key, TimeSpan value) => d[key] = value;
        public bool ContainsKey(string key) => d.ContainsKey(key);
        public bool TryGetValue(string key, out object value) => d.TryGetValue(key, out value);
        public IEnumerator<KeyValuePair<string, object>> GetEnumerator() => d.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => d.GetEnumerator();
        ICollection<string> IDictionary<string, object>.Keys => d.Keys;
        ICollection<object> IDictionary<string, object>.Values => d.Values;
        bool ICollection<KeyValuePair<string, object>>.IsReadOnly => false;
        void IDictionary<string, object>.Add(string key, object value) => d.Add(key, value);
        bool IDictionary<string, object>.Remove(string key) => d.Remove(key);
        void ICollection<KeyValuePair<string, object>>.Add(KeyValuePair<string, object> item) => d.Add(item.Key, item.Value);
        void ICollection<KeyValuePair<string, object>>.Clear() => d.Clear();
        bool ICollection<KeyValuePair<string, object>>.Contains(KeyValuePair<string, object> item) => ((ICollection<KeyValuePair<string, object>>)d).Contains(item);
        void ICollection<KeyValuePair<string, object>>.CopyTo(KeyValuePair<string, object>[] array, int arrayIndex) => ((ICollection<KeyValuePair<string, object>>)d).CopyTo(array, arrayIndex);
        bool ICollection<KeyValuePair<string, object>>.Remove(KeyValuePair<string, object> item) => ((ICollection<KeyValuePair<string, object>>)d).Remove(item);
    }

    // ---- the Guide ----

    public static partial class Guide
    {
        static int visible;
        public static bool IsScreenSaverEnabled { get; set; } = true;
        public static bool IsVisible { get { Deep.Check(); return visible > 0; } }
        public static NotificationPosition NotificationPosition { get; set; } = NotificationPosition.TopCenter;
        // the game was bought: it runs as the full version, also when it asks to simulate a trial
        public static bool IsTrialMode { get { Deep.Check(); return false; } }
        public static bool SimulateTrialMode { get; set; }

        public static IAsyncResult BeginShowMessageBox(PlayerIndex player, string title, string text, IEnumerable<string> buttons, int focusButton, MessageBoxIcon icon, AsyncCallback callback, object state) =>
            BeginShowMessageBox(title, text, buttons, focusButton, icon, callback, state);
        public static IAsyncResult BeginShowMessageBox(string title, string text, IEnumerable<string> buttons, int focusButton, MessageBoxIcon icon, AsyncCallback callback, object state)
        {
            var list = new List<string>(buttons ?? Array.Empty<string>());
            if (list.Count == 0 || list.Count > 2) throw new ArgumentException("A message box on the phone has one or two buttons.", nameof(buttons));
            return Shown(() => TextEntry.Message(title, text, list, focusButton), callback, state);
        }
        public static int? EndShowMessageBox(IAsyncResult result) => (int?)LiveResult.End(result);

        public static IAsyncResult BeginShowKeyboardInput(PlayerIndex player, string title, string description, string defaultText, AsyncCallback callback, object state) =>
            BeginShowKeyboardInput(player, title, description, defaultText, callback, state, false);
        public static IAsyncResult BeginShowKeyboardInput(PlayerIndex player, string title, string description, string defaultText, AsyncCallback callback, object state, bool usePasswordMode) =>
            Shown(() => TextEntry.Ask(title, description, defaultText, usePasswordMode), callback, state);
        public static string EndShowKeyboardInput(IAsyncResult result) => (string)LiveResult.End(result);

        static IAsyncResult Shown(Func<object> show, AsyncCallback callback, object state)
        {
            if (Interlocked.Increment(ref visible) > 1) { Interlocked.Decrement(ref visible); throw new GuideAlreadyVisibleException(); }
            return LiveResult.Start(() => { try { return show(); } finally { Interlocked.Decrement(ref visible); } }, callback, state);
        }

        public static void ShowSignIn(int paneCount, bool onlineOnly) { }
        public static void ShowMessages(PlayerIndex player) { }
        public static void ShowFriends(PlayerIndex player) { }
        public static void ShowPlayers(PlayerIndex player) { }
        public static void ShowFriendRequest(PlayerIndex player, Gamer gamer) { }
        public static void ShowPlayerReview(PlayerIndex player, Gamer gamer) { }
        public static void ShowGamerCard(PlayerIndex player, Gamer gamer) { }
        public static void ShowParty(PlayerIndex player) { }
        public static void ShowPartySessions(PlayerIndex player) { }
        public static void ShowComposeMessage(PlayerIndex player, string text, IEnumerable<Gamer> recipients) { }
        public static void DelayNotifications(TimeSpan delay) { }
        public static void ShowGameInvite(PlayerIndex player, IEnumerable<Gamer> recipients) { }
        public static void ShowGameInvite(string sessionId) { }
        // the game is already the full version: there is nothing to buy
        public static void ShowMarketplace(PlayerIndex player) => Log.Write("Guide.ShowMarketplace: the game already runs as the full version");
    }

    public partial class GamerPrivilegeException : Exception
    {
        public GamerPrivilegeException() { }
        public GamerPrivilegeException(string message) : base(message) { }
        public GamerPrivilegeException(string message, Exception innerException) : base(message, innerException) { }
    }
    public partial class GamerServicesNotAvailableException : Exception
    {
        public GamerServicesNotAvailableException() { }
        public GamerServicesNotAvailableException(string message) : base(message) { }
        public GamerServicesNotAvailableException(string message, Exception innerException) : base(message, innerException) { }
    }
    public partial class GameUpdateRequiredException : Exception
    {
        public GameUpdateRequiredException() { }
        public GameUpdateRequiredException(string message) : base(message) { }
        public GameUpdateRequiredException(string message, Exception innerException) : base(message, innerException) { }
    }
    public partial class GuideAlreadyVisibleException : Exception
    {
        public GuideAlreadyVisibleException() { }
        public GuideAlreadyVisibleException(string message) : base(message) { }
        public GuideAlreadyVisibleException(string message, Exception innerException) : base(message, innerException) { }
    }
    public partial class NetworkException : Exception
    {
        public NetworkException() { }
        public NetworkException(string message) : base(message) { }
        public NetworkException(string message, Exception innerException) : base(message, innerException) { }
    }
    public partial class NetworkNotAvailableException : NetworkException
    {
        public NetworkNotAvailableException() { }
        public NetworkNotAvailableException(string message) : base(message) { }
        public NetworkNotAvailableException(string message, Exception innerException) : base(message, innerException) { }
    }
}
