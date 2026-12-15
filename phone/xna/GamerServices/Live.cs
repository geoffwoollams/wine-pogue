// The offline Xbox LIVE behind GamerServices: who the player is, the title's achievements, what was earned and the
// leaderboard scores, kept in %LOCALAPPDATA%\WinePogue\Live\<product id>\.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Xml;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.GamerServices;

namespace WinePogue.Phone
{
    internal static class Live
    {
        static readonly object sync = new object();
        static SignedInGamer me;
        static SignedInGamerCollection gamers;
        static readonly List<EventHandler<SignedInEventArgs>> toTell = new List<EventHandler<SignedInEventArgs>>();
        static List<Achievement> titleAchievements;
        static Dictionary<string, DateTime> earned;
        static Dictionary<string, LeaderboardEntry> boards;
        static string dir;

        internal static LeaderboardWriter Writer { get; } = new LeaderboardWriter();

        internal static SignedInGamerCollection Gamers { get { Start(); return gamers; } }

        internal static void Start()
        {
            Deep.Check();
            lock (sync)
            {
                if (me != null) return;
                me = new SignedInGamer { tag = Gamertag() };
                gamers = new SignedInGamerCollection(new List<SignedInGamer> { me });
                Log.Write("Xbox LIVE: signed in as " + me.tag + " (offline)");
            }
        }

        internal static void TellSignedIn(EventHandler<SignedInEventArgs> handler)
        {
            Start();
            lock (toTell) toTell.Add(handler);
        }

        // GamerServicesDispatcher.Update, on the game's thread
        internal static void Pump()
        {
            EventHandler<SignedInEventArgs>[] tell;
            lock (toTell) { tell = toTell.ToArray(); toTell.Clear(); }
            foreach (var h in tell) h(null, new SignedInEventArgs(me));
        }

        /* the same player as wine-pogue's Store games: WINE_UWP_GAMERTAG, else the first name of the account's full
         * name, else the account name with a capital first letter */
        static string Gamertag()
        {
            var tag = Environment.GetEnvironmentVariable("WINE_UWP_GAMERTAG");
            if (!string.IsNullOrWhiteSpace(tag)) return tag.Trim();
            var full = (Environment.GetEnvironmentVariable("WINEUSERFULLNAME") ?? "").Trim();
            var first = full.Split(' ')[0];
            if (first.Length > 0 && first != "&") return first;
            var user = Environment.UserName;
            if (string.IsNullOrEmpty(user) || user.Equals("Administrator", StringComparison.OrdinalIgnoreCase)) return "Player";
            return char.ToUpperInvariant(user[0]) + user.Substring(1);
        }

        static string Dir
        {
            get
            {
                if (dir != null) return dir;
                string id = "app";
                try
                {
                    var x = new XmlDocument();
                    x.Load(Path.Combine(TitleContainer.Root, "WMAppManifest.xml"));
                    var app = x.SelectSingleNode("//*[local-name()='App']") as XmlElement;
                    var p = app?.GetAttribute("ProductID");
                    if (!string.IsNullOrEmpty(p)) id = p.Trim('{', '}');
                }
                catch (Exception) { }
                dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinePogue", "Live", id);
                try { Directory.CreateDirectory(dir); } catch (Exception) { }
                return dir;
            }
        }

        // ---- achievements ----

        internal static AchievementCollection Achievements()
        {
            lock (sync)
            {
                Load();
                var list = new List<Achievement>(titleAchievements);
                foreach (var k in earned.Keys)
                    if (!list.Any(a => a.key == k)) list.Add(Make(k, 0));
                foreach (var a in list) a.earned = earned.TryGetValue(a.key, out var t) ? t : default;
                return new AchievementCollection(list);
            }
        }

        internal static Achievement Unknown(string key)
        {
            lock (sync) { Load(); var a = Make(key, 0); a.earned = earned.TryGetValue(key, out var t) ? t : default; return a; }
        }

        internal static void Award(string key)
        {
            if (string.IsNullOrEmpty(key)) throw new ArgumentNullException("achievementKey");
            lock (sync)
            {
                Load();
                if (earned.ContainsKey(key)) return;
                earned[key] = DateTime.Now;
                Log.Write("Xbox LIVE: achievement earned: " + key);
                try { File.AppendAllText(Path.Combine(Dir, "achievements.txt"), key + "\t" + DateTime.Now.ToUniversalTime().ToString("o") + "\n"); }
                catch (Exception e) { Log.Write("achievement not saved: " + e.Message); }
            }
        }

