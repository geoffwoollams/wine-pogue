#!/usr/bin/env python3
"""Helpers for Wine (the runner's share/wine/uwp/uwptool.py), Pogue and scripts/test-run.sh.

  uwptool.py verify PACKAGE_DIR           check every file against AppxBlockMap.xml (the package's SHA-256 list)
  uwptool.py vclibs SOURCE DEST           copy the VC++ UWP runtime (*_app.dll) from a VCLibs .appx or folder
  uwptool.py registry PACKAGE_DIR APP_DIR print a REGEDIT4 file with the WinRT class registrations to import
  uwptool.py info PACKAGE_DIR              print the package name and the executable of its first application (name<TAB>exe)
  uwptool.py msil-check PACKAGE_DIR        print why the app can't start when its executable is .NET IL that CoreCLR won't run
                                           (nothing otherwise)
  uwptool.py clr-arch PACKAGE_DIR          print x64 or x86 when the app is IL-only .NET for the Windows Runtime (Windows 8.x,
                                           Windows Phone 8.1, UWP without .NET Native), which runs on CoreCLR; nothing otherwise
  uwptool.py install-clr DRIVE_C STORE ARCH...
                                           install CoreCLR (x64, x86) and the WinRT metadata into a prefix, downloading them
                                           into STORE/clr; print INSTALLED/HAVE/FAILED<TAB>what<TAB>version or error
  uwptool.py native-copy SRC DEST         copy a Wine PE DLL so Wine loads it as a native DLL (clears the builtin marker)
  uwptool.py resolve PACKAGE_DIR PATH      print PATH inside the package with its real case (Windows ignores case), or fail
  uwptool.py appinfo PACKAGE_DIR           print the app's display name and its best icon file (name<TAB>icon path, or name<TAB>)
  uwptool.py import-frameworks SOURCE STORE  copy framework packages (VCLibs, .NET Native, WinUI ...) into the shared store:
                                           SOURCE is an unpacked package folder, an .appx/.msix, or a folder of either
  uwptool.py link-frameworks PACKAGE_DIR STORE APP_DIR
                                           link the DLLs of the frameworks the package depends on into APP_DIR, and print
                                           the ones the store doesn't have (MISSING<TAB>name<TAB>min version)
  uwptool.py timezone-mui EXPORTED_REG    print a REGEDIT4 file deleting the time zones' MUI_* names (IL2CPP apps)
  uwptool.py link-package PACKAGE_DIR APP_DIR  link the package's files into APP_DIR, with percent-encoded names (from a
                                           plain unzip of an .appx) under their real names
  uwptool.py download-framework NAME STORE [x64|x86]
                                           download and import one of FRAMEWORK_DOWNLOADS (Microsoft.VCLibs.140.00 ...)
  uwptool.py download-frameworks PACKAGE_DIR STORE
                                           download and import the frameworks the package needs that STORE lacks and
                                           Microsoft publishes (FRAMEWORK_DOWNLOADS); print DOWNLOADED/FAILED<TAB>name
  uwptool.py fetch-frameworks STORE        download and import every framework of FRAMEWORK_DOWNLOADS, x64, x86 and ARM, that
                                           STORE has no copy of at that version or newer (a new installation's first
                                           setup); print DOWNLOADED/HAVE/FAILED<TAB>name<TAB>arch<TAB>version or error
  uwptool.py fetch-electron                make sure there is an Electron for web pages in apps, and bring it up to
                                           downloads.txt's version (WINE_NO_RUNTIME_DOWNLOADS=1: only look); the last line is
                                           ELECTRON<TAB>version<TAB>folder, or FAILED<TAB>electron<TAB>error
  uwptool.py unpack-electron ZIP FOLDER    unpack Electron's zip into a new folder (scripts/common.sh)
  uwptool.py install-vcredist DRIVE_C STORE x64|x86 DLL...
                                           unpack the MFC DLLs named (mfc80u.dll ... mfc140.dll) from Microsoft's Visual C++
                                           redistributable of their release (downloaded into STORE when it isn't there)
                                           into the prefix (2005 and 2008 into winsxs too)
  uwptool.py install-vb DRIVE_C STORE NAME...
                                           put msvbvm60.dll / msvbvm50.dll and the Visual Basic 6 SP6 controls (controls,
                                           or mscomctl.ocx ...) into the prefix; prints REGISTER<TAB>path for each to regsvr32
  uwptool.py install-physx DRIVE_C STORE   unpack NVIDIA's PhysX legacy system software into the prefix; prints REGEDIT<TAB>file
  uwptool.py install-mono STORE            copy Wine Mono's installer into Wine's download cache (installed offline)
  uwptool.py install-directx DRIVE_C STORE x64|x86 DLL...
                                           unpack the DirectX June 2010 DLLs named into the prefix, native first; prints REGEDIT<TAB>file
  uwptool.py arch PACKAGE_DIR              print x86 for a 32-bit app (a .NET one preferring 32-bit too), otherwise x64
  uwptool.py components PACKAGE_DIR        describe the package's managed WinRT components (CLRHost.dll classes) for wpnapps.dll
  uwptool.py runner-prepare PACKAGE_DIR STORE DRIVE_C
                                           what Wine runs when an app is started straight from its folder (Lutris, Heroic):
                                           import redist/ frameworks, download missing public ones, describe the components
  uwptool.py appinfo-json PACKAGE_DIR      print the app's manifest details (names, version, images, family) as JSON
  uwptool.py apps-json USER_DIR_NAME       turn the apps' lines on stdin into a JSON array (Pogue's list)
  uwptool.py family PACKAGE_DIR            print the package family name wine-pogue gives the app (its saves folder name)
  uwptool.py version PACKAGE_DIR           print the package version
  uwptool.py package-identity FILE         print the name and version of a package file (name<TAB>version)
  uwptool.py is-framework PATH             succeed if the package folder or file is a framework package, not an app
  uwptool.py unregister REG_FILE           print a REGEDIT4 file removing what a registry file made by "registry"
                                           added for the app alone (its own WinRT classes, for removing it)
  uwptool.py list-dlc PACKAGE_DIR|STORE_ID [--json] [--market CC]
                                           list the app's add-ons (DLC) from the Microsoft Store's public catalogue: Store
                                           ID, in-app offer token, kind, price and title of every one, bundles with their
                                           contents (one request per page of the catalogue; nothing about the user is sent)
  uwptool.py extract-package FILE ROOT    unpack an .appx/.msix (or an .appxbundle/.msixbundle's x64/x86 app package with its
                                           scale, DirectX level and player-language resource packages) into
                                           ROOT/<package name> unless that version is already there; print the folder
"""
import base64
import contextlib
import errno
import functools
import hashlib
import html
import io
import urllib.parse
import os
import re
import shutil
import struct
import sys
import xml.etree.ElementTree as ET
import zipfile

BLOCKMAP_NS = ("{http://schemas.microsoft.com/appx/2015/blockmap}", "{http://schemas.microsoft.com/appx/2010/blockmap}")

# Classes registered to a DLL of their own. GE-Proton's windows.storage, copied into the prefix, overrides Wine's own;
# ours is copied beside it as uwp-storage.dll for the classes GE-Proton's leaves as stubs. The classes the patched Wine
# implements are registered by Wine itself (wineboot), from twinapi.appcore.rgs and the dlls' classes.idl.
WINE_CLASSES = {
    # ours: GE-Proton's DataReader has CreateDataReader as a stub (Camera reads its photos with it)
    "wintypes.dll": ["Windows.Storage.Streams.DataReader"],
    # ours (as the runner places them): GE-Proton's windows.storage has CreateFromFile and CreateFromUri as stubs (Paint 3D), and
    # its memory stream FlushAsync and GetInputStreamAt (Camera's photos)
    "uwp-storage.dll": ["Windows.Storage.Streams.RandomAccessStreamReference",
                        "Windows.Storage.Streams.InMemoryRandomAccessStream",
                        # its RandomAccessStream has no factory (CopyAsync, CopyAndCloseAsync)
                        "Windows.Storage.Streams.RandomAccessStream"],
    # URL query decoding for link activation (Uri.QueryParsed); older prefixes lack the registration
    "iertutil.dll": ["Windows.Foundation.WwwFormUrlDecoder"],
    # Windows Information Protection, which apps (Paint 3D) look for: absent, as on a personal device
    "twinapi.appcore.dll": ["Windows.Security.EnterpriseData.ProtectionPolicyManager",
                            "Windows.Security.EnterpriseData.FileProtectionManager",
                            # image saving (Paint 3D Save as > Image), over WIC
                            "Windows.Graphics.Imaging.BitmapEncoder"],
    # Windows.Security.Credentials: a credential store for the life of the process
    "wpnapps.dll": ["Windows.Security.Credentials.PasswordVault", "Windows.Security.Credentials.PasswordCredential",
                    # motion sensors from a game controller: older prefixes lack the classes added after Accelerometer
                    "Windows.Devices.Sensors.Accelerometer", "Windows.Devices.Sensors.Gyrometer",
                    "Windows.Devices.Sensors.Inclinometer", "Windows.Devices.Sensors.OrientationSensor",
                    "Windows.Devices.Sensors.SimpleOrientationSensor",
                    # Windows 8.1 games schedule toasts as they close (Minion Rush)
                    "Windows.UI.Notifications.ScheduledToastNotification"],
}



def manifest_path(folder):
    """a package folder's AppxManifest.xml: the same name in another case when that's what it has (a GDK game copied
    from Windows has appxmanifest.xml; Windows doesn't tell them apart), else the usual name"""
    path = os.path.join(folder, "AppxManifest.xml")
    if os.path.exists(path):
        return path
    try:
        for name in os.listdir(folder):
            if name.lower() == "appxmanifest.xml":
                return os.path.join(folder, name)
    except OSError:
        pass
    return path

def verify(game_dir):
    path = os.path.join(game_dir, "AppxBlockMap.xml")
    if not os.path.exists(path):
        sys.exit("AppxBlockMap.xml not found in %s: is this the app's package folder?" % game_dir)
    root = ET.parse(path).getroot()
    ok, bad, missing = 0, [], []
    files = [f for ns in BLOCKMAP_NS for f in root.iter(ns + "File")]
    try:   # an ARM package of .NET code: the files changed at unpacking (convert_arm_il)
        converted = set(open(os.path.join(game_dir, CONVERTED_LIST)).read().split("\n")) - {""}
    except OSError:
        converted = set()
    if converted:
        print("skipping %d files changed to run the ARM package's .NET code here" % len(converted))
        files = [f for f in files if f.get("Name").replace("\\", "/") not in converted]
    for i, f in enumerate(files):
        name = f.get("Name").replace("\\", "/")
        full = os.path.join(game_dir, name)
        if not os.path.exists(full):
            missing.append(name)
            continue
        if os.path.getsize(full) != int(f.get("Size")):
            bad.append(name)
            continue
        file_hash = next((f.find(ns + "FileHash") for ns in BLOCKMAP_NS if f.find(ns + "FileHash") is not None), None)
        if file_hash is not None:
            with open(full, "rb") as fh:
                digest = hashlib.sha256()
                for chunk in iter(lambda: fh.read(1 << 20), b""):
                    digest.update(chunk)
            if digest.digest() != base64.b64decode(file_hash.get("Hash")):
                bad.append(name)
                continue
        else:
            blocks = [b for ns in BLOCKMAP_NS for b in f.iter(ns + "Block")]
            with open(full, "rb") as fh:
                if any(hashlib.sha256(fh.read(65536)).digest() != base64.b64decode(b.get("Hash")) for b in blocks):
                    bad.append(name)
                    continue
        ok += 1
        if i % 5000 == 0:
            print("  checked %d/%d files" % (i, len(files)), flush=True)
    print("verified %d files, %d modified, %d missing" % (ok, len(bad), len(missing)))
    for name in (bad + missing)[:20]:
        print("  problem: %s" % name)
    sys.exit(1 if bad or missing else 0)


def vclibs(source, dest):
    os.makedirs(dest, exist_ok=True)
    copied = []
    if os.path.isdir(source):
        for name in os.listdir(source):
            if name.lower().endswith("_app.dll"):
                shutil.copyfile(os.path.join(source, name), os.path.join(dest, name))
                copied.append(name)
    else:
        with zipfile.ZipFile(source) as z:
            for info in z.infolist():
                name = os.path.basename(info.filename)
                if name.lower().endswith("_app.dll") and "/" not in info.filename.strip("/"):
                    with z.open(info) as src, open(os.path.join(dest, name), "wb") as out:
                        shutil.copyfileobj(src, out)
                    copied.append(name)
    if not any(n.lower() == "vccorlib140_app.dll" for n in copied):
        sys.exit("no vccorlib140_app.dll found in %s: this does not look like the x64 Microsoft.VCLibs.140.00 package" % source)
    print("copied %d VC++ runtime DLLs: %s" % (len(copied), " ".join(sorted(copied))))


# ---- framework packages ----

def strip_comments(xml):
    """The manifest without its XML comments: a commented-out <PackageDependency> or extension isn't declared."""
    return re.sub(r"<!--.*?-->", "", xml, flags=re.S)


def read_manifest(path, **kw):
    with open(path, encoding="utf-8", **kw) as f:
        return strip_comments(f.read())


def manifest_identity(manifest):
    ident = re.search(r"<Identity\b([^>]*)>", manifest)
    if not ident:
        return None
    attrs = dict(re.findall(r'(\w+)="([^"]*)"', ident.group(1)))
    framework = re.search(r"<Framework>\s*true\s*</Framework>", manifest, re.I) is not None
    return attrs.get("Name"), attrs.get("Version", "0"), attrs.get("ProcessorArchitecture", "neutral").lower(), framework


def safe_folder_name(name):
    """Can a name read from a package be a folder of its own in another one? Not with a separator or a drive in it, and
    not "", ".", ".." or a hidden one."""
    return bool(name) and not name.startswith(".") and not re.search(r"[/\\:\x00-\x1f]", name)


def check_package_name(source, name):
    if not safe_folder_name(name):
        sys.exit("%s: %r can't be a package's name" % (source, name))


def version_key(version):
    return tuple(int(p) if p.isdigit() else 0 for p in version.split("."))


store_locks = set()   # the stores this process has locked


def one_at_a_time(function):
    """for a function (what, store) that puts something into the store: another process doing so is waited for, and what
    it put there is found. Without locks (some network folders) it is as without this."""
    @functools.wraps(function)
    def locked(what, store):
        import fcntl
        path = os.path.join(os.path.realpath(store), ".lock")
        if path in store_locks:
            return function(what, store)
        try:
            os.makedirs(store, exist_ok=True)
            lock = open(path, "a")
        except OSError:
            return function(what, store)
        with lock:   # (closing it unlocks it)
            with contextlib.suppress(OSError):
                fcntl.flock(lock, fcntl.LOCK_EX)
            store_locks.add(path)
            try:
                return function(what, store)
            finally:
                store_locks.discard(path)
    return locked


@one_at_a_time
def import_one(source, store):
    """Import one framework package (folder or .appx/.msix); returns its store folder name, or None."""
    if os.path.isdir(source):
        path = manifest_path(source)
        if not os.path.exists(path):
            return None
        manifest = open(path, encoding="utf-8", errors="replace").read()
    else:
        try:
            with zipfile.ZipFile(source) as z:
                manifest = z.read("AppxManifest.xml").decode("utf-8", "replace")
        except (zipfile.BadZipFile, KeyError, OSError):
            return None
    ident = manifest_identity(manifest)
    if not ident or not ident[3] or ident[2] not in ("x64", "x86", "arm", "neutral"):
        return None   # not a framework, or an ARM64 one (32-bit ARM ones serve ARM apps, which wowarmhw runs)
    name, version, arch, _ = ident
    folder = "%s_%s_%s" % (name, version, arch)
    if not safe_folder_name(name) or not safe_folder_name(folder):
        print("%s: %r can't be a framework package's name" % (source, folder), file=sys.stderr)
        return None
    dest = os.path.join(store, folder)
    if os.path.exists(manifest_path(dest)):
        return folder
    tmp = dest + ".tmp"
    shutil.rmtree(tmp, ignore_errors=True)
    if os.path.isdir(source):
        shutil.copytree(source, tmp, symlinks=False)
    else:
        with zipfile.ZipFile(source) as z:
            for info in z.infolist():
                target = os.path.normpath(os.path.join(tmp, info.filename.replace("%20", " ")))
                if not target.startswith(os.path.normpath(tmp) + os.sep) or info.is_dir():
                    continue   # nothing outside the folder
                os.makedirs(os.path.dirname(target), exist_ok=True)
                with z.open(info) as src, open(target, "wb") as out:
                    shutil.copyfileobj(src, out)
    move(tmp, dest)
    return folder


def import_frameworks(source, store):
    os.makedirs(store, exist_ok=True)
    candidates = [source]
    if os.path.isdir(source) and not os.path.exists(manifest_path(source)):
        candidates = [os.path.join(source, n) for n in sorted(os.listdir(source))]
    imported = []
    for path in candidates:
        if os.path.isdir(path) or path.lower().endswith((".appx", ".msix")):
            folder = import_one(path, store)
            if folder:
                imported.append(folder)
        elif path.lower().endswith(".dll") and os.path.basename(path).lower() in SYSTEM_DLLS:
            # Windows system DLLs a framework needs but doesn't carry (mrt100.dll, .NET Native's runtime service)
            os.makedirs(os.path.join(store, "system"), exist_ok=True)
            shutil.copyfile(path, os.path.join(store, "system", os.path.basename(path).lower()))
            imported.append("system/" + os.path.basename(path).lower())
    for folder in imported:
        print("framework %s" % folder)
    if not imported and os.path.exists(source):
        print("no x64 framework packages found in %s" % source, file=sys.stderr)


# from C:\Windows\System32, needed by framework packages: .NET Native's mrt100_app.dll calls mrt100.dll at start
SYSTEM_DLLS = {"mrt100.dll": "Microsoft.NET.Native.Runtime."}


def framework_lookup(name, minimum):
    """(name, min version) to look for in the store: a Windows Phone 8.1 app's phone build of a framework
    (Microsoft.VCLibs.120.00.Phone) is the same runtime as the PC's, whose version numbers are lower, so any version of
    the PC's does"""
    if name.endswith(".Phone"):
        return name[:-len(".Phone")], "0"
    return name, minimum


def matched_frameworks(package_dir, store):
    """[(name, min version, store folder or None)] for the package's dependencies"""
    manifest = read_manifest(manifest_path(package_dir))
    app_arch = (manifest_identity(manifest) or (0, 0, "x64"))[2]
    want = app_arch if app_arch in ("x86", "arm") else "x64"
    have = os.listdir(store) if os.path.isdir(store) else []
    result = []
    for dep in re.findall(r"<PackageDependency\b([^>]*)>", manifest):
        attrs = dict(re.findall(r'(\w+)="([^"]*)"', dep))
        name, minimum = attrs.get("Name"), attrs.get("MinVersion", "0")
        look, look_min = framework_lookup(name, minimum)
        best = None
        for folder in have:
            if folder.endswith(".tmp") or not folder.startswith(look + "_"):
                continue
            rest = folder[len(look) + 1:].rsplit("_", 1)
            if len(rest) != 2 or rest[0].count(".") != 3 or version_key(rest[0]) < version_key(look_min):
                continue
            if rest[1] not in (want, "neutral"):
                continue
            if best is None or version_key(rest[0]) > version_key(best[1]):
                best = (folder, rest[0])
        result.append((name, minimum, best[0] if best else None))
    return result


# Framework packages with public downloads from Microsoft: name -> {architecture: (version, URL, file inside it or None,
# SHA-256 of the .appx)}. The VC++ runtimes 140 come from winget's dependency bundle on GitHub, VCLibs 120 (Windows 8.1
# apps) from the Win10_LTSC_VP9_Installer repository, which keeps Microsoft's own signed packages (pinned to a commit),
# VCLibs 110 (Windows 8 apps) from archive.org's copies of Microsoft's packages (ARM: open-rt.party's), the others from Microsoft's NuGet
# packages on nuget.org; only the .appx is read out of the archives (HTTP range requests), not the whole archive.
# x86 apps need the x86 packages. scripts/check-downloads.sh checks every one. wine-pogue's downloads.txt (the main
# branch of pogue-data, else of wine-pogue: see load_downloads) is tried first: it can add sources, replace a moved file or offer a newer version.
WINGET_DEPS = "https://github.com/microsoft/winget-cli/releases/download/v1.29.380/DesktopAppInstaller_Dependencies.zip"
NUGET = "https://api.nuget.org/v3-flatcontainer/"
JNHUB = "https://raw.githubusercontent.com/adheus/jnhub/e990b329e7bb084e1b1a26566105db2150432a2c/JNHub/JNHub/AppPackages/JNHub_1.2.0.0_Test/Dependencies/"
LTSC_REPO = "https://raw.githubusercontent.com/M1k3G0/Win10_LTSC_VP9_Installer/1e9dc2df28527df2de01786148690966e0596799/"
ARCHIVE_ORG = "https://archive.org/download/"
OPEN_RT = "https://files.open-rt.party/Software/Redistributables/VCLibs/"
FRAMEWORK_DOWNLOADS = {
    "Microsoft.VCLibs.110.00": {   # Windows 8 apps: Microsoft's signed packages kept on archive.org (the hash is checked)
        "x64": ("11.0.51106.1", ARCHIVE_ORG + "microsoft.-vclibs.-110.00-11.0.51106.1-x-64-8wekyb-3d-8bbwe_202305/"
                "Microsoft.VCLibs.110.00_11.0.51106.1_x64__8wekyb3d8bbwe.zip",
                "Microsoft.VCLibs.110.00_11.0.51106.1_x64__8wekyb3d8bbwe.Appx",
                "b3383e6543e9ad90968143347f2ec5cb7b1e24acdd1c797af4a1ba98df98ae85"),
        "x86": ("11.0.51106.1", ARCHIVE_ORG + "VCLibs/VCLibs.zip", "VClibs/Visual C++ 2012 VCLibs 110 x86.appx",
                "22d49fa295486e0955a305bea65cfa4ff5d154d296878a1c577ec5507b602c9c"),
        # ARM (Windows RT apps): the open-rt.party Windows RT community's copy of Microsoft's signed package
        "arm": ("11.0.51106.1", OPEN_RT + "Microsoft.VCLibs.110.00_11.0.51106.1_arm__8wekyb3d8bbwe.Appx", None,
                "a9b5ee9723b9d41a58e084312a132f7a28f32fb17cae6360d4a2643eae8aa0e9"),
    },
    "Microsoft.VCLibs.120.00": {
        "x64": ("12.0.21005.1", LTSC_REPO + "Microsoft.VCLibs.120.00_12.0.21005.1_x64__8wekyb3d8bbwe.appx", None,
                "64dd765b88d1983c09ebb33dc631bdfefb415f45f29177ab423bbc12c506e64f"),
        "x86": ("12.0.21005.1", LTSC_REPO + "Microsoft.VCLibs.120.00_12.0.21005.1_x86__8wekyb3d8bbwe.appx", None,
                "f1302e899f015818b1b807f7a1dc44c221c184e3f34a19fe81b5874d4ab974bd"),
        # ARM (Windows Phone 8.1 and Windows RT 8.1 apps; it also stands in for Microsoft.VCLibs.120.00.Phone): the
        # open-rt.party Windows RT community's copy of Microsoft's signed package
        "arm": ("12.0.21005.1", OPEN_RT + "Microsoft.VCLibs.120.00_12.0.21005.1_arm__8wekyb3d8bbwe.appx", None,
                "3ab962f9e857f74ea533627d1b070a5a71fb423acedca45ecbff5c62719ea7e6"),
    },
    "Microsoft.VCLibs.140.00": {
        "x64": ("14.0.33519.0", WINGET_DEPS, "x64/Microsoft.VCLibs.140.00_14.0.33519.0_x64.appx",
                "9c17b521f9d690a1f504da5108ed6eec5669eb3a8fd1331eef43e40d84e74283"),
        "x86": ("14.0.33519.0", WINGET_DEPS, "x86/Microsoft.VCLibs.140.00_14.0.33519.0_x86.appx",
                "7ba6ea7bc32cd58b7e0683da588796086accfb74efb7a3e525e9f8014d2ad663"),
    },
    "Microsoft.VCLibs.140.00.UWPDesktop": {
        "x64": ("14.0.33728.0", WINGET_DEPS, "x64/Microsoft.VCLibs.140.00.UWPDesktop_14.0.33728.0_x64.appx",
                "077a3d1a5d0622bd3004dca85f5e192d6e98ec79b83d4aa06766759ea6c09c3d"),
        "x86": ("14.0.33728.0", WINGET_DEPS, "x86/Microsoft.VCLibs.140.00.UWPDesktop_14.0.33728.0_x86.appx",
                "596c7175c0b0fa27ed292a44f4681f687720a77e34e007bf6c403d1940e46005"),
    },
    "Microsoft.UI.Xaml.2.0": {   # WinUI 2.0 (Paint 3D); each WinUI 2 minor version is a framework of its own
        "x64": ("2.1810.18003.0", NUGET + "microsoft.ui.xaml/2.0.181018003/microsoft.ui.xaml.2.0.181018003.nupkg",
                "tools/AppX/x64/Release/Microsoft.UI.Xaml.2.0.appx",
                "37cd52ad7afd16c3d7a860fb280706a12e62124f30646474964c9713575093bb"),
        "x86": ("2.1810.18003.0", NUGET + "microsoft.ui.xaml/2.0.181018003/microsoft.ui.xaml.2.0.181018003.nupkg",
                "tools/AppX/x86/Release/Microsoft.UI.Xaml.2.0.appx",
                "2b7873ca9788ab128a2fcda127e164c6aab302f6b624ad33947c3ddfef7c44da"),
    },
    "Microsoft.UI.Xaml.2.8": {
        "x64": ("8.2501.31001.0", NUGET + "microsoft.ui.xaml/2.8.7/microsoft.ui.xaml.2.8.7.nupkg",
                "tools/AppX/x64/Release/Microsoft.UI.Xaml.2.8.appx",
                "1421dba0b7f1da87e6ad52e17c25d38bcd2159bd7f91c85034cfa837238abaaa"),
        "x86": ("8.2501.31001.0", NUGET + "microsoft.ui.xaml/2.8.7/microsoft.ui.xaml.2.8.7.nupkg",
                "tools/AppX/x86/Release/Microsoft.UI.Xaml.2.8.appx",
                "a8fbd7e1c5db042061fa7916127f603f773ff23d6d3a120a66ca1174c9d80540"),
    },
    # WinUI 3 / Windows App SDK apps (Notepad, Paint, the Clock's widgets): the Windows App Runtime framework package,
    # from Microsoft's NuGet package of it (only the .msix is read out of the archive)
    "Microsoft.WindowsAppRuntime.1.8": {
        "x64": ("8000.994.2142.0", NUGET + "microsoft.windowsappsdk.runtime/1.8.260921001/microsoft.windowsappsdk.runtime.1.8.260921001.nupkg",
                "tools/MSIX/win10-x64/Microsoft.WindowsAppRuntime.1.8.msix",
                "07af369968cd15c56a7fc8865b7190643a7adef49b8191752ff17094e4efe504"),
        "x86": ("8000.994.2142.0", NUGET + "microsoft.windowsappsdk.runtime/1.8.260921001/microsoft.windowsappsdk.runtime.1.8.260921001.nupkg",
                "tools/MSIX/win10-x86/Microsoft.WindowsAppRuntime.1.8.msix",
                "0af2a0e5fd6ed43d46240f930a5fdc6fcab46da5acf10fa12c4a7aee0fc9a74c"),
    },
    "Microsoft.WindowsAppRuntime.2": {
        "x64": ("2.7.2.0", NUGET + "microsoft.windowsappsdk.runtime/2.7.2/microsoft.windowsappsdk.runtime.2.7.2.nupkg",
                "tools/MSIX/win10-x64/Microsoft.WindowsAppRuntime.2.msix",
                "4ff1580cb977007b4b55c636efbccf4ade7da5e94c0ec7e0f267d16d2ce0f092"),
        "x86": ("2.7.2.0", NUGET + "microsoft.windowsappsdk.runtime/2.7.2/microsoft.windowsappsdk.runtime.2.7.2.nupkg",
                "tools/MSIX/win10-x86/Microsoft.WindowsAppRuntime.2.msix",
                "594578f2a6fc25fe03fc26b37010b5c31ee796935c54f22cbc59f3db5c9dac3a"),
    },
    "Microsoft.Advertising.Xaml": {
        "x64": ("10.1811.1.0",
                NUGET + "microsoft.advertising.xaml/10.1811.22001/"
                "microsoft.advertising.xaml.10.1811.22001.nupkg",
                "SDK/Windows%20Kits/10/ExtensionSDKs/Microsoft.Advertising.Xaml/10.0/Appx/x64/Microsoft.Advertising.Xaml.x64.10.0.appx",
                "01f4a38b4f203b49287fbe2664f609446e90842765d27666f8fa2c3204981710"),
        "x86": ("10.1811.1.0",
                NUGET + "microsoft.advertising.xaml/10.1811.22001/"
                "microsoft.advertising.xaml.10.1811.22001.nupkg",
                "SDK/Windows%20Kits/10/ExtensionSDKs/Microsoft.Advertising.Xaml/10.0/Appx/x86/Microsoft.Advertising.Xaml.x86.10.0.appx",
                "4257009c262848cefca60aa6c492e89cf8a76b41155ac4590e9ef613530b0ca6"),
    },
    "Microsoft.Services.Store.Engagement": {
        "x64": ("10.0.23012.0",
                NUGET + "microsoft.services.store.engagement/10.2307.3001/"
                "microsoft.services.store.engagement.10.2307.3001.nupkg",
                "SDK/Windows%20Kits/10/ExtensionSDKs/Microsoft.Services.Store.Engagement/10.0/Appx/x64/Microsoft.Services.Store.Engagement.x64.10.0.appx",
                "b6a50a8155bafd82727b5d5d1a3db513e8e972e3a08740f7cd241a5b474eb328"),
        "x86": ("10.0.23012.0",
                NUGET + "microsoft.services.store.engagement/10.2307.3001/"
                "microsoft.services.store.engagement.10.2307.3001.nupkg",
                "SDK/Windows%20Kits/10/ExtensionSDKs/Microsoft.Services.Store.Engagement/10.0/Appx/x86/Microsoft.Services.Store.Engagement.x86.10.0.appx",
                "06394f4dae46b7e110e919b671dc39400b4dc1fee5e0aead4ae07cd770ed69cd"),
    },
    # .NET Native Framework.1.2 (Visual Studio 2015 apps, 2015-2016): not on NuGet (it starts at 1.5); a copy of Microsoft's
    # signed package kept in an app's published sources
    "Microsoft.NET.Native.Framework.1.2": {
        "x64": ("1.2.23231.0", JNHUB + "x64/Microsoft.NET.Native.Framework.1.2.appx", None,
                "dc10859d1e40a5ca3ebc01e64a9e13c9a4a547243a342122f4d2a84224d73d1d"),
        "x86": ("1.2.23231.0", JNHUB + "x86/Microsoft.NET.Native.Framework.1.2.appx", None,
                "4570b19abe303a4c6bff0690ae3772a2d544cc4785c05c34c0d66ee99c040ca7"),
        "arm": ("1.2.23231.0", JNHUB + "ARM/Microsoft.NET.Native.Framework.1.2.appx", None,
                "feff5e77779937f91b6a70b9317c355d5242150f6448cc82d2096206486f1f8f"),
    },
    # .NET Native Runtime.1.1 (Visual Studio 2015 apps, 2015-2016): not on NuGet (it starts at 1.5); a copy of Microsoft's
    # signed package kept in an app's published sources
    "Microsoft.NET.Native.Runtime.1.1": {
        "x64": ("1.1.23406.0", JNHUB + "x64/Microsoft.NET.Native.Runtime.1.1.appx", None,
                "7c9c066a94156c094fb13fcb285448ec13489e28c782237af5e9453569e4286e"),
        "x86": ("1.1.23406.0", JNHUB + "x86/Microsoft.NET.Native.Runtime.1.1.appx", None,
                "c284cf5576915464a05b6f74a5a5d11a537d88f94c5f1b533a264306eaa17e27"),
        "arm": ("1.1.23406.0", JNHUB + "ARM/Microsoft.NET.Native.Runtime.1.1.appx", None,
                "4009f90efe734bc91c68c450e5d4f2d154e564421d2b8363b2b1825bfc110d60"),
    },
    "Microsoft.NET.Native.Framework.1.6": {
        "x64": ("1.6.27413.0",
                NUGET + "microsoft.net.native.sharedlibrary-x64/1.6.4/"
                "microsoft.net.native.sharedlibrary-x64.1.6.4.nupkg",
                "tools/SharedLibrary/ret/Native/Microsoft.NET.Native.Framework.1.6.appx",
                "667eb2e456b65de651b3a67bd34c3a1e0b343d6deb0be2ed733fb4d2e6524c9e"),
        "x86": ("1.6.27413.0",
                NUGET + "microsoft.net.native.sharedlibrary-x86/1.6.4/"
                "microsoft.net.native.sharedlibrary-x86.1.6.4.nupkg",
                "tools/SharedLibrary/ret/Native/Microsoft.NET.Native.Framework.1.6.appx",
                "caa700ead219d3b7b4bdc4add7f2a94c5ea51db24be5f1d569a8c51dda38e7fe"),
    },
    "Microsoft.NET.Native.Framework.1.7": {
        "x64": ("1.7.27413.0",
                NUGET + "microsoft.net.native.sharedlibrary-x64/1.7.3/"
                "microsoft.net.native.sharedlibrary-x64.1.7.3.nupkg",
                "tools/SharedLibrary/ret/Native/Microsoft.NET.Native.Framework.1.7.appx",
                "8ae47a272034c1bdf41f93e30d5bed092965af4ed70963a37ff2ed54ed1160e7"),
        "x86": ("1.7.27413.0",
                NUGET + "microsoft.net.native.sharedlibrary-x86/1.7.3/"
                "microsoft.net.native.sharedlibrary-x86.1.7.3.nupkg",
                "tools/SharedLibrary/ret/Native/Microsoft.NET.Native.Framework.1.7.appx",
                "7cdbdb48280f5df15a9bb37b31cb4c5b808aac02add317e2155bac5b20477895"),
    },
    "Microsoft.NET.Native.Framework.2.0": {
        "x64": ("2.0.27427.0",
                NUGET + "microsoft.net.native.sharedlibrary-x64/2.0.3/"
                "microsoft.net.native.sharedlibrary-x64.2.0.3.nupkg",
                "tools/SharedLibrary/ret/Native/Microsoft.NET.Native.Framework.2.0.appx",
                "bd56c281578a352d0e5aceeb03d972c3ab653bc4457d6be6db32c1022ec9767e"),
        "x86": ("2.0.27427.0",
                NUGET + "microsoft.net.native.sharedlibrary-x86/2.0.3/"
                "microsoft.net.native.sharedlibrary-x86.2.0.3.nupkg",
                "tools/SharedLibrary/ret/Native/Microsoft.NET.Native.Framework.2.0.appx",
                "5adb70b8951a1e7745158e68029cf71c5277e5f07f0ab79c0290528b763ed294"),
    },
    "Microsoft.NET.Native.Framework.2.1": {
        "x64": ("2.1.27427.0",
                NUGET + "runtime.win10-x64.microsoft.net.native.sharedlibrary/2.1.11/"
                "runtime.win10-x64.microsoft.net.native.sharedlibrary.2.1.11.nupkg",
                "tools/SharedLibrary/ret/Native/Microsoft.NET.Native.Framework.2.1.appx",
                "8e4d2c2c6a450201a000c0fa14f4ea61ceeff55d5b313cc6150b59dd640d110c"),
        "x86": ("2.1.27427.0",
                NUGET + "runtime.win10-x86.microsoft.net.native.sharedlibrary/2.1.11/"
                "runtime.win10-x86.microsoft.net.native.sharedlibrary.2.1.11.nupkg",
                "tools/SharedLibrary/ret/Native/Microsoft.NET.Native.Framework.2.1.appx",
                "e46685f6660c197fcb714f1c97f2b0d9c9fd138d14934001e9f372fb70f13040"),
    },
    "Microsoft.NET.Native.Runtime.1.6": {
        "x64": ("1.6.24903.0",
                NUGET + "microsoft.net.native.compiler/1.6.6/"
                "microsoft.net.native.compiler.1.6.6.nupkg",
                "tools/Runtime/x64/Microsoft.NET.Native.Runtime.1.6.appx",
                "613d74252f2680f0170220ae2808fab98c6bf181712eb3e7dad0df836ff4cc59"),
        "x86": ("1.6.24903.0",
                NUGET + "microsoft.net.native.compiler/1.6.6/"
                "microsoft.net.native.compiler.1.6.6.nupkg",
                "tools/Runtime/x86/Microsoft.NET.Native.Runtime.1.6.appx",
                "a43b96295e82ca04a4fc4acc6c21725d7f48535c7d5d99382b561e425007c624"),
    },
    "Microsoft.NET.Native.Runtime.1.7": {
        "x64": ("1.7.25531.0",
                NUGET + "microsoft.net.native.compiler/1.7.6/"
                "microsoft.net.native.compiler.1.7.6.nupkg",
                "tools/Runtime/x64/Microsoft.NET.Native.Runtime.1.7.appx",
                "f1e3b0ae4bf6bcc6fb450153490917e4328dce6332e05236beb0e255a5f9b95b"),
        "x86": ("1.7.25531.0",
                NUGET + "microsoft.net.native.compiler/1.7.6/"
                "microsoft.net.native.compiler.1.7.6.nupkg",
                "tools/Runtime/x86/Microsoft.NET.Native.Runtime.1.7.appx",
                "f6e077d46f42c6815412bd5b716945ab3331e6818ed057caa0f3bb605902f481"),
    },
    "Microsoft.NET.Native.Runtime.2.0": {
        "x64": ("2.0.25709.0",
                NUGET + "microsoft.net.native.compiler/2.0.6/"
                "microsoft.net.native.compiler.2.0.6.nupkg",
                "tools/Runtime/x64/Microsoft.NET.Native.Runtime.2.0.appx",
                "36fee67caa19bf12f1b7e318dc7fb0d2b3f6ef14ccfb08a5a13190327d70c023"),
        "x86": ("2.0.25709.0",
                NUGET + "microsoft.net.native.compiler/2.0.6/"
                "microsoft.net.native.compiler.2.0.6.nupkg",
                "tools/Runtime/x86/Microsoft.NET.Native.Runtime.2.0.appx",
                "de42990404385cc94048cabf4f26409a8a0bb1232401c2d47a2f0285575c4ad9"),
    },
    "Microsoft.NET.Native.Runtime.2.1": {
        "x64": ("2.1.26424.0",
                NUGET + "runtime.win10-x64.microsoft.net.native.compiler/2.1.11/"
                "runtime.win10-x64.microsoft.net.native.compiler.2.1.11.nupkg",
                "tools/Runtime/x64/Microsoft.NET.Native.Runtime.2.1.appx",
                "b4b4dee87febf5fdd45f56472422d584d46b34b25755017274051fdbc61de7bd"),
        "x86": ("2.1.26424.0",
                NUGET + "runtime.win10-x86.microsoft.net.native.compiler/2.1.11/"
                "runtime.win10-x86.microsoft.net.native.compiler.2.1.11.nupkg",
                "tools/Runtime/x86/Microsoft.NET.Native.Runtime.2.1.appx",
                "a52b9e26498c9bd44719fc5b20a57d5be1c3aead337267e2a349d5057afbc11b"),
    },
    "Microsoft.NET.Native.Framework.2.2": {
        "x64": ("2.2.29512.0",
                NUGET + "runtime.win10-x64.microsoft.net.native.sharedlibrary/2.2.8-rel-29512-01/"
                "runtime.win10-x64.microsoft.net.native.sharedlibrary.2.2.8-rel-29512-01.nupkg",
                "tools/SharedLibrary/ret/Native/Microsoft.NET.Native.Framework.2.2.appx",
                "c195047f4af9c3ff3d92c40e55a901cf7cfa08a679b8ca2543bb104bab2f7ff1"),
        "x86": ("2.2.29512.0",
                NUGET + "runtime.win10-x86.microsoft.net.native.sharedlibrary/2.2.8-rel-29512-01/"
                "runtime.win10-x86.microsoft.net.native.sharedlibrary.2.2.8-rel-29512-01.nupkg",
                "tools/SharedLibrary/ret/Native/Microsoft.NET.Native.Framework.2.2.appx",
                "e4c5dff287b59e27eb9da6ccd02ed1c76d3f6001eceb0f20e71eebd507b3aad2"),
    },
    "Microsoft.NET.Native.Runtime.2.2": {
        "x64": ("2.2.28604.0",
                NUGET + "runtime.win10-x64.microsoft.net.native.compiler/2.2.9-rel-29512-01/"
                "runtime.win10-x64.microsoft.net.native.compiler.2.2.9-rel-29512-01.nupkg",
                "tools/Runtime/x64/Microsoft.NET.Native.Runtime.2.2.appx",
                "27fae660d8c609e020703bb463b6601e62811dc75db19975bcb7d68d959b527d"),
        "x86": ("2.2.28604.0",
                NUGET + "runtime.win10-x86.microsoft.net.native.compiler/2.2.9-rel-29512-01/"
                "runtime.win10-x86.microsoft.net.native.compiler.2.2.9-rel-29512-01.nupkg",
                "tools/Runtime/x86/Microsoft.NET.Native.Runtime.2.2.appx",
                "ec7e811dca0cb511c69859c65aa1d94ccd5cc3cab3ec7f9d6bab95abb03149a8"),
    },
}


