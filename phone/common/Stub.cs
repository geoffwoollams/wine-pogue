// Compiled into each phone runtime assembly: what the generated stubs (Stubs.g.cs) call, and their marker.
using System;
using System.Collections.Concurrent;

namespace WinePogue.Phone
{
    [AttributeUsage(AttributeTargets.All, Inherited = false)]
    internal sealed class StubAttribute : Attribute { }

    internal static class Stub
    {
        static readonly ConcurrentDictionary<string, bool> seen = new ConcurrentDictionary<string, bool>();
        static readonly bool strict = Environment.GetEnvironmentVariable("POGUE_PHONE_STRICT") == "1";

        /* a member wine-pogue has not written yet: said once in the log (WINEDEBUG=+mscoree shows the CLR's stderr) */
        public static void Missing(string what)
        {
            if (seen.TryAdd(what, true)) Log.Write("stub: " + what);
            if (strict) throw new NotImplementedException("wine-pogue phone runtime: " + what);
        }
    }

    internal static class Log
    {
        static readonly bool on = Environment.GetEnvironmentVariable("POGUE_PHONE_LOG") != "0";
        public static void Write(string s)
        {
            if (!on) return;
            try { Console.Error.WriteLine("phone: " + s); } catch { }
        }
        /* POGUE_PHONE_TRACE=1: where the runtime is, step by step (a hang's last step) */
        public static readonly bool Tracing = Environment.GetEnvironmentVariable("POGUE_PHONE_TRACE") == "1";
        public static void Trace(string s) { if (Tracing) Write("trace: " + s); }
    }
}

namespace WinePogue.Phone
{
    /* POGUE_PHONE_DEEP=1: a call made with the stack almost used up says where it came from (a game recursing
     * without end, which otherwise ends the process with no word) */
    internal static class Deep
    {
        static readonly bool on = System.Environment.GetEnvironmentVariable("POGUE_PHONE_DEEP") == "1";
        static int told;
        public static void Check()
        {
            if (!on) return;
            try { System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack(); }
            catch (System.InsufficientExecutionStackException)
            {
                if (System.Threading.Interlocked.Exchange(ref told, 1) == 0)
                {
                    var lines = System.Environment.StackTrace.Split('\n');
                    Log.Write("stack almost used up:\n" + string.Join("\n", lines, 0, System.Math.Min(60, lines.Length)));
                }
                throw;
            }
        }
    }
}

namespace WinePogue.Phone
{
    /* the handlers of the generated stubs' events (and of the runtime's own), by object and event name */
    internal static class Events
    {
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, System.Collections.Generic.Dictionary<string, System.Delegate>> table
            = new System.Runtime.CompilerServices.ConditionalWeakTable<object, System.Collections.Generic.Dictionary<string, System.Delegate>>();

        public static void Add(object on, string name, System.Delegate handler)
        {
            if (handler == null) return;
            var d = table.GetOrCreateValue(on);
            lock (d) d[name] = System.Delegate.Combine(d.TryGetValue(name, out var old) ? old : null, handler);
        }
        public static void Remove(object on, string name, System.Delegate handler)
        {
            if (handler == null || !table.TryGetValue(on, out var d)) return;
            lock (d) if (d.TryGetValue(name, out var old)) { var n = System.Delegate.Remove(old, handler); if (n == null) d.Remove(name); else d[name] = n; }
        }
        public static T Get<T>(object on, string name) where T : System.Delegate
        {
            if (on == null || !table.TryGetValue(on, out var d)) return null;
            lock (d) return d.TryGetValue(name, out var h) ? h as T : null;
        }
        public static bool Has(object on, string name) => on != null && table.TryGetValue(on, out var d) && d.ContainsKey(name);
        /* raises it with (sender, args), whatever its delegate type */
        public static void Raise(object on, string name, object sender, object args)
        {
            System.Delegate h;
            if (on == null || !table.TryGetValue(on, out var d)) return;
            lock (d) if (!d.TryGetValue(name, out h)) return;
            foreach (var one in h.GetInvocationList())
            {
                try { one.DynamicInvoke(sender, args); }
                catch (System.Reflection.TargetInvocationException e) when (e.InnerException != null)
                { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw(); }
            }
        }
    }
}
