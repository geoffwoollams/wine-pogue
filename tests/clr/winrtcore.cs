// IL-only WinRT test app (no UI): what a Windows 8.1 / pre-.NET Native C# app needs from the CLR's WinRT interop.
// Built by tests/clr/build.sh against Windows.winmd, run by tests/clr/run.sh. Prints one line per check; exit status 0
// means every check passed.
using System;
using System.Runtime.Versioning;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Foundation.Collections;

// what Visual Studio writes into a Windows 8.1 Store app
[assembly: TargetFramework(".NETCore,Version=v4.5.1", FrameworkDisplayName = ".NET for Windows Store apps (Windows 8.1)")]

static class Program
{
    static int failed;

    static void Check(string name, Func<bool> test)
    {
        bool ok;
        string detail = "";
        var only = Environment.GetEnvironmentVariable("CLRTEST_ONLY");
        if (!string.IsNullOrEmpty(only) && only != name) return;
        try { ok = test(); }
        catch (Exception e)
        {
            ok = false;
            detail = Environment.GetEnvironmentVariable("CLRTEST_VERBOSE") != null ? "\n" + e : " (" + e.GetType().Name + ": " + e.Message + ")";
        }
        Console.WriteLine((ok ? "ok   " : "FAIL ") + name + detail);
        if (!ok) failed++;
    }

    static async Task<bool> FileRoundTrip()
    {
        var folder = await Windows.Storage.StorageFolder.GetFolderFromPathAsync(Environment.CurrentDirectory);
        var file = await folder.CreateFileAsync("winrtcore.txt", Windows.Storage.CreationCollisionOption.ReplaceExisting);
        await Windows.Storage.FileIO.WriteTextAsync(file, "hello from the CLR");
        var again = await folder.GetFileAsync("winrtcore.txt");
        return await Windows.Storage.FileIO.ReadTextAsync(again) == "hello from the CLR";
    }

    static int Main()
    {
        Console.WriteLine("runtime " + Environment.Version + ", " + (IntPtr.Size * 8) + "-bit");

        // activation factory + a factory method + string properties
        Check("Uri", () => new Uri("http://example.com:8080/a/b?c=d").Host == "example.com"
                          && new Uri("http://example.com:8080/a/b?c=d").Port == 8080);
        // static method of a runtime class, numbers and nested objects
        Check("JsonObject", () =>
        {
            var j = Windows.Data.Json.JsonObject.Parse("{\"a\":1.5,\"b\":{\"c\":\"x\"}}");
            return j.GetNamedNumber("a") == 1.5 && j.GetNamedObject("b").GetNamedString("c") == "x";
        });
        // IMap<String, Object> projected as IDictionary<string, object>, values boxed through IPropertyValue
        Check("PropertySet as IDictionary", () =>
        {
            var p = new PropertySet();
            IDictionary<string, object> d = p;
            d["n"] = 42;
            d["s"] = "str";
            return d.Count == 2 && (int)d["n"] == 42 && (string)d["s"] == "str" && d.ContainsKey("n") && !d.ContainsKey("x");
        });
        // a WinRT event with a managed delegate (a CCW the runtime calls back into)
        Check("MapChanged event", () =>
        {
            var p = new PropertySet();
            string seen = null;
            p.MapChanged += (sender, e) => seen = e.Key + ":" + e.CollectionChange;
            p["k"] = 1;
            return seen == "k:ItemInserted";
        });
        // IVector<T> projected as IList<T>
        Check("StringMap/IList", () =>
        {
            var m = new StringMap();
            m["a"] = "1";
            return m["a"] == "1" && m.Count == 1;
        });
        // IAsyncOperation<T> awaited (System.Runtime.WindowsRuntime's awaiters) and StorageFile I/O
        Check("StorageFile async", () => FileRoundTrip().GetAwaiter().GetResult());
        // a managed IStringable-free check of Windows.Globalization: calendar math through WinRT
        Check("Calendar", () =>
        {
            var c = new Windows.Globalization.Calendar();
            c.Year = 2024; c.Month = 2;
            return c.LastDayInThisMonth == 29;
        });
        Console.WriteLine(failed == 0 ? "all checks passed" : failed + " check(s) FAILED");
        return failed == 0 ? 0 : 1;
    }
}