# pogue-data' copy first, then wine-pogue's own (kept the same for releases before pogue17)
DOWNLOADS_URLS = ("https://raw.githubusercontent.com/geoffwoollams/pogue-data/main/downloads.txt",
                  "https://raw.githubusercontent.com/geoffwoollams/wine-pogue/main/downloads.txt")
_downloads = None


def pogue_number():
    """the N of the Wine beside this script's -pogueN version (a runner's share/wine/uwp), 0 when unknown"""
    import subprocess
    here = os.path.dirname(os.path.abspath(__file__))
    for wine in (os.path.join(here, "..", "..", "..", "bin", "wine"),
                 os.path.join(here, "..", "build", "wine-root", "usr", "local", "bin", "wine")):
        try:
            out = subprocess.run([wine, "--version"], capture_output=True, text=True, timeout=10).stdout
        except (OSError, subprocess.SubprocessError):
            continue
        m = re.search(r"-pogue(\d+)", out)
        if m:
            return int(m.group(1))
    return 0


def parse_downloads(text):
    """downloads.txt lines: name version sha256 min-pogue source...; a source is (url, member in a ZIP or None)"""
    entries = []
    for line in text.splitlines():
        t = line.split()
        if len(t) < 5 or t[0].startswith("#") or not re.fullmatch(r"[0-9a-f]{64}", t[2]) or not t[3].isdigit():
            continue
        sources = [(x.split("#", 1)[0], urllib.parse.unquote(x.split("#", 1)[1])) if "#" in x else (x, None)
                   for x in t[4:] if x.startswith("https://")]
        if sources:
            entries.append({"name": t[0], "version": t[1], "sha256": t[2], "min_pogue": int(t[3]), "sources": sources})
    return entries