        internal static int EarnedScore() { lock (sync) { Load(); return titleAchievements.Where(a => earned.ContainsKey(a.key)).Sum(a => a.score); } }
        internal static int EarnedCount() { lock (sync) { Load(); return earned.Count; } }

        static void Load()
        {
            if (titleAchievements != null) return;
            earned = new Dictionary<string, DateTime>();
            try
            {
                var f = Path.Combine(Dir, "achievements.txt");
                if (File.Exists(f))
                    foreach (var line in File.ReadAllLines(f))
                    {
                        var p = line.Split('\t');
                        if (p[0].Length == 0 || earned.ContainsKey(p[0])) continue;
                        earned[p[0]] = p.Length > 1 && DateTime.TryParse(p[1], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) ? t.ToLocalTime() : DateTime.Now;
                    }
            }
            catch (Exception e) { Log.Write("achievements not read: " + e.Message); }
            var keys = TitleKeys();
            titleAchievements = new List<Achievement>();
            // the phone's Xbox LIVE titles had 200 points to earn (50 more with later updates): shared out evenly
            int n = keys.Count;
            for (int i = 0; i < n; i++) titleAchievements.Add(Make(keys[i], n == 0 ? 0 : 200 / n + (i < 200 % n ? 1 : 0)));
            Log.Write("Xbox LIVE: " + n + " achievements, " + earned.Count + " earned");
        }

