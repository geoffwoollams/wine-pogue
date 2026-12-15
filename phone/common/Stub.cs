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
