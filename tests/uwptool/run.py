#!/usr/bin/env python3
"""uwptool.py with packages made to write outside their own folder. Needs nothing but Python; works in a temporary folder."""
import concurrent.futures, os, subprocess, sys, tempfile, zipfile

TOOL = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "scripts", "uwptool.py")
failed = 0


def check(what, ok, more=""):
    global failed
    failed += not ok
    print("  %s %s%s" % ("ok  " if ok else "FAIL", what, "" if ok else ": %s" % (more,)))


def tool(*args):
    env = dict(os.environ, HOME=top, XDG_CACHE_HOME=os.path.join(top, "cache"), XDG_DATA_HOME=os.path.join(top, "data"))
    return subprocess.run([sys.executable, "-I", TOOL, *args], capture_output=True, text=True, env=env, timeout=60)


def manifest(name, version="1.0.0.0", framework=False):
    return ('<?xml version="1.0" encoding="utf-8"?>\n<Package><Identity Name="%s" Publisher="CN=Test" Version="%s" '
            'ProcessorArchitecture="x64"/><Properties>%s<DisplayName>Test</DisplayName></Properties></Package>'
            % (name, version, "<Framework>true</Framework>" if framework else ""))


def pack(path, files):
    with zipfile.ZipFile(path, "w") as z:
        for name, data in files.items():
            z.writestr(name, data)
    return path


def snapshot():
    """what must stay as it is: everything beside the folder that packages go to"""
    return sorted((os.path.relpath(os.path.join(t, f), top), open(os.path.join(t, f), "rb").read())
                  for t, dirs, fs in os.walk(top) for f in fs
                  if not t.startswith((root, store, os.path.join(top, "in"))))


def frameworks():
    return [n for n in os.listdir(store) if n != ".lock"]