def load_downloads():
    """wine-pogue's downloads.txt entries meant for this wine-pogue: from ~/.cache/wine-pogue/downloads.txt, fetched
    again when a day old (WINE_POGUE_DOWNLOADS_URL names another copy); [] when it can't be had"""
    global _downloads
    if _downloads is not None:
        return _downloads
    import time
    import urllib.request
    cache = os.path.join(os.environ.get("XDG_CACHE_HOME") or os.path.expanduser("~/.cache"), "wine-pogue")
    path = os.path.join(cache, "downloads.txt")
    try:
        age = time.time() - os.path.getmtime(path)
    except OSError:
        age = None
    offline = os.environ.get("WINE_NO_RUNTIME_DOWNLOADS", "0") not in ("", "0")
    if not offline and (age is None or age > 24 * 3600):
        own = os.environ.get("WINE_POGUE_DOWNLOADS_URL")
        try:
            os.makedirs(cache, exist_ok=True)
            data = None
            for i, url in enumerate((own,) if own else DOWNLOADS_URLS):
                req = urllib.request.Request("%s?day=%d" % (url, time.time() // 86400), headers={"User-Agent": "wine-pogue"})
                try:
                    with urllib.request.urlopen(req, timeout=15) as f:
                        data = f.read()
                    break
                except OSError:
                    if own or i == len(DOWNLOADS_URLS) - 1:
                        raise
            with open(path + ".tmp", "wb") as o:
                o.write(data)
            os.replace(path + ".tmp", path)
        except OSError:
            try:   # not asked again for a day: the last copy, or the built-in addresses, serve until then
                if age is None:
                    with open(path, "w") as o:
                        o.write("# not available\n")
                else:
                    os.utime(path)
            except OSError:
                pass
    try:
        with open(path, encoding="utf-8", errors="replace") as f:
            entries = parse_downloads(f.read())
    except OSError:
        entries = []
    pogue = pogue_number() if any(e["min_pogue"] for e in entries) else 0
    _downloads = [e for e in entries if e["min_pogue"] <= pogue]
    return _downloads


def framework_offers(name, arch):
    """(version, sha256, sources) to try for a framework: downloads.txt's first, then the built-in one"""
    offers = [(e["version"], e["sha256"], e["sources"]) for e in load_downloads()
              if e["name"] == "framework/%s/%s" % (name, arch)][-1:]
    if arch in FRAMEWORK_DOWNLOADS.get(name, {}):
        version, url, member, sha256 = FRAMEWORK_DOWNLOADS[name][arch]
        offers.append((version, sha256, [(url, member)]))
    return offers


def framework_names():
    names = set(FRAMEWORK_DOWNLOADS)
    for e in load_downloads():
        parts = e["name"].split("/")
        if len(parts) == 3 and parts[0] == "framework":
            names.add(parts[1])
    return names


def http_range(url, start, end):
    """bytes start..end (inclusive) of url, and the resource's total size"""
    import urllib.request
    req = urllib.request.Request(url, headers={"Range": "bytes=%d-%d" % (start, end), "User-Agent": "wine-pogue"})
    with urllib.request.urlopen(req, timeout=60) as f:
        if f.status != 206:
            raise OSError("the server doesn't support range requests")
        total = int(f.headers["Content-Range"].rsplit("/", 1)[1])
        out = io.BytesIO()
        copy_reporting(f, out, end - start + 1)
        return out.getvalue(), total


# called with (bytes done, bytes expected) as a download goes, when set (fetch-frameworks' progress)
download_progress = None


def copy_reporting(src, dst, size):
    """copy src to dst in pieces, telling download_progress how far it is"""
    done = 0
    while True:
        chunk = src.read(256 * 1024)
        if not chunk:
            return
        dst.write(chunk)
        done += len(chunk)
        if download_progress and size:
            download_progress(done, size)


def fetch_zip_member(url, member, out):
    """copy one file out of a remote zip into out, reading only the zip's directory and that file"""
    import zlib
    _, total = http_range(url, 0, 0)
    tail, _ = http_range(url, max(0, total - 65557), total - 1)
    i = tail.rfind(b"PK\x05\x06")
    if i < 0:
        raise OSError("not a zip file")
    cd_size, cd_offset = struct.unpack("<II", tail[i + 12:i + 20])
    if cd_offset == 0xffffffff:   # zip64
        j = tail.rfind(b"PK\x06\x06")
        cd_size, cd_offset = struct.unpack("<QQ", tail[j + 40:j + 56])
    cd, _ = http_range(url, cd_offset, cd_offset + cd_size - 1)
    p = 0
    while cd[p:p + 4] == b"PK\x01\x02":
        method, = struct.unpack("<H", cd[p + 10:p + 12])
        crc, csize, usize = struct.unpack("<III", cd[p + 16:p + 28])
        n, e, c = struct.unpack("<HHH", cd[p + 28:p + 34])
        offset, = struct.unpack("<I", cd[p + 42:p + 46])
        if cd[p + 46:p + 46 + n].decode("utf-8", "replace") == member:
            if 0xffffffff in (csize, usize, offset):
                raise OSError("zip64 members aren't supported")
            head, _ = http_range(url, offset, offset + 29)
            ln, le = struct.unpack("<HH", head[26:30])
            start = offset + 30 + ln + le
            data, _ = http_range(url, start, start + csize - 1)
            if method == 8:
                data = zlib.decompress(data, -15)
            elif method != 0:
                raise OSError("unsupported compression %d" % method)
            if len(data) != usize or zlib.crc32(data) != crc:
                raise OSError("%s is damaged" % member)
            with open(out, "wb") as f:
                f.write(data)
            return
        p += 46 + n + e + c
    raise OSError("%s not found" % member)


def fetch_source(url, member, out):
    """download url (or the member of the ZIP there) into out"""
    import urllib.request
    if member:
        fetch_zip_member(url, member, out)
    else:
        req = urllib.request.Request(url, headers={"User-Agent": "wine-pogue"})
        with urllib.request.urlopen(req, timeout=60) as f, open(out, "wb") as o:
            copy_reporting(f, o, int(f.headers.get("Content-Length") or 0))


def download_framework(name, store, arch="x64"):
    """download a framework package (downloads.txt's offer, else the built-in one), check it and import it into the
    store; returns its version, raises when no source gives it"""
    import contextlib
    import tempfile
    offers = framework_offers(name, arch)
    if not offers:
        raise OSError("no %s download of %s" % (arch, name))
    errors = []
    for version, sha256, sources in offers:
        for url, member in sources:
            with tempfile.TemporaryDirectory() as tmp:
                out = os.path.join(tmp, name + ".appx")
                try:
                    fetch_source(url, member, out)
                except Exception as e:
                    errors.append("%s: %s" % (url, e))
                    continue
                with open(out, "rb") as f:
                    digest = hashlib.sha256(f.read()).hexdigest()
                if digest != sha256:
                    errors.append("%s: checksum mismatch (%s)" % (url, digest))
                    continue
                with contextlib.redirect_stdout(io.StringIO()):
                    import_frameworks(out, store)
                return version
    raise OSError("; ".join(errors))


def download_frameworks(package_dir, store):
    manifest = read_manifest(manifest_path(package_dir))
    arch = "x86" if (manifest_identity(manifest) or (0, 0, "x64"))[2] == "x86" else "x64"
    for name, minimum, folder in matched_frameworks(package_dir, store):
        name, minimum = framework_lookup(name, minimum)
        offered = framework_offers(name, arch)
        if folder or not offered or version_key(offered[0][0]) < version_key(minimum):
            continue
        try:
            print("DOWNLOADED\t%s\t%s" % (name, download_framework(name, store, arch)), flush=True)
        except Exception as e:
            print("FAILED\t%s\t%s" % (name, e), flush=True)


# The .NET runtime for IL-only Windows Runtime apps (Windows 8.x and Windows Phone 8.1 C#/VB apps, UWP apps built
# without .NET Native): Microsoft's CoreCLR 3.1, the last with WinRT interop, which Wine's mscoree starts for them,
# and the Windows Runtime metadata its interop reads (Windows keeps it in System32\WinMetaData; here the Windows SDK's
# per-contract .winmd files). From Microsoft's NuGet packages, whole (the runtime's files are spread over the archive);
# downloads.txt's "clr/<name>" entries come first. Kept in the store's clr folder, installed into each prefix.
CLR_DOWNLOADS = {
    "Microsoft.NETCore.App/x64": ("3.1.32", NUGET + "microsoft.netcore.app.runtime.win-x64/3.1.32/"
                                  "microsoft.netcore.app.runtime.win-x64.3.1.32.nupkg",
                                  "1cefabea41de8d5507bb24add822556ed461a3b603dba636ead819d4df005563"),
    "Microsoft.NETCore.App/x86": ("3.1.32", NUGET + "microsoft.netcore.app.runtime.win-x86/3.1.32/"
                                  "microsoft.netcore.app.runtime.win-x86.3.1.32.nupkg",
                                  "27001f8a7898ab737c3f68a19158a4399bfd692c4d4f3ba02cb6b2c5cd392227"),
    "Microsoft.NETCore.App/arm": ("3.1.32", NUGET + "microsoft.netcore.app.runtime.win-arm/3.1.32/"
                                  "microsoft.netcore.app.runtime.win-arm.3.1.32.nupkg",
                                  "b75fd31753e29a58bbb7c1af652dea544bc9900adcd32911da47f39f622dc002"),
    "WinMetadata/any": ("10.0.26100.7705", NUGET + "microsoft.windows.sdk.contracts/10.0.26100.7705/"
                        "microsoft.windows.sdk.contracts.10.0.26100.7705.nupkg",
                        "00b4b6c7b8b78b176d9b03a0f03f82295d6c489c1174fdf787b9b681da1c243a"),
}
# what an IL-only executable's TargetFrameworkAttribute says when it is a Windows Runtime app (not Windows Phone 8.0
# Silverlight, "WindowsPhone,Version="): the same test as Wine's mscoree
CLR_WINRT_FRAMEWORKS = (b".NETCore,Version=", b"WindowsPhoneApp,Version=")


def clr_offers(key):
    """(version, sha256, sources) to try for one of CLR_DOWNLOADS: downloads.txt's first, then the built-in one"""
    offers = [(e["version"], e["sha256"], e["sources"]) for e in load_downloads() if e["name"] == "clr/" + key][-1:]
    if key in CLR_DOWNLOADS:
        version, url, sha256 = CLR_DOWNLOADS[key]
        offers.append((version, sha256, [(url, None)]))
    return offers


@one_at_a_time
def fetch_clr(key, store):
    """the checked NuGet package of one of CLR_DOWNLOADS in the store's clr folder, downloaded when it isn't there:
    (version, path); raises when no source gives it"""
    folder = os.path.join(store, "clr")
    os.makedirs(folder, exist_ok=True)
    errors = []
    for version, sha256, sources in clr_offers(key):
        path = os.path.join(folder, "%s-%s.nupkg" % (key.replace("/", "-"), version))
        if os.path.exists(path):
            with open(path, "rb") as f:
                if hashlib.sha256(f.read()).hexdigest() == sha256:
                    return version, path
        for url, member in sources:
            try:
                fetch_source(url, member, path + ".part")
                with open(path + ".part", "rb") as f:
                    digest = hashlib.sha256(f.read()).hexdigest()
                if digest != sha256:
                    errors.append("%s: checksum mismatch (%s)" % (url, digest))
                    continue
                os.replace(path + ".part", path)
                return version, path
            except Exception as e:
                errors.append("%s: %s" % (url, e))
            finally:
                if os.path.exists(path + ".part"):
                    os.remove(path + ".part")
    raise OSError("; ".join(errors) or "no download of %s" % key)


# Runtimes that games need and Wine lacks, downloaded from their makers' own addresses in Pogue's first setup (no game
# waits for a download) and installed into a game's prefix only when that game needs them (Pogue reads its imports):
#   - Microsoft's Visual C++ redistributables 2005 to 2022 (x86, x64): the MFC DLLs (mfc80 ... mfc140) are unpacked from
#     them, the C and C++ runtimes are Wine's own;
#   - Visual Basic 5 and 6: the runtime msvbvm50/msvbvm60.dll and the SP6 common controls (mscomctl.ocx ...);
#   - NVIDIA's PhysX legacy system software (PhysXCore.dll ... of every 2.x engine), unpacked from its installer;
#   - Wine Mono, copied into Wine's download cache so Wine installs it without going online;
#   - Microsoft's DirectX June 2010 redistributable, only for the DLLs a game's knownapps entry names.
# Every download is checked against its SHA-256, listed in downloads.txt too ("vcredist/<year>/<arch>", "vb/...",
# "physx/legacy", "mono/x86", "directx/jun2010") and kept whole in the store's folder of its first name part; nothing
# downloaded is ever run: the files are unpacked here (cabinets, MSI tables) and copied into the prefix.
VCREDIST_DOWNLOADS = {
    "2005/x64": ("8.0.50727.6195", "https://download.microsoft.com/download/8/B/4/8B42259F-5D70-43F4-AC2E-4B208FD8D66A/"
                 "vcredist_x64.EXE", "4487570bd86e2e1aac29db2a1d0a91eb63361fcaac570808eb327cd4e0e2240d"),
    "2005/x86": ("8.0.50727.6195", "https://download.microsoft.com/download/8/B/4/8B42259F-5D70-43F4-AC2E-4B208FD8D66A/"
                 "vcredist_x86.EXE", "8648c5fc29c44b9112fe52f9a33f80e7fc42d10f3b5b42b2121542a13e44adfd"),
    "2008/x64": ("9.0.30729.6161", "https://download.microsoft.com/download/5/D/8/5D8C65CB-C849-4025-8E95-C3966CAFD8AE/"
                 "vcredist_x64.exe", "c5e273a4a16ab4d5471e91c7477719a2f45ddadb76c7f98a38fa5074a6838654"),
    "2008/x86": ("9.0.30729.6161", "https://download.microsoft.com/download/5/D/8/5D8C65CB-C849-4025-8E95-C3966CAFD8AE/"
                 "vcredist_x86.exe", "8742bcbf24ef328a72d2a27b693cc7071e38d3bb4b9b44dec42aa3d2c8d61d92"),
    "2010/x64": ("10.0.40219.325", "https://download.microsoft.com/download/1/6/5/165255E7-1014-4D0A-B094-B6A430A6BFFC/"
                 "vcredist_x64.exe", "f3b7a76d84d23f91957aa18456a14b4e90609e4ce8194c5653384ed38dada6f3"),
    "2010/x86": ("10.0.40219.325", "https://download.microsoft.com/download/1/6/5/165255E7-1014-4D0A-B094-B6A430A6BFFC/"
                 "vcredist_x86.exe", "99dce3c841cc6028560830f7866c9ce2928c98cf3256892ef8e6cf755147b0d8"),
    "2012/x64": ("11.0.61030", "https://download.microsoft.com/download/1/6/B/16B06F60-3B20-4FF2-B699-5E9B7962F9AE/VSU_4/"
                 "vcredist_x64.exe", "681be3e5ba9fd3da02c09d7e565adfa078640ed66a0d58583efad2c1e3cc4064"),
    "2012/x86": ("11.0.61030", "https://download.microsoft.com/download/1/6/B/16B06F60-3B20-4FF2-B699-5E9B7962F9AE/VSU_4/"
                 "vcredist_x86.exe", "b924ad8062eaf4e70437c8be50fa612162795ff0839479546ce907ffa8d6e386"),
    "2013/x64": ("12.0.40664.0", "https://download.visualstudio.microsoft.com/download/pr/10912041/"
                 "cee5d6bca2ddbcd039da727bf4acb48a/vcredist_x64.exe",
                 "a4bba7701e355ae29c403431f871a537897c363e215cafe706615e270984f17c"),
    "2013/x86": ("12.0.40664.0", "https://download.visualstudio.microsoft.com/download/pr/10912113/"
                 "5da66ddebb0ad32ebd4b922fd82e8e25/vcredist_x86.exe",
                 "53b605d1100ab0a88b867447bbf9274b5938125024ba01f5105a9e178a3dcdbd"),
    # 2015, 2017, 2019 and 2022 are one runtime (14.x): the newest, at its own versioned address
    "2022/x64": ("14.44.35211.0", "https://download.visualstudio.microsoft.com/download/pr/ced55bd0-7b56-4221-832d-ba87f2f40e8c/"
                 "CC0FF0EB1DC3F5188AE6300FAEF32BF5BEEBA4BDD6E8E445A9184072096B713B/VC_redist.x64.exe",
                 "cc0ff0eb1dc3f5188ae6300faef32bf5beeba4bdd6e8e445a9184072096b713b"),
    "2022/x86": ("14.44.35211.0", "https://download.visualstudio.microsoft.com/download/pr/ced55bd0-7b56-4221-832d-ba87f2f40e8c/"
                 "0C09F2611660441084CE0DF425C51C11E147E6447963C3690F97E0B25C55ED64/VC_redist.x86.exe",
                 "0c09f2611660441084ce0df425c51c11e147e6447963c3690f97e0b25c55ed64"),
}
RUNTIME_DOWNLOADS = {
    "vb/vbrun60": ("6.0.81.69", "https://download.microsoft.com/download/vb60pro/install/6/win98me/en-us/vbrun60.exe",
                   "ab0220420f5af23898b6a29861d0c4e0702990d6048ea9b40dc7935c7d6228db"),
    "vb/msvbvm50": ("5.0.82.44", "https://download.microsoft.com/download/vb50pro/utility/1/win98/EN-US/Msvbvm50.exe",
                    "b5f8ea5b9d8b30822a2be2cdcb89cda99ec0149832659ad81f45360daa6e6965"),
    "vb/controls6": ("6.0.98.40", "https://download.microsoft.com/download/5/6/3/5635d6a9-885e-4c80-a2e7-8a7f4488fbf1/"
                     "VB60SP6-KB2708437-x86-ENU.msi", "350602b2e084b39c97d1394c8594b18e41ef622315d4a9635c5e8ea6aa977b5e"),
    "physx/legacy": ("9.13.0604", "https://us.download.nvidia.com/Windows/9.13.0604/PhysX-9.13.0604-SystemSoftware-Legacy.msi",
                     "2b78df4a9004f5c4220d62c363709e5ac5e2e58df9f2284df0254cbfa4970d91"),
    "mono/x86": ("11.3.0", "https://dl.winehq.org/wine/wine-mono/11.3.0/wine-mono-11.3.0-x86.msi",
                 "df2dfc1665c2511882e7cabd56eafd0c0a3d94e5a7e86f969277f6c189d418d3"),
    "directx/jun2010": ("9.29.1974", "https://download.microsoft.com/download/8/4/A/84A35BF1-DAFE-4AE8-82AF-AD2AE20B6B14/"
                        "directx_Jun2010_redist.exe", "053f76dcbb28802e23341b6a787e3b0791c0fa5c8d4d011b1044172dbf89c73b"),
}


def runtime_table():
    """every pinned runtime download of this file: name -> (version, url, sha256)"""
    table = {"vcredist/" + key: v for key, v in VCREDIST_DOWNLOADS.items()}
    table.update(RUNTIME_DOWNLOADS)
    return table


def runtime_offers(name):
    """(version, sha256, sources) to try for one of runtime_table(): downloads.txt's first, then the built-in one"""
    offers = [(e["version"], e["sha256"], e["sources"]) for e in load_downloads() if e["name"] == name][-1:]
    if name in runtime_table():
        version, url, sha256 = runtime_table()[name]
        offers.append((version, sha256, [(url, None)]))
    return offers


def vcredist_offers(key):
    return runtime_offers("vcredist/" + key)


def runtime_path(name, version, store, url=""):
    ext = os.path.splitext(urllib.parse.urlparse(url).path)[1].lower() if url else ""
    if not ext:
        ext = {"vcredist": ".exe", "vb": ".exe", "physx": ".msi", "mono": ".msi", "directx": ".exe"}.get(name.split("/")[0], "")
        if name == "vb/controls6":
            ext = ".msi"
    return os.path.join(store, name.split("/")[0], "%s-%s%s" % (name.replace("/", "-"), version, ext))


def runtime_cached(name, store):
    """the versions of this runtime already in the store (not checked again: only fetch_runtime does that)"""
    return [v for v, sha, srcs in runtime_offers(name)
            if os.path.exists(runtime_path(name, v, store, srcs[0][0]))]


@one_at_a_time
def fetch_runtime(name, store):
    """the checked file of one of runtime_table() in the store, downloaded when it isn't there: (version, path,
    downloaded); raises when no source gives it"""
    errors = []
    for version, sha256, sources in runtime_offers(name):
        path = runtime_path(name, version, store, sources[0][0])
        os.makedirs(os.path.dirname(path), exist_ok=True)
        if os.path.exists(path):
            with open(path, "rb") as f:
                if hashlib.sha256(f.read()).hexdigest() == sha256:
                    return version, path, False
        for url, member in sources:
            try:
                fetch_source(url, member, path + ".part")
                with open(path + ".part", "rb") as f:
                    digest = hashlib.sha256(f.read()).hexdigest()
                if digest != sha256:
                    errors.append("%s: checksum mismatch (%s)" % (url, digest))
                    continue
                os.replace(path + ".part", path)
                return version, path, True
            except Exception as e:
                errors.append("%s: %s" % (url, e))
            finally:
                if os.path.exists(path + ".part"):
                    os.remove(path + ".part")
    raise OSError("; ".join(errors) or "no download of %s" % name)


def fetch_vcredist(key, store):
    return fetch_runtime("vcredist/" + key, store)


# ---- unpacking: cabinets (MSZIP, LZX, stored) and Windows Installer tables, without running anything ----

LZX_SLOTS = {15: 30, 16: 32, 17: 34, 18: 36, 19: 38, 20: 42, 21: 50}


def lzx_decode(blocks, window_bits, total, stop=None):
    """the LZX data of a cabinet folder (CFDATA blocks: (compressed bytes, uncompressed size)) decoded, with the
    translation of x86 call addresses undone; stops after the frame that reaches stop bytes"""
    slots = LZX_SLOTS[window_bits]
    extra = [0 if i < 4 else min(17, (i - 2) // 2) for i in range(slots)]
    base = [0] * slots
    for i in range(1, slots):
        base[i] = base[i - 1] + (1 << extra[i - 1])
    out = bytearray()
    res = bytearray()
    R0 = R1 = R2 = 1
    main_lens = [0] * (256 + 8 * slots)
    len_lens = [0] * 249
    btype = 0
    remaining = 0
    intel_size = 0
    intel_started = False
    intel_pos = 0
    header_read = False
    raw_odd = False
    main_table = len_table = al_table = None

    def build(lens):
        mx = max(lens) if lens else 0
        if mx == 0:
            return (0, [0])
        table = [0] * (1 << mx)
        code = 0
        for ln in range(1, mx + 1):
            for sym, l in enumerate(lens):
                if l == ln:
                    n = 1 << (mx - ln)
                    start = code << (mx - ln)
                    if start + n > len(table):
                        raise ValueError("bad huffman tree")
                    table[start:start + n] = [(sym << 5) | ln] * n
                    code += 1
            code <<= 1
        return (mx, table)

    for fi, (data, usize) in enumerate(blocks):
        data = bytes(data) + b"\0\0\0\0"
        pos = 0
        bitbuf = 0
        bits = 0
        frame_end = min((fi + 1) * 32768, total)

        def need(n):
            nonlocal bitbuf, bits, pos
            while bits < n:
                bitbuf = (bitbuf << 16) | data[pos] | (data[pos + 1] << 8)
                pos += 2
                bits += 16

        def getbits(n):
            nonlocal bitbuf, bits
            if n == 0:
                return 0
            need(n)
            bits -= n
            v = (bitbuf >> bits) & ((1 << n) - 1)
            bitbuf &= (1 << bits) - 1
            return v

        def decode(tab):
            nonlocal bitbuf, bits
            mx, t = tab
            if mx == 0:
                return t[0] >> 5
            need(mx)
            e = t[(bitbuf >> (bits - mx)) & ((1 << mx) - 1)]
            ln = e & 31
            if ln == 0:
                raise ValueError("bad code")
            bits -= ln
            bitbuf &= (1 << bits) - 1
            return e >> 5

        def read_lens(lens, first, last):
            pt = build([getbits(4) for _ in range(20)])
            x = first
            while x < last:
                z = decode(pt)
                if z == 17:
                    n = getbits(4) + 4
                    lens[x:x + n] = [0] * n
                    x += n
                elif z == 18:
                    n = getbits(5) + 20
                    lens[x:x + n] = [0] * n
                    x += n
                elif z == 19:
                    n = getbits(1) + 4
                    v = (lens[x] - decode(pt)) % 17
                    lens[x:x + n] = [v] * n
                    x += n
                else:
                    lens[x] = (lens[x] - z) % 17
                    x += 1

        while len(out) < frame_end:
            if remaining == 0:
                if not header_read:
                    header_read = True
                    if getbits(1):
                        intel_size = (getbits(16) << 16) | getbits(16)
                btype = getbits(3)
                remaining = (getbits(8) << 16) | getbits(16)
                if btype == 3:
                    raw_odd = remaining % 2 == 1
                    if bits == 0:   # already aligned: a whole padding word
                        pos += 2
                    pos -= (bits // 16) * 2   # whole words unread in the bit buffer go back, the partial one is dropped
                    bits = 0
                    bitbuf = 0
                    R0 = int.from_bytes(data[pos:pos + 4], "little")
                    R1 = int.from_bytes(data[pos + 4:pos + 8], "little")
                    R2 = int.from_bytes(data[pos + 8:pos + 12], "little")
                    pos += 12
                elif btype in (1, 2):
                    if btype == 2:
                        al_table = build([getbits(3) for _ in range(8)])
                    read_lens(main_lens, 0, 256)
                    read_lens(main_lens, 256, 256 + 8 * slots)
                    if main_lens[0xE8]:
                        intel_started = True
                    read_lens(len_lens, 0, 249)
                    main_table = build(main_lens)
                    len_table = build(len_lens)
                else:
                    raise ValueError("bad block type %d" % btype)
            if btype == 3:
                n = min(remaining, frame_end - len(out))
                out += data[pos:pos + n]
                pos += n
                remaining -= n
                if remaining == 0 and raw_odd:   # a block of odd size is padded to a whole 16-bit word
                    pos += 1
                continue
            while len(out) < frame_end and remaining > 0:
                m = decode(main_table)
                if m < 256:
                    out.append(m)
                    remaining -= 1
                    continue
                m -= 256
                mlen = m & 7
                slot = m >> 3
                if mlen == 7:
                    mlen += decode(len_table)
                mlen += 2
                if slot == 0:
                    off = R0
                elif slot == 1:
                    off = R1
                    R1 = R0
                    R0 = off
                elif slot == 2:
                    off = R2
                    R2 = R0
                    R0 = off
                else:
                    e = extra[slot] if slot < slots else 17
                    if slot == 3:
                        off = 1
                    elif btype == 2 and e >= 3:
                        v = (getbits(e - 3) << 3) if e > 3 else 0
                        off = base[slot] - 2 + v + decode(al_table)
                    else:
                        off = base[slot] - 2 + getbits(e)
                    R2 = R1
                    R1 = R0
                    R0 = off
                remaining -= mlen
                if off > len(out):
                    raise ValueError("bad offset")
                s = len(out) - off
                if off >= mlen:
                    out += out[s:s + mlen]
                else:
                    for i in range(mlen):
                        out.append(out[s + i])
            if remaining < 0:
                raise ValueError("block overrun")
        start = fi * 32768
        frame = bytearray(out[start:frame_end])
        if intel_started and intel_size and len(frame) > 10:
            i = 0
            limit = len(frame) - 10
            cur = intel_pos
            while i < limit:
                j = frame.find(b"\xe8", i, limit)
                if j < 0:
                    break
                cur_j = cur + (j - i)
                a = int.from_bytes(frame[j + 1:j + 5], "little", signed=True)
                if -cur_j <= a < intel_size:
                    rel = a - cur_j if a >= 0 else a + intel_size
                    frame[j + 1:j + 5] = rel.to_bytes(4, "little", signed=True)
                i = j + 5
                cur = cur_j + 5
        intel_pos += len(frame)
        res += frame
        if stop is not None and len(res) >= stop:
            break
    return bytes(res)


def cab_members(cab, select):
    """the members of the Microsoft cabinet at the start of cab that select(name) wants: {name: bytes}, decoded as far
    as they need; a cabinet with an unknown compression gives nothing for its members; None if it isn't a cabinet"""
    import zlib
    try:
        if cab[:4] != b"MSCF":
            return None
        size, files_at = struct.unpack("<II", cab[8:12] + cab[16:20])
        folders, files, flags = struct.unpack("<HHH", cab[26:32])
        if size > len(cab) or size < 36 or not folders or not files:
            return None
        if flags & 3:   # a cabinet in a set: names of the neighbours follow
            return {}
        at, rd, fres = 36, 0, 0
        if flags & 4:
            rh, fres, rd = struct.unpack("<HBB", cab[36:40])
            at = 40 + rh
        folder_info = []
        for _ in range(folders):
            folder_info.append(struct.unpack("<IHH", cab[at:at + 8]))
            at += 8 + fres
        wanted = {}   # folder -> [(name, offset, length)]
        at = files_at
        for _ in range(files):
            length, offset, folder = struct.unpack("<IIH", cab[at:at + 10])
            end = cab.index(b"\0", at + 16)
            name = cab[at + 16:end].decode("latin-1")
            at = end + 1
            if folder < folders and select(name):
                wanted.setdefault(folder, []).append((name, offset, length))
        out = {}
        for folder, members in wanted.items():
            first, nblocks, kind = folder_info[folder]
            need = max(o + l for _, o, l in members)
            blocks = []
            at = first
            for _ in range(nblocks):
                packed, plain = struct.unpack("<HH", cab[at + 4:at + 8])
                blocks.append((cab[at + 8 + rd:at + 8 + rd + packed], plain))
                at += 8 + rd + packed
            method = kind & 15
            total = sum(p for _, p in blocks)
            if method == 0:
                whole = b"".join(b for b, _ in blocks)
            elif method == 1:
                parts, last, have = [], b"", 0
                for chunk, plain in blocks:
                    if chunk[:2] != b"CK":
                        raise ValueError("not MSZIP")
                    d = zlib.decompressobj(-15, zdict=last) if last else zlib.decompressobj(-15)
                    piece = d.decompress(chunk[2:]) + d.flush()
                    last = (last + piece)[-32768:]   # the next block may reach back over several short ones
                    parts.append(piece)
                    have += len(piece)
                    if have >= need:
                        break
                whole = b"".join(parts)
            elif method == 3:
                whole = lzx_decode(blocks, (kind >> 8) & 31, total, need)
            else:
                continue
            for n, o, l in members:
                if o + l <= len(whole):
                    out[n] = whole[o:o + l]
        return out
    except (ValueError, struct.error, zlib.error, IndexError, KeyError):
        return {}


def unpack_cabs(data, select, depth=0, descend=None):
    """the files select(name) wants out of every cabinet found in data (an installer executable, an .msi with cabinets
    in it, a cabinet inside a cabinet, up to three deep: the members descend(name) says to look into, by default
    all of them): {name: bytes}"""
    if descend is None:
        descend = lambda n: True
    found = {}
    if data[:8] == b"\xd0\xcf\x11\xe0\xa1\xb1\x1a\xe1":   # an .msi: its cabinets are streams, perhaps in pieces
        try:
            for stream in cfb_streams(data).values():
                if stream[:4] == b"MSCF":
                    found.update(unpack_cabs(stream, select, depth, descend))
            return found
        except (struct.error, IndexError, ValueError):
            pass
    pos = 0
    while True:
        pos = data.find(b"MSCF", pos)
        if pos < 0:
            break
        cab = data[pos:]
        members = cab_members(cab, lambda n: select(n) or (depth < 2 and descend(n)))
        if members is None:
            pos += 4
            continue
        pos += struct.unpack("<I", cab[8:12])[0]
        for name, body in members.items():
            if select(name):
                found[name] = body
            elif depth < 2:
                found.update(unpack_cabs(body, select, depth + 1, descend))
    return found


def cfb_streams(data):
    """{name: bytes} of the streams of an OLE compound file (an .msi is one)"""
    sh = 1 << struct.unpack_from("<H", data, 30)[0]
    msh = 1 << struct.unpack_from("<H", data, 32)[0]
    dirstart, = struct.unpack_from("<I", data, 48)
    cutoff, minifat_start, nminifat, difat_start, ndifat = struct.unpack_from("<IIIII", data, 56)

    def sector(n):
        return data[(n + 1) * sh:(n + 2) * sh]

    difat = list(struct.unpack_from("<109I", data, 76))
    s = difat_start
    for _ in range(ndifat):
        vals = struct.unpack("<%dI" % (sh // 4), sector(s))
        difat += vals[:-1]
        s = vals[-1]
    fat = []
    for f in difat:
        if f < 0xFFFFFFFA:
            fat += struct.unpack("<%dI" % (sh // 4), sector(f))

    def read(start):
        out, n = [], 0
        while start < 0xFFFFFFFA and n <= len(fat):
            out.append(sector(start))
            start = fat[start]
            n += 1
        return b"".join(out)

    dirs = read(dirstart)
    entries = []
    for i in range(len(dirs) // 128):
        e = dirs[i * 128:(i + 1) * 128]
        nlen, typ = struct.unpack_from("<HB", e, 64)
        start, size = struct.unpack_from("<IQ", e, 116)
        entries.append((e[:max(nlen - 2, 0)].decode("utf-16le", "replace"), typ, start, size & 0xffffffff))
    ministream = read(entries[0][2])
    minifat = []
    if nminifat:
        mf = read(minifat_start)
        minifat = struct.unpack("<%dI" % (len(mf) // 4), mf)
    out = {}
    for name, typ, start, size in entries:
        if typ != 2:
            continue
        if size < cutoff:
            buf, c = [], start
            while c < 0xFFFFFFFA and len(buf) < 100000:
                buf.append(ministream[c * msh:(c + 1) * msh])
                c = minifat[c]
            out[name] = b"".join(buf)[:size]
        else:
            out[name] = read(start)[:size]
    return out


def msi_tables(data):
    """the tables of an .msi: {table name: [row dicts]}"""
    alpha = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz._"
    names = {}
    for key, value in cfb_streams(data).items():
        text = key[1:] if key and ord(key[0]) == 0x4840 else key
        s = ""
        for ch in text:
            c = ord(ch)
            if 0x3800 <= c < 0x4800:
                c -= 0x3800
                s += alpha[c & 0x3f] + alpha[(c >> 6) & 0x3f]
            elif 0x4800 <= c < 0x4840:
                s += alpha[c - 0x4800]
            else:
                s += ch
        names[s] = value
    pool, pdata = names["_StringPool"], names["_StringData"]
    wide = 3 if struct.unpack_from("<I", pool, 0)[0] & 0x80000000 else 2
    strings, at = [""], 0
    for p in range(4, len(pool), 4):
        ln, _ = struct.unpack_from("<HH", pool, p)
        strings.append(pdata[at:at + ln].decode("utf-8", "replace"))
        at += ln

    def sidx(buf, p):
        if wide == 3:
            return buf[p] | (buf[p + 1] << 8) | (buf[p + 2] << 16), p + 3
        return buf[p] | (buf[p + 1] << 8), p + 2

    def sget(i):
        return strings[i] if 0 <= i < len(strings) else ""

    cols = names["_Columns"]
    n = len(cols) // (2 * wide + 4)
    p = 0
    tabs, nums, nms, typs = [], [], [], []
    for _ in range(n):
        v, p = sidx(cols, p)
        tabs.append(sget(v))
    for _ in range(n):
        nums.append(struct.unpack_from("<H", cols, p)[0] ^ 0x8000)
        p += 2
    for _ in range(n):
        v, p = sidx(cols, p)
        nms.append(sget(v))
    for _ in range(n):
        typs.append(struct.unpack_from("<H", cols, p)[0] ^ 0x8000)
        p += 2
    defs = {}
    for i in range(n):
        defs.setdefault(tabs[i], []).append((nums[i], nms[i], typs[i]))
    tables = {}
    for table, cd in defs.items():
        if table not in names:
            continue
        cd.sort()
        buf = names[table]
        widths = [wide if ty & 0x0800 else (4 if (ty & 0xff) == 4 else 2) for _, _, ty in cd]
        rows = len(buf) // sum(widths)
        columns, p = [], 0
        for (_, _, ty), w in zip(cd, widths):
            vals = []
            for _ in range(rows):
                if ty & 0x0800:
                    v, p = sidx(buf, p)
                    vals.append(sget(v))
                elif w == 4:
                    v, = struct.unpack_from("<I", buf, p)
                    p += 4
                    vals.append(((v ^ 0x80000000) - 0x80000000) if v else None)
                else:
                    v, = struct.unpack_from("<H", buf, p)
                    p += 2
                    vals.append((v ^ 0x8000) if v else None)
            columns.append(vals)
        tables[table] = [dict(zip([c[1] for c in cd], r)) for r in zip(*columns)]
    return tables


def msi_file_paths(tables, folders):
    """{File key: (folder path, file name)} of an .msi's File table; folders maps a standard folder property
    (ProgramFilesFolder ...) to a path, the others are resolved through the Directory table"""
    directory = {r["Directory"]: r for r in tables.get("Directory", [])}

    def resolve(key, depth=0):
        if key in folders:
            return folders[key]
        row = directory.get(key)
        if row is None or depth > 20:
            return ""
        parent = "" if row["Directory_Parent"] in (None, "", key) else resolve(row["Directory_Parent"], depth + 1)
        name = (row["DefaultDir"] or "").split(":")[0].split("|")[-1]   # "target:source", "short|long"
        if name == ".":
            name = ""
        return parent + ("\\" + name if parent and name else name)

    component = {r["Component"]: r for r in tables.get("Component", [])}
    out = {}
    for r in tables.get("File", []):
        c = component.get(r["Component_"])
        if c is None:
            continue
        out[r["File"]] = (resolve(c["Directory_"]), r["FileName"].split("|")[-1])
    return out


RUNTIME_LABELS = {
    "vcredist": "Visual C++ %s runtime (%s)",
    "vb/vbrun60": "Visual Basic 6 runtime", "vb/msvbvm50": "Visual Basic 5 runtime",
    "vb/controls6": "Visual Basic 6 common controls", "physx/legacy": "NVIDIA PhysX legacy software",
    "mono/x86": "Wine Mono (.NET)", "directx/jun2010": "DirectX June 2010 runtime",
}

# the MFC DLLs of each Visual C++ release: file name -> release (the redistributable's year)
MFC_YEARS = {"80": "2005", "90": "2008", "100": "2010", "110": "2012", "120": "2013", "140": "2022"}
VCREDIST_MFC = {"mfc%s%s%s.dll" % (m, v, u): year for v, year in MFC_YEARS.items() for m in ("", "m") for u in ("", "u")}
# 2005 and 2008 are side-by-side assemblies: a game's manifest asks for Microsoft.VC80.MFC / Microsoft.VC90.MFC
VCREDIST_SXS = ("2005", "2008")


def vcredist_select(year, arch, dlls):
    """the test a cabinet member's name must pass to be one of dlls (or, for 2005 and 2008, their manifest)"""
    dlls = [d.lower() for d in dlls]
    if year in VCREDIST_SXS:
        return lambda n: (n.lower().startswith("manifest.") or
                          any(n.lower().startswith(d + ".") for d in dlls))
    if year == "2022":
        suffix = {"x64": "amd64", "x86": "x86"}[arch]
        return lambda n: n.lower() in {"%s_%s" % (d, suffix) for d in dlls}
    return lambda n: n.lower() in {"f_central_%s_%s" % (d[:-4], arch) for d in dlls}


def vcredist_extract(path, year, arch, dlls):
    """{dll: bytes} of the MFC DLLs named, unpacked from a redistributable file; for 2005 and 2008 also {"<dll>.manifest":
    bytes} of the assembly each belongs to"""
    with open(path, "rb") as f:
        found = unpack_cabs(f.read(), vcredist_select(year, arch, dlls))
    out = {}
    for d in (x.lower() for x in dlls):
        if year in VCREDIST_SXS:
            for name, body in found.items():
                low = name.lower()
                if low.startswith(d + "."):
                    out[d] = body
                    for mname, mbody in found.items():
                        if mname.lower() == "manifest." + low[len(d) + 1:]:
                            out[d + ".manifest"] = mbody
        else:
            member = vcredist_select(year, arch, [d])
            for name, body in found.items():
                if member(name):
                    out[d] = body
    return out


def prefix_folder(drive_c, arch):
    """System32 for 64-bit DLLs; SysWOW64 for 32-bit ones of a 64-bit prefix (System32 in a 32-bit prefix)"""
    win = os.path.join(drive_c, "windows")
    if arch == "x64" or not os.path.isdir(os.path.join(win, "syswow64")):
        return os.path.join(win, "system32")
    return os.path.join(win, "syswow64")


def write_file(path, data):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path + ".part", "wb") as out:
        out.write(data)
    os.replace(path + ".part", path)


def install_sxs(drive_c, dll, data, manifest):
    """put a side-by-side MFC assembly where Wine's loader looks (windows/winsxs): its manifest in winsxs/manifests and
    the DLL in a folder named like it; returns the assembly's name"""
    m = re.search(rb'<assemblyIdentity[^>]*\bname="([^"]+)"[^>]*', manifest)
    ident = m.group(0).decode("latin-1") if m else ""

    def attr(n):
        a = re.search(r'\b%s="([^"]*)"' % n, ident)
        return a.group(1) if a else ""
    name, version, arch, token = attr("name"), attr("version"), attr("processorArchitecture"), attr("publicKeyToken")
    if not (name and version and arch and token):
        return None
    folder = "%s_%s_%s_%s_none_%s" % (arch.lower(), name.lower(), token.lower(), version,
                                      hashlib.sha256((name + version + arch).encode()).hexdigest()[:16])
    sxs = os.path.join(drive_c, "windows", "winsxs")
    write_file(os.path.join(sxs, "manifests", folder + ".manifest"), manifest)
    write_file(os.path.join(sxs, folder, dll), data)
    return name


def install_vcredist(drive_c, store, arch, names):
    """put the MFC DLLs named (mfc110u.dll ... mfc140.dll) of the matching Visual C++ redistributable for this
    architecture into the prefix (System32 for x64, SysWOW64 for x86), unless they are there; the 2005 and 2008 ones
    into winsxs too. Prints INSTALLED/HAVE/FAILED<TAB>name<TAB>version or error; returns False when something failed"""
    ok = True
    folder = prefix_folder(drive_c, arch)
    years = {}
    for n in names:
        year = VCREDIST_MFC.get(n.lower())
        if year:
            years.setdefault(year, set()).add(n.lower())
    for year, wanted in sorted(years.items()):
        if year in VCREDIST_SXS:   # the four DLLs are one assembly
            wanted = {n for n, y in VCREDIST_MFC.items() if y == year}
        missing = sorted(n for n in wanted if not os.path.exists(os.path.join(folder, n)))
        for n in sorted(wanted - set(missing)):
            print("HAVE\t%s\t%s" % (n, arch), flush=True)
        if not missing:
            continue
        try:
            version, path, _ = fetch_vcredist("%s/%s" % (year, arch), store)
            files = vcredist_extract(path, year, arch, missing)
            for n in missing:
                if n not in files:
                    print("FAILED\t%s\tnot in the redistributable" % n, flush=True)
                    ok = False
                    continue
                write_file(os.path.join(folder, n), files[n])
                if year in VCREDIST_SXS and n + ".manifest" in files:
                    install_sxs(drive_c, n, files[n], files[n + ".manifest"])
                print("INSTALLED\t%s\t%s" % (n, version), flush=True)
        except Exception as e:
            print("FAILED\t%s\t%s" % (",".join(missing), e), flush=True)
            ok = False
    return ok


# ---- Visual Basic 5 and 6 ----

VB_RUNTIMES = {"msvbvm60.dll": "vb/vbrun60", "msvbvm50.dll": "vb/msvbvm50"}


def install_vb(drive_c, store, names):
    """put the Visual Basic runtime (msvbvm60.dll, msvbvm50.dll) and the SP6 controls (mscomctl.ocx ...: every one when
    "controls" is named) into SysWOW64 (VB programs are 32-bit). Prints INSTALLED/HAVE/FAILED<TAB>name<TAB>version or
    error, and REGISTER<TAB><Windows path> for each control to register (the caller runs regsvr32)"""
    ok = True
    folder = prefix_folder(drive_c, "x86")
    win = "C:\\windows\\" + ("syswow64" if folder.endswith("syswow64") else "system32")
    wanted = [n.lower() for n in names]
    for dll, entry in VB_RUNTIMES.items():
        if dll not in wanted:
            continue
        if os.path.exists(os.path.join(folder, dll)):
            print("HAVE\t%s\tx86" % dll, flush=True)
            continue
        try:
            version, path, _ = fetch_runtime(entry, store)
            with open(path, "rb") as f:
                found = unpack_cabs(f.read(), lambda n, d=dll: n.lower() == d, 0, lambda n: False)
            body = next((b for n, b in found.items() if n.lower() == dll), None)
            if not body:
                raise OSError("not in the download")
            write_file(os.path.join(folder, dll), body)
            print("INSTALLED\t%s\t%s" % (dll, version), flush=True)
        except Exception as e:
            print("FAILED\t%s\t%s" % (dll, e), flush=True)
            ok = False
    controls = [n for n in wanted if n.endswith((".ocx", ".dll")) and n not in VB_RUNTIMES]
    if "controls" in wanted or controls:
        try:
            version, path, _ = fetch_runtime("vb/controls6", store)
            with open(path, "rb") as f:
                data = f.read()
            tables = msi_tables(data)
            register = [r["File_"].lower() for r in tables.get("SelfReg", [])]
            have = {n.lower() for n in os.listdir(folder)} if os.path.isdir(folder) else set()
            files = unpack_cabs(data, lambda n: n.lower().endswith((".ocx", ".dll")), 0, lambda n: False)
            for name, body in sorted(files.items()):
                low = name.lower()
                if "controls" not in wanted and low not in controls:
                    continue
                if low in have:
                    print("HAVE\t%s\tx86" % low, flush=True)
                else:
                    write_file(os.path.join(folder, name), body)
                    print("INSTALLED\t%s\t%s" % (low, version), flush=True)
                if low in register and low not in have:
                    print("REGISTER\t%s\\%s" % (win, name), flush=True)
        except Exception as e:
            print("FAILED\tcontrols\t%s" % e, flush=True)
            ok = False
    return ok


# ---- NVIDIA PhysX legacy system software ----

def reg_string(s):
    return '"%s"' % s.replace("\\", "\\\\").replace('"', '\\"')


def install_physx(drive_c, store):
    """unpack the PhysX legacy system software (the .msi, not run) into the prefix the way it installs: the loader and
    device DLLs in Program Files\\NVIDIA Corporation\\PhysX\\Common (and the 32-bit ones in Program Files (x86)), every
    2.x engine's PhysXCore.dll and cooking DLL in Engine\\v2.x.y, and the registry entries the loader reads (written as
    a .reg file for the caller to import). Prints INSTALLED/HAVE/FAILED and REGEDIT<TAB><.reg path>"""
    try:
        version, path, _ = fetch_runtime("physx/legacy", store)
        with open(path, "rb") as f:
            data = f.read()
        tables = msi_tables(data)
        wow = os.path.isdir(os.path.join(drive_c, "windows", "syswow64"))
        folders = {"TARGETDIR": "", "ProgramFiles64Folder": "Program Files" if wow else "Program Files",
                   "ProgramFilesFolder": "Program Files (x86)" if wow else "Program Files",
                   "SystemFolder": "windows\\system32", "WindowsFolder": "windows"}
        paths = msi_file_paths(tables, folders)
        marker = os.path.join(drive_c, folders["ProgramFilesFolder"], "NVIDIA Corporation", "PhysX", "Engine", "v2.7.2",
                              "PhysXCore.dll")
        if os.path.exists(marker):
            print("HAVE\tphysx\t%s" % version, flush=True)
            return True
        files = unpack_cabs(data, lambda n: n in paths, 0, lambda n: False)
        count = 0
        for key, (folder, name) in paths.items():
            if key not in files or name.lower().endswith(".ico"):
                continue
            write_file(os.path.join(drive_c, folder.replace("\\", os.sep), name), files[key])
            count += 1
        engines = "C:\\" + folders["ProgramFilesFolder"] + "\\NVIDIA Corporation\\PhysX\\Engine"
        lines = ["Windows Registry Editor Version 5.00", ""]
        for root in ("SOFTWARE\\AGEIA Technologies", "SOFTWARE\\Wow6432Node\\AGEIA Technologies"):
            lines += ["[HKEY_LOCAL_MACHINE\\%s]" % root, '"HwSelection"="GPU"', '"PhysXCore Path"=' + reg_string(engines),
                      '"PhysX (Legacy) Version"=dword:008b4fac', ""]
        for row in tables.get("Registry", []):
            if row["Key"].lower() == "software\\ageia technologies\\physx_a32_engines":
                val = re.search(r"P_PHYSX_\d+_VERSION", row["Value"] or "")
                prop = next((p["Value"] for p in tables.get("Property", []) if val and p["Property"] == val.group(0)), "0")
                for root in ("SOFTWARE\\AGEIA Technologies", "SOFTWARE\\Wow6432Node\\AGEIA Technologies"):
                    lines += ["[HKEY_LOCAL_MACHINE\\%s\\PhysX_A32_Engines]" % root, '"%s"=dword:%08x' % (row["Name"], int(prop)), ""]
        lines += ["[HKEY_LOCAL_MACHINE\\SOFTWARE\\NVIDIA Corporation\\PhysX_SystemSoftware]",
                  '"PhysXCore Path"=' + reg_string(engines), '"PhysX (Legacy) Version"="%s"' % version, ""]
        reg = os.path.join(store, "physx", "physx-legacy.reg")
        write_file(reg, "\r\n".join(lines).encode("utf-8"))
        print("INSTALLED\tphysx\t%s\t%d files" % (version, count), flush=True)
        print("REGEDIT\t" + reg, flush=True)
        return True
    except Exception as e:
        print("FAILED\tphysx\t%s" % e, flush=True)
        return False


# ---- Wine Mono ----

def wine_cache_dir():
    return os.path.join(os.environ.get("XDG_CACHE_HOME") or os.path.expanduser("~/.cache"), "wine")


def install_mono(store):
    """put Wine Mono's installer where Wine's own add-on installer looks before it would go online
    ($XDG_CACHE_HOME/wine/wine-mono-<version>-x86.msi), so a prefix that needs .NET installs it from this copy. Prints
    INSTALLED/HAVE/FAILED<TAB>wine-mono<TAB>version<TAB>msi path"""
    try:
        version, path, _ = fetch_runtime("mono/x86", store)
        target = os.path.join(wine_cache_dir(), "wine-mono-%s-x86.msi" % version)
        if os.path.exists(target) and os.path.getsize(target) == os.path.getsize(path):
            print("HAVE\twine-mono\t%s\t%s" % (version, target), flush=True)
            return True
        os.makedirs(wine_cache_dir(), exist_ok=True)
        shutil.copyfile(path, target + ".part")
        os.replace(target + ".part", target)
        print("INSTALLED\twine-mono\t%s\t%s" % (version, target), flush=True)
        return True
    except Exception as e:
        print("FAILED\twine-mono\t%s" % e, flush=True)
        return False


# ---- DirectX June 2010 (only the DLLs a game's knownapps entry names) ----

def directx_hints(dll):
    """words the inner cabinet (Jun2010_<word>_x86.cab) of a DirectX DLL is likely to have in its name"""
    base = dll.lower()[:-4] if dll.lower().endswith(".dll") else dll.lower()
    hints = {base, re.sub(r"\d+(_\d+)?$", "", base).rstrip("_")}
    for prefix, word in (("xactengine", "xact"), ("xapofx", "xaudio"), ("x3daudio", "xaudio"), ("xaudio", "xaudio")):
        if base.startswith(prefix):
            hints.add(word)
    return {h for h in hints if h}


def install_directx(drive_c, store, arch, names):
    """put the DirectX June 2010 DLLs named (d3dx9_43.dll, xactengine3_7.dll, d3dcompiler_43.dll ...) of this
    architecture into the prefix, and say native first for them (a .reg file for the caller to import). Prints
    INSTALLED/HAVE/FAILED<TAB>name<TAB>version or error, then REGEDIT<TAB><.reg path>"""
    folder = prefix_folder(drive_c, arch)
    wanted = sorted({n.lower() if n.lower().endswith(".dll") else n.lower() + ".dll" for n in names})
    missing = [n for n in wanted if not os.path.exists(os.path.join(folder, n))]
    for n in wanted:
        if n not in missing:
            print("HAVE\t%s\t%s" % (n, arch), flush=True)
    if not missing:
        return True
    try:
        version, path, _ = fetch_runtime("directx/jun2010", store)
        with open(path, "rb") as f:
            data = f.read()
        suffix = "_%s.cab" % arch
        found = {}
        for narrow in (True, False):   # the cabinets named like the DLLs first, then every one of this architecture
            todo = [n for n in missing if not any(name.lower() == n for name in found)]
            if not todo:
                break
            hints = set()
            for n in todo:
                hints |= directx_hints(n)
            found.update(unpack_cabs(
                data, lambda name, t=todo: name.lower() in t, 0,
                lambda name, h=hints, nr=narrow: name.lower().endswith(suffix) and (not nr or any(x in name.lower() for x in h))))
        ok = True
        done = []
        for n in missing:
            body = next((b for name, b in found.items() if name.lower() == n), None)
            if not body:
                print("FAILED\t%s\tnot in the DirectX redistributable" % n, flush=True)
                ok = False
                continue
            write_file(os.path.join(folder, n), body)
            done.append(n[:-4])
            print("INSTALLED\t%s\t%s" % (n, version), flush=True)
        if done:
            lines = ["Windows Registry Editor Version 5.00", "", "[HKEY_CURRENT_USER\\Software\\Wine\\DllOverrides]"]
            lines += ['"%s"="native,builtin"' % d for d in done]
            reg = os.path.join(store, "directx", "overrides-%s.reg" % arch)
            write_file(reg, "\r\n".join(lines + [""]).encode("utf-8"))
            print("REGEDIT\t" + reg, flush=True)
        return ok
    except Exception as e:
        print("FAILED\t%s\t%s" % (",".join(missing), e), flush=True)
        return False


# Libraries winedmo loads when an app records video and the computer has no H.264 encoder of its own (no NVIDIA or
# VA-API video encoding, no libopenh264.so.8 installed): Cisco's OpenH264 build, which Cisco licenses H.264's patents
# for when it is downloaded from Cisco itself (so it is fetched from there, never copied elsewhere). bzip2-compressed;
# unpacked into the store's codecs folder. downloads.txt's "codec/<name>" entries come first. "<name>/arm64" is the same
# library for an ARM64 computer.
CODEC_DOWNLOADS = {
    "libopenh264.so.8": ("2.7.0", "https://ciscobinary.openh264.org/libopenh264-2.7.0-linux64.8.so.bz2",
                         "44ad0dd2c5af2bac84d26f89f2eb4e268708b8739323d15d33837f7221ce4980"),
    "libopenh264.so.8/arm64": ("2.7.0", "https://ciscobinary.openh264.org/libopenh264-2.7.0-linux-arm64.8.so.bz2",
                               "74c7a1d02003d80daf2b4bc7bbb02f73e5548debd4c158b495e1f83d80ebd136"),
}


def codec_offers(name):
    """(version, sha256, sources) to try for one of CODEC_DOWNLOADS: downloads.txt's first, then the built-in one"""
    offers = [(e["version"], e["sha256"], e["sources"]) for e in load_downloads() if e["name"] == "codec/" + name][-1:]
    if name in CODEC_DOWNLOADS:
        version, url, sha256 = CODEC_DOWNLOADS[name]
        offers.append((version, sha256, [(url, None)]))
    return offers


@one_at_a_time
def fetch_codec(name, store):
    """one of CODEC_DOWNLOADS, checked and unpacked into the store's codecs folder unless it is there already:
    (version, path, downloaded); raises when no source gives it"""
    import bz2
    folder = os.path.join(store, "codecs")
    os.makedirs(folder, exist_ok=True)
    path = os.path.join(folder, name.split("/")[0])
    record = path + ".sha256"
    errors = []
    for version, sha256, sources in codec_offers(name):
        try:
            with open(record) as f:
                if f.read().split() == [sha256, version] and os.path.exists(path):
                    return version, path, False
        except OSError:
            pass
        for url, member in sources:
            try:
                fetch_source(url, member, path + ".part")
                with open(path + ".part", "rb") as f:
                    data = f.read()
                digest = hashlib.sha256(data).hexdigest()
                if digest != sha256:
                    errors.append("%s: checksum mismatch (%s)" % (url, digest))
                    continue
                with open(path + ".part", "wb") as f:
                    f.write(bz2.decompress(data))
                os.chmod(path + ".part", 0o755)
                os.replace(path + ".part", path)
                with open(record, "w") as f:
                    f.write("%s %s\n" % (sha256, version))
                return version, path, True
            except Exception as e:
                errors.append("%s: %s" % (url, e))
            finally:
                if os.path.exists(path + ".part"):
                    os.remove(path + ".part")
    raise OSError("; ".join(errors) or "no download of %s" % name)


def pe_clr_info(path):
    """(is the file an IL-only .NET image, its COR20 flags, is it PE32+, its metadata bytes) or None; path may also be
    the file's bytes"""
    try:
        with (io.BytesIO(path) if isinstance(path, bytes) else open(path, "rb")) as f:
            data = f.read(4096)   # the headers: the rest only for a .NET image (games' programs can be large)
            pe = struct.unpack_from("<I", data, 0x3c)[0]
            if data[pe:pe + 4] != b"PE\0\0":
                return None
            nsec, optsz = struct.unpack_from("<H", data, pe + 6)[0], struct.unpack_from("<H", data, pe + 20)[0]
            magic = struct.unpack_from("<H", data, pe + 24)[0]
            dirs = pe + 24 + (112 if magic == 0x20b else 96)
            clr_rva, clr_size = struct.unpack_from("<II", data, dirs + 14 * 8)
            if not clr_rva:
                return None
            data += f.read()
        secs = [struct.unpack_from("<IIII", data, pe + 24 + optsz + 40 * i + 8) for i in range(nsec)]

        def offset(rva):
            for vsize, va, rsize, raw in secs:
                if va <= rva < va + max(vsize, rsize):
                    return rva - va + raw
            raise ValueError("bad RVA")
        cor = offset(clr_rva)
        md_rva, md_size, flags = struct.unpack_from("<III", data, cor + 8)
        md = data[offset(md_rva):offset(md_rva) + md_size]
        return bool(flags & 1), flags, magic == 0x20b, md
    except (OSError, struct.error, ValueError):
        return None


def clr_app_arch(package_dir):
    """x64, x86 or arm when the package's executable is an IL-only Windows Runtime app that Wine runs on CoreCLR (x86
    for one that must or prefers to run as 32-bit, as Windows runs it; arm for one marked for ARM, which runs in the ARM
    interpreter with the ARM runtime), None otherwise"""
    try:
        manifest = open(manifest_path(package_dir), encoding="utf-8").read()
    except OSError:
        return None
    exe = re.search(r"<Application\b[^>]*\bExecutable=\"([^\"]+)\"", manifest)
    path = exe and find_case_insensitive(package_dir, exe.group(1).replace("\\", "/"))
    info = path and pe_clr_info(path)
    if not info or not info[0] or not any(f in info[3] for f in CLR_WINRT_FRAMEWORKS):
        return None
    with open(path, "rb") as f:
        head = f.read(4096)
    try:
        machine = struct.unpack_from("<H", head, struct.unpack_from("<I", head, 0x3c)[0] + 4)[0]
    except struct.error:
        machine = 0
    if machine == 0x1c4:
        return "arm"   # ARM-marked (an ARM package with native ARM code too, such as a Unity game): ARM CoreCLR
    return "x86" if not info[2] and info[1] & (0x2 | 0x20000) else "x64"   # 32BITREQUIRED, 32BITPREFERRED


def app_kind(package_dir, manifest):
    """what a package is, for a front end: the Windows it was made for and its code, such as "Windows 8.1, .NET (IL-only)" """
    families = set(re.findall(r"<(?:\w+:)?TargetDeviceFamily\b[^>]*\bName=\"([^\"]+)\"", manifest))
    if gdk_names(package_dir):
        made_for = "GDK"   # a Game Development Kit game: xgameruntime and GameInput
    elif "schemas.microsoft.com/appx/manifest/foundation/windows10" in manifest and families == {"Windows.Mobile"}:
        made_for = "Windows 10 Mobile"   # runs in phone mode: a portrait window with the phone's status bar
    elif "schemas.microsoft.com/appx/manifest/foundation/windows10" in manifest:
        made_for = "Windows 10/11"
    elif "PhoneIdentity" in manifest:
        made_for = "Windows Phone 8.1"
    else:   # Windows 8.x: OSMinVersion 6.2 is Windows 8, 6.3 Windows 8.1 (which the 2013 schema needs)
        min_os = re.search(r"<OSMinVersion>\s*([\d.]+)", manifest)
        newer = "schemas.microsoft.com/appx/2013/manifest" in manifest or (min_os and min_os.group(1).startswith("6.3"))
        made_for = "Windows 8.1" if newer else "Windows 8"
    exe = re.search(r"<Application\b[^>]*\bExecutable=\"([^\"]+)\"", manifest)
    path = exe and find_case_insensitive(package_dir, exe.group(1).replace("\\", "/"))
    info = path and pe_clr_info(path)
    if info and info[0]:
        code = ".NET (IL-only)" if any(f in info[3] for f in CLR_WINRT_FRAMEWORKS) else ".NET (IL-only, not for WinRT)"
    elif "Microsoft.NET.Native" in manifest:
        code = ".NET Native"
    elif info:
        code = "mixed .NET and native code"
    else:
        code = "native code"
    return "%s, %s" % (made_for, code)


def winmd_namespaces(data):
    """the namespaces a .winmd file (bytes) defines types in"""
    pe = struct.unpack_from("<I", data, 0x3c)[0]
    nsec, optsz = struct.unpack_from("<H", data, pe + 6)[0], struct.unpack_from("<H", data, pe + 20)[0]
    magic = struct.unpack_from("<H", data, pe + 24)[0]
    dirs = pe + 24 + (112 if magic == 0x20b else 96)
    clr_rva = struct.unpack_from("<I", data, dirs + 14 * 8)[0]
    secs = [struct.unpack_from("<IIII", data, pe + 24 + optsz + 40 * i + 8) for i in range(nsec)]

    def offset(rva):
        for vsize, va, rsize, raw in secs:
            if va <= rva < va + max(vsize, rsize):
                return rva - va + raw
        raise ValueError("bad RVA")
    md_rva, md_size = struct.unpack_from("<II", data, offset(clr_rva) + 8)
    root = offset(md_rva)
    p = root + 16 + struct.unpack_from("<I", data, root + 12)[0]
    streams = {}
    for _ in range(struct.unpack_from("<H", data, p + 2)[0]):
        off, size = struct.unpack_from("<II", data, p + 4)
        end = data.index(b"\0", p + 12)
        streams[data[p + 12:end].decode()] = (root + off, size)
        p += 8 + ((end - (p + 12) + 4) & ~3)
    tables, strings = streams.get("#~", streams.get("#-"))[0], streams["#Strings"][0]
    heap = data[tables + 6]
    str_size, guid_size = 4 if heap & 1 else 2, 4 if heap & 2 else 2
    valid = struct.unpack_from("<Q", data, tables + 8)[0]
    rows, q = {}, tables + 24
    for i in range(64):
        if valid >> i & 1:
            rows[i] = struct.unpack_from("<I", data, q)[0]
            q += 4
    if heap & 0x40:
        q += 4
    r = rows.get
    scope = 2 if max(r(0x00, 0), r(0x1a, 0), r(0x23, 0), r(0x01, 0)) < 1 << 14 else 4
    tdor = 2 if max(r(0x02, 0), r(0x01, 0), r(0x1b, 0)) < 1 << 14 else 4
    field, method = 2 if r(0x04, 0) < 1 << 16 else 4, 2 if r(0x06, 0) < 1 << 16 else 4
    row = q + r(0x00, 0) * (2 + str_size + 3 * guid_size) + r(0x01, 0) * (scope + 2 * str_size)
    size = 4 + 2 * str_size + tdor + field + method
    found = set()
    for i in range(r(0x02, 0)):
        at = row + i * size + 4 + str_size
        ns = struct.unpack_from("<I" if str_size == 4 else "<H", data, at)[0]
        if ns:
            found.add(data[strings + ns:data.index(b"\0", strings + ns)].decode("utf-8", "replace"))
    return found


def move(src, dest):
    """rename a file or folder. Where files lie in a layer over others (overlayfs), a folder that was there before can't
    be renamed, though it is on the same disk: it is copied then, and dest is there only once all of it is"""
    try:
        os.rename(src, dest)
        return
    except OSError as e:
        if e.errno != errno.EXDEV or os.path.islink(src) or not os.path.isdir(src):
            raise
    part = "%s.moving-%d" % (dest, os.getpid())
    shutil.rmtree(part, ignore_errors=True)
    try:
        shutil.copytree(src, part, symlinks=True)
        os.rename(part, dest)
    except BaseException:
        shutil.rmtree(part, ignore_errors=True)
        raise
    shutil.rmtree(src)


def metadata_folder(metadata):
    """make System32\\WinMetaData one folder: Wine's setup makes it as "winmetadata" for its own .winmd files and Windows
    sees both names as one, but Linux doesn't, so a prefix could have two, each hiding the other's files from Wine"""
    parent, name = os.path.split(metadata)
    try:
        others = [n for n in os.listdir(parent) if n.lower() == name.lower() and n != name]
    except OSError:
        return
    for other in others:
        src = os.path.join(parent, other)
        if not os.path.exists(metadata):
            move(src, metadata)
            continue
        for entry in os.listdir(src):
            dest = os.path.join(metadata, entry)
            if os.path.isdir(dest) and not os.path.islink(dest):
                shutil.rmtree(dest)
            elif os.path.lexists(dest):
                os.remove(dest)
            move(os.path.join(src, entry), dest)
        os.rmdir(src)


def install_clr(drive_c, store, archs):
    r"""install CoreCLR for each architecture into the prefix (Program Files\dotnet\shared\Microsoft.NETCore.App\<ver>,
    Program Files (x86) for x86, Program Files (Arm) for ARM) and the WinRT metadata into System32\WinMetaData, each
    SDK contract file in a folder of its own named for it, under the name of a namespace prefix of all its types, which the CLR requires (Windows'
    own files are split that way: Windows.Foundation.winmd ...); RoResolveNamespace looks in those folders. Prints
    INSTALLED/HAVE/FAILED<TAB>what<TAB>version or error; returns False when something failed."""
    ok = True
    for arch in archs:
        key = "Microsoft.NETCore.App/" + arch
        try:
            version = clr_offers(key)[0][0]
            folder = {"x86": "Program Files (x86)", "arm": "Program Files (Arm)"}.get(arch, "Program Files")
            dest = os.path.join(drive_c, folder, "dotnet", "shared", "Microsoft.NETCore.App", version)
            if os.path.exists(os.path.join(dest, ".wine-pogue")):
                print("HAVE\t%s\t%s" % (key, version), flush=True)
                continue
            version, nupkg = fetch_clr(key, store)
            os.makedirs(dest, exist_ok=True)
            prefixes = ("runtimes/win-%s/lib/netcoreapp3.1/" % arch, "runtimes/win-%s/native/" % arch)
            with zipfile.ZipFile(nupkg) as z:
                for member in z.namelist():
                    folder = next((p for p in prefixes if member.startswith(p)), None)
                    rel = member[len(folder):] if folder else ""
                    if not rel or "/" in rel:
                        continue
                    with z.open(member) as src, open(os.path.join(dest, rel), "wb") as out:
                        shutil.copyfileobj(src, out)
            open(os.path.join(dest, ".wine-pogue"), "w").write("%s\n" % version)
            print("INSTALLED\t%s\t%s" % (key, version), flush=True)
        except Exception as e:
            print("FAILED\t%s\t%s" % (key, e), flush=True)
            ok = False
    key = "WinMetadata/any"
    try:
        metadata = os.path.join(drive_c, "windows", "system32", "WinMetaData")
        metadata_folder(metadata)
        marker = os.path.join(metadata, ".wine-pogue")
        version = clr_offers(key)[0][0]
        try:
            installed = open(marker).read().split()
        except OSError:
            installed = []
        if installed[:1] == [version]:
            print("HAVE\t%s\t%s" % (key, version), flush=True)
            return ok
        version, nupkg = fetch_clr(key, store)
        for folder in installed[1:]:   # an older version's folders
            shutil.rmtree(os.path.join(metadata, folder), ignore_errors=True)
        folders = []
        with zipfile.ZipFile(nupkg) as z:
            for member in z.namelist():
                if not member.startswith("ref/netstandard2.0/") or not member.lower().endswith(".winmd"):
                    continue
                data = z.read(member)
                spaces = [ns.split(".") for ns in winmd_namespaces(data)]
                common = spaces[0] if spaces else ["Windows"]
                for ns in spaces[1:]:
                    n = 0
                    while n < min(len(common), len(ns)) and common[n] == ns[n]:
                        n += 1
                    common = common[:n]
                folder = os.path.basename(member)[:-6]
                os.makedirs(os.path.join(metadata, folder), exist_ok=True)
                with open(os.path.join(metadata, folder, ".".join(common or ["Windows"]) + ".winmd"), "wb") as out:
                    out.write(data)
                folders.append(folder)
        with open(marker, "w") as f:
            f.write("%s\n%s\n" % (version, "\n".join(folders)))
        print("INSTALLED\t%s\t%s" % (key, version), flush=True)
    except Exception as e:
        print("FAILED\t%s\t%s" % (key, e), flush=True)
        ok = False
    return ok


def stored_version(store, name, arch):
    """the newest version of a framework the store has for an architecture (or neutral), or None"""
    best = None
    for folder in os.listdir(store) if os.path.isdir(store) else []:
        if folder.endswith(".tmp") or not folder.startswith(name + "_"):
            continue
        rest = folder[len(name) + 1:].rsplit("_", 1)
        if len(rest) == 2 and rest[0].count(".") == 3 and rest[1] in (arch, "neutral"):
            if best is None or version_key(rest[0]) > version_key(best):
                best = rest[0]
    return best


def fetch_frameworks(store):
    """every framework Microsoft publishes that the store lacks, the .NET Core runtime and WinRT metadata
    (CLR_DOWNLOADS), the runtimes (runtime_table), OpenH264 (CODEC_DOWNLOADS) and Electron when downloads.txt has a newer
    one than the runner, so apps set up later need no download; True if all are there.
    Prints a "==> " step for each download ("n of N") and the whole run's progress as "  42.0%" lines, which Pogue
    shows as its progress bar"""
    global download_progress
    work = []   # (label, kind, name, arch, version wanted)
    for name in sorted(framework_names()):
        for arch in ("x64", "x86", "arm"):
            offers = framework_offers(name, arch)
            if offers:
                work.append(("%s (%s)" % (name, arch), "framework", name, arch, offers[0][0]))
    for key in sorted(CLR_DOWNLOADS):
        name, arch = key.split("/")
        work.append(("%s (%s)" % ({"WinMetadata": "Windows Runtime metadata"}.get(name, ".NET runtime " + name), arch),
                     "clr", key, arch, None))
    for name in sorted(CODEC_DOWNLOADS):
        arch = (name.split("/") + ["x64"])[1]
        if arch == electron_arch():   # this computer's: Wine's own side loads it, not the app
            work.append(("OpenH264 (%s)" % name.split("/")[0], "codec", name, arch, None))
    for name in sorted(runtime_table()):
        parts = name.split("/")
        work.append((RUNTIME_LABELS.get(parts[0], "%s") % tuple(parts[1:]) if parts[0] == "vcredist" else RUNTIME_LABELS[name],
                     "runtime", name, parts[-1] if parts[0] == "vcredist" else "x86", None))
    if electron_arch():
        work.append(("Electron, for web pages in apps", "electron", "electron", electron_arch(), None))
    ok = True
    total = len(work)
    shown = [-1]

    def report(i, part):
        pct = int((i + part) * 1000 / total)   # tenths of a percent: not more lines than the bar can show
        if pct != shown[0]:
            shown[0] = pct
            print("  %.1f%%" % (pct / 10), flush=True)

    for i, (label, kind, name, arch, version) in enumerate(work):
        if kind == "framework":
            have = stored_version(store, name, arch)
            if have and version_key(have) >= version_key(version):
                print("HAVE\t%s\t%s\t%s" % (name, arch, have), flush=True)
                report(i + 1, 0)
                continue
        cached = []
        if kind == "clr":
            cached = [v for v, sha, _ in clr_offers(name)
                      if os.path.exists(os.path.join(store, "clr", "%s-%s.nupkg" % (name.replace("/", "-"), v)))]
        elif kind == "runtime":
            cached = runtime_cached(name, store)
        elif kind == "codec":
            try:
                with open(os.path.join(store, "codecs", name.split("/")[0] + ".sha256")) as f:
                    cached = f.read().split()[1:]
            except (OSError, IndexError):
                pass
        elif kind == "electron":
            here, offers = electron_copies(arch, electron_store()), electron_offers(arch)
            cached = [v for v, _ in here[:1] if not offers or version_key(v) >= version_key(offers[0][0])]
        if not cached:   # a check of what is there already needs no step of its own
            print("==> Downloading %s, %d of %d" % (label, i + 1, total), flush=True)
            report(i, 0)
        download_progress = lambda done, size, i=i: report(i, min(done / size, 1.0))
        try:
            if kind == "framework":
                print("DOWNLOADED\t%s\t%s\t%s" % (name, arch, download_framework(name, store, arch)), flush=True)
            elif kind == "clr":
                version, _ = fetch_clr(name, store)
                print("%s\tclr/%s\t%s\t%s" % ("HAVE" if version in cached else "DOWNLOADED", name.split("/")[0], arch,
                                               version), flush=True)
            elif kind == "runtime":
                version, _, downloaded = fetch_runtime(name, store)
                parts = name.split("/")   # "vcredist/2012/x64" -> vcredist/2012, x64; "vb/vbrun60" -> vb, vbrun60
                print("%s\t%s\t%s\t%s" % ("DOWNLOADED" if downloaded else "HAVE", "/".join(parts[:-1]) if len(parts) > 2 else parts[0],
                                           parts[-1], version), flush=True)
            elif kind == "electron":
                version, _, downloaded = fetch_electron(arch=arch)
                print("%s\telectron\t%s\t%s" % ("DOWNLOADED" if downloaded else "HAVE", arch, version), flush=True)
            else:
                version, _, downloaded = fetch_codec(name, store)
                print("%s\tcodec/%s\t%s\t%s" % ("DOWNLOADED" if downloaded else "HAVE", name.split("/")[0], arch, version), flush=True)
        except Exception as e:
            print("FAILED\t%s\t%s\t%s" % (name if kind == "framework" else (name if kind == "runtime" else "%s/%s" % (kind, name.split("/")[0])), arch, e),
                  flush=True)
            ok = False
        finally:
            download_progress = None
        report(i + 1, 0)
    return ok


# Electron, the web engine of the apps' web views (WebView, WebView2, WebBrowser, Internet Explorer's control): the
# official builds, whole. The runner has one in share/wine/electron; downloads.txt's "electron/<arch>" lines can name a
# newer one, kept in ~/.local/share/wine-pogue/electron/<version>-<arch>, so its security updates need no new
# wine-pogue. Raised with scripts/common.sh's pins by scripts/update-electron.sh.
ELECTRON_DOWNLOADS = {
    "x64": ("45.8.3", "https://github.com/electron/electron/releases/download/v45.8.3/electron-v45.8.3-linux-x64.zip",
            "274b637d90afc70e027efac2423161769b4ccc953c3af248d0287af6e6fe5d4c"),
    "arm64": ("45.8.3", "https://github.com/electron/electron/releases/download/v45.8.3/electron-v45.8.3-linux-arm64.zip",
              "25f49e194042f771abd72b5524ed4750112d4da7101a3ee35f788c8ddbe1f447"),
}
ELECTRON_LOCK = ".pogue-lock"   # in each fetched copy: Wine holds it (shared) while its Electron runs


def electron_arch():
    """Electron's name for this computer's processor, or None when there is no Electron for it"""
    return {"x86_64": "x64", "amd64": "x64", "aarch64": "arm64", "arm64": "arm64"}.get(os.uname().machine.lower())


def electron_offers(arch):
    """(version, sha256, sources) to try for Electron, the newest first: downloads.txt's and the built-in one"""
    offers = [(e["version"], e["sha256"], e["sources"]) for e in load_downloads()
              if e["name"] == "electron/" + arch and re.fullmatch(r"\d+\.\d+\.\d+", e["version"])][-1:]
    if arch in ELECTRON_DOWNLOADS:
        version, url, sha256 = ELECTRON_DOWNLOADS[arch]
        offers.append((version, sha256, [(url, None)]))
    return sorted(offers, key=lambda o: version_key(o[0]), reverse=True)   # stable: downloads.txt's first when equal


def electron_store():
    data = os.environ.get("UWP_DATA_DIR") or os.path.join(
        os.environ.get("XDG_DATA_HOME") or os.path.expanduser("~/.local/share"), "wine-pogue")
    return os.path.join(data, "electron")


def electron_version(folder):
    """the version of the Electron unpacked in folder, or None when there is none that can be started"""
    try:
        with open(os.path.join(folder, "version")) as f:
            version = f.read().strip().lstrip("v")
    except OSError:
        return None
    return version if re.fullmatch(r"\d+\.\d+\.\d+", version) and os.access(os.path.join(folder, "electron"), os.X_OK) else None


def electron_copies(arch, store):
    """(version, folder) of every Electron here for arch, the newest first; the runner's own before a fetched one of the
    same version"""
    copies = []
    if arch == electron_arch():
        here = os.path.dirname(os.path.abspath(__file__))
        for folder in (os.path.join(here, "..", "electron"),   # share/wine/uwp's neighbour
                       os.path.join(here, "..", "build", "wine-root", "usr", "local", "share", "wine", "electron")):
            version = electron_version(folder)
            if version:
                copies.append((version, os.path.normpath(folder)))
                break
    for name in sorted(os.listdir(store)) if os.path.isdir(store) else []:
        folder = os.path.join(store, name)
        version = electron_version(folder)
        if version and name == "%s-%s" % (version, arch):
            copies.append((version, folder))
    return sorted(copies, key=lambda c: version_key(c[0]), reverse=True)


def unpack_electron(archive, dest):
    """Electron's zip unpacked into the new folder dest, with its files' permissions (zipfile alone loses them)"""
    os.makedirs(dest)
    with zipfile.ZipFile(archive) as z:
        for info in z.infolist():
            parts = info.filename.split("/")
            if info.filename.startswith("/") or ".." in parts or (info.external_attr >> 28) == 0xa:
                raise OSError("unexpected file in the archive: %s" % info.filename)
            path = z.extract(info, dest)
            if not info.is_dir():
                os.chmod(path, 0o755 if (info.external_attr >> 16) & 0o111 else 0o644)
    if not electron_version(dest):
        raise OSError("there is no Electron in the archive")


def electron_in_use(folder):
    """a program is running from folder, as far as this process may see"""
    real = os.path.realpath(folder) + os.sep
    for pid in os.listdir("/proc") if os.path.isdir("/proc") else []:
        if pid.isdigit():
            try:
                if os.readlink("/proc/%s/exe" % pid).startswith(real):
                    return True
            except OSError:
                pass
    return False


def remove_old_electrons(arch, store, newest):
    """remove what fetch-electron left half made, and the fetched copies older than newest that nothing uses: Wine
    holds a shared lock on a copy's ELECTRON_LOCK while it runs. Only with the store's lock held"""
    import fcntl
    for name in os.listdir(store) if os.path.isdir(store) else []:
        folder = os.path.join(store, name)
        if name.startswith(".new-") or name.startswith(".old-"):
            if not electron_in_use(folder):
                shutil.rmtree(folder, ignore_errors=True)
            continue
        m = re.fullmatch(r"(\d+\.\d+\.\d+)-" + re.escape(arch), name)
        if not m or version_key(m.group(1)) >= version_key(newest):
            continue
        try:
            with open(os.path.join(folder, ELECTRON_LOCK), "a") as lock:
                try:
                    fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
                except OSError:
                    continue
                if electron_in_use(folder):
                    continue
                gone = os.path.join(store, ".old-%s-%d" % (name, os.getpid()))
                move(folder, gone)   # out of the way at once: nothing finds it half removed
                shutil.rmtree(gone, ignore_errors=True)
        except OSError:
            continue


def fetch_electron(store=None, arch=None):
    """the newest Electron offered (downloads.txt's, else the built-in one) or a newer one that is here, fetched into the
    store when it isn't: (version, folder, downloaded). When it can't be had, the newest copy here; raises without one"""
    import fcntl
    store = store or electron_store()
    arch = arch or electron_arch()
    if not arch:
        raise OSError("there is no Electron for this processor (%s)" % os.uname().machine)
    offers = electron_offers(arch)
    wanted = offers[0][0] if offers else "0"

    def good_enough():
        copies = electron_copies(arch, store)
        return copies[0] if copies and version_key(copies[0][0]) >= version_key(wanted) else None

    offline = os.environ.get("WINE_NO_RUNTIME_DOWNLOADS", "0") not in ("", "0")
    have = good_enough()
    if have and not (os.path.isdir(store) and [n for n in os.listdir(store) if n not in (".lock", ".failed")]):
        return have[0], have[1], False   # the runner's own, and nothing fetched to look after
    if offline:
        copies = electron_copies(arch, store)
        if not copies:
            raise OSError("no Electron here, and WINE_NO_RUNTIME_DOWNLOADS is set")
        return copies[0][0], copies[0][1], False
    # a download that failed isn't tried again for a day while there is a copy to use
    import time
    failed = os.path.join(store, ".failed")

    def failed_today():
        try:
            with open(failed) as f:
                return f.read().strip() == wanted and 0 <= time.time() - os.path.getmtime(failed) < 24 * 3600
        except OSError:
            return False

    os.makedirs(store, exist_ok=True)
    errors = []
    with open(os.path.join(store, ".lock"), "a") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)   # one download at a time: the others find it done
        have = good_enough()
        downloaded = False
        if not have and electron_copies(arch, store) and failed_today():
            have = electron_copies(arch, store)[0]
        for version, sha256, sources in [] if have else offers:
            copies = electron_copies(arch, store)
            if copies and version_key(copies[0][0]) >= version_key(version):
                break   # the newest offer failed, and the next is no newer than what is here
            for url, member in sources:
                part = os.path.join(store, ".new-%s-%s.zip" % (version, arch))
                new = os.path.join(store, ".new-%s-%s" % (version, arch))
                try:
                    shutil.rmtree(new, ignore_errors=True)
                    fetch_source(url, member, part)
                    digest = hashlib.sha256()
                    with open(part, "rb") as f:
                        for chunk in iter(lambda: f.read(1 << 20), b""):
                            digest.update(chunk)
                    if digest.hexdigest() != sha256:
                        errors.append("%s: checksum mismatch (%s)" % (url, digest.hexdigest()))
                        continue
                    unpack_electron(part, new)
                    if electron_version(new) != version:
                        errors.append("%s: it is Electron %s, not %s" % (url, electron_version(new), version))
                        continue
                    with open(os.path.join(new, ELECTRON_LOCK), "w"):
                        pass
                    dest = os.path.join(store, "%s-%s" % (version, arch))
                    shutil.rmtree(dest, ignore_errors=True)   # only one that isn't valid can be there
                    move(new, dest)
                    have, downloaded = (version, dest), True
                    break
                except Exception as e:
                    errors.append("%s: %s" % (url, e))
                finally:
                    shutil.rmtree(new, ignore_errors=True)
                    if os.path.exists(part):
                        os.remove(part)
            if have:
                break
        if not have:
            copies = electron_copies(arch, store)
            if not copies:
                raise OSError("; ".join(errors) or "no download of Electron")
            with open(failed, "w") as f:
                f.write(wanted + "\n")
            print("warning: Electron %s could not be fetched, %s stays in use: %s" % (wanted, copies[0][0], "; ".join(errors)),
                  file=sys.stderr, flush=True)
            have = copies[0]
        remove_old_electrons(arch, store, have[0])
        return have[0], have[1], downloaded


def blockmap_names(package_dir):
    """the package's file names as AppxBlockMap.xml records them (decoded), lower-case with "/", or None"""
    path = os.path.join(package_dir, "AppxBlockMap.xml")
    if not os.path.exists(path):
        return None
    root = ET.parse(path).getroot()
    return {f.get("Name").replace("\\", "/").lower() for ns in BLOCKMAP_NS for f in root.iter(ns + "File")}


def link_package(package_dir, app_dir):
    """Link the package's files into app_dir. Package archives store names percent-encoded ("edit%400.5x.png" for
    "edit@0.5x.png") and Windows decodes them on install; a package unpacked by a plain unzip keeps the encoded names,
    so apps can't find those files (Minecraft's menu icons). A name is linked decoded when AppxBlockMap.xml has the
    decoded name. Folders holding such names become real folders of links; everything else is linked as it is."""
    names = blockmap_names(package_dir)

    def decoded(rel):
        if names is None or "%" not in rel:
            return None
        name = urllib.parse.unquote(rel)
        parts = name.split("/")
        if len(parts) != rel.count("/") + 1 or any(p in ("", ".", "..") or "\0" in p for p in parts):
            return None   # another place than the file's own folder
        return name if name != rel and name.lower() in names else None

    needs = set()   # relative folders holding (at any depth) a name to decode
    for top, dirs, files in os.walk(package_dir):
        for n in dirs + files:
            rel = os.path.relpath(os.path.join(top, n), package_dir).replace(os.sep, "/")
            if decoded(rel):
                parent = os.path.dirname(rel)
                while parent:
                    needs.add(parent)
                    parent = os.path.dirname(parent)

    def link_folder(src, dest, rel):
        here = os.listdir(src)
        for n in sorted(here):
            child_rel = (rel + "/" + n) if rel else n
            # a folder that has the decoded name too (made by hand beside the encoded one) keeps both as they are
            name = urllib.parse.unquote(n) if decoded(child_rel) else n
            target = os.path.join(dest, name if name == n or name not in here else n)
            if child_rel in needs and os.path.isdir(os.path.join(src, n)):
                os.mkdir(target)
                link_folder(os.path.join(src, n), target, child_rel)
            else:
                os.symlink(os.path.join(src, n), target)

    os.makedirs(app_dir, exist_ok=True)
    # what an earlier run linked: links, and folders of links (never anything else)
    for n in os.listdir(app_dir):
        path = os.path.join(app_dir, n)
        if os.path.islink(path):
            os.remove(path)
        elif os.path.isdir(path) and os.path.exists(os.path.join(package_dir, n)) and \
                all(os.path.islink(os.path.join(t, f)) for t, _, fs in os.walk(path) for f in fs):
            shutil.rmtree(path)
    link_folder(package_dir, app_dir, "")
    renamed = sum(1 for top, _, files in os.walk(package_dir) for f in files
                  if decoded(os.path.relpath(os.path.join(top, f), package_dir).replace(os.sep, "/")))
    if renamed:
        print("decoded %d file names" % renamed)


def link_mui_folders(src, app_dir):
    """A framework's per-language folders (en-US\\Microsoft.ui.xaml.dll.mui, ...): Windows loads a DLL's strings from
    the .mui file in the language folder next to it, so they go next to the linked DLLs. A language folder the app
    has itself (a link to its package's folder) becomes a folder of links, so nothing is added to the package."""
    existing = {n.lower(): n for n in os.listdir(app_dir)}
    for lang in os.listdir(src):
        lang_src = os.path.abspath(os.path.join(src, lang))
        if not os.path.isdir(lang_src) or os.path.islink(lang_src):
            continue
        muis = [f for f in os.listdir(lang_src) if f.lower().endswith(".mui")]
        if not muis:
            continue
        lang_dest = os.path.join(app_dir, existing.get(lang.lower(), lang))
        if os.path.islink(lang_dest):
            own = os.path.realpath(lang_dest)
            os.unlink(lang_dest)
            os.mkdir(lang_dest)
            if os.path.isdir(own):
                for f in os.listdir(own):
                    os.symlink(os.path.join(own, f), os.path.join(lang_dest, f))
        elif not os.path.exists(lang_dest):
            os.mkdir(lang_dest)
            existing[lang.lower()] = lang
        have = {f.lower() for f in os.listdir(lang_dest)}
        for f in muis:
            if f.lower() not in have:
                os.symlink(os.path.join(lang_src, f), os.path.join(lang_dest, f))


def link_frameworks(package_dir, store, app_dir):
    linked = []
    for name, minimum, folder in matched_frameworks(package_dir, store):
        if not folder:
            print("MISSING\t%s\t%s" % (name, minimum))
            continue
        src = os.path.join(store, folder)
        for entry in os.listdir(src):
            if not entry.lower().endswith((".dll", ".winmd")):
                continue
            target = os.path.join(app_dir, entry)
            # the VC++ runtime from VCLibs replaces copies the app may carry; the app's other files win
            if os.path.lexists(target):
                if not (name.startswith("Microsoft.VCLibs.") and os.path.islink(target)):
                    continue
                os.unlink(target)
            os.symlink(os.path.join(src, entry), target)
        link_mui_folders(src, app_dir)
        linked.append(folder)
        # its resources.pri, as <package name>.pri: XAML finds the files ms-appx://<package name>/... in it
        # (WinUI's theme resources)
        pri = os.path.join(src, "resources.pri")
        pri_target = os.path.join(app_dir, name + ".pri")
        if os.path.exists(pri) and not os.path.lexists(pri_target):
            os.symlink(pri, pri_target)
        # the system DLLs this framework needs: Microsoft's copy when one was imported (wine-pogue's Wine has its own
        # mrt100.dll, which it uses otherwise)
        for dll, prefix in SYSTEM_DLLS.items():
            path = os.path.join(store, "system", dll)
            target = os.path.join(app_dir, dll)
            if name.startswith(prefix) and os.path.exists(path) and not os.path.lexists(target):
                os.symlink(path, target)
    for folder in linked:
        print("LINKED\t%s" % folder)


def runner_prepare(package_dir, store, drive_c):
    """What an app started straight from its folder (wine-pogue as a Lutris or Heroic runner) needs and Wine can't make
    itself: run by Wine as the app starts, once for each version of the package and each folder it starts from (C:\\uwp-<package>.prepared), and again
    when a framework it depends on isn't in the store. Imports the framework packages in the package's redist folder,
    downloads the public ones still missing, writes the managed components' description (C:\\uwp-<package>.components),
    links percent-encoded file names under their real ones, and warns about executables and DLLs that aren't the
    package's own, and installs CoreCLR into the prefix for an IL-only .NET app."""
    if xap_add_dependencies(package_dir):
        print("the Windows Phone package now depends on Microsoft.VCLibs.110.00 (Visual C++ 2012's runtime)",
              flush=True)
    xap_update_host(package_dir)
    name = (manifest_identity(read_manifest(manifest_path(package_dir))) or ("",))[0]
    if name:
        check_package_name(package_dir, name)
    if any(not folder for _, _, folder in matched_frameworks(package_dir, store)):
        redist = os.path.join(package_dir, "redist")
        if os.path.isdir(redist):
            import_frameworks(redist, store)
        for name_, minimum, folder in matched_frameworks(package_dir, store):
            if folder:
                continue
            print("downloading the framework package %s (%s or newer)" % (name_, minimum), flush=True)
        download_frameworks(package_dir, store)
        # an app set up in C:\UWP\<package> before the frameworks it needs were there: link them into its folder now
        app_dir = os.path.join(drive_c, "UWP", name) if name else ""
        if app_dir and os.path.isdir(app_dir):
            with contextlib.redirect_stdout(io.StringIO()):
                link_frameworks(package_dir, store, app_dir)
    note = msil_note(package_dir)
    if note:
        print("warning: " + note, flush=True)
    clr_ok = True
    clr_arch = clr_app_arch(package_dir)
    if clr_arch and os.path.isdir(drive_c):   # an IL-only .NET app: CoreCLR and the WinRT metadata into the prefix
        print("%s is a .NET app for the Windows Runtime: installing the .NET Core runtime (%s)" % (name, clr_arch),
              flush=True)
        clr_ok = install_clr(drive_c, store, [clr_arch])
    text = components(package_dir)
    if text and name and os.path.isdir(drive_c):
        with open(os.path.join(drive_c, "uwp-%s.components" % name), "w") as f:
            f.write(text)
        print("described the managed components of %s" % name)
    decoded = decode_names(package_dir)
    if decoded:
        print("linked %d files under their real names (the package was unpacked with their names percent-encoded)" % decoded)
    odd = check_binaries(package_dir)
    for state, rel in odd:
        if state == "CHANGED":
            print("warning: %s differs from the package's own (AppxBlockMap.xml): it was changed after the app was "
                  "installed" % rel)
        else:
            print("warning: %s is not part of the package (AppxBlockMap.xml): it was added after the app was "
                  "installed" % rel)
        if os.path.basename(rel).lower().startswith(("vcruntime", "msvcp", "vccorlib", "concrt")):
            print("         (the VC++ runtime comes from the Microsoft.VCLibs framework instead, so it isn't used)")
    if name and os.path.isdir(drive_c) and clr_ok:   # (a failed runtime download is tried again next start)
        with open(os.path.join(drive_c, "uwp-%s.prepared" % name), "w") as f:
            # the folder first: Wine prepares again when the app starts from another one (its names decoded there)
            f.write("folder\t%s\n" % package_dir + "".join("%s\t%s\n" % o for o in odd))


def decode_names(package_dir):
    """Package archives store some names percent-encoded ("edit%400.5x.png" for "edit@0.5x.png") and Windows decodes
    them on install; a package unpacked with a plain unzip keeps the encoded names, and apps can't find those files.
    Each file or folder whose decoded name is one AppxBlockMap.xml lists gets a link under that name, beside it (the
    package's own files are left as they are). Returns how many were linked."""
    names = blockmap_names(package_dir)
    if not names:
        return 0
    prefixes = set()
    for n in names:
        parts = n.split("/")
        for i in range(1, len(parts)):
            prefixes.add("/".join(parts[:i]))
    count = 0
    for top, dirs, files in os.walk(package_dir):
        for n in dirs + files:
            if "%" not in n:
                continue
            real = urllib.parse.unquote(n)
            if real == n:
                continue
            rel_dir = os.path.relpath(top, package_dir).replace(os.sep, "/")
            rel_dir = "" if rel_dir == "." else urllib.parse.unquote(rel_dir)
            rel = (rel_dir + "/" + real if rel_dir else real).lower()
            if rel not in names and rel not in prefixes:
                continue
            target = os.path.join(top, real)
            if os.path.lexists(target):
                continue
            try:
                os.symlink(n, target)
                count += 1
            except OSError as e:
                print("warning: can't link %s as %s: %s" % (n, real, e), file=sys.stderr)
    return count


def check_binaries(package_dir):
    """The package's executables and DLLs that don't match AppxBlockMap.xml: [("CHANGED"|"EXTRA", relative path)].
    Uninstallers an installer added (unins000.exe) aren't counted."""
    path = os.path.join(package_dir, "AppxBlockMap.xml")
    if not os.path.exists(path):
        return []
    files = {}
    for ns in BLOCKMAP_NS:
        for f in ET.parse(path).getroot().iter(ns + "File"):
            files[f.get("Name").replace("\\", "/").lower()] = (f, ns)
    odd = []
    for top, _, names in os.walk(package_dir):
        for n in names:
            if not n.lower().endswith((".dll", ".exe")) or n.lower().startswith("unins") or os.path.islink(os.path.join(top, n)):
                continue
            full = os.path.join(top, n)
            rel = os.path.relpath(full, package_dir).replace(os.sep, "/")
            entry = files.get(rel.lower()) or files.get(urllib.parse.unquote(rel).lower())
            if not entry:
                odd.append(("EXTRA", rel))
                continue
            f, ns = entry
            if os.path.getsize(full) != int(f.get("Size")):
                odd.append(("CHANGED", rel))
                continue
            with open(full, "rb") as fh:
                for b in f.iter(ns + "Block"):
                    if hashlib.sha256(fh.read(65536)).digest() != base64.b64decode(b.get("Hash")):
                        odd.append(("CHANGED", rel))
                        break
    return odd


def reg_key(cls):
    return "[HKEY_LOCAL_MACHINE\\Software\\Microsoft\\WindowsRuntime\\ActivatableClassId\\%s]" % cls


def package_reg_key(package, cls):
    # an app's own classes are registered for its package only (combase looks there first, with DllPath relative
    # to the package folder): apps that ship the same classes, such as every Unity game's UnityPlayer ones, would
    # otherwise load each other's DLLs
    return "[HKEY_LOCAL_MACHINE\\Software\\Wine\\WindowsRuntime\\Packages\\%s\\ActivatableClassId\\%s]" % (package, cls)


# ---- managed WinRT components ----

def _load_winmd2idl():
    import importlib.util
    sys.dont_write_bytecode = True
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "winmd2idl.py")
    spec = importlib.util.spec_from_file_location("winmd2idl", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


# sizes (32-bit, 64-bit) of the structs of Windows' own metadata that components pass by value
KNOWN_STRUCTS = {
    "Windows.Foundation.DateTime": (8, 8), "Windows.Foundation.TimeSpan": (8, 8), "Windows.Foundation.Point": (8, 8),
    "Windows.Foundation.Size": (8, 8), "Windows.Foundation.Rect": (16, 16), "Windows.UI.Color": (4, 4),
    "Windows.Foundation.EventRegistrationToken": (8, 8), "Windows.UI.Xaml.Interop.TypeName": (12, 16),
    "Windows.UI.Xaml.Thickness": (32, 32), "Windows.UI.Xaml.CornerRadius": (32, 32),
}
KNOWN_ENUMS_PREFIX = ("Windows.UI.Notifications.Tile", "Windows.UI.Notifications.Toast", "Windows.Web.")


def components(game_dir):
    """Describe the managed WinRT components a package ships, for wpnapps.dll's stand-in engine. Windows hosts them
    through its CLRHost.dll, which Wine doesn't have; the engine builds objects with the right interfaces and vtable
    layout from this description: properties keep what is set, objects are made on demand, other methods succeed.
    The description is made from the package's .winmd files for the classes its manifest has CLRHost.dll serve, and
    everything they reference. One record per line:
      class NAME / iface NAME GUID          start a record
      default|impl|static|factory IFACE     (class) its interfaces; activatable: has a default constructor
      requires IFACE                        (iface) an interface it brings along
      m NAME KIND RET ARG...                a method; KIND g(et) p(ut) a(dd) r(emove) m
    and types: b c y i2 u2 i4 u4 i8 u8 f4 f8 s(tring) o(bject) g(uid) e(num) S:32:64 (struct by value) I:NAME D:NAME
    (interface, class, delegate) G:NAME (generic: not supported) A (array), prefixed with * for an out parameter."""
    manifest = read_manifest(manifest_path(game_dir))
    wanted = []
    for server in re.findall(r"<InProcessServer>(.*?)</InProcessServer>", manifest, re.S):
        if re.search(r"<Path>([^<]+)</Path>", server).group(1).lower() == "clrhost.dll":
            wanted += re.findall(r'ActivatableClassId="([^"]+)"', server)
    if not wanted:
        return ""
    w2i = _load_winmd2idl()
    models = []
    for name in sorted(os.listdir(game_dir)):
        if name.lower().endswith(".winmd"):
            try:
                models.append(w2i.WinRT(w2i.Metadata(os.path.join(game_dir, name))))
            except Exception as e:
                print("warning: could not read %s: %s" % (name, e), file=sys.stderr)

    def find(full):
        for m in models:
            if full in m.types:
                return m
        return None

    prims = {"boolean": "b", "WCHAR": "c", "INT8": "y", "BYTE": "y", "INT16": "i2", "UINT16": "u2", "INT32": "i4",
             "UINT32": "u4", "INT64": "i8", "UINT64": "u8", "FLOAT": "f4", "DOUBLE": "f8", "HSTRING": "s",
             "IInspectable": "o", "GUID": "g", "HRESULT": "i4", "INT_PTR": "p", "UINT_PTR": "p", "void": "v"}
    prim_size = {"b": 1, "c": 2, "y": 1, "i2": 2, "u2": 2, "i4": 4, "u4": 4, "i8": 8, "u8": 8, "f4": 4, "f8": 8,
                 "s": "ptr", "o": "ptr", "g": 16, "p": "ptr"}

    def struct_size(model, name, ptr):
        fields = [t for _, _, t, _ in model.fields(model.types[name])]
        size = align = 0
        align = 1
        for t in fields:
            if t.kind == "prim":
                token = prims.get(t.name, "i4")
                n = prim_size.get(token, 4)
                n = ptr if n == "ptr" else n
                a = min(n, 8) if n != 16 else 4
            elif t.kind == "named" and t.name in model.types and model.kind(model.types[t.name]) == "struct":
                n, a = struct_size(model, t.name, ptr), 4
            elif t.kind == "named" and t.name in model.types and model.kind(model.types[t.name]) == "enum":
                n = a = 4
            else:
                n = a = ptr
            size = (size + a - 1) // a * a + n
            align = max(align, a)
        return (size + align - 1) // align * align

    needed = []           # type names to describe, in order
    seen = set()

    def need(full):
        if full not in seen and find(full):
            seen.add(full)
            needed.append(full)

    def token(model, t, out=False):
        if t.kind == "byref":
            return token(model, t.inner, True)
        star = "*" if out else ""
        if t.kind == "array":
            return star + "A"
        if t.kind == "prim":
            return star + prims.get(t.name, "i4")
        if t.kind == "generic":
            return star + "G:" + t.name.split("`")[0]
        if t.kind == "var":
            return star + "o"
        full = t.name
        m = find(full)
        if m:
            kind = m.kind(m.types[full])
            if kind == "enum":
                return star + "e"
            if kind == "struct":
                return "%sS:%d:%d" % (star, struct_size(m, full, 4), struct_size(m, full, 8))
            need(full)
            return star + ("D:" if kind == "delegate" else "I:") + full
        if full in KNOWN_STRUCTS:
            return "%sS:%d:%d" % ((star,) + KNOWN_STRUCTS[full])
        if full.startswith(KNOWN_ENUMS_PREFIX) and not full.rsplit(".", 1)[1].startswith(("ITile", "IToast", "Tile", "Toast")) \
                or full.endswith(("Branding", "Flavor", "Kind", "Status", "Type", "Mode", "Option", "Options")):
            return star + "e"
        return star + "I:" + full

    for full in wanted:
        need(full)
    lines = ["# wine-pogue managed components, made by uwptool.py components (%s)" % os.path.basename(game_dir.rstrip("/\\"))]
    i = 0
    while i < len(needed):
        full = needed[i]
        i += 1
        model = find(full)
        idx = model.types[full]
        kind = model.kind(idx)
        if kind == "runtimeclass":
            lines.append("class " + full)
            for iface, ii in model.ifaces[idx]:
                t = model.typespec(iface)
                if t.kind != "named":
                    continue
                need(t.name)
                lines.append(" %s %s" % ("default" if model.attr(ii, "DefaultAttribute") else "impl", t.name))
            for attr, word in (("StaticAttribute", "static"), ("ActivatableAttribute", "factory"),
                               ("ComposableAttribute", "factory")):
                for v in model.attr((0x02, idx + 1), attr):
                    name, _ = w2i.attr_string(v, 2)
                    if name and find(name):
                        need(name)
                        lines.append(" %s %s" % (word, name))
                    elif attr == "ActivatableAttribute":
                        lines.append(" activatable")
        elif kind in ("interface", "delegate"):
            lines.append("%s %s %s" % ("iface" if kind == "interface" else "delegate", full, model.guid(idx) or "-"))
            for req, _ in model.ifaces[idx]:
                t = model.typespec(req)
                if t.kind == "named":
                    need(t.name)
                    lines.append(" requires " + t.name)
            for method in model.methods(idx):
                name = method["name"]
                if method["flags"] & 0x800 and name.startswith("get_"):
                    mk = "g"
                elif method["flags"] & 0x800 and name.startswith("put_"):
                    mk = "p"
                elif method["flags"] & 0x800 and name.startswith("add_"):
                    mk = "a"
                elif method["flags"] & 0x800 and name.startswith("remove_"):
                    mk = "r"
                else:
                    mk = "m"
                ret = token(model, method["ret"])
                args = []
                for _, t, pflags in method["args"]:
                    args.append(token(model, t, bool(pflags & 2) and t.kind != "byref"))
                if ret != "v":
                    args.append("*" + ret)       # the return value is the last, out parameter of the ABI
                lines.append(" m %s %s %s" % (name, mk, " ".join(["v"] + args)))
    return "\n".join(lines) + "\n"


def registry(game_dir, app_dir, store=None):
    out = ["REGEDIT4", ""]
    manifest = read_manifest(manifest_path(game_dir))
    package = re.search(r"<Identity\b[^>]*\bName=\"([^\"]+)\"", manifest).group(1)
    # the frameworks' own classes too: their DLLs are linked into the app's folder
    if store:
        for _, _, folder in matched_frameworks(game_dir, store):
            if folder:
                manifest += read_manifest(manifest_path(os.path.join(store, folder)), errors="replace")
    for server in re.findall(r"<InProcessServer>(.*?)</InProcessServer>", manifest, re.S):
        dll = re.search(r"<Path>([^<]+)</Path>", server).group(1)
        for cls in re.findall(r'ActivatableClassId="([^"]+)"', server):
            if dll.lower() == "clrhost.dll":
                # a managed WinRT component Windows hosts through its own CLRHost.dll, which isn't in the package: Wine's
                # wpnapps.dll stands in, building the objects from the package's .winmd (see components())
                out += ["[-" + reg_key(cls)[1:], "", package_reg_key(package, cls),
                        '"DllPath"="C:\\\\windows\\\\system32\\\\wpnapps.dll"', ""]
                continue
            # the manifest's Path (GearGame\Binaries\x.dll) is a Windows path relative to the package: escape it
            # for .reg. The global key an older setup wrote for the class is removed.
            out += ["[-" + reg_key(cls)[1:], "", package_reg_key(package, cls),
                    '"DllPath"="%s"' % dll.replace("\\", "\\\\"), ""]
    # marshaling of the app's own interfaces between apartments: a windows.activatableClass.proxyStub extension names
    # a DLL whose DllGetClassObject makes the proxy and stub (Asphalt 7's Microsoft.Xbox.dll, for ICallbackInvoker).
    # The class is global, and apps built with the same library register the same one (Asphalt 7, Despicable Me and
    # Jetpack Joyride all carry Microsoft.Xbox.dll as {10EE0CAA-...}), so it is registered by its path in the package,
    # not in one app's folder: COM loads it with the DLL search, which finds each app's own copy next to its executable
    # or in its folder (Pogue and the runners start it there). A path naming one app's folder broke the others once that app was
    # removed, or in a copy of the prefix without it.
    for proxy in re.findall(r"<ProxyStub\b(.*?)</ProxyStub>", manifest, re.S):
        clsid = re.search(r'ClassId="([^"]+)"', proxy)
        path = re.search(r"<Path>([^<]+)</Path>", proxy)
        if not clsid or not path:
            continue
        clsid = "{" + clsid.group(1).strip("{}").upper() + "}"
        out += ["[HKEY_LOCAL_MACHINE\\Software\\Classes\\CLSID\\%s\\InprocServer32]" % clsid,
                '@="%s"' % path.group(1).replace("\\", "\\\\"),
                '"ThreadingModel"="Both"', ""]
        for iid in re.findall(r'InterfaceId="([^"]+)"', proxy):
            iid = "{" + iid.strip("{}").upper() + "}"
            out += ["[HKEY_LOCAL_MACHINE\\Software\\Classes\\Interface\\%s\\ProxyStubClsid32]" % iid,
                    '@="%s"' % clsid, ""]
    for dll, classes in WINE_CLASSES.items():
        for cls in classes:
            out += [reg_key(cls), '"DllPath"="C:\\\\windows\\\\system32\\\\%s"' % dll, ""]
    # write crash dumps to C:\crash.txt so bug reports have a backtrace
    out += ["[HKEY_LOCAL_MACHINE\\Software\\Microsoft\\Windows NT\\CurrentVersion\\AeDebug]",
            '"Debugger"="C:\\\\windows\\\\system32\\\\cmd.exe /c C:\\\\windows\\\\system32\\\\winedbg.exe --auto %ld %ld > C:\\\\crash.txt 2>&1"',
            '"Auto"="1"', ""]
    sys.stdout.write("\r\n".join(out) + "\r\n")


def unregister(reg_file):
    """Undo the app's own part of a registry file written by registry(): its package's WinRT classes. The global keys
    it writes (Wine's stand-in classes, the crash handler) serve every app and stay; so do proxy/stub classes, which
    other apps built with the same library share (registered by the DLL's path in the package, they name no folder)."""
    text = open(reg_file, encoding="utf-8", errors="replace").read()
    packages = sorted(set(re.findall(r"^\[HKEY_LOCAL_MACHINE\\Software\\Wine\\WindowsRuntime\\Packages\\([^\\\]]+)\\",
                                     text, re.M)))
    out = ["REGEDIT4", ""]
    for package in packages:
        out += ["[-HKEY_LOCAL_MACHINE\\Software\\Wine\\WindowsRuntime\\Packages\\%s]" % package, ""]
    sys.stdout.write("\r\n".join(out) + "\r\n")


def timezone_mui(exported):
    # Wine gives each time zone MUI_Display/MUI_Std/MUI_Dlt values ("@tzres.dll,-n"). .NET resolves those through
    # Environment.SystemDirectory, which IL2CPP refuses in a UWP app ("Failed getting the path of a special folder"),
    # so DateTime.Now threw in Microsoft Sudoku's start-up. Without them .NET uses the plain Display/Std/Dlt names.
    data = open(exported, "rb").read()
    text = data.decode("utf-16") if data[:2] in (b"\xff\xfe", b"\xfe\xff") else data.decode("utf-8", "replace")
    out, key = ["REGEDIT4", ""], None
    for line in text.splitlines():
        if line.startswith("[") and line.endswith("]"):
            key = line
        else:
            m = re.match(r'"(MUI_(?:Display|Std|Dlt))"=', line)
            if m and key:
                out += [key, '"%s"=-' % m.group(1), ""]
    sys.stdout.write("\r\n".join(out) + "\r\n")


def info(package_dir):
    path = manifest_path(package_dir)
    if not os.path.exists(path):
        sys.exit("AppxManifest.xml not found in %s: is this an unpacked UWP package folder?" % package_dir)
    manifest = open(path, encoding="utf-8").read()
    name = re.search(r"<Identity\b[^>]*\bName=\"([^\"]+)\"", manifest)
    exe = re.search(r"<Application\b[^>]*\bExecutable=\"([^\"]+)\"", manifest)
    if not name or not exe:
        sys.exit("no package name or application executable in %s" % path)
    print("%s\t%s" % (canonical_package_name(name.group(1)), gdk_launch_target(package_dir, exe.group(1))))


def msil_note(package_dir):
    """a note when the app's executable is .NET IL not compiled to native code (a Windows 8.x C# app, or a package
    from outside the Store, which the Store compiles with .NET Native before installing it): those need the .NET
    runtime with WinRT support, which Wine doesn't have; None otherwise"""
    try:
        manifest = open(manifest_path(package_dir), encoding="utf-8").read()
    except OSError:
        return None
    exe = re.search(r"<Application\b[^>]*\bExecutable=\"([^\"]+)\"", manifest)
    if not exe or "Microsoft.NET.Native" in manifest or clr_app_arch(package_dir):
        return None   # .NET Native, or IL that runs on CoreCLR
    path = find_case_insensitive(package_dir, exe.group(1).replace("\\", "/"))
    try:
        with open(path, "rb") as f:
            data = f.read(1 << 20)
        pe = struct.unpack_from("<I", data, 0x3c)[0]
        if data[pe:pe + 4] != b"PE\0\0":
            return None
        magic = struct.unpack_from("<H", data, pe + 24)[0]
        dirs = pe + 24 + (112 if magic == 0x20b else 96)
        clr_rva, clr_size = struct.unpack_from("<II", data, dirs + 14 * 8)
    except (OSError, struct.error, TypeError):
        return None
    if not clr_rva or not clr_size:
        return None
    return ("%s is a .NET program that was never compiled to native code and isn't made for the Windows Runtime (its "
            "TargetFramework is neither .NETCore nor WindowsPhoneApp), so wine-pogue doesn't start it on CoreCLR; "
            "the Store's own package of the app, installed on Windows and copied from C:\\Program Files\\WindowsApps, "
            "may be a different build that runs." % exe.group(1))


def png_width(path):
    try:
        with open(path, "rb") as f:
            header = f.read(24)
    except OSError:
        return 0
    if len(header) < 24 or header[:8] != b"\x89PNG\r\n\x1a\n" or header[12:16] != b"IHDR":
        return 0
    return int.from_bytes(header[16:20], "big")


def find_case_insensitive(root, relative):
    """root/relative with each part matched regardless of case, as Windows does ("Assets" finds "assets")."""
    path = root
    for part in [p for p in relative.split("/") if p]:
        try:
            match = next((n for n in os.listdir(path) if n.lower() == part.lower()), None)
        except OSError:
            return None
        if match is None:
            return None
        path = os.path.join(path, match)
    return path


# Package names as their games' other packages and wine-pogue's own settings spell them: a GDK game's
# MicrosoftGame.config may write its name in capitals (Minecraft's MICROSOFT.MINECRAFTUWP), which Windows doesn't tell
# apart, but folders and settings files on Linux do.
KNOWN_PACKAGE_NAMES = ("Microsoft.MinecraftUWP", "Microsoft.MinecraftWindowsBeta")


def canonical_package_name(name):
    """name as wine-pogue spells the package (KNOWN_PACKAGE_NAMES, the apps' defaults and settings), else as given"""
    if not name:
        return name
    known = list(KNOWN_PACKAGE_NAMES)
    here = os.path.dirname(os.path.abspath(__file__))
    for folder in (os.environ.get("WINE_UWP_APPS_DIR") or "", os.path.join(here, "apps"),
                   os.path.join(here, "..", "apps")):
        try:
            known += [os.path.splitext(f)[0] for f in os.listdir(folder) if f.endswith((".defaults", ".conf"))]
        except OSError:
            pass
    return next((k for k in known if k.lower() == name.lower()), name)


def gdk_launch_target(package_dir, exe):
    """the program a GDK game copied from Windows really starts: Windows registers its GameLaunchHelper.exe, which
    reads MicrosoftGame.config with Windows' own GameConfigHelper.dll and starts the game named there"""
    if not exe or exe.lower() != "gamelaunchhelper.exe":
        return exe
    try:
        for name in os.listdir(package_dir):
            if name.lower() == "microsoftgame.config":
                with open(os.path.join(package_dir, name), encoding="utf-8-sig", errors="replace") as f:
                    found = re.search(r'<Executable\b[^>]*\bName="([^"]+)"', f.read())
                return found.group(1) if found else exe
    except OSError:
        pass
    return exe


# a folder named for a resource qualifier ("scale-180", "targetsize-48", "contrast-high", a language such as "en-us")
QUALIFIER_FOLDER = re.compile(r"^(?:(?:scale|targetsize|contrast|altform|theme|lang|language|layoutdir|homeregion|"
                              r"dxfeaturelevel|configuration|devicefamily)-[\w-]+|[a-z]{2,3}(?:-[a-z0-9]{2,8})+)$", re.I)


def image_variants(package_dir, logo):
    """[(path, qualifiers)] for each file a manifest's image name ("Images\\Logo.png") stands for: the name with
    qualifiers in it ("Logo.scale-200.png", "Logo.targetsize-48_altform-unplated.png") or inside qualifier folders
    ("scale-180\\Logo.png", "en-us\\scale-100\\Logo.png"), as Windows' resource system finds them. The qualifiers
    come lowercased, each starting with a dot. Any extension when the name has none."""
    logo = logo.replace("\\", "/")
    folder = find_case_insensitive(package_dir, os.path.dirname(logo))
    base, ext = os.path.splitext(os.path.basename(logo))
    out = []
    if folder is None or not base:
        return out

    def scan(directory, qualifiers, depth):
        try:
            names = os.listdir(directory)
        except OSError:
            return
        for name in names:
            path = os.path.join(directory, name)
            if os.path.isdir(path):
                if depth < 2 and QUALIFIER_FOLDER.match(name):
                    scan(path, qualifiers + "." + name.lower(), depth + 1)
                continue
            stem, e = os.path.splitext(name)
            if (ext and e.lower() != ext.lower()) or not stem.lower().startswith(base.lower()):
                continue
            more = stem[len(base):].lower()
            if more and not more.startswith("."):
                continue   # "Logo2.png" isn't "Logo.png"
            out.append((path, qualifiers + more))

    scan(folder, "", 0)
    return out


def best_icon(package_dir, logo):
    """The largest image (up to 256 pixels) among the logo's size and scale variants, preferring the "unplated" ones
    (no coloured tile behind them) and skipping high-contrast ones; the same choice the CoreWindow makes for its icon."""
    best = None
    for path, qualifiers in image_variants(package_dir, logo):
        if not path.lower().endswith(".png") or "contrast-" in qualifiers:
            continue
        size = png_width(path)
        if not size or size > 256:
            continue
        rank = 0 if "altform-lightunplated" in qualifiers else 2 if "altform-unplated" in qualifiers else 1
        if best is None or (rank, size) > best[:2]:
            best = (rank, size, path)
    return best[2] if best else None


def best_image(package_dir, logo):
    """The largest variant (by file size) of a tile or splash image, any scale, PNG or JPEG, skipping high-contrast
    ones: for showing the app's artwork large, where best_icon's 256-pixel limit doesn't apply."""
    best = None
    for path, qualifiers in image_variants(package_dir, logo):
        if "contrast-" in qualifiers or not path.lower().endswith((".png", ".jpg", ".jpeg")):
            continue
        try:
            size = os.path.getsize(path)
        except OSError:
            continue
        if best is None or size > best[0]:
            best = (size, path)
    return os.path.abspath(best[1]) if best else None


# where packages keep their images, and the names Windows 10 and Windows 8 manifests give them, for a package whose
# manifest names images it doesn't hold
IMAGE_FOLDERS = ("Assets", "Images", "", "Resources", "Content", "Assets/Images", "Content/Images")
IMAGE_NAMES = {
    "icon": ("Square44x44Logo", "Square150x150Logo", "SmallLogo", "Logo", "StoreLogo"),
    "square": ("Square310x310Logo", "Square150x150Logo", "LargeTile", "Logo"),
    "wide": ("Wide310x150Logo", "WideLogo", "WideTile"),
    "splash": ("SplashScreen",),
}


def guess_image(package_dir, kind):
    """The package's image of a kind ("icon", "square", "wide", "splash") by the usual names in the usual folders,
    for when the manifest's own names find nothing."""
    find = best_icon if kind == "icon" else best_image
    for name in IMAGE_NAMES[kind]:
        for folder in IMAGE_FOLDERS:
            found = find(package_dir, (folder + "/" if folder else "") + name)
            if found:
                return os.path.abspath(found)
    return None


# ---- resources.pri: names a manifest gives as "ms-resource:..." (port of patches 0100 and 0122's reader) ----

def _u16(d, o):
    return int.from_bytes(d[o:o + 2], "little")


def _u32(d, o):
    return int.from_bytes(d[o:o + 4], "little")


def _user_languages():
    """The user's languages, best first, from LANGUAGE and LANG ("en_NZ.UTF-8" -> "en-NZ"), then en-US."""
    out = []
    for var in ("LANGUAGE", "LC_ALL", "LC_MESSAGES", "LANG"):
        for v in os.environ.get(var, "").split(":"):
            v = v.split(".")[0].split("@")[0].replace("_", "-")
            if v and v not in ("C", "POSIX") and v not in out:
                out.append(v)
    if "en-US" not in out:
        out.append("en-US")
    return out[:8]


def _language_match(value, language):
    a, b = value.lower().split("-"), language.lower().split("-")
    n = 0
    for x, y in zip(a, b):
        if x != y:
            return n
        n += 1
    return n + 8 if len(a) == len(b) == n else n


def _language_score(value, languages):
    best = 0
    for one in value.split(";"):
        for i, lang in enumerate(languages):
            m = _language_match(one, lang)
            if m:
                best = max(best, (8 - i) * 16 + m)
    return best


class Pri:
    """The strings of a package's resources.pri, by name ("Resources/AppName"), in the user's language."""

    def __init__(self, path):
        d = open(path, "rb").read()
        if len(d) < 32 or d[:7] != b"mrm_pri":
            raise ValueError("not a PRI file")
        self.d = d
        toc, start, count = _u32(d, 16), _u32(d, 20), _u16(d, 24)
        self.sections = []
        for i in range(count):
            e = toc + i * 32
            ident = d[e:e + 16]
            offset, length = start + _u32(d, e + 24), _u32(d, e + 28)
            # a section: a 32-byte header, its content, an 8-byte footer
            self.sections.append((ident, d[offset + 32:offset + length - 8] if length >= 40 else b""))
        self.languages = _user_languages()

        def find(*names):
            for i, (ident, body) in enumerate(self.sections):
                if body and any(ident.startswith(n) for n in names):
                    return i
            return -1
        schema = find(b"[mrm_hschemaex]", b"[mrm_hschema]")
        self.map = find(b"[mrm_res_map2_]", b"[mrm_res_map__]")
        self.decisions = find(b"[mrm_decn_info]")
        if schema < 0 or self.map < 0:
            raise ValueError("no schema or resource map")
        self.names = self._schema(self.sections[schema][1], self.sections[schema][0].startswith(b"[mrm_hschemaex]"))

    def _schema(self, s, extended):
        if _u16(s, 0) != 1:
            raise ValueError("unknown schema version")
        unique_length, name_length = _u16(s, 2), _u16(s, 4)
        pos = 8
        extended_names = False
        if extended:
            extended_names = s[pos:pos + 13] == b"[def_hnamesx]"
            pos += 16
        scopes, items = _u32(s, pos + 12), _u32(s, pos + 16)
        pos += 20 + (unique_length + name_length) * 2 + 2
        unicode_length = _u32(s, pos + 16)
        pos += 24 + (4 if extended_names else 0)
        count = scopes + items
        entries = pos
        unicode = entries + count * 12 + scopes * 8 + items * 2
        ascii_ = unicode + unicode_length * 2
        table = []
        for i in range(count):
            p = entries + i * 12
            flags = s[p + 7]
            table.append((_u16(s, p), _u16(s, p + 2), flags, _u16(s, p + 8) | ((flags & 0xF) << 16), _u16(s, p + 10)))

        def name(e):
            parent, full_len, flags, off, _ = e
            if not full_len:
                return ""
            if flags & 0x20:
                end = s.index(b"\0", ascii_ + off)
                return s[ascii_ + off:end].decode("ascii", "replace")
            o = unicode + off * 2
            chars = []
            while o + 1 < len(s) and _u16(s, o):
                chars.append(_u16(s, o))
                o += 2
            return "".join(map(chr, chars))
        names = {}
        for i, e in enumerate(table):
            if e[2] & 0x10:
                continue   # a scope
            chain, k = [], i
            while k and len(chain) < 64:
                chain.append(k)
                if table[k][0] >= count or table[k][0] == k:
                    break
                k = table[k][0]
            path = "/".join(name(table[c]) for c in reversed(chain))
            names[path.lower()] = e[4]
        return names

    def _choose(self, decision, count):
        if self.decisions < 0 or count <= 1:
            return 0
        s = self.sections[self.decisions][1]
        distinct, qualifiers, sets, decisions, index_entries = (_u16(s, 0), _u16(s, 2), _u16(s, 4), _u16(s, 6), _u16(s, 8))
        data_length = _u16(s, 10) * 2
        quals = 12
        set_infos = quals + decisions * 4
        qual_infos = set_infos + sets * 4
        distinct_infos = qual_infos + qualifiers * 8
        index_table = distinct_infos + distinct * 12
        strings = index_table + index_entries * 2
        if decision >= decisions:
            return 0
        first_set, set_count = _u16(s, quals + decision * 4), _u16(s, quals + decision * 4 + 2)
        best, best_score = 0, 0
        for i in range(min(count, set_count)):
            if first_set + i >= index_entries:
                break
            st = _u16(s, index_table + (first_set + i) * 2)
            if st >= sets:
                break
            first_qual, qual_count = _u16(s, set_infos + st * 4), _u16(s, set_infos + st * 4 + 2)
            score = 1
            for j in range(qual_count):
                q = _u16(s, index_table + (first_qual + j) * 2)
                if q >= qualifiers:
                    break
                dq, fallback = _u16(s, qual_infos + q * 8), _u16(s, qual_infos + q * 8 + 4)
                if dq >= distinct:
                    break
                qtype = _u16(s, distinct_infos + dq * 12 + 2)
                offset = _u32(s, distinct_infos + dq * 12 + 8) * 2
                if qtype != 0 or offset >= data_length:
                    continue
                raw = s[strings + offset:strings + data_length]
                end = next((k for k in range(0, len(raw) - 1, 2) if raw[k] == 0 and raw[k + 1] == 0), len(raw))
                value = raw[:end].decode("utf-16-le", "replace")
                m = _language_score(value, self.languages)
                score = 1024 + m if m else (2 if fallback else 0)
            if score > best_score:
                best, best_score = i, score
        return best

    def string(self, name):
        item = self.names.get(name.lower())
        if item is None:
            return None
        s = self.sections[self.map][1]
        env_length, schema_ref_length, types = _u16(s, 0), _u16(s, 6), _u16(s, 10)
        map_count, group_count = _u16(s, 12), _u16(s, 14)
        info_count, candidates, data_length, large_length = _u32(s, 16), _u32(s, 20), _u32(s, 24), _u32(s, 28)
        types_pos = 32 + env_length + schema_ref_length
        maps = types_pos + types * 8
        groups = maps + map_count * 4
        infos = groups + group_count * 4
        pos = infos + info_count * 4
        large = pos
        large_maps = large_groups = large_infos = 0
        if large_length:
            large_maps, large_groups, large_infos = _u32(s, large), _u32(s, large + 4), _u32(s, large + 8)
        pos += large_length
        string_data = pos + candidates * 8
        total_maps, total_groups = map_count + large_maps, group_count + large_groups
        for i in range(total_maps):
            if i < map_count:
                first_item, group = _u16(s, maps + i * 4), _u16(s, maps + i * 4 + 2)
            else:
                first_item, group = _u32(s, large + 12 + (i - map_count) * 8), _u32(s, large + 12 + (i - map_count) * 8 + 4)
            if group < group_count:
                group_size, first_info = _u16(s, groups + group * 4), _u16(s, groups + group * 4 + 2)
            elif group < total_groups:
                g = large + 12 + large_maps * 8 + (group - group_count) * 8
                group_size, first_info = _u32(s, g), _u32(s, g + 4)
            else:
                group_size, first_info = 1, group - total_groups
            if not first_item <= item < first_item + group_size:
                continue
            j = first_info + (item - first_item)
            if j < info_count:
                decision, info = _u16(s, infos + j * 4), _u16(s, infos + j * 4 + 2)
            elif j - info_count < large_infos:
                e = large + 12 + large_maps * 8 + large_groups * 8 + (j - info_count) * 8
                decision, info = _u32(s, e), _u32(s, e + 4)
            else:
                return None
            info += self._choose(decision, candidates - info)
            if info >= candidates:
                return None
            c = pos + info * 8
            vtype = _u32(s, types_pos + s[c + 1] * 8 + 4) if s[c + 1] < types else 2
            if s[c] == 1:
                source, location, section = _u16(s, c + 2), _u16(s, c + 4), _u16(s, c + 6)
                if source or section >= len(self.sections):
                    return None
                data = self._data_item(self.sections[section][1], location)
            elif s[c] == 0:
                size, offset = _u16(s, c + 2), _u32(s, c + 4)
                data = s[string_data + offset:string_data + offset + size]
            else:
                return None
            if data is None:
                return None
            if vtype in (0, 1):   # UTF-16 string or path
                text = data.decode("utf-16-le", "replace")
            elif vtype in (3, 4, 5, 6):
                text = data.decode("utf-8", "replace")
            else:
                return None
            return text.split("\0")[0]
        return None

    @staticmethod
    def _data_item(s, index):
        strings, blobs = _u16(s, 4), _u16(s, 6)
        start = 12 + strings * 4 + blobs * 8
        if index < strings:
            offset, size = _u16(s, 12 + index * 4), _u16(s, 12 + index * 4 + 2)
        elif index < strings + blobs:
            offset, size = _u32(s, 12 + strings * 4 + (index - strings) * 8), _u32(s, 12 + strings * 4 + (index - strings) * 8 + 4)
        else:
            return None
        return s[start + offset:start + offset + size]


def resource_string(package_dir, ref, _cache={}):
    """The text of an "ms-resource:" reference from the manifest, from the package's resources.pri, or None."""
    if not ref.startswith("ms-resource:"):
        return ref
    path = find_case_insensitive(package_dir, "resources.pri")
    if not path:
        return None
    if path not in _cache:
        try:
            _cache[path] = Pri(path)
        except (OSError, ValueError, IndexError):
            _cache[path] = None
    pri = _cache[path]
    if not pri:
        return None
    name = ref[len("ms-resource:"):]
    if name.startswith("//"):
        name = name[2:].split("/", 1)[1] if "/" in name[2:] else ""   # ms-resource://Package.Name/Resources/X
    # a name without a leading slash is in the Resources map ("ms-resource:LandingPageTitle\\Text"); with one, it is
    # from the root ("ms-resource:///Resources/AppName")
    absolute = name.startswith("/")
    name = name.replace("\\", "/").lstrip("/")
    candidates = [name] if absolute else ["Resources/" + name, name]
    for n in candidates:
        try:
            v = pri.string(n)
        except (IndexError, ValueError):
            v = None
        if v:
            return v
    return None


def manifest_display_name(manifest, visual, package_dir=None):
    for m in (re.search(r'\bDisplayName="([^"]+)"', visual), re.search(r"<DisplayName>([^<]+)</DisplayName>", manifest)):
        if not m:
            continue
        value = html.unescape(m.group(1))   # "Solitaire &amp; Casual Games"
        if value.startswith("ms-resource:"):
            value = resource_string(package_dir, value) if package_dir else None
        if value:
            return value
    return re.search(r"<Identity\b[^>]*\bName=\"([^\"]+)\"", manifest).group(1)


STORE_EDGE = "https://storeedgefd.dsx.mp.microsoft.com/v9.0"
DISPLAY_CATALOG = "https://displaycatalog.mp.microsoft.com/v7.0"
STORE_ID_RE = re.compile(r"^[0-9A-Z]{12}$")


def store_json(url):
    """GET a JSON document from the Store's public catalogue."""
    import gzip
    import json
    import urllib.request
    req = urllib.request.Request(url, headers={"User-Agent": "wine-pogue", "Accept": "application/json",
                                               "Accept-Encoding": "gzip"})
    try:
        with urllib.request.urlopen(req, timeout=30) as f:
            data = f.read()
            if f.headers.get("Content-Encoding") == "gzip": data = gzip.decompress(data)
        return json.loads(data)
    except (OSError, ValueError) as e:
        raise SystemExit("couldn't read the Microsoft Store's catalogue: %s" % getattr(e, "reason", e))


def store_id_for(target, market):
    """The Store ID of a package folder (looked up by its package family name), or TARGET when it is one already."""
    if STORE_ID_RE.match(target): return target
    family = package_family(open(manifest_path(target), encoding="utf-8", errors="replace").read())
    q = urllib.parse.urlencode({"alternateId": "PackageFamilyName", "value": family, "market": market,
                                "languages": "en-US"})
    products = store_json("%s/products/lookup?%s" % (DISPLAY_CATALOG, q)).get("Products") or []
    if not products: raise SystemExit("%s (%s) isn't in the Microsoft Store's catalogue" % (target, family))
    return products[0]["ProductId"]


def addon_ids(store_id, market):
    """The add-ons the Store lists for an app: its product page's add-on lists and every page of its add-on list
    (the pages are uneven, so all of them are read and the two joined), in the order first seen."""
    q = urllib.parse.urlencode({"market": market, "locale": "en-US", "deviceFamily": "Windows.Desktop"})
    ids = []
    def add(i):
        if i and i != store_id and i not in ids: ids.append(i)
    page = store_json("%s/pages/pdp?productId=%s&%s" % (STORE_EDGE, store_id, q))
    for item in page if isinstance(page, list) else []:
        payload = item.get("Payload") or {}
        if isinstance(payload, dict) and payload.get("ListType") == "AddOnDetails":
            for card in payload.get("Cards") or payload.get("Products") or []: add(card.get("ProductId"))
    skip, total = 0, 1
    while skip < total and skip < 1000:
        payload = store_json("%s/products/%s/addons?%s&skipItems=%d" % (STORE_EDGE, store_id, q, skip)).get("Payload") or {}
        for a in payload.get("AddOns") or []: add(a.get("ProductId"))
        total, step = payload.get("TotalItems") or 0, payload.get("PageSize") or 0
        if not step: break
        skip += step
    return ids


def catalogue_products(ids, market):
    """Catalogue entries of products, by Store ID (20 to a request)."""
    out = {}
    for i in range(0, len(ids), 20):
        q = urllib.parse.urlencode({"bigIds": ",".join(ids[i:i + 20]), "market": market, "languages": "en-US"})
        for p in store_json("%s/products?%s" % (DISPLAY_CATALOG, q)).get("Products") or []: out[p["ProductId"]] = p
    return out


def addon_entry(p):
    """One add-on as list-dlc reports it."""
    props = p.get("Properties") or {}
    skus = p.get("DisplaySkuAvailabilities") or []
    prices, currency, members = [], "", []
    for s in skus:
        sp = (s.get("Sku") or {}).get("Properties") or {}
        for b in sp.get("BundledSkus") or []:
            if b.get("BigId") and b["BigId"] not in members: members.append(b["BigId"])
        for a in s.get("Availabilities") or []:
            if "Purchase" not in (a.get("Actions") or []): continue
            price = ((a.get("OrderManagementData") or {}).get("Price") or {})
            if price.get("ListPrice") is not None:
                prices.append(price["ListPrice"])
                currency = price.get("CurrencyCode") or currency
    kind = p.get("ProductKind") or ""
    if members: kind = "Bundle"
    elif "Consumable" in kind: kind = "Consumable"
    title = ((p.get("LocalizedProperties") or [{}])[0]).get("ProductTitle") or ""
    price = min(prices) if prices else None
    return {"store_id": p["ProductId"], "token": props.get("InAppOfferToken") or "", "kind": kind, "title": title,
            "price": price, "currency": currency, "free": price == 0, "package": props.get("PackageIdentityName") or "",
            "contains": members}


def list_dlc(target, as_json=False, market="US"):
    """Every add-on of an app the Store lists, in the Store's order, then the contents of its bundles (fetched too)."""
    store_id = store_id_for(target, market)
    ids = addon_ids(store_id, market)
    products = catalogue_products(ids, market)
    extra = [m for p in products.values() for m in addon_entry(p)["contains"] if m not in products and m != store_id]
    products.update(catalogue_products(list(dict.fromkeys(extra)), market))
    entries = [addon_entry(products[i]) for i in list(dict.fromkeys(ids + extra)) if i in products]
    if as_json:
        import json
        json.dump({"store_id": store_id, "market": market, "addons": entries}, sys.stdout, indent=1)
        sys.stdout.write("\n")
        return
    print("# %s: %d add-ons (Store ID<TAB>offer token<TAB>kind<TAB>price<TAB>title)" % (store_id, len(entries)))
    for e in entries:
        price = "free" if e["free"] else "?" if e["price"] is None else "%.2f %s" % (e["price"], e["currency"])
        title = e["title"] + (" (contains %s)" % ", ".join(e["contains"]) if e["contains"] else "")
        print("\t".join((e["store_id"], e["token"] or "-", e["kind"], price, title)))


def publisher_id(publisher):
    """The 13 characters after the name in a package family name: the first 8 bytes of the SHA-256 of the publisher
    string (UTF-16), in base 32 without a, i, l, o and u ("CN=Microsoft Corporation, ..." gives 8wekyb3d8bbwe)."""
    digest = hashlib.sha256(publisher.encode("utf-16-le")).digest()[:8]
    bits = "".join(format(b, "08b") for b in digest) + "0"
    return "".join("0123456789abcdefghjkmnpqrstvwxyz"[int(bits[i:i + 5], 2)] for i in range(0, 65, 5))


def package_family(manifest):
    """The package family name, made the way wine-pogue's kernelbase makes it (Windows' own way: the name and the
    publisher id). Saves live in AppData\\Local\\Packages\\<family>."""
    ident = dict(re.findall(r'(\w+)="([^"]*)"', re.search(r"<Identity\b([^>]*)>", manifest).group(1)))
    return "%s_%s" % (ident["Name"], publisher_id(html.unescape(ident.get("Publisher", ""))))


def app_details(package_dir):
    """Everything a front end shows about a package folder, as a dict."""
    manifest = read_manifest(manifest_path(package_dir))
    visual = re.search(r"<(?:\w+:)?VisualElements\b[^>]*>", manifest)
    visual = visual.group(0) if visual else ""
    tile = re.search(r"<(?:\w+:)?DefaultTile\b[^>]*>", manifest)
    tile = tile.group(0) if tile else ""
    splash = re.search(r"<(?:\w+:)?SplashScreen\b[^>]*>", manifest)
    splash = splash.group(0) if splash else ""
    icon = None
    # Windows 10 names, then Windows 8's (SmallLogo, Logo)
    # a 30-pixel SmallLogo loses to a 150-pixel Logo; otherwise the first found wins
    for attr in ("Square44x44Logo", "Square150x150Logo", "SmallLogo", "Logo"):
        m = re.search(r'\b%s="([^"]+)"' % attr, visual)
        found = best_icon(package_dir, m.group(1)) if m else None
        if found and (not icon or png_width(icon) < 64 <= png_width(found)):
            icon = found
        if icon and png_width(icon) >= 64:
            break

    def attr(tag, name):
        m = re.search(r'\b%s="([^"]*)"' % name, tag)
        return html.unescape(m.group(1)) if m else None

    def image(tag, name):
        value = attr(tag, name)
        return best_image(package_dir, value) if value else None

    def element(name):
        m = re.search(r"<%s>([^<]*)</%s>" % (name, name), manifest)
        return resource_string(package_dir, html.unescape(m.group(1).strip())) if m else None

    name, version, arch, _ = manifest_identity(manifest)
    exe = re.search(r"<Application\b[^>]*\bExecutable=\"([^\"]+)\"", manifest)
    description = attr(visual, "Description")
    return {
        "name": canonical_package_name(name),
        "version": version,
        "architecture": arch,
        "display_name": manifest_display_name(manifest, visual, package_dir),
        "publisher": element("PublisherDisplayName"),
        "description": (resource_string(package_dir, description) if description else None) or element("Description"),
        "background_color": attr(visual, "BackgroundColor"),
        "executable": gdk_launch_target(package_dir, exe.group(1)) if exe else None,
        "kind": app_kind(package_dir, manifest),
        "family": package_family(manifest),
        "icon": os.path.abspath(icon) if icon else guess_image(package_dir, "icon"),
        "square_image": image(tile, "Square310x310Logo") or image(visual, "Square150x150Logo") or image(visual, "Logo")
                        or guess_image(package_dir, "square"),
        "wide_image": image(tile, "Wide310x150Logo") or image(tile, "WideLogo") or guess_image(package_dir, "wide"),
        "splash_image": image(splash, "Image") or guess_image(package_dir, "splash"),
        "splash_color": attr(splash, "BackgroundColor"),
        "dependencies": [dict(re.findall(r'(\w+)="([^"]*)"', d)).get("Name") for d in
                         re.findall(r"<PackageDependency\b([^>]*)>", manifest)],
    }


def appinfo(package_dir):
    details = app_details(package_dir)
    print("%s\t%s" % (details["display_name"].replace("\t", " "), details["icon"] or ""))


def apps_json(users_dir_name):
    """Read the apps set up, one per line (name, prefix, package folder, version slot, app folder,
    launcher file, settings file), and print them as a JSON array with their manifest details, saves folder and versions."""
    import json
    versions_root = os.path.join(os.environ["UWP_VERSIONS"])
    out = []
    for line in sys.stdin.read().splitlines():
        if not line.strip():
            continue
        name, prefix, source, slot, app_dir, launcher, env_file, own = (line.split("\t") + [""] * 8)[:8]
        try:
            details = app_details(app_dir)
        except Exception as e:   # a broken link or manifest shouldn't hide every other app
            details = {"name": name, "display_name": name, "error": str(e)}
        data_dir = os.path.join(prefix, "drive_c", "users", users_dir_name, "AppData", "Local", "Packages",
                                details.get("family") or name)
        versions = []
        folder = os.path.join(versions_root, name)
        if os.path.isdir(folder):
            for s in sorted(os.listdir(folder)):
                src_file = os.path.join(folder, s, "source")
                if not os.path.isfile(src_file):
                    continue
                vsrc = open(src_file, encoding="utf-8").read().strip()
                try:
                    vver = manifest_identity(open(manifest_path(vsrc), encoding="utf-8",
                                                  errors="replace").read())[1]
                except (OSError, TypeError):
                    vver = None
                versions.append({"slot": s, "source": vsrc, "version": vver, "active": s == slot,
                                 "data_dir": os.path.join(folder, s, "data"),
                                 "available": vver is not None})
        details.update({
            "prefix": prefix,
            "own_prefix": own == "1",
            "source": source or None,
            "slot": slot or None,
            "app_dir": app_dir,
            "data_dir": data_dir,
            "launcher": launcher or None,
            "settings_file": env_file,
            "versions": versions,
        })
        out.append(details)
    json.dump(out, sys.stdout, indent=1)
    sys.stdout.write("\n")


def native_copy(src, dest):
    data = bytearray(open(src, "rb").read())
    marker = b"Wine builtin DLL"
    if data[0x40:0x40 + len(marker)] == marker:
        data[0x40:0x40 + len(marker)] = bytes(len(marker))
    with open(dest, "wb") as out:
        out.write(data)


# ---- packages given as files ----

class FileSlice(io.RawIOBase):
    """A read-only view of part of a file: a package stored uncompressed inside a bundle, read in place."""
    def __init__(self, path, start, size):
        self.f, self.start, self.size, self.pos = open(path, "rb"), start, size, 0
    def readable(self): return True
    def seekable(self): return True
    def tell(self): return self.pos
    def seek(self, offset, whence=0):
        self.pos = max(0, offset if whence == 0 else self.pos + offset if whence == 1 else self.size + offset)
        return self.pos
    def readinto(self, buf):
        n = max(0, min(len(buf), self.size - self.pos))
        self.f.seek(self.start + self.pos)
        data = self.f.read(n)
        buf[:len(data)] = data
        self.pos += len(data)
        return len(data)


class BundleFolder:
    """An .appxbundle unpacked into a folder (its packages as files beside AppxMetadata/AppxBundleManifest.xml, as
    players often get them), read like the bundle file: the few ZipFile methods extract_package uses."""
    class Member:
        def __init__(self, path, name):
            self.path, self.filename = path, name
    def __init__(self, folder):
        self.folder, self.members = folder, {}
        for top, _, files in os.walk(folder):
            for f in files:
                path = os.path.join(top, f)
                self.members[os.path.relpath(path, folder).replace(os.sep, "/")] = path
    def namelist(self): return list(self.members)
    def getinfo(self, name): return BundleFolder.Member(self.members[name], name)
    def read(self, name):
        with open(self.members[name], "rb") as f:
            return f.read()


def is_bundle_folder(path):
    return (os.path.isdir(path) and os.path.isfile(os.path.join(path, "AppxMetadata", "AppxBundleManifest.xml"))
            and not os.path.isfile(manifest_path(path)))


def bundle_member(name, names):
    """a bundle manifest's FileName as the bundle names the member: as written, or %-escaped either way (zip members
    are escaped; a bundle unpacked by some tools keeps the escapes in its file names)"""
    for member in (name, urllib.parse.unquote(name), urllib.parse.quote(name, safe="/")):
        if member in names:
            return member
    return None


def open_member(path, info, scratch):
    """A bundle's inner package as a seekable file: in place when stored, else copied out to a temporary file."""
    if isinstance(info, BundleFolder.Member):
        return open(info.path, "rb")
    if info.compress_type == zipfile.ZIP_STORED:
        with open(path, "rb") as f:
            f.seek(info.header_offset)
            header = f.read(30)
            start = info.header_offset + 30 + int.from_bytes(header[26:28], "little") + int.from_bytes(header[28:30], "little")
        return FileSlice(path, start, info.file_size)
    import tempfile
    os.makedirs(scratch, exist_ok=True)
    tmp = tempfile.TemporaryFile(dir=scratch)   # removed when closed
    with zipfile.ZipFile(path) as z, z.open(info) as src:
        shutil.copyfileobj(src, tmp, 1 << 20)
    tmp.seek(0)
    return tmp


def open_package_file(source):
    if is_bundle_folder(source):
        return BundleFolder(source)
    try:
        return zipfile.ZipFile(source)
    except (zipfile.BadZipFile, OSError):
        sys.exit("%s is not a readable package: encrypted Store downloads (.eappx, .emsix) can't be used, "
                 "only plain .appx/.msix files" % source)


def package_file_identity(source):
    """(name, version) of a package file without unpacking it; for a bundle, the bundle's own identity, which has
    the same name as its application package; for a Windows Phone .xap, the package it becomes."""
    source = gdk_content(source)
    if is_gdk(source):
        d = gdk_details(gdk_read(source, gdk_names(source)[GDK_CONFIG]))
        return d["name"], d["version"]
    if is_xap(source):
        z = BundleFolder(source) if os.path.isdir(source) else zipfile.ZipFile(source)
        d = xap_details(z.read(xap_manifest_name(z.namelist())).decode("utf-8-sig", "replace"),
                        os.path.splitext(os.path.basename(os.path.normpath(source)))[0])
        return d["name"], d["version"]
    z = open_package_file(source)
    names = set(z.namelist())
    for member in ("AppxMetadata/AppxBundleManifest.xml", "AppxManifest.xml"):
        if member in names:
            ident = re.search(r"<Identity\b([^>]*)>", z.read(member).decode("utf-8", "replace"))
            attrs = dict(re.findall(r'(\w+)="([^"]*)"', ident.group(1))) if ident else {}
            if attrs.get("Name"):
                return attrs["Name"], attrs.get("Version", "0")
    sys.exit("%s has no AppxManifest.xml: is it a UWP package?" % source)


def is_framework(path):
    """Is a package folder or file a framework package (VCLibs, .NET Native, WinUI ...) rather than an app?"""
    if os.path.isdir(path):
        manifest = manifest_path(path)
        text = open(manifest, encoding="utf-8", errors="replace").read() if os.path.exists(manifest) else ""
    else:
        z = open_package_file(path)
        text = z.read("AppxManifest.xml").decode("utf-8", "replace") if "AppxManifest.xml" in z.namelist() else ""
    return bool(re.search(r"<(?:\w+:)?Framework>\s*true\s*</(?:\w+:)?Framework>", text, re.I))


def arm_supported():
    """Whether this Wine runs 32-bit ARM apps (wowarmhw.dll and the ARM DLLs, lib/wine/arm-windows): looked for beside
    this script, in a runner or release (share/wine/uwp/uwptool.py) or a checkout's build (scripts/uwptool.py)"""
    here = os.path.dirname(os.path.abspath(__file__))
    roots = [os.environ.get("UWP_WINE_ROOT", ""), os.path.join(here, "..", "..", ".."),
             os.path.join(here, "..", "build", "wine-root", "usr", "local")]
    for root in roots:
        lib = os.path.join(root, "lib", "wine")
        if root and os.path.isfile(os.path.join(lib, "arm-windows", "ntdll.dll")) and \
                os.path.isfile(os.path.join(lib, "x86_64-windows", "wowarmhw.dll")):
            return True
    return False


def arm_only_message(source, archs, manifest):
    """One line for a front end (Pogue shows the last line of the error): an app built only for ARM processors"""
    phone = "Windows.Mobile" in manifest or "PhoneIdentity" in manifest
    what = "ARM phones and tablets" if phone else "ARM processors"
    return ("%s has only %s code: it was built for %s, and wine-pogue runs x64, x86 and neutral (processor-independent) "
            "packages. A version of the app with x86 or x64 code (often in the .appxbundle offered for PCs) would run."
            % (os.path.basename(source), " and ".join(sorted(a.upper() for a in archs)), what))


ARM_MACHINES = {0x1c4: ("x86", 0x14c), 0xaa64: ("x64", 0x8664)}   # ARMNT -> i386, ARM64 -> AMD64
CONVERTED_LIST = ".wine-pogue-converted"   # in the package folder: files changed at unpacking, which verify skips


def arm_il_only(z):
    """whether an ARM package's code is all .NET IL (a C# or VB app, such as most Windows Phone 8.1 apps): its programs
    run on CoreCLR like any IL-only app, as it would with the machine its assemblies name changed. False when any
    program or library is native ARM code."""
    programs = 0
    for info in z.infolist():
        if info.is_dir() or not info.filename.lower().endswith((".exe", ".dll")):
            continue
        clr = pe_clr_info(z.read(info))
        if not clr or not clr[0]:
            return False
        programs += 1
    return programs > 0


def convert_arm_il(folder):
    """An IL-only ARM package unpacked in folder: its assemblies marked for ARM become x86 ones (32-bit, as on the
    phone; ARM64 ones x64) and its manifest's architecture follows, so CoreCLR loads them and the frameworks matched
    are the PC's. The changed files are listed in CONVERTED_LIST."""
    changed = []
    for base, _, files in os.walk(folder):
        for name in files:
            if not name.lower().endswith((".exe", ".dll", ".winmd")):
                continue
            path = os.path.join(base, name)
            with open(path, "r+b") as f:
                head = f.read(4096)
                try:
                    pe = struct.unpack_from("<I", head, 0x3c)[0]
                    machine = struct.unpack_from("<H", head, pe + 4)[0]
                except struct.error:
                    continue
                if head[pe:pe + 4] != b"PE\0\0" or machine not in ARM_MACHINES:
                    continue
                clr = pe_clr_info(path)
                if not clr or not clr[0]:
                    continue
                f.seek(pe + 4)
                f.write(struct.pack("<H", ARM_MACHINES[machine][1]))
                if machine == 0x1c4:
                    # the COR20 header's flags: 32BITREQUIRED, as ARMNT code is 32-bit
                    magic = struct.unpack_from("<H", head, pe + 24)[0]
                    dirs = pe + 24 + (112 if magic == 0x20b else 96)
                    clr_rva = struct.unpack_from("<I", head, dirs + 14 * 8)[0]
                    nsec, optsz = struct.unpack_from("<H", head, pe + 6)[0], struct.unpack_from("<H", head, pe + 20)[0]
                    for i in range(nsec):
                        vsize, va, rsize, raw = struct.unpack_from("<IIII", head, pe + 24 + optsz + 40 * i + 8)
                        if va <= clr_rva < va + max(vsize, rsize):
                            f.seek(clr_rva - va + raw + 16)
                            f.write(struct.pack("<I", clr[1] | 0x2))
                            break
            changed.append(os.path.relpath(path, folder).replace(os.sep, "/"))
    manifest = manifest_path(folder)
    text = open(manifest, encoding="utf-8").read()
    text, n = re.subn(r'(<(?:\w+:)?Identity\b[^>]*\bProcessorArchitecture=")(arm64|arm)(")',
                      lambda m: m.group(1) + ("x64" if m.group(2) == "arm64" else "x86") + m.group(3), text, count=1)
    if n:
        with open(manifest, "w", encoding="utf-8") as f:
            f.write(text)
        changed.append("AppxManifest.xml")
    with open(os.path.join(folder, CONVERTED_LIST), "w") as f:
        f.write("".join(name + "\n" for name in changed))
    print("An ARM package of .NET code only: %d assemblies made x86/x64 ones" % (len(changed) - n), file=sys.stderr)


RESOURCE_PRIS = ".wine-pogue-resources"   # in the package folder: the resource packages' resources.pri files


def user_languages():
    """The player's languages, as primary subtags ("de", "en"), from the locale variables; English always."""
    langs = []
    for var in ("LANGUAGE", "LC_ALL", "LC_MESSAGES", "LANG"):
        for item in os.environ.get(var, "").split(":"):
            lang = re.split(r"[_.@-]", item)[0].lower()
            if lang and lang not in ("c", "posix") and lang not in langs:
                langs.append(lang)
    return langs + ["en"] * ("en" not in langs)


def bundle_resource_packages(bundle):
    """The resource packages of a bundle manifest worth unpacking with its application package, as (file name,
    resource id): every scale and DirectX feature level one (images and textures for other screens and graphics cards;
    the folder's file lookup picks among them), and the language ones for the player's languages."""
    wanted, langs = [], user_languages()
    for m in re.finditer(r"<(?:\w+:)?Package\b([^>]*?)(/>|>(.*?)</(?:\w+:)?Package>)", bundle, re.S):
        attrs = dict(re.findall(r'(\w+)="([^"]*)"', m.group(1)))
        if attrs.get("Type", "application").lower() != "resource" or not attrs.get("FileName"):
            continue
        resources = [dict(re.findall(r'(\w+)="([^"]*)"', r)) for r in re.findall(r"<(?:\w+:)?Resource\b([^>]*)/?>",
                                                                                    m.group(3) or "")]
        languages = [r["Language"].lower() for r in resources if r.get("Language")]
        if languages and not any(re.split(r"[-_]", l)[0] in langs for l in languages):
            continue
        wanted.append((attrs["FileName"], attrs.get("ResourceId") or os.path.splitext(attrs["FileName"])[0]))
    return wanted


PACKAGE_METADATA = {"appxmanifest.xml", "appxblockmap.xml", "appxsignature.p7x", "[content_types].xml"}


def extract_resource_package(source, outer, member, rid, dest, folders, scratch):
    """A bundle's resource package (a language, a scale) unpacked over its application package in dest, as Windows
    merges them: its files beside the app's (never replacing one), its resources.pri as
    .wine-pogue-resources/<resource id>.pri, where the resource manager looks for the strings of other languages."""
    try:
        z = zipfile.ZipFile(open_member(source, outer.getinfo(member), scratch))
    except (zipfile.BadZipFile, OSError) as e:
        print("Skipping resource package %s: %s" % (member, e), file=sys.stderr)
        return
    base = os.path.normpath(dest) + os.sep
    count = 0
    for info in z.infolist():
        if info.is_dir():
            continue
        parts = urllib.parse.unquote(info.filename).replace("\\", "/").split("/")
        if len(parts) == 1 and parts[0].lower() in PACKAGE_METADATA or parts[0].lower() == "appxmetadata":
            continue
        if len(parts) == 1 and parts[0].lower() == "resources.pri":
            safe = re.sub(r"[^\w.-]", "_", rid)[:100] or "resources"
            parts = [RESOURCE_PRIS, safe + ".pri"]
        for i in range(len(parts) - 1):
            key = tuple(p.lower() for p in parts[:i + 1])
            parts[i] = folders.setdefault(key, parts[i])
        target = os.path.normpath(os.path.join(dest, *parts))
        if not target.startswith(base) or os.path.exists(target):
            continue
        os.makedirs(os.path.dirname(target), exist_ok=True)
        with z.open(info) as src, open(target, "wb") as out:
            shutil.copyfileobj(src, out, 1 << 20)
        count += 1
    print("Added %d files of resource package %s" % (count, rid), file=sys.stderr)


# Windows Phone 7/8.0 packages (.xap): a zip with WMAppManifest.xml instead of AppxManifest.xml. They are converted
# into an unpacked package with an AppxManifest.xml written from it, so they install and start as the phone's later
# packages do. A package made from a .xap carries XAP_MARKER, so it can be told from one that had an AppxManifest.xml.
XAP_MARKER = "WinePogue.xap"
# On the phone, Visual C++ 2012's runtime (vccorlib110, msvcr110, msvcp110) came with the system, so a .xap names no
# framework for it: its package depends on Microsoft.VCLibs.110.00, whose vccorlib110 is Microsoft's (Wine's builtin
# is only part of it).
XAP_DEPENDENCIES = """  <Dependencies>
    <PackageDependency Name="Microsoft.VCLibs.110.00" MinVersion="11.0.50727.1" />
  </Dependencies>
"""


# Silverlight and XNA apps (managed .xap) run on wine-pogue's Windows Phone runtime (share/wine/phone, on the .NET Core
# runtime installed for IL-only apps): its host program is copied into the package and started as the app's own.
XAP_HOST = "WinePogue.XapHost.exe"
XAP_HOST_ENTRY = "WinePogue.Phone.XapHost"


def phone_host():
    """WinePogue.XapHost.exe of this Wine's phone runtime (share/wine/phone), looked for as arm_supported looks, or
    None"""
    here = os.path.dirname(os.path.abspath(__file__))
    for root in (os.environ.get("UWP_WINE_ROOT", ""), os.path.join(here, "..", ".."),
                 os.path.join(here, "..", "build", "wine-root", "usr", "local", "share")):
        if root:
            for path in (os.path.join(root, "wine", "phone", XAP_HOST), os.path.join(root, "share", "wine", "phone", XAP_HOST)):
                if os.path.isfile(path):
                    return os.path.normpath(path)
    return None


def pe_machine(head):
    """The machine of a PE file's first bytes (0x1c4 ARM, 0x14c x86, 0x8664 x64), 0 when it isn't one"""
    try:
        o = struct.unpack_from("<I", head, 0x3c)[0]
        return struct.unpack_from("<H", head, o + 4)[0] if head[o:o + 4] == b"PE\0\0" else 0
    except struct.error:
        return 0


def xap_copy_host(package_dir, arch):
    """Puts this Wine's phone host into a package made from a managed .xap, marked ARM when the app has native ARM
    DLLs (Unity's player, ...: the ARM .NET runtime runs it then). True if it was added or changed."""
    host = phone_host()
    if not host:
        return False
    data = bytearray(open(host, "rb").read())
    if arch == "arm":
        struct.pack_into("<H", data, struct.unpack_from("<I", data, 0x3c)[0] + 4, 0x1c4)
    target = os.path.join(package_dir, XAP_HOST)
    if os.path.isfile(target) and open(target, "rb").read() == data:
        os.utime(target)   # Wine prepares the app again while the runtime's host is newer than this copy
        return False
    with open(target + ".tmp", "wb") as out:
        out.write(data)
    os.replace(target + ".tmp", target)
    return True


def xap_update_host(package_dir):
    """A package made from a managed .xap gets this Wine's phone host again (it may have changed with wine-pogue)"""
    if not os.path.isfile(os.path.join(package_dir, XAP_MARKER)):
        return
    text = read_manifest(manifest_path(package_dir)) or ""
    if 'Executable="%s"' % XAP_HOST not in text:
        return
    ident = re.search(r'ProcessorArchitecture="([^"]+)"', text)
    arch = ident.group(1) if ident else "x64"
    if arch == "x64" and xap_native_arm(package_dir) and arm_supported():
        # set up before wine-pogue ran Windows CE ARM libraries (Angry Birds Rio): an ARM app now
        path = manifest_path(package_dir)
        with open(path, encoding="utf-8") as f:
            raw = f.read()
        with open(path + ".tmp", "w", encoding="utf-8") as out:
            out.write(raw.replace('ProcessorArchitecture="x64"', 'ProcessorArchitecture="arm"', 1))
        os.replace(path + ".tmp", path)
        arch = "arm"
        print("the app's native ARM code now runs: it is an ARM app", flush=True)
    if xap_copy_host(package_dir, arch):
        print("the Windows Phone runtime's host was updated", flush=True)
    if xap_patch_unity_bridge(package_dir):
        print("Unity's WinRTBridge.dll now names the core types as the phone does (mscorlib.dll)", flush=True)


def xap_native_arm(package_dir):
    """whether a managed .xap's folder has native ARM DLLs (Windows Phone 8 ARM or Windows CE ARM libraries)"""
    for root, _, files in os.walk(package_dir):
        for name in files:
            if name.lower().endswith(".dll"):
                try:
                    with open(os.path.join(root, name), "rb") as f:
                        if pe_machine(f.read(4096)) in (0x1c4, 0x1c2):
                            return True
                except OSError:
                    pass
    return False


def clr_tables(data):
    """the metadata tables of a .NET PE file (bytes): {"strings": offset of #Strings, "str": its index size,
    "rows": {table: count}, "at": {table: offset of its first row}, "size": {table: row size}, "col": size of a column
    kind}, for the tables up to AssemblyRef (0x23)"""
    pe = struct.unpack_from("<I", data, 0x3c)[0]
    nsec, optsz = struct.unpack_from("<H", data, pe + 6)[0], struct.unpack_from("<H", data, pe + 20)[0]
    magic = struct.unpack_from("<H", data, pe + 24)[0]
    dirs = pe + 24 + (112 if magic == 0x20b else 96)
    clr_rva = struct.unpack_from("<I", data, dirs + 14 * 8)[0]
    secs = [struct.unpack_from("<IIII", data, pe + 24 + optsz + 40 * i + 8) for i in range(nsec)]

    def offset(rva):
        for vsize, va, rsize, raw in secs:
            if va <= rva < va + max(vsize, rsize):
                return rva - va + raw
        raise ValueError("bad RVA")
    md_rva = struct.unpack_from("<I", data, offset(clr_rva) + 8)[0]
    root = offset(md_rva)
    p = root + 16 + struct.unpack_from("<I", data, root + 12)[0]
    streams = {}
    for _ in range(struct.unpack_from("<H", data, p + 2)[0]):
        off, size = struct.unpack_from("<II", data, p + 4)
        end = data.index(b"\0", p + 12)
        streams[data[p + 12:end].decode()] = (root + off, size)
        p += 8 + ((end - (p + 12) + 4) & ~3)
    tables = streams.get("#~", streams.get("#-"))[0]
    heap = data[tables + 6]
    valid = struct.unpack_from("<Q", data, tables + 8)[0]
    rows, q = {}, tables + 24
    for i in range(64):
        if valid >> i & 1:
            rows[i] = struct.unpack_from("<I", data, q)[0]
            q += 4
    if heap & 0x40:
        q += 4
    r = lambda *t: max(rows.get(x, 0) for x in t)
    coded = lambda bits, *t: 2 if r(*t) < 1 << (16 - bits) else 4
    col = {"u8": 1, "u16": 2, "u32": 4, "str": 4 if heap & 1 else 2, "guid": 4 if heap & 2 else 2,
           "blob": 4 if heap & 4 else 2,
           "tdor": coded(2, 0x02, 0x01, 0x1b), "const": coded(2, 0x04, 0x08, 0x17),
           "hca": coded(5, 0x06, 0x04, 0x01, 0x02, 0x08, 0x09, 0x0a, 0x00, 0x0e, 0x17, 0x14, 0x11, 0x1a, 0x1b, 0x20,
                        0x23, 0x26, 0x27, 0x28, 0x2a, 0x2c, 0x2b),
           "hfm": coded(1, 0x04, 0x08), "hds": coded(2, 0x02, 0x06, 0x20), "mrp": coded(3, 0x02, 0x01, 0x1a, 0x06, 0x1b),
           "hs": coded(1, 0x14, 0x17), "mdor": coded(1, 0x06, 0x0a), "mf": coded(1, 0x04, 0x06),
           "cat": coded(3, 0x06, 0x0a), "scope": coded(2, 0x00, 0x1a, 0x23, 0x01)}
    for t in range(0x2d):
        col[t] = 2 if rows.get(t, 0) < 1 << 16 else 4
    schema = {0x00: ("u16", "str", "guid", "guid", "guid"), 0x01: ("scope", "str", "str"),
              0x02: ("u32", "str", "str", "tdor", 0x04, 0x06), 0x03: (0x04,), 0x04: ("u16", "str", "blob"),
              0x05: (0x06,), 0x06: ("u32", "u16", "u16", "str", "blob", 0x08), 0x07: (0x08,),
              0x08: ("u16", "u16", "str"), 0x09: (0x02, "tdor"), 0x0a: ("mrp", "str", "blob"),
              0x0b: ("u16", "const", "blob"), 0x0c: ("hca", "cat", "blob"), 0x0d: ("hfm", "blob"),
              0x0e: ("u16", "hds", "blob"), 0x0f: ("u16", "u32", 0x02), 0x10: ("u32", 0x04), 0x11: ("blob",),
              0x12: (0x02, 0x14), 0x13: (0x14,), 0x14: ("u16", "str", "tdor"), 0x15: (0x02, 0x17), 0x16: (0x17,),
              0x17: ("u16", "str", "blob"), 0x18: ("u16", 0x06, "hs"), 0x19: (0x02, "mdor", "mdor"), 0x1a: ("str",),
              0x1b: ("blob",), 0x1c: ("u16", "mf", "str", 0x1a), 0x1d: ("u32", 0x04), 0x1e: ("u32", "u32"),
              0x1f: ("u32",), 0x20: ("u32", "u16", "u16", "u16", "u16", "u32", "blob", "str", "str"), 0x21: ("u32",),
              0x22: ("u32", "u32", "u32"), 0x23: ("u16", "u16", "u16", "u16", "u32", "blob", "str", "str", "blob")}
    at, size = {}, {}
    for t in range(0x24):
        at[t], size[t] = q, sum(col[c] for c in schema[t])
        q += rows.get(t, 0) * size[t]
    return {"strings": streams["#Strings"][0], "str": col["str"], "rows": rows, "at": at, "size": size, "col": col}


UNITY_BRIDGE_PATH = {"ChangeExtension", "GetFileNameWithoutExtension", "GetFileName", "GetExtension", "GetDirectoryName",
                     "Combine"}


def xap_patch_unity_bridge(package_dir):
    """Unity 4.5 and later for Windows Phone 8 (Bad Piggies, Hitman GO): the app's WinRTBridge.dll names the assembly
    of a value's type to Unity's player as Path.ChangeExtension(type.Module.Name, ".dll"), and the player knows the core
    types (int, float, string) only as mscorlib.dll's. On .NET Core their module is System.Private.CoreLib.dll: the
    player found no class and crashed (Bad Piggies, as soon as a coroutine yielded a number). Its reference to
    System.IO.Path is pointed to the phone runtime's WinRTBridge.Path in Microsoft.Phone.dll (the same methods, and
    mscorlib.dll for the core types): one row of its metadata changes. The file as it came is kept beside it
    (.unpatched). True if it was changed now."""
    path = find_case_insensitive(package_dir, "WinRTBridge.dll")
    if not path:
        return False
    with open(path, "rb") as f:
        data = bytearray(f.read())
    try:
        md = clr_tables(data)
    except (ValueError, struct.error, KeyError, TypeError):
        return False
    rows, at, size, col, strings = md["rows"], md["at"], md["size"], md["col"], md["strings"]

    def read(o, n):
        return struct.unpack_from("<I" if n == 4 else "<H", data, o)[0]

    def text(index):
        return data[strings + index:data.index(b"\0", strings + index)].decode("utf-8", "replace")
    phone = 0
    for i in range(rows.get(0x23, 0)):
        if text(read(at[0x23] + i * size[0x23] + 12 + col["blob"], col["str"])) == "Microsoft.Phone":
            phone = i + 1
    path_ref = 0
    for i in range(rows.get(0x01, 0)):
        o = at[0x01] + i * size[0x01]
        scope = read(o, col["scope"])
        name, ns = text(read(o + col["scope"], col["str"])), text(read(o + col["scope"] + col["str"], col["str"]))
        if name == "Path" and ns == "System.IO" and scope & 3 == 2:
            path_ref = i + 1
        elif name == "Path" and ns == "WinRTBridge" and scope == (phone << 2 | 2):
            return False   # done before
    if not phone or not path_ref:
        return False
    used = set()
    for i in range(rows.get(0x0a, 0)):
        o = at[0x0a] + i * size[0x0a]
        parent = read(o, col["mrp"])
        if parent & 7 == 1 and parent >> 3 == path_ref:
            used.add(text(read(o + col["mrp"], col["str"])))
    if "ChangeExtension" not in used or not used <= UNITY_BRIDGE_PATH:
        return False
    ns = data.find(b"\0WinRTBridge\0", strings)
    if ns < 0:
        return False
    ns += 1 - strings
    o = at[0x01] + (path_ref - 1) * size[0x01]
    data[o:o + col["scope"]] = (phone << 2 | 2).to_bytes(col["scope"], "little")
    o += col["scope"] + col["str"]
    data[o:o + col["str"]] = ns.to_bytes(col["str"], "little")
    if not os.path.exists(path + ".unpatched"):
        shutil.copy2(path, path + ".unpatched")
    with open(path + ".tmp", "wb") as out:
        out.write(data)
    os.replace(path + ".tmp", path)
    return True


def xap_managed(d):
    return d["runtime"] != "Modern Native"


def xap_manifest_name(names):
    for n in names:
        if n.replace("\\", "/").lower() == "wmappmanifest.xml":
            return n
    return None


def is_xap(source):
    if os.path.isdir(source):
        return (not os.path.isfile(manifest_path(source))
                and xap_manifest_name(os.listdir(source)) is not None)
    if not source.lower().endswith(".xap"):
        try:
            with zipfile.ZipFile(source) as z:
                names = z.namelist()
        except (zipfile.BadZipFile, OSError):
            return False
        return "AppxManifest.xml" not in names and xap_manifest_name(names) is not None
    return True


def xap_details(manifest, folder_name):
    """what a WMAppManifest.xml says: (name, display name, version, publisher, runtime, executable, icon, product id,
    in-process servers [(dll, [class ids])])"""
    app = re.search(r"<App\b([^>]*)>", manifest)
    attrs = dict(re.findall(r'(\w+)="([^"]*)"', app.group(1))) if app else {}
    title = attrs.get("Title", "")
    if not title or title.startswith("@"):   # a string in the app's resource DLL: the folder or file name will do
        title = re.sub(r"\s+v?\d+(\.\d+)+$", "", folder_name)
    version = ".".join((attrs.get("Version", "1.0.0.0").split(".") + ["0"] * 4)[:4])
    version = ".".join(str(int(p)) if p.isdigit() else "0" for p in version.split("."))
    product = attrs.get("ProductID", "").strip("{}")
    # two apps may share a title (Angry Birds Space calls itself Angry Birds): the product id tells them apart
    name = "WindowsPhone.%s.%s" % (re.sub(r"[^A-Za-z0-9]", "", title) or "App",
                                   re.sub(r"[^A-Za-z0-9]", "", product)[:8].lower() or "0")
    # the name shown: the title, or its Start tile's token name when that says more (Angry Birds Space's title is
    # "Angry Birds", its token AngryBirdsSpaceToken); the package name above stays the title's
    token = re.search(r'<PrimaryToken\b[^>]*\bTokenID="([^"]+)"', manifest)
    if token:
        words = re.sub(r"(?<=[a-z0-9])(?=[A-Z])", " ", re.sub(r"Token$", "", token.group(1))).strip()
        squeeze = lambda t: re.sub(r"[^A-Za-z0-9]", "", t).lower()
        if len(squeeze(words)) > len(squeeze(title)) and squeeze(words).startswith(squeeze(title)) and squeeze(title):
            display = words
        else:
            display = title
    else:
        display = title
    task = re.search(r"<DefaultTask\b([^>]*)>", manifest)
    task = dict(re.findall(r'(\w+)="([^"]*)"', task.group(1))) if task else {}
    icon = re.search(r"<IconPath\b[^>]*>([^<]*)<", manifest)
    servers = []
    for block in re.findall(r"<InProcessServer>(.*?)</InProcessServer>", manifest, re.S):
        path = re.search(r"<Path>([^<]+)</Path>", block)
        ids = re.findall(r'ActivatableClassId="([^"]+)"', block)
        if path and ids:
            servers.append((path.group(1).strip(), ids))
    return dict(name=name, title=display, version=version,
                publisher=attrs.get("Publisher") or attrs.get("Author") or "Unknown",
                runtime=attrs.get("RuntimeType", "Silverlight"), exe=task.get("ImagePath", ""),
                page=task.get("NavigationPage", ""), icon=icon.group(1).strip() if icon else "",
                product=product or "00000000-0000-0000-0000-000000000000", servers=servers,
                platform=(re.search(r'AppPlatformVersion="([^"]+)"', manifest) or re.search("()", "")).group(1))


def xap_appx_manifest(d, arch):
    esc = lambda s: s.replace("&", "&amp;").replace('"', "&quot;").replace("<", "&lt;").replace(">", "&gt;")
    icon = esc(d["icon"] or "ApplicationIcon.png")
    servers = "".join(
        '    <Extension Category="windows.activatableClass.inProcessServer">\n      <InProcessServer>\n'
        "        <Path>%s</Path>\n%s      </InProcessServer>\n    </Extension>\n"
        % (esc(path), "".join('        <ActivatableClass ActivatableClassId="%s" ThreadingModel="both" />\n' % esc(i)
                              for i in ids)) for path, ids in d["servers"])
    return """﻿<?xml version="1.0" encoding="utf-8" standalone="yes"?>
<!-- written by wine-pogue from the WMAppManifest.xml of a Windows Phone %(platform)s package (.xap, %(runtime)s) -->
<Package xmlns="http://schemas.microsoft.com/appx/2010/manifest" xmlns:m2="http://schemas.microsoft.com/appx/2013/manifest" xmlns:m3="http://schemas.microsoft.com/appx/2014/manifest" xmlns:mp="http://schemas.microsoft.com/appx/2014/phone/manifest">
  <Identity Name="%(name)s" Publisher="CN=%(publisher)s" Version="%(version)s" ProcessorArchitecture="%(arch)s" />
  <mp:PhoneIdentity PhoneProductId="%(product)s" PhonePublisherId="00000000-0000-0000-0000-000000000000" />
  <Properties>
    <DisplayName>%(title)s</DisplayName>
    <PublisherDisplayName>%(publisher)s</PublisherDisplayName>
    <Logo>%(icon)s</Logo>
  </Properties>
  <Prerequisites>
    <OSMinVersion>6.3.1</OSMinVersion>
    <OSMaxVersionTested>6.3.1</OSMaxVersionTested>
  </Prerequisites>
  <Resources>
    <Resource Language="EN-US" />
  </Resources>
  <Applications>
    <Application Id="App" Executable="%(exe)s" EntryPoint="%(entry)s">
      <m3:VisualElements DisplayName="%(title)s" Square150x150Logo="%(icon)s" Square44x44Logo="%(icon)s" Description="%(title)s" ForegroundText="light" BackgroundColor="transparent">
        <m3:DefaultTile Square71x71Logo="%(icon)s" />
        <m3:SplashScreen Image="%(icon)s" />
      </m3:VisualElements>
    </Application>
  </Applications>
  <Capabilities />
%(ext)s%(deps)s</Package>
""" % dict(platform=esc(d["platform"]), runtime=esc(d["runtime"]), name=esc(d["name"]), publisher=esc(d["publisher"]),
           version=d["version"], arch=arch, product=esc(d["product"]), title=esc(d["title"]), icon=icon,
           exe=XAP_HOST if xap_managed(d) else esc(d["exe"]),
           entry=XAP_HOST_ENTRY if xap_managed(d) else esc(os.path.splitext(d["exe"])[0] + ".App"),
           ext=("  <Extensions>\n%s  </Extensions>\n" % servers) if servers else "",
           deps="" if xap_managed(d) else XAP_DEPENDENCIES)


def xap_add_dependencies(package_dir):
    """A package made from a .xap by an older wine-pogue, whose manifest names no framework: Microsoft.VCLibs.110.00
    is added to it (its AppxManifest.xml, often a link into the package store, is changed where it lies). True if it
    was changed."""
    path = manifest_path(package_dir)
    if not os.path.isfile(os.path.join(package_dir, XAP_MARKER)) or not os.path.isfile(path):
        return False
    with open(path, encoding="utf-8", errors="replace") as f:
        text = f.read()
    if "Microsoft.VCLibs.110.00" in strip_comments(text) or "</Package>" not in text or XAP_HOST in text:
        return False
    text = text.replace("</Package>", XAP_DEPENDENCIES + "</Package>", 1)
    path = os.path.realpath(path)
    with open(path + ".tmp", "w", encoding="utf-8") as f:
        f.write(text)
    os.replace(path + ".tmp", path)
    return True


def xap_install(source, root):
    """Unpack (or copy) a .xap into root/<name> as a package with an AppxManifest.xml; returns the folder."""
    if os.path.isdir(source):
        z = BundleFolder(source)
    else:
        z = zipfile.ZipFile(source)
    names = z.namelist()
    manifest = z.read(xap_manifest_name(names)).decode("utf-8-sig", "replace")
    d = xap_details(manifest, os.path.splitext(os.path.basename(os.path.normpath(source)))[0])
    if xap_managed(d):
        if not phone_host():
            sys.exit("%s is a Windows Phone %s %s app (.xap), and this Wine has no Windows Phone runtime "
                     "(share/wine/phone)" % (source, d["platform"], d["runtime"]))
        # IL only, unless it brings native ARM DLLs (Unity's player, a game engine; a Windows Phone 7 game's Windows CE
        # ARM library, machine THUMB, which coredll.dll loads): then it is an ARM app
        arm = any(n.lower().endswith(".dll") and pe_machine(z.read(n)[:4096]) in (0x1c4, 0x1c2) for n in names)
        arch = "arm" if arm else "x64"
    else:
        exe = next((n for n in names if n.replace("\\", "/").lower() == d["exe"].replace("\\", "/").lower()), None)
        if not exe:
            sys.exit("%s names %s, which isn't in the package" % (source, d["exe"]))
        arch = {0x1c4: "arm", 0x14c: "x86", 0x8664: "x64"}.get(pe_machine(z.read(exe)[:4096]), "arm")
    if arch == "arm" and not arm_supported():
        sys.exit(arm_only_message(source, {"arm"}, '<mp:PhoneIdentity/>'))
    dest = os.path.join(root, d["name"])
    old = manifest_path(dest)
    if os.path.exists(old) and os.path.exists(os.path.join(dest, XAP_MARKER)):
        ident = manifest_identity(open(old, encoding="utf-8", errors="replace").read())
        if ident and ident[1] == d["version"]:
            print("%s %s is already unpacked in %s" % (d["name"], d["version"], dest), file=sys.stderr)
            # the manifest made here may have improved since (the name shown, its extensions): written again
            manifest = xap_appx_manifest(d, arch)
            if open(old, encoding="utf-8", errors="replace").read() != manifest:
                with open(old, "w", encoding="utf-8") as f:
                    f.write(manifest)
            if xap_managed(d):
                xap_copy_host(dest, arch)
            print(dest)
            return
    print("Unpacking Windows Phone %s package %s %s into %s" % (d["platform"], d["name"], d["version"], dest),
          file=sys.stderr)
    tmp = dest + ".tmp"
    shutil.rmtree(tmp, ignore_errors=True)
    base = os.path.normpath(tmp) + os.sep
    folders = {}
    for n in names:
        if n.endswith("/"):
            continue
        parts = urllib.parse.unquote(n).replace("\\", "/").split("/")
        for i in range(len(parts) - 1):
            parts[i] = folders.setdefault(tuple(p.lower() for p in parts[:i + 1]), parts[i])
        target = os.path.normpath(os.path.join(tmp, *parts))
        if not target.startswith(base):
            continue
        os.makedirs(os.path.dirname(target), exist_ok=True)
        if isinstance(z, BundleFolder):
            shutil.copyfile(z.members[n], target)
        else:
            with z.open(n) as src, open(target, "wb") as out:
                shutil.copyfileobj(src, out, 1 << 20)
    with open(os.path.join(tmp, "AppxManifest.xml"), "w", encoding="utf-8") as f:
        f.write(xap_appx_manifest(d, arch))
    with open(os.path.join(tmp, XAP_MARKER), "w") as f:
        f.write("This package was made by wine-pogue from a Windows Phone .xap.\n")
    if xap_managed(d):
        xap_copy_host(tmp, arch)
    shutil.rmtree(dest, ignore_errors=True)
    os.makedirs(root, exist_ok=True)
    move(tmp, dest)
    print(dest)


GDK_CONFIG = "microsoftgame.config"


def gdk_names(source):
    """the member names of an installed GDK game (a folder, or a zip of one, with MicrosoftGame.config at its top),
    as {lower-case name: name}; None when source isn't one"""
    if os.path.isdir(source):
        names = {n.lower(): n for n in os.listdir(source)}
    elif zipfile.is_zipfile(source):
        with zipfile.ZipFile(source) as z:
            names = {n.lower(): n for n in z.namelist() if "/" not in n.rstrip("/")}
    else:
        return None
    return names if GDK_CONFIG in names else None


def is_gdk(source):
    return gdk_names(source) is not None


def gdk_content(source):
    """source, or its Content folder when source is the folder Windows installed the game in (C:\\XboxGames\\<game>)"""
    if os.path.isdir(source) and not is_gdk(source):
        for n in os.listdir(source):
            if n.lower() == "content" and is_gdk(os.path.join(source, n)):
                return os.path.join(source, n)
    return source


GDK_ENCRYPTED_MESSAGE = ("%s: the game's files are still encrypted (%s or its DLLs aren't Windows programs). Windows keeps GDK "
                         "games encrypted on the drive and decrypts them only for the game itself, so a copy "
                         "made with Explorer or from outside Windows (a live Linux system, or the drive opened in Linux) can't run. "
                         "Copy it on Windows with Bedrock Downloader's gdk-export.ps1, which copies it from inside the game's package, "
                         "where Windows decrypts it: https://github.com/geoffwoollams/bedrock-downloader/blob/main/scripts/gdk-export.ps1")


def gdk_encrypted(source, exe):
    """whether an installed GDK game's files are still encrypted as Windows stores them (copied from outside Windows):
    its program, or a DLL beside it, that doesn't start as Windows programs do"""
    want = exe.replace("\\", "/").lower()
    try:
        if os.path.isdir(source):
            def find(path, parts):
                for part in parts:
                    path = next((os.path.join(path, n) for n in os.listdir(path) if n.lower() == part), None)
                    if not path:
                        return None
                return path
            program = find(source, want.split("/"))
            if not program:
                return False
            here = os.path.dirname(program)
            files = [program] + [os.path.join(here, n) for n in os.listdir(here) if n.lower().endswith(".dll")]
            for path in files:
                if os.path.isfile(path):
                    with open(path, "rb") as f:
                        if f.read(2) != b"MZ":
                            return True
            return False
        with zipfile.ZipFile(source) as z:
            here = want.rpartition("/")[0]
            for n in z.namelist():
                low = n.lower()
                if low == want or (low.endswith(".dll") and low.rpartition("/")[0] == here):
                    with z.open(n) as f:
                        if f.read(2) != b"MZ":
                            return True
    except OSError:
        pass
    return False


def gdk_read(source, name):
    if os.path.isdir(source):
        with open(os.path.join(source, name), "rb") as f:
            return f.read().decode("utf-8-sig", "replace")
    with zipfile.ZipFile(source) as z:
        return z.read(name).decode("utf-8-sig", "replace")


def gdk_details(config):
    """what an AppxManifest.xml needs from a GDK game's MicrosoftGame.config"""
    def attrs(tag):
        m = re.search(r"<%s\b([^>]*)>" % tag, config)
        return dict(re.findall(r'(\w+)="([^"]*)"', m.group(1))) if m else {}
    def text(tag):
        m = re.search(r"<%s>\s*([^<]*?)\s*</%s>" % (tag, tag), config)
        return m.group(1) if m else ""
    ident, visuals = attrs("Identity"), attrs("ShellVisuals")
    exes = [dict(re.findall(r'(\w+)="([^"]*)"', m)) for m in re.findall(r"<Executable\b([^>]*)>", config)]
    exe = next((e for e in exes if e.get("TargetDeviceFamily", "PC").lower() == "pc"), exes[0] if exes else {})
    deps = [dict(re.findall(r'(\w+)="([^"]*)"', m)) for m in re.findall(r"<Dependency\b([^>]*)>", config)]
    known = re.findall(r'<KnownDependency\b[^>]*Name="([^"]*)"', config)
    protocols = re.findall(r'<Protocol\b[^>]*Name="([^"]*)"', config)
    return {"name": canonical_package_name(ident.get("Name", "")), "publisher": ident.get("Publisher", "CN=Unknown"),
            "version": ident.get("Version", "1.0.0.0"), "title_id": text("TitleId"), "store_id": text("StoreId"),
            "display_name": visuals.get("DefaultDisplayName", ident.get("Name", "")),
            "publisher_display_name": visuals.get("PublisherDisplayName", ""),
            "description": visuals.get("Description", ""), "logo": visuals.get("StoreLogo", ""),
            "square150": visuals.get("Square150x150Logo", ""), "square44": visuals.get("Square44x44Logo", ""),
            "splash": visuals.get("SplashScreenImage", ""), "executable": exe.get("Name", ""),
            "app_id": exe.get("Id", "Game"), "dependencies": deps, "known": known, "protocols": protocols}


def gdk_appx_manifest(d):
    """an AppxManifest.xml for a GDK game that has none: a full-trust desktop app, as Windows registers it"""
    x = lambda v: (v or "").replace("&", "&amp;").replace('"', "&quot;").replace("<", "&lt;")
    deps = []
    if any(k.upper() == "VC14" for k in d["known"]):
        deps.append('<PackageDependency Name="Microsoft.VCLibs.140.00.UWPDesktop" MinVersion="14.0.24217.0" '
                    'Publisher="CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US"/>')
    for dep in d["dependencies"]:
        if dep.get("Name"):
            deps.append('<PackageDependency Name="%s" MinVersion="%s" Publisher="CN=Microsoft Corporation, '
                        'O=Microsoft Corporation, L=Redmond, S=Washington, C=US"/>'
                        % (x(dep["Name"]), x(dep.get("MinVersion", "0.0.0.0"))))
    protocols = "".join('<uap:Extension Category="windows.protocol"><uap:Protocol Name="%s"/></uap:Extension>'
                        % x(p) for p in d["protocols"])
    return ('<?xml version="1.0" encoding="utf-8"?>\n'
            '<!-- made by wine-pogue from MicrosoftGame.config -->\n'
            '<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10" '
            'xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10" '
            'xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities" '
            'IgnorableNamespaces="uap rescap">\n'
            '  <Identity Name="%s" Publisher="%s" Version="%s" ProcessorArchitecture="x64"/>\n'
            '  <Properties><DisplayName>%s</DisplayName><PublisherDisplayName>%s</PublisherDisplayName>'
            '<Logo>%s</Logo></Properties>\n'
            '  <Dependencies><TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.19041.0" '
            'MaxVersionTested="10.0.22621.0"/>%s</Dependencies>\n'
            '  <Resources><Resource Language="en-us"/></Resources>\n'
            '  <Applications><Application Id="%s" Executable="%s" EntryPoint="Windows.FullTrustApplication">'
            '<uap:VisualElements DisplayName="%s" Description="%s" BackgroundColor="transparent" '
            'Square150x150Logo="%s" Square44x44Logo="%s"><uap:SplashScreen Image="%s"/></uap:VisualElements>'
            '<Extensions>%s</Extensions></Application></Applications>\n'
            '  <Capabilities><rescap:Capability Name="runFullTrust"/></Capabilities>\n'
            '</Package>\n') % (x(d["name"]), x(d["publisher"]), x(d["version"]), x(d["display_name"]),
                               x(d["publisher_display_name"]), x(d["logo"]), "".join(deps), x(d["app_id"]),
                               x(d["executable"]), x(d["display_name"]), x(d["description"] or d["display_name"]),
                               x(d["square150"]), x(d["square44"]), x(d["splash"]), protocols)


def gdk_unflatten(folder):
    """Files named "data\\x\\y.json" in folder (a zip Windows' own zip code wrote, whose folders are backslashes,
    unpacked by a Linux tool, which keeps them in the names) go into the folders their names say."""
    base = os.path.normpath(folder) + os.sep
    for name in os.listdir(folder):
        if "\\" not in name:
            continue
        parts = [p for p in name.split("\\") if p not in ("", ".", "..")]
        if not parts:
            continue
        target = os.path.normpath(os.path.join(folder, *parts))
        if not target.startswith(base):
            continue
        os.makedirs(os.path.dirname(target), exist_ok=True)
        os.replace(os.path.join(folder, name), target)


def gdk_install(source, root):
    """Copy an installed GDK game (its folder, or a zip of it) into root/<package name>, with an AppxManifest.xml:
    the lower-case appxmanifest.xml GDK games carry, else one made from MicrosoftGame.config. The packages Microsoft
    serves (.msixvc) are encrypted for the buyer's account and can't be used: install the game on Windows and copy
    its folder."""
    names = gdk_names(source)
    d = gdk_details(gdk_read(source, names[GDK_CONFIG]))
    if not d["name"] or not d["executable"]:
        sys.exit("%s: MicrosoftGame.config names no identity or executable" % source)
    if gdk_encrypted(source, d["executable"]):
        sys.exit(GDK_ENCRYPTED_MESSAGE % (source, d["executable"]))
    check_package_name(source, d["name"])
    dest = os.path.join(root, d["name"])
    manifest = manifest_path(dest)
    if os.path.exists(manifest):
        old = manifest_identity(open(manifest, encoding="utf-8", errors="replace").read())
        if old and old[1] == d["version"]:
            print("%s %s is already installed in %s" % (d["name"], d["version"], dest), file=sys.stderr)
            print(dest)
            return
    tmp = dest + ".tmp"
    shutil.rmtree(tmp, ignore_errors=True)
    print("Copying the GDK game %s %s into %s" % (d["name"], d["version"], dest), file=sys.stderr)
    if os.path.isdir(source):
        shutil.copytree(source, tmp, symlinks=False)
    else:
        base = os.path.normpath(tmp) + os.sep
        with zipfile.ZipFile(source) as z:
            for info in z.infolist():
                target = os.path.normpath(os.path.join(tmp, info.filename.replace("\\", "/")))
                if info.is_dir() or not target.startswith(base):
                    continue   # nothing outside the folder
                os.makedirs(os.path.dirname(target), exist_ok=True)
                with z.open(info) as src, open(target, "wb") as out:
                    shutil.copyfileobj(src, out, 1 << 20)
    gdk_unflatten(tmp)
    present = {n.lower(): n for n in os.listdir(tmp)}
    if "appxmanifest.xml" in present:
        if present["appxmanifest.xml"] != "AppxManifest.xml":
            os.replace(os.path.join(tmp, present["appxmanifest.xml"]), os.path.join(tmp, "AppxManifest.xml"))
        # Windows registers its GameLaunchHelper.exe, which reads MicrosoftGame.config with Windows' own
        # GameConfigHelper.dll and starts the game: start the game's program itself.
        path = os.path.join(tmp, "AppxManifest.xml")
        text = open(path, encoding="utf-8-sig", errors="replace").read()
        fixed = re.sub(r'(<Application\b[^>]*\bExecutable=")gamelaunchhelper\.exe"',
                       lambda m: m.group(1) + d["executable"].replace('"', "&quot;") + '"', text, flags=re.I)
        # the package's name as wine-pogue spells it (MICROSOFT.MINECRAFTUWP: Microsoft.MinecraftUWP)
        fixed = re.sub(r'(<Identity\b[^>]*\bName=")([^"]*)"', lambda m: m.group(1) + d["name"] + '"', fixed, count=1)
        if fixed != text:
            with open(path, "w", encoding="utf-8") as f:
                f.write(fixed)
    else:
        with open(os.path.join(tmp, "AppxManifest.xml"), "w", encoding="utf-8") as f:
            f.write(gdk_appx_manifest(d))
    shutil.rmtree(dest, ignore_errors=True)
    os.makedirs(root, exist_ok=True)
    move(tmp, dest)
    print(dest)


def extract_package(source, root):
    """Unpack a package file into root/<package name>, replacing an older version there; returns the folder."""
    if source.lower().endswith((".msixvc", ".xvc")):
        sys.exit("%s is an encrypted GDK package (.msixvc): only Windows can unpack it. Install it on Windows "
                 "(in PowerShell: Add-AppxPackage -Path <file>.msixvc), disconnect the network (online, the Xbox app updates it to "
                 "the newest version), start it once, and copy it with Bedrock Downloader's "
                 "gdk-export.ps1, which writes a zip of the game to add here: "
                 "https://github.com/geoffwoollams/bedrock-downloader/blob/main/scripts/gdk-export.ps1" % source)
    source = gdk_content(source)
    if is_gdk(source):
        return gdk_install(source, root)
    if is_xap(source):
        return xap_install(source, root)
    z = open_package_file(source)
    names = set(z.namelist())
    resource_packages = []
    if "AppxMetadata/AppxBundleManifest.xml" in names:
        # a bundle: its application package that runs here, x64 before x86 before neutral (as 64-bit Windows picks),
        # with the resource packages that suit this machine and player (bundle_resource_packages)
        bundle = z.read("AppxMetadata/AppxBundleManifest.xml").decode("utf-8", "replace")
        outer, outer_names = z, names
        for name, rid in bundle_resource_packages(bundle):
            member = bundle_member(name, outer_names)
            if member:
                resource_packages.append((member, rid))
        rank = {"x64": 3, "x86": 2, "neutral": 1}
        chosen, best, others, arm_files = None, 0, set(), []
        for tag in re.findall(r"<(?:\w+:)?Package\b[^>]*>", bundle):
            attrs = dict(re.findall(r'(\w+)="([^"]*)"', tag))
            if attrs.get("Type", "application").lower() != "application":
                continue
            arch = attrs.get("Architecture", "neutral").lower()
            if rank.get(arch, 0) > best:
                chosen, best = attrs.get("FileName"), rank[arch]
            elif arch not in rank:
                others.add(arch)
                if arch in ("arm", "arm64") and attrs.get("FileName"):
                    arm_files.append(attrs["FileName"])
        for name in arm_files if not chosen else ():
            # an ARM-only bundle runs when its package is .NET code only, or when this Wine runs ARM code
            member = bundle_member(name, names)
            if member and arm_il_only(zipfile.ZipFile(open_member(source, z.getinfo(member), root))):
                chosen = name
                break
        if not chosen and arm_supported():
            for tag in re.findall(r"<(?:\w+:)?Package\b[^>]*>", bundle):
                attrs = dict(re.findall(r'(\w+)="([^"]*)"', tag))
                if attrs.get("Type", "application").lower() == "application" and \
                        attrs.get("Architecture", "").lower() == "arm" and attrs.get("FileName"):
                    chosen = attrs["FileName"]
                    break
        if not chosen:
            if others and others <= {"arm", "arm64"}:
                sys.exit(arm_only_message(source, others, bundle))
            sys.exit("%s has only %s application packages; only x64, x86 and neutral ones run here"
                     % (source, " and ".join(sorted(others)) or "no"))
        inner = urllib.parse.unquote(chosen)
        member = bundle_member(chosen, names)
        if not member:
            sys.exit("%s names %s, which isn't in the bundle" % (source, inner))
        print("Using %s from the bundle" % inner, file=sys.stderr)
        z = zipfile.ZipFile(open_member(source, z.getinfo(member), root))
        names = set(z.namelist())
    if "AppxManifest.xml" not in names:
        sys.exit("%s has no AppxManifest.xml: is it a UWP package?" % source)
    ident = manifest_identity(z.read("AppxManifest.xml").decode("utf-8", "replace"))
    if not ident or not ident[0]:
        sys.exit("%s: no package identity in AppxManifest.xml" % source)
    name, version, arch, _ = ident
    check_package_name(source, name)
    convert = arch in ("arm", "arm64") and arm_il_only(z)
    native_arm = arch == "arm" and not convert and arm_supported()
    if arch in ("arm", "arm64") and not convert and not native_arm:
        sys.exit(arm_only_message(source, {arch}, z.read("AppxManifest.xml").decode("utf-8", "replace")))
    if arch not in ("x64", "x86", "neutral") and not convert and not native_arm:
        sys.exit("%s is a %s package; only x64, x86 and neutral ones run here" % (source, arch))
    dest = os.path.join(root, name)
    manifest = manifest_path(dest)
    if os.path.exists(manifest):
        old = manifest_identity(open(manifest, encoding="utf-8", errors="replace").read())
        if old and old[1] == version:
            print("%s %s is already unpacked in %s" % (name, version, dest), file=sys.stderr)
            print(dest)
            return
    infos = [i for i in z.infolist() if not i.is_dir()]
    total = sum(i.file_size for i in infos)
    print("Unpacking %s %s (%d files, %.1f GB) into %s" % (name, version, len(infos), total / 1e9, dest), file=sys.stderr)
    tmp = dest + ".tmp"
    shutil.rmtree(tmp, ignore_errors=True)
    base = os.path.normpath(tmp) + os.sep
    # Windows' file system doesn't tell upper from lower case: a package can have both data/SWF/a.swf and
    # data/Swf/b.swf (Asphalt 7 does) and mean one folder. Linux would make two, and the app asks for b.swf in SWF.
    # A folder keeps the case it was first written with.
    folders, paths = {}, {}
    for info in infos:
        parts = urllib.parse.unquote(info.filename).replace("\\", "/").split("/")
        for i in range(len(parts) - 1):
            key = tuple(p.lower() for p in parts[:i + 1])
            parts[i] = folders.setdefault(key, parts[i])
        paths[info.filename] = "/".join(parts)
    for info in infos:
        target = os.path.normpath(os.path.join(tmp, paths[info.filename]))
        if not target.startswith(base):
            continue   # nothing outside the folder
        os.makedirs(os.path.dirname(target), exist_ok=True)
        with z.open(info) as src, open(target, "wb") as out:
            shutil.copyfileobj(src, out, 1 << 20)
    if convert:
        convert_arm_il(tmp)
    for member, rid in resource_packages:
        extract_resource_package(source, outer, member, rid, tmp, folders, root)
    shutil.rmtree(dest, ignore_errors=True)
    os.makedirs(root, exist_ok=True)
    move(tmp, dest)
    print(dest)


if __name__ == "__main__":
    if len(sys.argv) == 3 and sys.argv[1] == "verify":
        verify(sys.argv[2])
    elif len(sys.argv) == 3 and sys.argv[1] == "timezone-mui":
        timezone_mui(sys.argv[2])
    elif len(sys.argv) == 4 and sys.argv[1] == "extract-package":
        extract_package(sys.argv[2], sys.argv[3])
    elif len(sys.argv) == 3 and sys.argv[1] == "info":
        info(sys.argv[2])
    elif len(sys.argv) == 3 and sys.argv[1] == "clr-arch":
        arch = clr_app_arch(sys.argv[2])
        if arch:
            print(arch)
    elif len(sys.argv) >= 4 and sys.argv[1] == "install-vb":
        sys.exit(0 if install_vb(sys.argv[2], sys.argv[3], sys.argv[4:]) else 1)
    elif len(sys.argv) == 4 and sys.argv[1] == "install-physx":
        sys.exit(0 if install_physx(sys.argv[2], sys.argv[3]) else 1)
    elif len(sys.argv) == 3 and sys.argv[1] == "install-mono":
        sys.exit(0 if install_mono(sys.argv[2]) else 1)
    elif len(sys.argv) >= 6 and sys.argv[1] == "install-directx":
        sys.exit(0 if install_directx(sys.argv[2], sys.argv[3], sys.argv[4], sys.argv[5:]) else 1)
    elif len(sys.argv) >= 6 and sys.argv[1] == "install-vcredist":
        sys.exit(0 if install_vcredist(sys.argv[2], sys.argv[3], sys.argv[4], sys.argv[5:]) else 1)
    elif len(sys.argv) >= 5 and sys.argv[1] == "install-clr":
        sys.exit(0 if install_clr(sys.argv[2], sys.argv[3], sys.argv[4:]) else 1)
    elif len(sys.argv) == 3 and sys.argv[1] == "msil-check":
        note = msil_note(sys.argv[2])
        if note:
            print(note)
    elif len(sys.argv) == 4 and sys.argv[1] == "vclibs":
        vclibs(sys.argv[2], sys.argv[3])
    elif len(sys.argv) == 4 and sys.argv[1] == "resolve":
        rel = sys.argv[3].replace("\\", "/")
        path = find_case_insensitive(sys.argv[2], rel)
        if not path or not os.path.isfile(path):
            # a folder unpacked with the names as the package's zip stores them ("Crossy%20Road.exe"): link-package
            # links those under their real names
            path = find_case_insensitive(sys.argv[2], urllib.parse.quote(rel, safe="/-._~!$&'()*+,;=:@"))
        if not path or not os.path.isfile(path):
            sys.exit(1)
        print(path)
    elif len(sys.argv) == 3 and sys.argv[1] == "appinfo":
        appinfo(sys.argv[2])
    elif len(sys.argv) == 3 and sys.argv[1] == "appinfo-json":
        import json
        json.dump(app_details(sys.argv[2]), sys.stdout, indent=1)
        sys.stdout.write("\n")
    elif len(sys.argv) == 3 and sys.argv[1] == "apps-json":
        apps_json(sys.argv[2])
    elif len(sys.argv) == 3 and sys.argv[1] == "family":
        print(package_family(open(manifest_path(sys.argv[2]), encoding="utf-8").read()))
    elif len(sys.argv) == 3 and sys.argv[1] == "version":
        print(manifest_identity(open(manifest_path(sys.argv[2]), encoding="utf-8",
                                     errors="replace").read())[1])
    elif len(sys.argv) == 3 and sys.argv[1] == "package-identity":
        print("%s\t%s" % package_file_identity(sys.argv[2]))
    elif len(sys.argv) == 3 and sys.argv[1] == "is-framework":
        sys.exit(0 if is_framework(sys.argv[2]) else 1)
    elif len(sys.argv) == 3 and sys.argv[1] == "unregister":
        unregister(sys.argv[2])
    elif len(sys.argv) == 4 and sys.argv[1] == "native-copy":
        native_copy(sys.argv[2], sys.argv[3])
    elif len(sys.argv) == 3 and sys.argv[1] == "arch":
        ident = manifest_identity(read_manifest(manifest_path(sys.argv[2])))
        # a neutral package of a .NET app that runs as 32-bit (Any CPU preferring 32-bit) needs the 32-bit DLLs too
        print("x86" if ident and ident[2] == "x86" or clr_app_arch(sys.argv[2]) == "x86" else "x64")
    elif len(sys.argv) == 3 and sys.argv[1] == "components":
        sys.stdout.write(components(sys.argv[2]))
    elif len(sys.argv) in (4, 5) and sys.argv[1] == "registry":
        registry(sys.argv[2], sys.argv[3], sys.argv[4] if len(sys.argv) == 5 else None)
    elif len(sys.argv) == 4 and sys.argv[1] == "import-frameworks":
        import_frameworks(sys.argv[2], sys.argv[3])
    elif len(sys.argv) == 4 and sys.argv[1] == "link-package":
        link_package(sys.argv[2], sys.argv[3])
    elif len(sys.argv) in (4, 5) and sys.argv[1] == "download-framework" and sys.argv[2] in framework_names():
        try:
            download_framework(sys.argv[2], sys.argv[3], *sys.argv[4:])
        except Exception as e:
            sys.exit("%s: %s" % (sys.argv[2], e))
    elif len(sys.argv) == 4 and sys.argv[1] == "unpack-electron":
        unpack_electron(sys.argv[2], sys.argv[3])
    elif len(sys.argv) == 2 and sys.argv[1] == "fetch-electron":
        shown = [-1]

        def progress(done, size):
            if done * 1000 // size != shown[0]:
                shown[0] = done * 1000 // size
                print("  %.1f%%" % (shown[0] / 10), flush=True)
        download_progress = progress
        try:
            print("ELECTRON\t%s\t%s" % fetch_electron()[:2], flush=True)
        except Exception as e:
            print("FAILED\telectron\t%s" % " ".join(str(e).split()), flush=True)
            sys.exit(1)
    elif len(sys.argv) == 3 and sys.argv[1] == "fetch-frameworks":
        sys.exit(0 if fetch_frameworks(sys.argv[2]) else 1)
    elif len(sys.argv) == 4 and sys.argv[1] == "download-frameworks":
        download_frameworks(sys.argv[2], sys.argv[3])
    elif len(sys.argv) >= 3 and sys.argv[1] == "list-dlc":
        rest = sys.argv[3:]
        market = rest[rest.index("--market") + 1] if "--market" in rest and rest.index("--market") + 1 < len(rest) else "US"
        list_dlc(sys.argv[2], "--json" in rest, market.upper())
    elif len(sys.argv) == 5 and sys.argv[1] == "runner-prepare":
        runner_prepare(sys.argv[2], sys.argv[3], sys.argv[4])
    elif len(sys.argv) == 5 and sys.argv[1] == "link-frameworks":
        link_frameworks(sys.argv[2], sys.argv[3], sys.argv[4])
    else:
        sys.exit(__doc__)
