// winrefs OUTDIR WINMD... -- ASSEMBLY...
// winrefs --windows EXE...   (rewrite in place)
// System.Runtime.WindowsRuntime(.UI.Xaml).dll refer to WinRT types in one "Windows" assembly (the Windows SDK's union
// metadata, Windows.winmd). The test apps are compiled against the SDK's per-contract .winmd files instead, so this
// writes copies of those assemblies, for compiling only, whose "Windows" type references point at the contract file
// that defines each type. At run time the CLR finds WinRT types by namespace, whatever the reference says.
using Mono.Cecil;

if (args[0] == "--windows")
{
    // A compiled test app refers to each contract file it used; an app built by Visual Studio against the union
    // metadata refers to one "Windows, Version=255.255.255.255, ContentType=WindowsRuntime": make it so
    foreach (var path in args[1..])
    {
        var m = ModuleDefinition.ReadModule(path, new ReaderParameters { InMemory = true });
        var winrt = m.AssemblyReferences.Where(r => r.IsWindowsRuntime).ToList();
        if (winrt.Count == 0) continue;
        var windows = new AssemblyNameReference("Windows", new Version(255, 255, 255, 255)) { IsWindowsRuntime = true };
        m.AssemblyReferences.Add(windows);
        foreach (var tr in m.GetTypeReferences())
            if (tr.Scope is AssemblyNameReference a && a.IsWindowsRuntime) tr.Scope = windows;
        foreach (var r in winrt) m.AssemblyReferences.Remove(r);
        m.Write(path);
        Console.WriteLine($"{Path.GetFileName(path)}: {winrt.Count} contract references now \"Windows\"");
    }
    return;
}

if (args[0] == "--system")
{
    // winrefs --system OUTDIR WINMD...: the SDK's contract .winmd files as Windows keeps its own metadata, every file
    // an assembly "Windows, Version=255.255.255.255" and every reference between them to that name
    foreach (var path in args[2..])
    {
        var m = ModuleDefinition.ReadModule(path, new ReaderParameters { InMemory = true });
        m.Assembly.Name.Name = "Windows";
        m.Assembly.Name.Version = new Version(255, 255, 255, 255);
        var winrt = m.AssemblyReferences.Where(r => r.IsWindowsRuntime).ToList();
        if (winrt.Count > 0)
        {
            var windows = new AssemblyNameReference("Windows", new Version(255, 255, 255, 255)) { IsWindowsRuntime = true };
            m.AssemblyReferences.Add(windows);
            foreach (var tr in m.GetTypeReferences())
                if (tr.Scope is AssemblyNameReference a && a.IsWindowsRuntime) tr.Scope = windows;
            foreach (var r in winrt) m.AssemblyReferences.Remove(r);
        }
        m.Write(Path.Combine(args[1], Path.GetFileName(path)));
    }
    return;
}

var sep = Array.IndexOf(args, "--");
var outDir = args[0];
var owner = new Dictionary<string, string>();
foreach (var winmd in args[1..sep])
{
    using var m = ModuleDefinition.ReadModule(winmd);
    foreach (var t in m.Types)
        if (t.IsPublic) owner[t.FullName] = m.Assembly.Name.Name;
}
foreach (var path in args[(sep + 1)..])
{
    var m = ModuleDefinition.ReadModule(path, new ReaderParameters { ReadWrite = false, InMemory = true });
    // "Windows" (the union metadata), or for Wine's own .winmd files (widl names a reference after the .idl file that
    // declares the type) every WinRT reference to a name that is not one of the contracts
    var contracts = new HashSet<string>(owner.Values);
    bool Moves(IMetadataScope scope) => scope is AssemblyNameReference a &&
        (a.Name == "Windows" || (a.IsWindowsRuntime && !contracts.Contains(a.Name)));
    if (!m.GetTypeReferences().Any(tr => Moves(tr.Scope))) { File.Copy(path, Path.Combine(outDir, Path.GetFileName(path)), true); continue; }
    var refs = new Dictionary<string, AssemblyNameReference>();
    int moved = 0;
    foreach (var tr in m.GetTypeReferences().ToList())
    {
        if (!Moves(tr.Scope) || tr.DeclaringType != null) continue;
        if (!owner.TryGetValue(tr.FullName, out var contract)) { Console.Error.WriteLine($"not found: {tr.FullName}"); continue; }
        if (!refs.TryGetValue(contract, out var ar))
        {
            ar = new AssemblyNameReference(contract, new Version(255, 255, 255, 255)) { IsWindowsRuntime = true };
            m.AssemblyReferences.Add(ar);
            refs[contract] = ar;
        }
        tr.Scope = ar;
        moved++;
    }
    m.Attributes |= ModuleAttributes.ILOnly;   // ReadyToRun images: keep only the metadata and IL, enough to compile against
    m.Attributes &= ~ModuleAttributes.ILLibrary;
    m.Write(Path.Combine(outDir, Path.GetFileName(path)));
    Console.WriteLine($"{Path.GetFileName(path)}: {moved} type references moved to {refs.Count} contracts");
}