with tempfile.TemporaryDirectory() as top:
    root, store, inputs, victim = (os.path.join(top, n) for n in ("apps", "store", "in", "victim"))
    for folder in (root, store, inputs, victim):
        os.mkdir(folder)
    with open(os.path.join(victim, "keep.txt"), "w") as f:
        f.write("mine")
    before = snapshot()
    names = ["../victim", victim, "..", ".", ".hidden", "a/../../victim", "..\\victim", "C:victim", "x\ty"]
    for name in names:
        package = pack(os.path.join(inputs, "bad.appx"), {"AppxManifest.xml": manifest(name), "a.txt": "a"})
        r = tool("extract-package", package, root)
        check("package %r refused" % name, r.returncode != 0 and "can't be a package's name" in r.stderr, r.stderr[-300:])
        config = '<Game><Identity Name="%s" Publisher="CN=T" Version="1.0.0.0"/><Executable Name="g.exe" Id="Game"/></Game>' % name
        r = tool("extract-package", pack(os.path.join(inputs, "bad.zip"), {"MicrosoftGame.config": config, "g.exe": "MZ"}), root)
        check("GDK game %r refused" % name, r.returncode != 0 and "can't be a package's name" in r.stderr, r.stderr[-300:])
        framework = pack(os.path.join(inputs, "fw.appx"), {"AppxManifest.xml": manifest(name, framework=True), "a.dll": "a"})
        tool("import-frameworks", framework, store)
        check("framework %r refused" % name, not frameworks(), frameworks())
    # a bundle's own name can be another than its package's
    inner = pack(os.path.join(inputs, "inner.appx"), {"AppxManifest.xml": manifest("../victim"), "a.txt": "a"})
    bundle = pack(os.path.join(inputs, "bad.appxbundle"), {
        "AppxMetadata/AppxBundleManifest.xml": '<Bundle><Identity Name="Good" Publisher="CN=Test" Version="1.0.0.0"/><Packages>'
        '<Package Type="application" Version="1.0.0.0" Architecture="x64" FileName="inner.appx"/></Packages></Bundle>',
        "inner.appx": open(inner, "rb").read()})
    check("bundle with a bad package refused", tool("extract-package", bundle, root).returncode != 0)
    framework = pack(os.path.join(inputs, "fw.appx"), {"AppxManifest.xml": manifest("Good.Framework", "../../victim", True), "a.dll": "a"})
    tool("import-frameworks", framework, store)
    check("framework version with a path refused", not frameworks(), frameworks())
    check("nothing else was touched", snapshot() == before, snapshot())
    check("nothing was unpacked", not os.listdir(root), os.listdir(root))

    # good ones still work, files that name another place are left out
    package = pack(os.path.join(inputs, "good.appx"), {"AppxManifest.xml": manifest("Test_Company.Good-App"), "Data/a%20b.txt": "a",
                                                       "../victim/new.txt": "x", "..%2f..%2fvictim%2fnew.txt": "x"})
    r = tool("extract-package", package, root)
    dest = os.path.join(root, "Test_Company.Good-App")
    check("good package", r.returncode == 0 and r.stdout.strip() == dest and os.path.isfile(os.path.join(dest, "Data", "a b.txt")), r.stderr[-300:])
    framework = pack(os.path.join(inputs, "fw.appx"), {"AppxManifest.xml": manifest("Good.Framework.1.0", "1.2.3.4", True), "a.dll": "a"})
    tool("import-frameworks", framework, store)
    check("good framework", os.path.isfile(os.path.join(store, "Good.Framework.1.0_1.2.3.4_x64", "a.dll")), os.listdir(store))

    # several at once: every one finds the framework whole, and nothing half made is left
    files = {"AppxManifest.xml": manifest("Shared.Framework", "1.2.3.4", True)}
    files.update({"%d.dll" % i: b"x" for i in range(3000)})
    framework, made = pack(os.path.join(inputs, "fw.appx"), files), os.path.join(store, "Shared.Framework_1.2.3.4_x64")
    def imported(_):
        r = tool("import-frameworks", framework, store)
        return r.returncode == 0 and len(os.listdir(made)) == 3001
    with concurrent.futures.ThreadPoolExecutor(8) as pool:
        check("imported by eight at once", all(pool.map(imported, range(8))))
    check("nothing half made", not [n for n in os.listdir(store) if n.endswith(".tmp")], os.listdir(store))

    # links to a package unpacked by hand: encoded names stay in their folder
    source, links = os.path.join(root, "byhand"), os.path.join(root, "links")
    os.mkdir(source)
    for name in ("..%2f..%2fvictim%2flink.txt", "%2e%2e", "a%40b.txt"):
        with open(os.path.join(source, name), "w") as f:
            f.write("x")
    with open(os.path.join(source, "AppxManifest.xml"), "w") as f:
        f.write(manifest("Hand"))
    with open(os.path.join(source, "AppxBlockMap.xml"), "w") as f:
        f.write('<BlockMap xmlns="http://schemas.microsoft.com/appx/2010/blockmap">%s</BlockMap>' % "".join(
            '<File Name="%s"/>' % n for n in ("..\\..\\victim\\link.txt", "..", "a@b.txt", "AppxManifest.xml")))
    r = tool("link-package", source, links)
    check("a name is linked decoded", r.returncode == 0 and os.path.islink(os.path.join(links, "a@b.txt")), r.stderr[-300:])
    check("a name for another place is not", os.path.islink(os.path.join(links, "..%2f..%2fvictim%2flink.txt")))
    check("nothing else was touched", snapshot() == before, snapshot())

    # in a layer over other files (overlayfs), where the folders below can't be renamed
    layer = os.path.join(top, "in", "layer")
    system32 = os.path.join(layer, "low", "whole")
    for folder in ("low/whole/winmetadata/Sub", "low/both/winmetadata/Sub", "low/both/WinMetaData/Sub", "up", "work", "seen"):
        os.makedirs(os.path.join(layer, folder))
    for name, data in (("whole/winmetadata/a.winmd", "a"), ("whole/winmetadata/Sub/b.winmd", "b"), ("both/winmetadata/Sub/b.winmd", "new"),
                       ("both/WinMetaData/Sub/b.winmd", "old"), ("both/WinMetaData/c.winmd", "c")):
        with open(os.path.join(layer, "low", name), "w") as f:
            f.write(data)
    os.symlink("a.winmd", os.path.join(system32, "winmetadata", "link.winmd"))
    code = ("import importlib.util, os, sys\nspec = importlib.util.spec_from_file_location('uwptool', sys.argv[1])\n"
            "tool = importlib.util.module_from_spec(spec)\nspec.loader.exec_module(tool)\n"
            "for d in ('whole', 'both'):\n    tool.metadata_folder(os.path.join('seen', d, 'WinMetaData'))\n"
            "for t, dirs, files in sorted(os.walk('seen')):\n"
            "    for f in sorted(files):\n        p = os.path.join(t, f)\n"
            "        print(os.path.relpath(p, 'seen'), os.path.islink(p), open(p).read())\n")
    inside = ["unshare", "-Urm", "sh", "-c"]
    mount = "mount -t overlay overlay -o userxattr,lowerdir=low,upperdir=up,workdir=work seen"
    if subprocess.run(inside + [mount], cwd=layer, capture_output=True).returncode:
        print("  (not tried: a layer, which needs user namespaces)")
    else:
        r = subprocess.run(inside + [mount + ' && exec "$@"', "sh", sys.executable, "-I", "-c", code, os.path.abspath(TOOL)],
                           cwd=layer, capture_output=True, text=True)
        check("folders in a layer get their names", r.stdout.splitlines() == [
            "both/WinMetaData/c.winmd False c", "both/WinMetaData/Sub/b.winmd False new", "whole/WinMetaData/a.winmd False a",
            "whole/WinMetaData/link.winmd True a", "whole/WinMetaData/Sub/b.winmd False b"], r.stdout + r.stderr[-600:])
        check("what is below the layer stays", sorted(os.listdir(system32)) == ["winmetadata"])

print("%d failed" % failed if failed else "all passed")
sys.exit(bool(failed))
