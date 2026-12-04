# wine-uwp

Run **UWP (Microsoft Store) apps and games** on Linux with a patched Wine 11.23 (development release).

<p align="center"><img src=".github/winrt-methods.svg" width="800" alt="3,834 of 33,757 Windows Runtime methods implemented (11.4%), written in Wine's C, no Microsoft DLLs"></p>

UWP apps don't create a normal Win32 window. They ask Windows for a `CoreApplication`, get a `CoreWindow`, and read their identity, storage, licence and sign-in from WinRT classes that Wine 11.23 mostly lacks. This project adds the missing pieces, without touching the app's files:

- a `CoreApplication`/`CoreWindow` host (window with the app's own icon, fullscreen, lifecycle, keyboard, and mouse input including pointer events, raw mouse motion for mouse look and a hideable cursor)
- package identity read from the app's `AppxManifest.xml`
- `ApplicationData` (local files and settings), `GameSaveProvider` (Xbox connected storage kept on disk), `DisplayRequest`
- an Xbox sign-in for your Linux user and a fake Xbox Live that answers games' requests in the process as for a signed-in, online player (nothing is sent to Microsoft), including the Windows 8 Xbox LIVE SDK that older games carry in their package (`Microsoft.Xbox.dll`: signed in at once, profile, friends, achievements, leaderboards and multiplayer sessions answered locally); an offline Store licence for the app itself and its free add-ons (`StoreContext`, the older `CurrentApp` and `CurrentAppSimulator`); a local Xbox Live device address lets games create their sessions
- `MessageDialog` (shown as a small window of its own) and other everyday WinRT classes games ask for, including real network sockets and WebSockets (`Windows.Networking.Sockets`) for LAN, direct-connect and online play
- audio and video decoding through GStreamer (Wine's Media Foundation and DirectShow decoders: WMA, MP3, Ogg, WebM and more)
- `MediaPlayer` that really plays sound and video: `MediaSource` (from a link, a file or a stream), `MediaPlaybackItem` (with its audio and video track lists), `MediaPlaybackList` (with shuffle) and `MediaPlaybackSession`, with sound through the default audio device, position, seeking, pause, volume, playback rate, looping and the `MediaOpened`, `MediaEnded` and `MediaFailed` events; video frames go to the app's own Direct3D 11 texture in frame server mode (`VideoFrameAvailable`, `CopyFrameToVideoSurface`), to XAML's `MediaPlayerElement` and `MediaElement`, whose transport controls work with mouse, touch, keyboard and controller, and to `MediaPlayer.GetSurface` drawn by a composition visual
- A small `Windows.UI.Composition`: `Compositor`, `ContainerVisual` and `SpriteVisual` trees with colour and surface brushes (a `MediaPlayer`'s surface, stretched and aligned), shown over the app's window through `CreateTargetForCurrentView` or `ICompositorDesktopInterop`, above a game's swap chain
- file and folder pickers (Wine's own file dialogs, which a game controller can drive too), the lists in which apps remember the files you picked (`AccessCache`), and `KnownFolders` (your Pictures, Music, Videos and Documents folders)
- a title bar that slides down from the top of a borderless window (minimise, full screen/restore, close, drag to move, drag down to leave full screen), window titles from `ms-resource:` names, and the launch size an app asks for
- a partial `Windows.UI.Xaml`, so simple XAML apps start and draw; see [XAML apps](#xaml-apps)
- 32-bit (x86) apps, such as Windows 8.1 games: they run in WoW64 with a 32-bit DXVK, and the managed WinRT components they ship (which Windows hosts with its own CLRHost.dll) are built from their `.winmd` files; see [32-bit apps](#32-bit-x86-apps)
- motion sensors from a game controller: a Nintendo Switch Pro Controller or Joy-Con (USB or Bluetooth), a Sony DualSense or DualShock 4 (USB or Bluetooth; the Sony ones are written from the reports' documented layout and not yet tested on hardware) back `Windows.Devices.Sensors` (`Accelerometer`, `Gyrometer`, `Inclinometer`, `OrientationSensor`, `SimpleOrientationSensor`), so games that steer by tilt (Asphalt 7) can be played by tilting the controller; without one a PC has no sensors, as before. `WINE_UWP_IMU_AXES="x,y,z"` (in an app's `.env` file) chooses which controller axis is which of the game's (`"-y,x,z"`: a minus flips one); `WINE_UWP_IMU_FAKE=1` is a synthetic sensor for testing
- a DXVK `dxgi.dll` with `CreateSwapChainForCoreWindow`, so D3D12 apps (through vkd3d-proton) and D3D11 apps (through DXVK's `d3d11.dll`) can draw into the CoreWindow

**Tested apps:**

| | App | Status |
|---|---|---|
| ✅ | Minecraft for Windows (`Microsoft.MinecraftUWP`) | Playable including LAN play.<br><br>✅ 1.21.114<br>✅ 1.19.83<br>✅ 1.16.221.1<br>✅ 1.14.60.5<br>✅ 1.0.0.16<br>✅ 0.14.0.1 |
| ✅ | Halo Wars 2 (`Microsoft.HoganThreshold`) | Playable. See [the example](#example-halo-wars-2). |
| ✅ | Gears of War 4 (`Microsoft.SpartaUWP`) | Playable. See [the example](#example-gears-of-war-4). |
| ✅ | Crackdown 3 (`Microsoft.48248D2C77101`) | Playable. |
| ✅ | Microsoft Minesweeper (`Microsoft.MicrosoftMinesweeper`) | Playable. |
| ✅ | Microsoft Sudoku (`Microsoft.MicrosoftSudoku`) | Playable. |
| ✅ | Microsoft Mahjong (`Microsoft.MicrosoftMahjong`) | Playable. |
| ✅ | Microsoft Ultimate Word Games / Wordament (`Microsoft.Studios.Wordament`) | Playable. |
| ✅ | Asphalt 7: Heat (`GAMELOFTSA.Asphalt7HeatByGameloft`) | Playable. |
| ✅ | Despicable Me: Minion Rush (`GAMELOFTSA.DespicableMeMinionRush`) | Playable (32-bit). |
| ✅ | Hydro Thunder Hurricane (`Microsoft.Studios.HydroThunderHurricane`) | Playable (32-bit). |
| ✅ | Jetpack Joyride (`HalfbrickStudiosPtyLtd.JetpackJoyride`) | Playable (32-bit), signed in to Xbox LIVE. |
| ✅ | Forza Horizon 3 (`Microsoft.OpusPG`) | Playable. |
| ✅ | Forza Motorsport 7 (`Microsoft.ApolloBaseGame`) | Playable. |
| ✅ | Microsoft Solitaire Collection (`Microsoft.MicrosoftSolitaireCollection`) | Playable. |
| ❌ | Windows Calculator (`Microsoft.WindowsCalculator`) | Starts and stays running, but only its title bar and navigation button show so far. |

Other native C++ UWP apps may work; many will need WinRT classes this project doesn't have yet. XAML apps (built with `Windows.UI.Xaml` pages and markup) have partial support: simple ones start and work, real Store apps will often still stop or look wrong; see [XAML apps](#xaml-apps). Reports and patches are welcome.

## Quick start: Lutris or Heroic

wine-uwp is a Wine runner: add it to Lutris or Heroic like any other Wine version, and run a UWP game the way you run any Windows game. Each [release](https://github.com/geoffwoollams/wine-uwp/releases) has **`wine-uwp-runner-x86_64.tar.xz`**, the patched Wine with DXVK and vkd3d-proton built in. No set-up scripts are needed: Wine reads the app's `AppxManifest.xml` itself as it starts.

```bash
wget https://github.com/geoffwoollams/wine-uwp/releases/latest/download/wine-uwp-runner-x86_64.tar.xz
mkdir -p ~/.local/share/lutris/runners/wine
tar -xJf wine-uwp-runner-x86_64.tar.xz -C ~/.local/share/lutris/runners/wine      # Lutris
mkdir -p ~/.config/heroic/tools/wine
tar -xJf wine-uwp-runner-x86_64.tar.xz -C ~/.config/heroic/tools/wine             # Heroic
```

The archive holds one folder, `wine-<version>` (for example `wine-11.23-uwp12`), which is the name Lutris and Heroic list it under; restart the launcher so it lists the new version. Step by step:

**Lutris**

```bash
mkdir -p ~/.local/share/lutris/runners/wine
curl -L https://github.com/geoffwoollams/wine-uwp/releases/latest/download/wine-uwp-runner-x86_64.tar.xz | tar -xJ -C ~/.local/share/lutris/runners/wine
```

The Flatpak version of Lutris keeps its runners in `~/.var/app/net.lutris.Lutris/data/lutris/runners/wine` instead. Then add the game:

1. **+** → **Add locally installed game**, and pick **Wine** as the runner.
2. **Game options**: the executable is the one in the app's unpacked package folder (the folder with `AppxManifest.xml`), the file its manifest names, for example `GearGame/Binaries/UWP64/GearGame.exe` for Gears of War 4. Set a **Wine prefix** folder of the game's own (otherwise Lutris shares `~/.wine`); the game's saves go there.
3. **Runner options**: **Wine version** `wine-<version>`. Leave DXVK, VKD3D and D3D Extras as they are: for UWP apps this Wine uses its own (a launcher's DXVK can't draw into a UWP window).

**Heroic**

```bash
mkdir -p ~/.config/heroic/tools/wine
curl -L https://github.com/geoffwoollams/wine-uwp/releases/latest/download/wine-uwp-runner-x86_64.tar.xz | tar -xJ -C ~/.config/heroic/tools/wine
```

The Flatpak version of Heroic uses `~/.var/app/com.heroicgameslauncher.hgl/config/heroic/tools/wine` instead. Then **Add Game** (the **+** in the library), choose **Windows** and the executable as above, and in the game's settings pick `wine-<version>` as its **Wine version**.

**Anything else** (Bottles' custom runners, a shell):

```bash
WINEPREFIX=~/Games/prefixes/my-game ~/path/to/wine-<version>/bin/wine /path/to/Game/Game.exe
```

**Updating**: extract the new release beside the old one (each has its own version in its folder name), pick it in the game's settings, then delete the old folder.

Notes:

- Apps must be unpacked folders. A packed `.appx`/`.msix` (or bundle) is a zip file: unpack it with UWP Launcher, `scripts/setup-prefix.sh`, or `unzip` (then use the folder with `AppxManifest.xml`).
- The [requirements](#scripts-prebuilt-release) are the same as for the release: Vulkan, GStreamer for music and video, and `python3`.
- **Framework packages** an app depends on (`Microsoft.VCLibs`, .NET Native, WinUI) are not in the archive. Wine looks for them in `~/.local/share/wine-uwp/frameworks` (shared with UWP Launcher and the scripts, so apps set up there once are ready) and the prefix's `C:\Program Files\WindowsApps`. The first time one is missing, Wine takes it from the game's `redist` folder or downloads Microsoft's public copy into that folder (with `python3`); the launcher's log says so. `mrt100.dll`, the system part of .NET Native that Windows keeps in `System32`, is built into wine-uwp's Wine.
- The first time an app starts (and after it is updated), Wine also links any file names a plain `unzip` left percent-encoded (`edit%400.5x.png`) under their real names, and checks the app's executables and DLLs against the package's own list (`AppxBlockMap.xml`): ones changed or added after install are named in the launcher's log. The VC++ runtime always comes from the `Microsoft.VCLibs` framework, as with UWP Launcher, so a replaced `vcruntime140_app.dll` in the game's folder isn't used.
- If the launcher points at the wrong executable (some packages carry more than one, such as Solitaire's small `Microsoft.MicrosoftSolitaireCollection.exe` beside `Solitaire.exe`), the log names the right one.
- Wine also registers the app's WinRT classes from its manifest and applies its settings from [`apps/`](apps) (the runner carries a copy); variables you set in the launcher's options win.
- Version slots, menu shortcuts and the per-user `apps/<package>.env` files belong to UWP Launcher and the scripts.

## UWP Launcher: everything in one app

For more than a runner can do, use **[UWP Launcher](https://github.com/geoffwoollams/wine-uwp-gui)**, wine-uwp's own launcher: it installs apps from `.appx`/`.msix` packages, bundles, folders or install discs, imports their framework packages, opens the files and links an app registers for (file associations and protocols such as `minecraft://`), manages add-ons and DLC, keeps several versions of an app side by side, and shows your library with artwork and play time. It is one file: download `wine-uwp-gui-x86_64` from its [releases](https://github.com/geoffwoollams/wine-uwp-gui/releases) and run it.

```bash
chmod +x wine-uwp-gui-x86_64 && ./wine-uwp-gui-x86_64
```

It offers to add itself to your applications menu under Games, then downloads wine-uwp's latest release and keeps it up to date (no git needed). From there you install apps from package files, folders or install discs (ISOs), or add the ones already on this PC, and play them from a library with their artwork, play time, logs, per-app options, versions kept side by side, and Steam shortcuts. It uses the same data folder as the scripts below, so you can use both.

The rest of this README covers the scripts themselves, which UWP Launcher runs for you.

## Scripts: prebuilt release

The [releases page](https://github.com/geoffwoollams/wine-uwp/releases) has the patched Wine, `dxgi.dll` and the D3D12/WinRT DLLs ready to use. No Docker, no compiling, no GE-Proton.

Requirements: x86-64 Linux with a Vulkan GPU and driver that vkd3d-proton supports (recent Mesa RADV/ANV or NVIDIA proprietary), `git`, `curl`, `python3`, and Wine's usual runtime libraries on the host (Vulkan loader, FreeType, X11/Wayland, PulseAudio/ALSA, GnuTLS), and GStreamer 1.x with its base, good, bad, ugly and libav plugins for game music and video (WMA, MP3, Ogg, WebM, H.264; Debian and Ubuntu: `gstreamer1.0-plugins-{base,good,bad,ugly} gstreamer1.0-libav`). Without GStreamer, games run but those sounds and videos are silent or missing. The release is built on Debian trixie, so a 2025 or newer distribution is best.

```bash
git clone https://github.com/geoffwoollams/wine-uwp.git
cd wine-uwp
scripts/fetch-release.sh
```

Then start an app straight from its package folder or `.appx`: the first time, it is set up for you (see [Set up an app](#set-up-an-app) for what that does and what apps need).

```bash
scripts/run-app.sh /path/to/MyGame.appx
```

## Build from source instead

Needs Docker (the build runs in a Debian container, so you don't need Wine's build dependencies), about 10 GB of disk, and **GE-Proton 11-15** (for vkd3d-proton and two WinRT DLLs) installed where Steam or Lutris keeps compatibility tools, for example with ProtonUp-Qt, or anywhere if you set `GE_PROTON=/path/to/GE-Proton11-15`.

```bash
git clone https://github.com/geoffwoollams/wine-uwp.git
cd wine-uwp
scripts/build-dxvk.sh      # a few minutes
scripts/build-wine.sh      # 20 to 60 minutes depending on your CPU
```

Both put their output in `build/`, where `fetch-release.sh` would also unpack. Later builds are quick: `build-wine.sh` applies the patches to a copy of the Wine source (`build/src/wine-patched`) and copies over only the files that changed, so only what a new patch touches is rebuilt. Changes made directly in `build/src/wine` are built as they are and never overwritten. Maintainers can then publish a release with [`scripts/package-release.sh`](#publishing-a-release).

## Set up an app

You need the app as an **unpacked package folder** (the folder with `AppxManifest.xml`, `AppxBlockMap.xml` and the executable, for example copied from `C:\Program Files\WindowsApps\<package>`) or as a **package file**: an `.appx`/`.msix`, or an `.appxbundle`/`.msixbundle`, from which the x64 app package is taken. Both x64 and x86 (32-bit) packages work; ARM ones can't run on an x86 PC. A package file is unpacked once into `~/.local/share/wine-uwp/packages/<package name>/` and set up from there; giving it a newer version of the same app replaces that folder. A folder made by unzipping an `.appx` with an ordinary unzip tool works too: such tools keep the package's percent-encoded file names (`edit%400.5x.png` for `edit@0.5x.png`), and setup links those files under their real names, so the app finds them (Minecraft's menu icons were white boxes otherwise). Encrypted Store downloads (`.eappx`, `.emsix`) can't be used. This project does not provide apps and does not bypass licensing: the app is treated as licensed because Wine has no Store client to ask, so you need to own it.

If you installed a game with **Lutris**, its game folder works too. Lutris puts the files in its own Wine prefix, for example `~/Games/<game>/drive_c/Games/<game name>/`. Pass the folder that holds `AppxManifest.xml` to `setup-prefix.sh`. Starting the game from Lutris still won't work, because Lutris runs it with a Wine that has no UWP support. Start it with `run-app.sh` or the launcher `setup-prefix.sh` offers to add. The game's files are only linked, never changed, so the Lutris install is unaffected.

Apps also need the **framework packages** their `AppxManifest.xml` lists as dependencies: the VC++ runtime (`Microsoft.VCLibs.140.00`) for C++/CX apps, and for some apps .NET Native (`Microsoft.NET.Native.Framework.2.2` and `Microsoft.NET.Native.Runtime.2.2`) or WinUI 2 (`Microsoft.UI.Xaml.2.8`). They are Microsoft's, so releases don't include them.
- **Downloaded automatically:** `setup-prefix.sh` downloads the ones an app needs from Microsoft's own public copies, once, and refuses any file whose SHA-256 doesn't match the known one. The VC++ runtimes (`Microsoft.VCLibs.140.00` 14.0.33519.0 and `.UWPDesktop` 14.0.33728.0, x64 and x86) come from the dependency bundle of Microsoft's winget release on GitHub, and `Microsoft.VCLibs.120.00` 12.0.21005.1 (Windows 8.1 apps, x64 and x86) from the [Win10_LTSC_VP9_Installer](https://github.com/M1k3G0/Win10_LTSC_VP9_Installer) repository, which keeps Microsoft's own signed packages (pinned to a commit), and `Microsoft.VCLibs.110.00` 11.0.51106.1 (Windows 8 apps, x64 and x86) from [APPXBox](https://appxbox.dankassassin368.com/browse/Dependencies/Windows%208.0%20APPX%20Dependencies/VCLibs/11.0.51106.1/); .NET Native 2.2 (Framework 2.2.29512.0, Runtime 2.2.28604.0) and WinUI 2.8 (8.2501.31001.0) from Microsoft's NuGet packages on nuget.org. Only the `.appx` is read out of each archive (a few MB in all). The list is `FRAMEWORK_DOWNLOADS` in `scripts/uwptool.py`; `--no-download` turns this off.
- **Or from Windows:** a Windows 10/11 install has them in `C:\Program Files\WindowsApps` (folders such as `Microsoft.VCLibs.140.00_14.0.33519.0_x64__8wekyb3d8bbwe`). Copy the x64 ones you need into one folder and pass it with `--frameworks`; `.appx`/`.msix` files work too. Use this for a framework not in the list, or an app that needs a newer version. Many games carry their VC++ package in a `redist/` folder (Halo Wars 2, Gears of War 4, Forza Motorsport 7), and those are imported automatically.
- **.NET Native apps** need nothing more: `mrt100.dll`, the part of .NET Native that Windows keeps in `System32`, is built into wine-uwp's Wine.
- **Where they go:** one copy of each, in `~/.local/share/wine-uwp/frameworks`. Each app gets the newest stored version of every framework it depends on, linked into its folder; nothing is copied per app. Setup names any framework an app needs that isn't there yet.

```bash
scripts/setup-prefix.sh "/path/to/package-folder"
scripts/setup-prefix.sh /path/to/MyApp.appx       # or a package file
# importing framework packages first (once):
scripts/setup-prefix.sh "/path/to/package-folder" --frameworks /path/to/folder-of-framework-packages
```

This creates the shared Wine prefix on first use, and links the package into it as `C:\UWP\<package name>`. The package folder is never modified. Run it again for each further app; they share the prefix. To give an app a prefix of its own instead, for example when it needs registry settings the others shouldn't see, add `--prefix /path/to/prefix`. That folder is remembered, so `run-app.sh`, launchers and later setups use it too. It can also be an existing prefix, such as one Lutris made, but wine-uwp's Wine upgrades it on first use and setup replaces its `dxgi`, D3D12 and WinRT DLLs, so the tool that made it may not run it properly afterwards. Add `--verify` to first check every file against the hashes in `AppxBlockMap.xml`, which catches a damaged or incomplete copy (a few minutes for a big app).

At the end it asks whether to **add a launcher** for the app: a `.desktop` file in your applications menu (`~/.local/share/applications/wine-uwp-<package name>.desktop`) and a copy on your desktop, with the app's own icon taken from its package. Pass `--shortcut` to add it without asking, or `--no-shortcut` to skip the question, for example in scripts. To remove a launcher, delete those two files.

Play, either from the launcher or from a terminal:

```bash
scripts/run-app.sh                       # pick from a numbered list (or start the only app set up)
scripts/run-app.sh Microsoft.HoganThreshold
scripts/run-app.sh /path/to/package-folder   # or an .appx: set up the first time, then started
```

Given a package folder or package file, `run-app.sh` runs `setup-prefix.sh` on it first unless the app is already set up from that folder (a package file is unpacked into `~/.local/share/wine-uwp/packages/` once), so one command takes an app from download to running. Without a package name and with several apps set up, `run-app.sh` lists them by name and package, one per line, and asks for a number.

**Controllers:** games see a controller when it looks like an Xbox (XInput) gamepad. Wine's SDL backend presents every controller SDL recognises that way, including PlayStation and Switch pads, because `setup-prefix.sh` turns off Wine's raw-HID handling for Sony (`054C`) and Nintendo (`057E`) devices in the prefix. To get a raw device back, set `Hidraw` to 1 under `HKLM\System\CurrentControlSet\Services\WineBus\Devices\<vendor id>`. Steam's controller handling also works, since it presents an Xbox pad. Controllers SDL doesn't recognise as gamepads reach games only as raw controllers, which most games ignore; an `SDL_GAMECONTROLLERCONFIG` mapping for the device fixes that.

The game window shows the app's icon in the taskbar, in Alt-Tab and in its title bar, and the desktop groups it under the launcher's icon. This works under X11 and under Wayland through XWayland, which is how Wine runs on a Wayland desktop by default. With Wine's own Wayland driver it needs a compositor that supports the `xdg-toplevel-icon` protocol (KDE Plasma 6.1 or later, for example). Elsewhere the launcher's icon still shows.

`scripts/list-apps.sh` lists the apps set up, with their names, versions and version slots; `--json` prints the details (names, images, folders, versions) for front ends such as [UWP Launcher](https://github.com/geoffwoollams/wine-uwp-gui).

**Several versions of one app.** Only one version of a package name is set up at a time, but versions can be kept side by side, each with its own saves, settings and logs. Set each one up with `--data-slot NAME` (usually its version), and switch between them with `--switch`:

```bash
scripts/setup-prefix.sh ~/Games/Minecraft/1.21.114.1 --data-slot 1.21.114.1
scripts/setup-prefix.sh "Minecraft 1.19.83.1.appx" --data-slot 1.19.83.1
scripts/setup-prefix.sh --switch Microsoft.MinecraftUWP 1.21.114.1
```

The app's saves folder (see [Saves and settings](#saves-and-settings)) becomes a link to `~/.local/share/wine-uwp/versions/<package>/<slot>/data`. The first time, the version set up until then becomes a slot named after its version and keeps the saves made so far. A package file set up with a slot is unpacked into the slot's folder, so versions don't replace each other. Setting an app up again without `--data-slot` keeps the slot it has, so a newer copy of the same version replaces it in place.

**Removing an app:** `scripts/remove-app.sh <package name>` removes what wine-uwp made for it: its folder of links in the prefix, its WinRT class registrations, its launchers, its settings files and the copies unpacked from package files. Its saves are kept unless you add `--data`, and the folder you set it up from (a copy from Windows, a Lutris install) is never touched: the script prints its path. `--slot <slot>` removes one kept version instead. It asks first; `--yes` doesn't.

Everything lives under `~/.local/share/wine-uwp/` (the prefix, logs and launcher icons) and the repo's `build/` folder, plus any launchers you added. Delete those to uninstall everything.

## Upgrading

To move to a newer release, run:

```bash
git pull
scripts/fetch-release.sh
```

After unpacking the new build, `fetch-release.sh` sets up every app you have set up again (in the shared prefix or its own), with `setup-prefix.sh --update-all`. That copies in the new `dxgi.dll` and D3D12 DLLs, registers the WinRT classes the new build adds, and relinks each package from the folder it was set up from. It doesn't ask the launcher question; your saves, settings and launchers are kept. If you build from source instead, run it yourself after `build-wine.sh`:

```bash
scripts/setup-prefix.sh --update-all
```

An app whose package folder has moved or is gone is skipped with a warning. Set it up again with `scripts/setup-prefix.sh /new/path/to/it`.

## XAML apps

Wine has no `Windows.UI.Xaml`, the UI framework most non-game UWP apps are built on. This project adds a **partial** implementation: enough for Visual Studio-style XAML apps, Unity games hosted in XAML, and several Microsoft casual games. Larger Store apps may still stop or look wrong where they need something missing.

**App model.** `Application` (start-up, `OnLaunched`, `OnWindowCreated`, `LeavingBackground`, `Application.Current`, `Resources`, `RequestedTheme`) and `Window` (`Current`, `Content`, `Activate`, `Activated`, `VisibilityChanged`, `Bounds`, `Dispatcher`). Apps' own classes can derive from the framework's (`App`, pages, user controls, controls). `DispatcherTimer`, `CompositionTarget` and `SwapChainPanel` (how Unity draws inside a XAML page).

**Markup and resources.** Compiled XAML (`.xbf`) from the package's files or `resources.pri`, loose `.xaml` files, `XamlReader.Load` and `Application.LoadComponent`. `x:Name`, event handlers, localized `x:Uid` strings, `{StaticResource}` and `{ThemeResource}`, explicit and implicit styles with `BasedOn`, theme and merged dictionaries, and a built-in `generic.xaml` with Windows 10's theme colours, text styles and default control styles. `{Binding}` and `Binding` made in code (`SetBinding`, `BindingOperations`) (DataContext, Source, ElementName, `{RelativeSource Self}`, TwoWay, converters, `INotifyPropertyChanged`), `x:Bind` through its generated code, dependency properties and attached properties registered by apps, and app-defined properties reached through the app's XAML metadata.

**Layout.** `StackPanel`, `Grid` (Auto, pixel and star sizes, spans), `Canvas`, `Border`, `Viewbox`, `ScrollViewer` (mouse wheel, keys, scroll bars, `ChangeView`), margins, alignment, and minimum and maximum sizes.

**Controls.** `TextBlock`, `Button`, `ToggleButton`, `CheckBox`, `RadioButton`, `ToggleSwitch`, `Slider`, `ProgressBar`, `ProgressRing`, `TextBox` and `PasswordBox` (selection, clipboard, multi-line), `Image` with `BitmapImage` (formats WIC reads), `ItemsControl`, `ListView` and `GridView` (selection modes, item templates, keyboard navigation), `ContentDialog`, `Flyout`, `CommandBar` with app bar buttons, `SymbolIcon` and `FontIcon`, and `Page`, `UserControl` and `Frame` (navigation with back and forward history).

**Templates and states.** `ControlTemplate`, `TemplateBinding`, `ContentPresenter`, `DataTemplate`, and `VisualStateManager` states for templates and user controls (`GoToState`), with setters and storyboards that run over time. Theme transitions: elements, panels' children, content and item containers fade and slide in with `EntranceThemeTransition` and `ContentThemeTransition` (staggered when asked); the other theme transitions are kept. State triggers pick states by themselves: `AdaptiveTrigger` by the window's size, `StateTrigger`, and an app's own triggers derived from `StateTriggerBase`.

**Drawing.** Direct2D and DirectWrite through DXVK, with GDI as a fallback: shapes, paths and geometries, solid, gradient and image brushes (`AcrylicBrush` as its fallback colour), corner radii, opacity, render transforms (`TransformGroup` and `SkewTransform` too) and clips. Fonts include the ones an app ships in its package, and icon glyphs fall back to Segoe Fluent Icons or Segoe MDL2 Assets. Light and dark themes, including changes while the app runs.

**Input.** Mouse (and touch through it), keyboard focus with Tab navigation and a focus visual, routed key and focus events (with `PreviewKeyDown`, `CharacterReceived`, keyboard accelerators, access keys on Alt, and `GettingFocus`/`LosingFocus` that can cancel or redirect), `Holding`, manipulations (`ManipulationMode`, with inertia), `ContextRequested` and context flyouts (right click, hold, Shift+F10, the menu key, the gamepad's Menu button), `BringIntoViewRequested`, drag and drop inside the app (`CanDrag`, `AllowDrop`) and of files and text from the desktop, a controller's buttons as gamepad keys with D-pad and stick focus navigation (A presses, B backs out; Xbox, DualSense, DualShock 4 and Switch Pro controllers), `FocusManager`, `VisualTreeHelper` and `AutomationProperties`. `DataPackage` holds clipboard and drag data (`Clipboard.SetContent` puts its text, HTML and files on the desktop's clipboard).

**Not yet:** most WinUI 2 controls (the `Microsoft.UI.Xaml` library Calculator uses: its theme resources and default styles load, the controls are work in progress), menus (`MenuFlyout`), list virtualization, grouping, list item reordering by drag, IME input and undo in text boxes, transitions, automation peers (Narrator), SVG images, and composition brushes beyond `XamlCompositionBrushBase` as a base class (WinUI's reveal brushes draw their fallback colour).

To try it, build the test clients and run them in a throwaway prefix (each opens a window for a few seconds and checks what was drawn):

```bash
tests/xaml/build.sh
```

```bash
tests/xaml/run.sh
```

## Options

| Variable | Effect |
|---|---|
| `WINE_CORE_WINDOWED=1` | Run in a normal 1280x720 window instead of borderless fullscreen |
| `WINE_CORE_SCALE=1.5` | Report a display scale (like Windows' 150% setting); leave unset for 100% |
| `WINE_APP_STORE_ID=...` | The Store ID reported for the app (it is not in the package manifest); apps that care need it set in [`apps/<package name>.conf`](apps/README.md) |
| `WINE_APP_STORE_PACKAGES=...` | Free add-ons (DLC) reported as owned: `StoreId:InAppOfferToken:Kind` entries separated by `;`, Kind `Durable` (default) or `Consumable`. Set in [`apps/<package name>.conf`](apps/README.md) |
| `WINE_MESSAGEDIALOG_AUTO=Continue` | Answer an app's pop-up dialogs without showing them: the first button whose label starts with this text (or a button number). Set for Gears of War 4 and Forza Motorsport 7 and Horizon 3 in their `apps/` files, to get past their hardware warnings; `WINE_MESSAGEDIALOG_AUTO=` (empty) shows them again |
| `WINE_UWP_PICKER_AUTO=cancel` | Answer file and folder pickers without a dialog: `cancel`, or the Windows path of the file or folder to pick |
| `WINE_UWP_OFFLINE=1` | Report no internet connection to the app (`NetworkInformation`), as Windows does offline. Set for apps that otherwise keep retrying their online services; Xbox Live itself always looks unreachable to apps |
| `WINE_UWP_BLOCK_NET=1` | No network beyond this computer: names other than `localhost` don't resolve, and connecting or sending to anything but loopback fails as with the cable out. For apps that play better offline; only Minesweeper's `apps/` file sets it, with `WINE_UWP_OFFLINE=0` (set either empty or `0` in `~/.local/share/wine-uwp/apps/<package>.env` to switch it off) |
| `WINE_UWP_NET_FAIL_MS=2000` | With `WINE_UWP_BLOCK_NET`, how long the first lookup of each refused name takes to fail (0 for none). Microsoft Minesweeper closes its "Downloading Game Data" prompt as soon as its requests fail, and never closes it if that is before the prompt has finished opening |
| `WINE_UWP_XBL_FAKE=0` | Turn off the fake Xbox Live. Requests an app makes to `*.xboxlive.com` through `IXMLHTTPRequest2` (Xbox Live's C++ SDK) are answered in the process as for a signed-in player with an empty history: profile, "Online" presence, no stats, achievements or friends, an auth token. Nothing is sent over the network. Off by itself with `WINE_UWP_OFFLINE` or `WINE_UWP_BLOCK_NET` |
| `WINE_UWP_XBL_LOG=1` | List each request the fake Xbox Live answers, and with what, on stderr (and so in the run log) |
| `WINE_UWP_GAMERTAG=name` | The player name apps see for the offline Xbox user, and Minecraft's LAN name (default: the first name from your account's full name, or else your Linux user name with a capital first letter). The user ID comes from your user name (or this setting) and the computer name, so two people on the same LAN don't clash. |
| `WINE_UWP_WEB_BLOCK=name;name` | More web addresses web views refuse (a name matches its subdomains), added to the built-in telemetry list; `0` refuses nothing |
| `WINE_UWP_WEB_DEBUG=1` | With `WINEDEBUG=warn+uwpweb`: web pages' script errors, unhandled promise rejections, console output and frames in the log |
| `WINE_UWP_WEB_CONVERT=0` | Don't convert web pages' scripts for current browsers into ES5, and give pages no polyfills |
| `WINE_UWP_WEB_USER_AGENT=...` | The user agent web views send and report (default: Windows' WebView's) |
| `WINE_UWP_WEBVIEW2=wine` | Give apps WebView2 (`Microsoft.Web.WebView2.Core` and WinUI 2's WebView2 control) on Wine Gecko instead of their own WebView2 library, which finds no Edge. Experimental: pages that need current JavaScript (the casual games' ads) stay blank |
| `WINE_UWP_ADS=local` | Answer the Unity ad SDK of Microsoft's casual games in the process, as before: a rewarded video counts as watched at once and banners stay empty, with no ad shown |
| `WINE_REPORT_HOSTNAMES=1` | Report the PC's real IP addresses to the app (off by default) |
| `WINEDEBUG=-all` | Turn off logging (a release logs errors only; a build from source also logs fixmes and the WinRT channel; `WINEDEBUG=err+all,fixme+all,+twinapi` gives a release the full log) |
| `UWP_WRAPPER="mangohud gamemoderun"` | A command to start the app's Wine through, such as MangoHud or GameMode |
| `UWP_OPEN_FILE=/path/to/file` | Start the app to open that file (file activation: `Activated` with `ActivationKind.File` and the file as a `StorageFile`), as a file type association does on Windows. A link (`minecraft://...`) starts the app with protocol activation instead (`ActivationKind.Protocol`, with the `Uri`) |
| `UWP_LAUNCHER_EXEC=...` | The command launchers made by `setup-prefix.sh` run, followed by the package name (default: this repo's `run-app.sh`); UWP Launcher sets it to its own `--run` |
| `UWP_PREFIX`, `UWP_DATA_DIR`, `UWP_LOGS`, `UWP_BUILD_DIR` | Move the shared prefix, data, logs or build folders |
| `UWP_RELEASE_REPO` | GitHub `owner/repo` that `fetch-release.sh` downloads from (default: this project) |
| `GE_PROTON` | Path to GE-Proton 11-15 when building from source, if it isn't found automatically |

To set any of these for one app only, put `export` lines in `~/.local/share/wine-uwp/apps/<package name>.env` (or `<package name>@<slot>.env` for a [version kept apart](#set-up-an-app)): `run-app.sh` reads it after the repo's [`apps/<package name>.conf`](apps/README.md), so it wins, and launchers use it too. For example `export WINE_CORE_WINDOWED=1`.

## Saves and settings

Local files and settings are written where Windows would put them, inside the prefix: `drive_c/users/<you>/AppData/Local/Packages/<package family name>/` (`LocalState` for the app's files, `Settings` for its settings store). Xbox connected storage is kept there too, under `LocalState/XboxGameSaves/<service config id>/<container>/<blob>`, because there is no Xbox Live to sync it to. They persist between runs; back that folder up if you care about it. The package family name is made the way Windows makes it (the name, then the publisher id: a base 32 hash of the manifest's publisher), so the `LocalState` of an app copied from a Windows install goes in unrenamed; before 11.23-uwp10 every publisher but Microsoft's got thirteen zeros, and setup moves such a folder to its new name.

## Limitations

- **File pickers are Wine's file dialogs.** With a controller: d-pad or left stick moves, A is Enter, B is Escape, X is Space, Y is Backspace, LB and RB move between the dialog's controls. The game still sees the controller while the dialog is up, and there is no on-screen keyboard for typing a file name. The dialogs show your Linux files under the `Z:` drive. `KnownFolders` and the pickers don't check the capabilities an app's manifest declares.
- **No telemetry; web pages and ads work.** Apps are told diagnostics collection is off, the advertising ID is empty and nothing is opted in to Microsoft's experience programmes. Web views (XAML `WebView`) show real pages, from the web and from the app (`ms-appx-web:`, strings, local streams), drawn by Wine Gecko. Scripts written for current browsers (classes, arrow functions, template literals, optional chaining, async/await ...) are made into ES5 for Wine's script engine as they load, by Babel running in QuickJS, and every page gets polyfills (Promise, Symbol, fetch, AbortController ...); each converted script is cached in `~/.cache/wine-uwp/js`. Requests to known telemetry, crash-reporting and analytics servers fail as if offline; ad servers and everything else load (`WINE_UWP_WEB_BLOCK`). WebView2 (`Microsoft.Web.WebView2.Core` and WinUI 2's WebView2 control) is there on the same engine with `WINE_UWP_WEBVIEW2=wine`, but not by default yet: the casual games' ad page is written for current browsers (arrow functions, classes, async/await), which Wine's script engine doesn't run, so their ads show as empty white boxes. By default they see no WebView2 and show no ads.
- **No real Xbox Live.** You are signed in as your Linux user name, and Xbox Live is faked inside the process: it looks online, with an empty history, but nothing reaches Microsoft's services. Multiplayer and LAN may work for some games. `Windows.Networking.Sockets` is real: `StreamSocket`, `StreamSocketListener` and `DatagramSocket` use the computer's own network (not with `WINE_UWP_BLOCK_NET`), so a game with its own LAN or direct-connect multiplayer can work. `MessageWebSocket` is real too, except towards Microsoft's own services (Xbox Live, PlayFab, `live.com`, `microsoft.com`), which always look unreachable; with `WINE_UWP_OFFLINE` only this computer can be reached. `tests/sockets` and `tests/uwp` check them over loopback.
- **Only free add-ons.** Wine has no Store client: the app's own licence and the free add-ons listed in its `apps/` file (`WINE_APP_STORE_PACKAGES`) are reported as owned; paid add-ons and DLC are unavailable.
- **Xbox cloud saves stay on this PC.** Nothing is synchronised with Xbox Live, so saves from Windows or Xbox do not appear, and the reverse.
- **The screen can still blank.** `DisplayRequest` asks Wine to keep the display on, but Wine 11.23 does not pass that on to the desktop, so a screensaver or display power-off may still happen.
- **Fullscreen or windowed is chosen at launch.** The window is created borderless at your screen's resolution, or, when the app last asked to launch windowed, at the size it asked for with `PreferredLaunchViewSize` (kept in the registry as Windows keeps it) or else 1280x720 (its `PreferredLaunchWindowingMode`, which casual games such as Minesweeper set; it is kept per app in `HKCU\Software\Wine\WindowsRuntime\Packages\<package name>`), or with a real title bar with `WINE_CORE_WINDOWED=1`. In a borderless window, moving the pointer (or swiping) to the top edge slides down a title bar like the one Windows gives Store apps (app name, minimise, full screen/restore, close; drag the name to move a windowed app, partly off screen too; the bar stays away until the drag ends and then slides down again). Dragging the name of a full screen app takes it out of full screen at its windowed size and goes on moving it, as dragging a maximised window does on Windows. Leaving full screen gives back the size you last gave the window, or the one the app asked for with `TryResizeView`, never the screen's (a window your desktop maximised, dropped at the top of the screen say, doesn't count). A windowed app can be resized by its left, right and bottom edges and corners, down to 320x240 or the app's `SetPreferredMinSize`, which is how to close a game with no exit button. Its style is not changed while you play, because resizing a mapped window under its Vulkan swapchain can leave it without mouse input under XWayland. An app's own windowed-mode option may lose the mouse the same way; set `WINE_CORE_WINDOWED=1` instead.
- **MediaPlayer video and composition are partial.** `Windows.UI.Composition` draws its visual trees in software into a popup over the window: visuals have position, size, scale and opacity but no rotation, clips, effects, animations (accepted, they do nothing), property sets or drawing surfaces. `CreateDirect3D11SurfaceFromDXGISurface`, which frame server apps use to hand over their texture, isn't exported by DXVK's or Wine's `d3d11.dll` yet. A playback rate changes the pitch as well as the speed, and reverse play isn't supported. Timed text and subtitles, timed metadata tracks, media breaks, `MediaTimelineController`, adaptive streaming, `MediaStreamSource`, audio and video effects, custom `MediaTransportControls` (the built-in bar is drawn instead) and full-window mode are not supported. Codecs come from the host's GStreamer plugins (H.264 needs gst-libav).
- **D3D12 and D3D11 only.** The graphics setup covers D3D12 (vkd3d-proton) and D3D11 (DXVK, tested with Minecraft and the Unity games); other renderers on a CoreWindow are untested.

## 32-bit (x86) apps

Packages whose `ProcessorArchitecture` is `x86`, mostly Windows 8.1 and Windows Phone-era Store apps, run in Wine's WoW64 mode. `setup-prefix.sh` sets them up like any other app and also puts the 32-bit DXVK, vkd3d-proton, `wintypes` and `windows.storage` DLLs into the prefix's `syswow64`, and downloads the x86 framework packages they need (for Windows 8.1 apps, `Microsoft.VCLibs.120.00`). Their compiled XAML (XBF 1.0) is read too.

Apps from that era often ship **managed WinRT components** (NotificationsExtensions for live tiles, Facebook helpers, analytics), which Windows hosts with a `CLRHost.dll` that isn't in the package. At set-up time `uwptool.py components` reads the package's `.winmd` files and writes a description (`C:\uwp-<package>.components` in the prefix); Wine's `wpnapps.dll` builds those components from it, with the exact interfaces and method order of the version the app ships. They keep what the app sets on them and do nothing else: there are no live tiles, and the Facebook and MSN components behave as logged out and offline.

**Saves and downloaded game data** go where Windows keeps them (see [Saves and settings](#saves-and-settings)): copy a folder such as `GAMELOFTSA.DespicableMeMinionRush_0pp20fcewvvtj` (the one in `AppData\Local\Packages` on Windows) into `drive_c/users/<you>/AppData/Local/Packages/` of the prefix, after setting the app up and before the first start. The folder name is the package family name, which Wine now makes as Windows does, so nothing needs renaming. An app set up with `--data-slot` keeps its data in the slot's `data` folder instead: copy the folder's contents there. Some Gameloft titles do not start without that data ("stuck on the loading screen").

## Example: Halo Wars 2

Package `Microsoft.HoganThreshold` 1.11.2931.2, x64, DirectX 12, a native C++/CX game. The game files are used exactly as shipped; `setup-prefix.sh --verify` checks all of them against `AppxBlockMap.xml` and refuses to continue if any differ.

```bash
scripts/setup-prefix.sh "/path/to/Halo Wars 2"
scripts/run-app.sh Microsoft.HoganThreshold
```

Things specific to this game:

- Its Store ID is set in [`apps/Microsoft.HoganThreshold.conf`](apps/Microsoft.HoganThreshold.conf).
- In-game, keep **Resolution Scale at 100%**. Higher values render above your screen resolution and scale down, which costs a lot of performance.
- The game renders at 1280x720 for the first moments of startup, stretched to the screen, until it switches to your full resolution. A few seconds of black screen while it starts and compiles shaders is normal; the first launch takes longest.
- **Crash on quit.** The game's network code faults during shutdown because its network subsystem never came up. It happens after you choose to quit, so nothing is lost; the backtrace lands in the log folder.
- It keeps a "Progression" container in Xbox connected storage (blobs such as `data`, `LeaderboardEntries` and `keyremaps`); see [Saves and settings](#saves-and-settings).

## Example: Gears of War 4

Package `Microsoft.SpartaUWP`, x64, DirectX 12, an Unreal Engine 4 game of over 60 GB. Its executable is in a subfolder (`GearGame\Binaries\UWP64\GearGame.exe`), which `setup-prefix.sh` handles; the game finds its content from the package root.

```bash
scripts/setup-prefix.sh "/path/to/Gears of War 4"
scripts/run-app.sh Microsoft.SpartaUWP
```

Things specific to this game:

- **Run it fullscreen** (the default, without `WINE_CORE_WINDOWED=1`): in a window the mouse may not reach the game; see [Limitations](#limitations).
- At start it warns, in a **"Thank you for installing Gears of War 4"** dialog, that the graphics driver has known compatibility problems. It reads the driver version the way Windows reports it, which Wine doesn't match. [`apps/Microsoft.SpartaUWP.conf`](apps/Microsoft.SpartaUWP.conf) answers it with Continue, so you won't see it.
- It then says the **Xbox user and the Store user don't match**, because both are offline stand-ins here. It carries on.
- The campaign and the benchmark work. Everything online (multiplayer, Horde, co-op, cards, profile stats) fails as offline. The game keeps retrying Xbox Live in the background, which shows in the log but does no harm.
- The first launch compiles a lot of shaders, so expect long loads and some stutter the first time through a level.

## Troubleshooting

Each run writes `~/.local/share/wine-uwp/logs/run-<package>-<time>.log` (`run-<package>@<slot>-<time>.log` for a version kept apart; the last 8 of each are kept, and `latest.log` points at the newest). The last line says how the app exited. If it crashed, a backtrace is saved next to it as `run-<package>-<time>.crash.txt`. Include both when reporting a problem.

## Publishing a release

For maintainers. After building (see above) and committing, with GE-Proton 11-15 installed:

```bash
scripts/build-wine.sh
scripts/package-release.sh
gh release create 11.23-uwp11 --title wine-11.23-uwp11 dist/wine-uwp-x86_64.tar.xz dist/wine-uwp-x86_64.tar.xz.sha256 \
    dist/wine-uwp-runner-x86_64.tar.xz dist/wine-uwp-runner-x86_64.tar.xz.sha256 --notes-file dist/NOTES.md
```

**Version numbers** look like `11.23-uwp9`: the Wine release the patches are based on, then wine-uwp's own version, a whole number. Raise `UWP_VERSION` in `scripts/common.sh` by one for each GitHub release (`4`, `5`, ...; releases before 4 were `3.0`, `v2.1` and so on) and change `WINE_TAG` when moving to a newer Wine; `RELEASE_VERSION` is made from both. `build-wine.sh` tags its source checkout so that `wine --version` reports `wine-11.23-uwp9`, and `package-release.sh` refuses a build whose version doesn't match. The download keeps the same file name, `wine-uwp-x86_64.tar.xz`, in every release, which is what lets `fetch-release.sh` find the latest one.

The archive contains the Wine install tree, DXVK's `dxgi.dll`, `d3d11.dll` and `d3d10core.dll` (D3D11 games and XAML's Direct2D drawing need them with that dxgi), the four component DLLs (`d3d12.dll`, `d3d12core.dll`, `wintypes.dll`, `windows.storage.dll`), the licence texts, `SOURCE.txt` (where to get every part's source) and a copy of `patches/`, `docker/` and `scripts/` (the recipe that built it). Both archives are stripped (the Linux libraries' unneeded symbols, the Windows DLLs' debug information). `wine-uwp-runner-x86_64.tar.xz` is the runner for other launchers (`scripts/make-runner.sh`): one folder, `wine-<version>` (`RUNNER_NAME` in `scripts/common.sh`), with DXVK and vkd3d-proton in Wine's own DLL folders and `share/wine/uwp` (the apps' defaults and the framework helper). The script refuses to run with uncommitted changes in those folders, and refuses a Wine build containing add-on unlocking code.

## Licences

Everything in a release is free software, and a release contains no Microsoft software and no app files. Framework packages (the VC++ runtime, .NET Native, WinUI) come from your own copies at setup time and are never redistributed here.

This repository's own work is licensed under the **GNU LGPL 3 or later** (the Wine patches) and the **GNU GPL 3 or later** (everything else of ours), with one additional term under section 7(b) of the GPL 3: the attribution **"Based on wine-uwp by Geoff Woollams, https://github.com/geoffwoollams/wine-uwp"** must be kept in every copy, modified version and work based on it, in its source (the [NOTICE](NOTICE) file), in the documentation or licence files of its binaries, and among the legal notices of any user interface that shows them. See [NOTICE](NOTICE), [LICENCE](LICENCE) (LGPL 3) and [COPYING](COPYING) (GPL 3). Wine, DXVK and the other parts keep their own licences.

| Part | Licence |
|---|---|
| Wine itself | LGPL 2.1 or later |
| The patches in `patches/wine/` | LGPL 3 or later, plus the attribution term in [NOTICE](NOTICE) |
| The scripts, tests, docker files and app settings in this repository | GPL 3 or later, plus the attribution term in [NOTICE](NOTICE) |
| DXVK `dxgi.dll`, `d3d11.dll`, `d3d10core.dll` and the patches in `patches/dxvk/` | zlib |
| vkd3d-proton `d3d12.dll`, `d3d12core.dll` and Wine's `wintypes.dll`, `windows.storage.dll` (from GE-Proton) | LGPL 2.1 or later |

A patched Wine build combines Wine (LGPL 2.1 or later) with the patches (LGPL 3 or later), so the build as a whole is under the LGPL 3 or later, which Wine's "or later" allows. Releases from before this change stay under the LGPL 2.1 or later they were published with.

This is not legal advice. The LGPL and GPL require that anyone who gets the binaries can get the matching source; the release's `SOURCE.txt` and bundled `source/` folder do that.

## Repository layout

```
patches/wine/   patches against the wine-11.23 tag (apply in order with git apply): 0001-0007 the UWP host and
                services (0004 replaces Wine's stub CoreApplication factory; 0007's JsonObject works with Wine's
                JsonValue and JsonArray), 0008 CurrentApp, 0009 DisplayRequest, 0010 GameSaveProvider,
                0011 class registration (CoreWindow and DisplayInformation come from twinapi.appcore, not Wine's
                stubs), 0012 no hard-coded Store ID, 0013-0016 Windows.UI.Xaml milestone 1 (widl fix,
                generated IDL, ProcessUntilQuit, the XAML code), 0017-0018 milestone 2 (IDL, layout, panels,
                Button), 0019-0022 milestone 3 (widl registration fix, IDL, launch args, markup loading),
                0023 milestone 4 part 1 (styles, theme and merged dictionaries), 0024-0025 part 2 (control
                templates, visual states), 0026-0027 part 3 (ToggleButton, CheckBox, RadioButton, live
                TemplateBinding), 0028-0029 part 4 (XAML text, XamlReader, generic.xaml),
                0030-0031 part 5 (shapes, corners, theme changes, loose XAML), 0032-0033 part 6
                (ToggleSwitch, Slider, ProgressBar, ItemsControl, DataTemplate, {Binding}, animation timing),
                0034-0035 Direct2D rendering (transforms, clips, gradients), 0036-0039 Gears of War 4
                (CoreApplication error and view interfaces, package root lookup, LoadPackagedLibrary,
                MouseDevice, MessageDialog, Xbox Live device address, msxml6 HTTP class registration,
                pointer devices and cursor; COM ContextCallback is Wine's own since 11.x), 0040 the app's icon
                on its window, 0041-0042 Forza Motorsport 7 and automatic dialog answers, 0043-0044 XAML
                milestone 5 part 1 (ScrollViewer, keyboard focus, key events), 0045-0046 part 2 (TextBox,
                PasswordBox), 0047-0048 part 3 (Image, BitmapImage, ImageBrush), 0049-0050 part 4 (ListView,
                GridView, their items and panels), 0051-0052 part 5a (ContentDialog; 0051 has all of part 5's IDL),
                0053 part 5b (CommandBar, app bar buttons, icons), 0054 compiled XAML read from resources.pri
                and app pages from C++/CX TypeNames, 0055-0060 for Microsoft Minesweeper (a Unity XAML game):
                PointerVisualizationSettings, PnpObject, SystemNavigationManager, input capabilities,
                ICoreApplication2, MediaDevice selectors, the thread pool's IAsyncAction, SwapChainPanel,
                CompositionTarget, Loaded/SizeChanged, 0061 delay-load failure handling and
                SetProcessValidCallTargets (.NET Native's runtime), 0062 ExtendedExecution's
                async operation interfaces, 0063 an offline WinRT HTTP filter (requests fail as
                "name not resolved"), 0064 store objects' interfaces, 0065 StorageFolder
                CreateFolderAsync/GetFolderAsync, 0066 PlatformDiagnosticsAndUsageDataSettings, 0067
                twinapi shims answering only their own interfaces and CoreDispatcher.RunIdleAsync, 0068
                ApiInformation answers and HighContrastChanged, 0069 StorageFile and file streams,
                0070 Clipboard text, 0071 GetProxyConfigurationAsync, 0072 ApiInformation from
                twinapi.appcore (GE-Proton's wintypes fails its checks) and signed Xbox Live tokens, 0073-0078
                for Crackdown 3: CPU set queries, DisplayInformation 3 and 4, the add-on licence map,
                GameChatOverlay, CryptographicBuffer, gaming privilege checks, IMediaPlayer3 and
                MediaPlaybackSession, 0079 AcceleratorKeyActivated (Unreal Engine's game keys) and CoreWindow key
                state from any thread, 0080 the *FromApp file functions, 0081-0083 for Microsoft Sudoku
                (Unity 6): a package's own WinRT classes first (Unity games no longer load each other's),
                DispatcherQueue.GetForCurrentThread, ResourceContext, 0084 FileIO, 0085 hash algorithms, 0086
                classes from a package's namespace-named DLLs, 0087 ThreadPoolTimer lifetime (a game's main loop
                hung on a timer that never fired), 0088-0093 for Minecraft: ResolveDelayLoadsFromDll,
                DeviceInformation.CreateFromIdAsync, InputPane events, ICoreDispatcherWithTaskPriority,
                CoreTextEditContext, LocalCacheFolder and publisher cache folders, 0094-0095 for Minecraft
                1.19: PnpObject.CreateFromIdAsync, HolographicApplicationPreview, 0096-0098 for Microsoft
                Mahjong (not working yet): XAML SizeHelper, PointHelper, Canvas and more FrameworkElement members,
                SpatialAudio classes, device information, CoreTextEditContext2, 0099 game controllers: a
                controller's User and its events (Minecraft stopped when a pad was connected), 0100 ResourceManager over
                the package's resources.pri (.NET Native's resx strings; Mahjong stopped after "Play Offline"), 0101
                relative paths in StorageFolder.GetFileAsync and the like, 0102-0105 for Mahjong: AppInfo,
                DateTimeFormatter, KeyRoutedEventArgs.OriginalKey, and a title bar for apps launched windowed, 0106-0108
                for Wordament: Store and user vectors answer only their own interfaces, Xbox Live hosts don't
                resolve in apps (their placeholder token was refused with 401), WINE_UWP_OFFLINE, 0109
                CoreWindow.Activated raised again once the app has subscribed (the first click was ignored), 0110-0113
                towards Calculator: real DependencyProperty/PropertyMetadata/DependencyObject (app-registered
                properties, change callbacks, Grid and Canvas properties), App.xaml loaded for C# apps, PropertyValue
                class names (.NET unboxing), ResourceLoader, NamedPolicy, SplashScreen, LanguageFontGroup
                0114-0115 for Minecraft LAN games: the computer's own name resolves to its network addresses (RakNet
                broadcast only to 127.0.1.255), and the offline Xbox user ID differs between computers, 0116
                ConnectionCost (Minecraft disabled multiplayer while it failed), 0117 publisher storage for the
                Microsoft casual games: GetPublisherCacheFolder subfolders ("mcg\analytics"), CreateFolderAsync and
                CreateFileAsync make missing parent folders, GetFoldersAsync/GetFilesAsync/GetItemsAsync, and
                IStorageItemProperties (launch data such as mcg\user_data\Guest\launch_data was never written), 0118
                IStorageFolder2.TryGetItemAsync (their ad-consent files), GetItemAsync and deleting a folder
                0143-0156 for Despicable Me: Minion Rush (32-bit, Windows 8.1): compiled XAML version 1 (XBF 1.0),
                ConnectionProfile.NetworkAdapter, ThreadPoolTimer's TimerDestroyedHandler (the C++ runtime's PPL
                timers froze waiting for it), managed WinRT components built from the package's .winmd files
                (replacing the Asphalt 7-only stand-ins) with PasswordVault and offline Facebook/MSN stand-ins,
                symmetric encryption (AES and others) in Windows.Security.Cryptography.Core, and the package
                publisher id made as Windows makes it (saves from a Windows install need no renaming), and manifest
                ms-resource: names (the window title) read from resources.pri, FileStreamInformation,
                the Windows 8.1 OnlineIdAuthenticator (an offline Xbox sign-in), and closing the window ending the process
                as Windows does (the game aborted in its own shutdown), and CoreApplication.Suspending with
                deferrals, raised when the window is closed (games save there), and the Accelerometer, Gyrometer,
                Inclinometer and orientation sensors from a Switch Pro, DualSense or DualShock 4 motion sensor, DataTransferManager.GetForCurrentView (Jetpack Joyride quit without it), 0161 WebView (offline), 0162 kept XAML properties, 0163 real StreamSocket, StreamSocketListener and DatagramSocket, 0164 connection profile name and Package.InstalledLocation, 0165 ApplicationData clear and DataChanged, 0166 CurrentAppSimulator, 0167 the title bar drags the window anywhere, 0168 PreferredLaunchViewSize, 0169 AudioGraph (silent) and StorageFolder.GetFolderFromPathAsync, 0178 SocketError.GetStatus and StreamSocket.Information, 0179 DataReader and the rest of DataWriter (Asphalt 7's server exchange), 0180-0184 the borderless window moved and resized by the window manager, its title bar following it and staying away while it is dragged, 0185 the Concurrency Runtime pieces of msvcr110 that C++ `task<>` needs (Hydro Thunder Hurricane), 0186 LampArrayEffectPlaylist (Solitaire's end-of-game screen), 0187 AudioGraph EncodingProperties (Minecraft 1.21 crashed at start without them), 0188 the gamertag from the account's full name, 0189 WinHTTP WebSockets (refused upgrades, pings with a payload, locked sends), 0190 the AES-GCM encryption size query, 0191 smooth (linear, cubic, Fant) bitmap scaling, 0192 file and folder pickers, AccessCache and KnownFolders, 0193 MessageWebSocket, 0194 StorageFile.GetFileFromPathAsync and GetFileFromApplicationUriAsync (ms-appx: and ms-appdata: links), 0195 EndpointPair, 0196 BackgroundTaskRegistration and BackgroundExecutionManager (no background tasks, access denied), PowerManager and StandardDataFormats, 0197 NetworkInformation.GetConnectionProfiles, 0198 CeipIsOptedIn and CheckTokenMembershipEx, 0199 the IDL of MediaSource's statics, MediaPlaybackItem, MediaPlaybackList, MediaPlaybackSession, track lists and MediaPlayer's video interfaces, 0200 MediaPlayer playback: sources opened with Media Foundation source readers, audio through WASAPI with the audio clock as the position, video frames for frame server mode and XAML, playback rate, playback lists with shuffle, track lists, 0201 XAML MediaPlayerElement, MediaPlayerPresenter and MediaElement with transport controls, 0202 the IDL of IVisual2 and ICompositorDesktopInterop, 0203 Windows.UI.Composition: Compositor, visuals, colour and surface brushes, targets drawn over the window, 0204 CreateDirect3D11DeviceFromDXGIDevice and CreateDirect3D11SurfaceFromDXGISurface, 0205 XAML navigation transitions, WriteableBitmap, BitmapImage.SetSource from a stream, FrameworkElement statics and FlyoutBase as a base class, 0206 ScheduledToastNotification, 0207 CharacterGroupings, 0208 CoreWindow.GetForCurrentThread only on the window's thread (Media Player's tasks), 0209 UIViewSettings.UserInteractionMode, 0210 Language.IsWellFormed and input language, DecimalFormatter, CalendarIdentifiers and ClockIdentifiers, 0211 XAML Binding, PropertyPath, RelativeSource and BindingOperations in code, state triggers (AdaptiveTrigger, StateTrigger and StateTriggerBase-derived) and ButtonBase's statics, 0212 CoreWindow and AcceleratorKeyActivated input handlers removed by their token, with no limit on how many (keys to skip games' intro videos were never seen), 0213 UWP apps started straight from their package folder by a launcher (Lutris, Heroic): framework packages found in the shared store and searched after the app's folder, a helper fetching missing ones, the apps' defaults, the runner's own DXVK and vkd3d winning over a launcher's, classes and proxy/stubs registered from the manifests, Sony and Nintendo controllers through SDL by default, 0214 the title bar comes down when the pointer is in the top 8 pixels of the app, not only on its edge, 0215 a prefix made by Proton (links to its read-only DLLs) gets this Wine's class registrations when updated, 0216 WINE_MESSAGEDIALOG_AUTO takes several labels tried in turn, 0281 web views on Wine Gecko: uwpweb.dll (pages from the web and the app, scripts both ways, chrome.webview, telemetry refused), XAML WebView on it, FEATURE_BROWSER_EMULATION in mshtml, INET_E_USE_DEFAULT_PROTOCOLHANDLER in urlmon, the casual games' own Unity ad SDK, 0282 WebView2's WinRT classes on it (uwpwebview2.dll, with WINE_UWP_WEBVIEW2=wine), 0283 WinUI 2's WebView2 control on them, web views on a thread of their own, 0284 weak references to BitmapImage and the CoreDispatcher (Solitaire's TriPeaks end screen crashed), 0285 current JavaScript in web views: scripts made into ES5 by Babel in QuickJS (uwpweb's Unix side), polyfills in every page, 0286 the casual games' ad page talks to the game (script files converted, window.crypto, newer WebView2 event arguments, web views closed safely, Function.prototype.apply with no arguments), 0287 ads render (script load events after src is set, downloads off the browser thread, no waiting on a closing app), 0288 script downloads time out instead of freezing the web view, 0289 every frame and script-written document in a web view gets the polyfills and converted scripts, document.currentScript, Proxy, a 32 MB browser thread stack, 0290 XAML text measurements cached (Jigsaw's hub in about 11 seconds instead of 30)
patches/dxvk/   patches against DXVK v3.2: CoreWindow and composition swap chains (shown in
                the core window for XAML apps, windowless otherwise)
docker/         build containers
apps/           optional per-app settings
scripts/        fetch-release.sh, build-wine.sh, build-dxvk.sh, make-runner.sh (the Lutris/Heroic runner),
                setup-prefix.sh, run-app.sh, list-apps.sh,
                remove-app.sh, package-release.sh, uwptool.py, winmd2idl.py (WinRT IDL from Windows metadata),
                xbf.py (dump compiled XAML, or compile test XAML), winrt-coverage.py (how many WinRT methods are implemented)
tests/xaml/     the XAML test clients (build.sh, run.sh): xamlhello (milestone 1), xamllayout (milestone 2),
                xamlmarkup + markup/ (milestones 3 and 4)
tests/sockets/  StreamSocket and DatagramSocket over loopback (build.sh, run.sh)
tests/uwp/      pickers, access lists, known folders, StorageFile by path and link, EndpointPair, background
                tasks, PowerManager, data formats, connection profiles, MessageWebSocket (against a local server),
                scaling, AES-GCM, MediaPlayer playing one of Minecraft's Ogg records (or WINE_UWP_TEST_OGG) and
                one of its WebM menu videos (or WINE_UWP_TEST_VIDEO) into a Direct3D 11 texture, XAML elements and
                a composition SpriteVisual over a window, DataPackage and the clipboard, UIElement event plumbing, theme transitions,
                ProgressRing and TransformGroup ("run.sh events" runs only these)
                (build.sh, run.sh; "run.sh dialogs" also opens each picker for a moment)
tests/uwpweb/   the web view engine: string, ms-appx-web:, virtual host and live pages, scripts both ways,
                chrome.webview, telemetry refused, page capture, current JavaScript made into ES5
                (build.sh, run.sh; UWPWEB_PAGE=page.html runs one page and prints its messages and errors; UWPWEB_SHOW=728x90 shows it at that size at the end and saves a picture of it to build/tests/uwpweb/capture.png)
tests/apps/     app-state.sh: save an app's data under a name and restore it, to start a test at a known point
                (a game's end screen that crashed)
tests/coreinput/ CoreWindow key, character and accelerator handlers added and removed as games do (build.sh, run.sh)
tests/scripts/  run.sh: version slots, list-apps.sh and remove-app.sh in a throwaway prefix
```