        /* The achievements a title has were Xbox LIVE's to say, and it isn't asked. A game that keeps its achievement
         * keys in a list of its own (a static string[] field named for achievements) has them found there; any other
         * game's achievements appear as it awards them. */
        static List<string> TitleKeys()
        {
            var keys = new List<string>();
            try
            {
                foreach (var file in Directory.GetFiles(TitleContainer.Root, "*.dll"))
                {
                    var name = Path.GetFileNameWithoutExtension(file);
                    if (name.StartsWith("Microsoft.", StringComparison.Ordinal) || name.StartsWith("System.", StringComparison.Ordinal)) continue;
                    Assembly asm;
                    try { asm = Assembly.Load(new AssemblyName(name)); } catch (Exception) { continue; }
                    Type[] types;
                    try { types = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
                    foreach (var t in types)
                        foreach (var f in t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                        {
                            if (f.FieldType != typeof(string[]) || f.Name.IndexOf("achievement", StringComparison.OrdinalIgnoreCase) < 0) continue;
                            if (f.Name.IndexOf("key", StringComparison.OrdinalIgnoreCase) < 0 && f.Name.IndexOf("id", StringComparison.OrdinalIgnoreCase) < 0) continue;
                            try
                            {
                                if (f.GetValue(null) is string[] v)
                                    foreach (var k in v) if (!string.IsNullOrEmpty(k) && !keys.Contains(k)) keys.Add(k);
                            }
                            catch (Exception) { }
                        }
                    if (keys.Count > 0) break;
                }
            }
            catch (Exception e) { Log.Write("achievement keys not found: " + e.Message); }
            return keys;
        }

        static Achievement Make(string key, int score)
        {
            var a = new Achievement { key = key, name = key, score = score };
            a.description = Strings.Describe(key) ?? "";
            a.howToEarn = a.description;
            return a;
        }

        // ---- leaderboards ----

        internal static LeaderboardEntry Entry(LeaderboardIdentity id)
        {
            Start();
            lock (sync)
            {
                if (boards == null)
                {
                    boards = new Dictionary<string, LeaderboardEntry>();
                    try
                    {
                        var f = Path.Combine(Dir, "leaderboards.txt");
                        if (File.Exists(f))
                            foreach (var line in File.ReadAllLines(f))
                            {
                                var p = line.Split('\t');
                                if (p.Length < 3 || !long.TryParse(p[2], out var r)) continue;
                                var e = new LeaderboardEntry { Gamer = me, board = new LeaderboardIdentity { Key = p[0], GameMode = int.TryParse(p[1], out var m) ? m : 0 } };
                                e.Load(r);
                                boards[e.board.Id] = e;
                            }
                    }
                    catch (Exception e) { Log.Write("leaderboards not read: " + e.Message); }
                }
                if (!boards.TryGetValue(id.Id, out var entry)) boards[id.Id] = entry = new LeaderboardEntry { Gamer = me, board = id };
                return entry;
            }
        }

        internal static void SaveBoards()
        {
            lock (sync)
            {
                if (boards == null) return;
                try
                {
                    var sb = new StringBuilder();
                    foreach (var e in boards.Values) if (e.Rating != 0) sb.Append(e.board.Key).Append('\t').Append(e.board.GameMode).Append('\t').Append(e.Rating).Append('\n');
                    File.WriteAllText(Path.Combine(Dir, "leaderboards.txt"), sb.ToString());
                }
                catch (Exception e) { Log.Write("leaderboards not saved: " + e.Message); }
            }
        }
    }

    /* An achievement's description: Xbox LIVE had it, but games that show their achievements often keep the same
     * texts in their own string tables ("[ID_TITLE]" then the text, "[ID_DESCRIPTION]" then its description). */
    internal static class Strings
    {
        static Dictionary<string, string> table;

        internal static string Describe(string name)
        {
            if (table == null) table = Read();
            foreach (var kv in table)
            {
                if (!kv.Key.EndsWith("_TITLE", StringComparison.Ordinal) && !kv.Key.EndsWith("_NAME", StringComparison.Ordinal)) continue;
                if (!string.Equals(Simple(kv.Value), Simple(name), StringComparison.OrdinalIgnoreCase)) continue;
                var stem = kv.Key.Substring(0, kv.Key.LastIndexOf('_'));
                if (table.TryGetValue(stem + "_DESCRIPTION", out var d) || table.TryGetValue(stem + "_DESC", out d)) return d;
            }
            return null;
        }

        static string Simple(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray());

        static Dictionary<string, string> Read()
        {
            var t = new Dictionary<string, string>();
            try
            {
                var lang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
                var files = Directory.GetFiles(TitleContainer.Root, "*.txt");
                var pick = files.FirstOrDefault(f => f.EndsWith("_" + lang + ".txt", StringComparison.OrdinalIgnoreCase))
                           ?? files.FirstOrDefault(f => f.EndsWith("_en.txt", StringComparison.OrdinalIgnoreCase));
                if (pick == null) return t;
                string key = null; var sb = new StringBuilder();
                foreach (var raw in File.ReadAllLines(pick))
                {
                    var line = raw.TrimEnd('\r');
                    if (line.StartsWith("[") && line.EndsWith("]"))
                    {
                        if (key != null) t[key] = sb.ToString().Trim();
                        key = line.Substring(1, line.Length - 2); sb.Clear();
                    }
                    else if (key != null) { if (sb.Length > 0) sb.Append(' '); sb.Append(line); }
                }
                if (key != null) t[key] = sb.ToString().Trim();
            }
            catch (Exception) { }
            return t;
        }
    }

    /* An Xbox LIVE call answered on a worker thread, as the phone answered them; End* waits and gives the result or
     * throws what the call threw. */
    internal sealed class LiveResult : IAsyncResult
    {
        readonly ManualResetEvent done = new ManualResetEvent(false);
        object result; Exception error; volatile bool completed;
        public object AsyncState { get; private set; }
        public WaitHandle AsyncWaitHandle => done;
        public bool CompletedSynchronously => false;
        public bool IsCompleted => completed;

        internal static IAsyncResult Start(Func<object> work, AsyncCallback callback, object state)
        {
            var r = new LiveResult { AsyncState = state };
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { r.result = work(); } catch (Exception e) { r.error = e; }
                r.completed = true;
                r.done.Set();
                try { callback?.Invoke(r); } catch (Exception e) { Log.Write("Xbox LIVE callback threw " + e); throw; }
            });
            return r;
        }

        internal static object End(IAsyncResult ar)
        {
            if (!(ar is LiveResult r)) throw new ArgumentException("Not a result of this call.", "result");
            r.done.WaitOne();
            if (r.error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(r.error).Throw();
            return r.result;
        }
    }
}
