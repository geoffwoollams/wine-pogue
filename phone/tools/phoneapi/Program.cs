// phoneapi key ASSEMBLY OUT.snk     : write the assembly's public key as a public-key-only strong name key file
// phoneapi api ASSEMBLY             : list its public types and members, one per line (a checklist for phone/)
// phoneapi stubs OUT.cs MINE REFDIR REAL... : stubs for what MINE lacks (see Stubs.cs)
// phoneapi types ASSEMBLY           : list its public type names (for type-forwarding facades)
using Mono.Cecil;

var cmd = args[0];
if (cmd == "stubs") return Stubs.Run(args);
var asm = AssemblyDefinition.ReadAssembly(args[1], new ReaderParameters { ReadingMode = ReadingMode.Deferred });
switch (cmd)
{
case "key":
    File.WriteAllBytes(args[2], asm.Name.PublicKey);
    Console.WriteLine($"{asm.Name.Name} {asm.Name.Version} {BitConverter.ToString(asm.Name.PublicKeyToken).Replace("-", "").ToLowerInvariant()}");
    break;
case "types":
    foreach (var t in asm.MainModule.Types.Where(t => t.IsPublic).OrderBy(t => t.FullName))
        Console.WriteLine(t.FullName);
    break;
case "api":
    foreach (var t in All(asm.MainModule.Types).Where(Visible).OrderBy(t => t.FullName))
    {
        string kind = t.IsEnum ? "enum" : t.IsInterface ? "interface" : t.IsValueType ? "struct" : (t.BaseType?.FullName == "System.MulticastDelegate" ? "delegate" : "class");
        Console.WriteLine($"{kind} {t.FullName}" + (t.BaseType != null && !t.IsValueType && !t.IsEnum ? $" : {t.BaseType.FullName}" : "")
            + (t.Interfaces.Count > 0 ? " , " + string.Join(", ", t.Interfaces.Select(i => i.InterfaceType.FullName)) : ""));
        foreach (var f in t.Fields.Where(f => f.IsPublic || f.IsFamily))
            Console.WriteLine($"  field {(f.IsStatic ? "static " : "")}{f.FieldType.FullName} {f.Name}" + (f.HasConstant ? $" = {f.Constant}" : ""));
        foreach (var p in t.Properties.Where(p => (p.GetMethod ?? p.SetMethod) is var m && (m.IsPublic || m.IsFamily)))
            Console.WriteLine($"  prop {((p.GetMethod ?? p.SetMethod).IsStatic ? "static " : "")}{p.PropertyType.FullName} {p.Name} {{{(p.GetMethod != null ? " get;" : "")}{(p.SetMethod != null && (p.SetMethod.IsPublic || p.SetMethod.IsFamily) ? " set;" : "")} }}");
        foreach (var e in t.Events.Where(e => e.AddMethod.IsPublic || e.AddMethod.IsFamily))
            Console.WriteLine($"  event {e.EventType.FullName} {e.Name}");
        foreach (var m in t.Methods.Where(m => (m.IsPublic || m.IsFamily) && !m.IsGetter && !m.IsSetter && !m.IsAddOn && !m.IsRemoveOn))
            Console.WriteLine($"  method {(m.IsStatic ? "static " : "")}{(m.IsAbstract ? "abstract " : m.IsVirtual ? "virtual " : "")}{m.ReturnType.FullName} {m.Name}({string.Join(", ", m.Parameters.Select(p => p.ParameterType.FullName + " " + p.Name))})");
    }
    break;
}
return 0;

static IEnumerable<TypeDefinition> All(IEnumerable<TypeDefinition> types)
{
    foreach (var t in types) { yield return t; foreach (var n in All(t.NestedTypes)) yield return n; }
}
static bool Visible(TypeDefinition t) => t.IsNested ? (t.IsNestedPublic || t.IsNestedFamily) && Visible(t.DeclaringType) : t.IsPublic;
