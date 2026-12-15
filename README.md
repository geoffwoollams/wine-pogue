<p align="center"><img src=".github/wine-pogue.svg" width="128" alt=""></p>

<h1 align="center">wine-pogue</h1>

<p align="center"><b>Your games, forever.</b><br>The games and apps you own run from their own files on your own PC. No Store, licence server or Microsoft account has to say yes first, so they start offline and will still start when those servers are switched off for good. Only what a game fetches from its own developer's servers can still go away.</p>

<p align="center">Run Windows software from every era on Linux with a patched Wine 12: <b>DOS and Windows 3.x games</b> (see <a href="#windows-3x-and-dos-games">Windows 3.x and DOS games</a>), Windows 95 and 98 programs, <b>Microsoft Store, UWP and Windows 8 apps</b>, and <b>Windows Phone apps</b>, ARM-only ones included. Windows Phone 7/8 (Silverlight and XNA), WinUI 3 and GDK games are in progress.</p>

<p align="center"><img src=".github/wine-pogue-vs-wine.svg" width="800" alt="wine-pogue vs Wine 12, feature by feature. DOS games: Wine partly, wine-pogue yes, extended; Windows 3.x programs: Wine yes, wine-pogue yes, extended; Windows 8 apps: Wine no, wine-pogue yes; UWP apps: Wine no, wine-pogue yes; WinRT APIs: Wine partly, wine-pogue yes; Store licences, no server: Wine no, wine-pogue yes; Xbox Live, offline: Wine no, wine-pogue yes; ARM apps on x86 PCs: Wine no, wine-pogue yes; Windows Phone 8.0: Wine no, wine-pogue yes; Phone 8.1 / 10 Mobile: Wine no, wine-pogue yes; Silverlight (phone): Wine no, wine-pogue in progress; XNA (phone): Wine no, wine-pogue in progress; WinUI 2: Wine no, wine-pogue in progress; WinUI 3: Wine no, wine-pogue in progress; GDK games: Wine no, wine-pogue in progress"></p>

## Quick start: Pogue (recommended)

**[Pogue](https://github.com/geoffwoollams/pogue)** is wine-pogue's own launcher, and the easiest way to play. It is one file: download `pogue-x86_64` from its [releases](https://github.com/geoffwoollams/pogue/releases) and run it.

```bash
chmod +x pogue-x86_64 && ./pogue-x86_64
```

It offers to add itself to your applications menu under Games, then downloads wine-pogue's runner and keeps it up to date. From there:

- **Install apps** from `.appx`/`.msix` packages, bundles, unpacked folders or install discs (ISOs), or add the ones already on this PC. It imports their framework packages and downloads the public ones they need.
- **Play** from a library with each game's artwork and play time.
- Use the files and links an app registers for (file associations, and protocols such as `minecraft://`).
- Manage **add-ons and DLC**, and keep **several versions** of a game side by side, each with its own saves.
- Set **per-game options** (the runner, window or full screen, the options below), and see each game's **logs**.
- Make **menu launchers and Steam shortcuts**, set your **Xbox Live player** (gamertag, gamer picture, parental controls), and **export a game** as a standalone folder.

## What wine-pogue adds to Wine

UWP apps don't create a normal Win32 window. They ask Windows for a `CoreApplication`, get a `CoreWindow`, and read their identity, storage, licence and sign-in from WinRT classes that Wine 12.0 mostly lacks. This project adds the missing pieces, without touching the app's files:

- a `CoreApplication`/`CoreWindow` host (window with the app's own icon, fullscreen, lifecycle, keyboard, and mouse input including pointer events, raw mouse motion for mouse look and a hideable cursor)
- package identity read from the app's `AppxManifest.xml`
- `ApplicationData` (local files and settings), `GameSaveProvider` (Xbox connected storage kept on disk), `DisplayRequest`
- an Xbox sign-in for your Linux user and a fake Xbox Live that answers games' requests in the process as for a signed-in, online player with an adult account's privileges, real-time activity included (nothing is sent to Microsoft), including the Windows 8 Xbox LIVE SDK that older games carry in their package (`Microsoft.Xbox.dll`: signed in at once, profile, friends, achievements, leaderboards and multiplayer sessions answered locally); an offline Store licence for the app itself and its free add-ons (`StoreContext`, the older `CurrentApp` and `CurrentAppSimulator`); a local Xbox Live device address lets games create their sessions
- GDK games (built with Microsoft's Game Development Kit, such as Minecraft for Windows since 1.21.120): the game runtime they reach everything through (`xgameruntime.dll`: task queues, the signed-in Xbox user, the game's licence and package, saves, networking and more) answered in the process like the fake Xbox Live, and GameInput (its 0.x, 1.x and 2.x interfaces) for their keyboard, mouse, controllers and controller motion. Add the folder of a GDK game installed on Windows (the one with its `MicrosoftGame.config`); the store's `.msixvc` packages are encrypted for the buyer's account and can't be used
- `MessageDialog` (shown as a small window of its own) and other everyday WinRT classes games ask for, including real network sockets and WebSockets (`Windows.Networking.Sockets`) for LAN, direct-connect and online play
- audio and video decoding built in, with FFmpeg (Media Foundation, DirectShow and Windows Media decoders: H.264, HEVC, AV1, VP9, WMV, WMA, AAC, MP3, Ogg, WebM and more), so nothing else needs installing for game music and video
- `MediaPlayer` that really plays sound and video: `MediaSource` (from a link, a file or a stream), `MediaPlaybackItem` (with its audio and video track lists), `MediaPlaybackList` (with shuffle) and `MediaPlaybackSession`, with sound through the default audio device, position, seeking, pause, volume, playback rate, looping and the `MediaOpened`, `MediaEnded` and `MediaFailed` events; video frames go to the app's own Direct3D 11 texture in frame server mode (`VideoFrameAvailable`, `CopyFrameToVideoSurface`), to XAML's `MediaPlayerElement` and `MediaElement`, whose transport controls work with mouse, touch, keyboard and controller, and to `MediaPlayer.GetSurface` drawn by a composition visual
- A small `Windows.UI.Composition`: `Compositor`, `ContainerVisual` and `SpriteVisual` trees with colour and surface brushes (a `MediaPlayer`'s surface, stretched and aligned), shown over the app's window through `CreateTargetForCurrentView` or `ICompositorDesktopInterop`, above a game's swap chain; key frame animations move visuals over time (and XAML elements through their visuals' opacity, scale and translation), and property sets, easing functions and batches complete as apps expect
- web views (XAML `WebView`, and WebView2 with `WINE_UWP_WEBVIEW2=wine`) drawn by Wine Gecko, with scripts written for current browsers converted as they load, so the casual games' ad pages run
- toasts shown as desktop notifications, with their click and dismiss events
- the player's location for apps that ask where you are (`Geolocator`: Weather, maps, local news), as Pogue finds it or you choose it in Pogue (`WINE_UWP_LOCATION`); without it, location is off as on Windows
- live tiles and badges kept: what an app sends its Start tiles (`TileUpdateManager`, secondary tiles, the notification queue, scheduled and expiring updates, periodic update addresses) and its badges (`BadgeUpdateManager`) is saved in `%LOCALAPPDATA%\Packages\<family>\Settings\tiles.xml` (its format is described at the top of `dlls/wpnapps/tile_notification.c`) and read again when it starts, so apps see their tiles as they left them; Pogue draws them on the library's cards and fetches the periodic updates while it is open. There is no push channel (WNS), which only Microsoft's servers provide
- the camera window apps open to take a photo (`CameraCaptureUI`): a live picture from your webcam, taken with a click, tap, Space, Enter or a controller's A
- file and folder pickers (Wine's own file dialogs, which a game controller can drive too), the lists in which apps remember the files you picked (`AccessCache`), and `KnownFolders` (your Pictures, Music, Videos and Documents folders)
- the app's splash screen (its manifest's image and colour, the title bar in that colour too) while it loads, as Windows shows it
- our own title bar, drawn like Windows 11's, in its light or dark theme or in the colours the app sets (`ApplicationView.TitleBar`): above the app in a window (or just its caption buttons over an app that draws its own title bar, as Calculator does, with the app's title bar dragging the window), and sliding down from the top of the screen in full screen (minimise, full screen/restore, close, drag to move, drag down to leave full screen), window titles from `ms-resource:` names, the launch size an app asks for, and games' own full screen buttons
- a partial `Windows.UI.Xaml`, so simple XAML apps start and draw; see [XAML apps](#xaml-apps)
- 32-bit (x86) apps, such as Windows 8.1 games: they run in WoW64 with a 32-bit DXVK, and the managed WinRT components they ship (which Windows hosts with its own CLRHost.dll) are built from their `.winmd` files; see [32-bit apps](#32-bit-x86-apps)
- .NET apps never compiled to native code (C# and VB apps for Windows 8.x and Windows Phone 8.1, and UWP apps built without .NET Native), which run on Microsoft's .NET Core 3.1 runtime with its WinRT interop, downloaded into the prefix when such an app is set up; see [.NET (IL) apps](#net-il-apps)
- Windows 10 Mobile and Windows Phone 8.1 apps (x86, x64 and neutral packages; ARM ones whose code is all .NET IL run on CoreCLR, and those with native 32-bit ARM code run through an ARM JIT, dynarmic) in a phone mode: a portrait phone-sized window whose title bar is the phone's status bar, the Mobile device family, and the phone's back and camera buttons on keys and controllers; see [Windows 10 Mobile apps](#windows-10-mobile-apps)
- motion sensors from a game controller: a Nintendo Switch Pro Controller or Joy-Con (USB or Bluetooth), a Sony DualSense or DualShock 4 (USB or Bluetooth; the Sony ones are written from the reports' documented layout and not yet tested on hardware) back `Windows.Devices.Sensors` (`Accelerometer`, `Gyrometer`, `Inclinometer`, `OrientationSensor`, `SimpleOrientationSensor`), so games that steer by tilt (Asphalt 7) can be played by tilting the controller; without one a PC has no sensors, as before. `WINE_UWP_IMU_AXES="x,y,z"` (in an app's `.env` file) chooses which controller axis is which of the game's (`"-y,x,z"`: a minus flips one); `WINE_UWP_IMU_FAKE=1` is a synthetic sensor for testing
- a DXVK `dxgi.dll` with `CreateSwapChainForCoreWindow`, so D3D12 apps (through vkd3d-proton) and D3D11 apps (through DXVK's `d3d11.dll`) can draw into the CoreWindow

<p align="center"><img src=".github/winrt-methods.svg" width="800" alt="21,502 of 33,757 Windows Runtime methods implemented (63.7%), each counted once. UI frameworks: UWP XAML 91%, WinUI 2 91% (of the Windows APIs it calls), WinUI 3 partially implemented, Windows Phone 8.x 98%. By feature: app model, windows and storage 66%, Xbox Live and gaming 72%, input, controllers and sensors 56%, media 60%, networking and web 53%, security and accounts 70%, composition 63%, graphics, display and printing 38%, devices 36%, apps and services 44%, AI and machine learning 4%. Also built in: DOS games (DOSBox-X), Windows 3.x and VB runtimes, Direct3D 9 to 12, .NET apps (CoreCLR), audio and video (FFmpeg), video recording (H.264), controllers, gyro and touch."></p>

## Tested apps

<!-- Each tested app goes in the section for its package type (from its manifest): UWP for Windows 10 and 11 (TargetDeviceFamily Windows.Universal or Windows.Desktop), Windows 8 and 8.1 (OSMinVersion 6.2 or 6.3), WinUI 3 (Windows App SDK), GDK games (a MicrosoftGame.config), Windows Phone 8.1 and Windows 10 Mobile (Windows.Mobile), Windows Phone 7 and 8.0 (.xap), Windows 3.x and DOS. -->

### UWP apps (Windows 10 and 11)

| | App | Status |
|---|---|---|
| ✅ | Minecraft for Windows (`Microsoft.MinecraftUWP`) | Playable including LAN play.<br><br>✅ 1.21.114<br>✅ 1.19.83<br>✅ 1.16.221.1<br>✅ 1.14.60.5<br>✅ 1.0.0.16<br>✅ 0.14.0.1 |
| ✅ | Halo Wars 2 (`Microsoft.HoganThreshold`) | Playable. See [the example](#example-halo-wars-2). |
| ✅ | Gears of War 4 (`Microsoft.SpartaUWP`) | Playable. See [the example](#example-gears-of-war-4). |
| ✅ | Crackdown 3 (`Microsoft.48248D2C77101`) | Playable. |
| ✅ | Forza Horizon 3 (`Microsoft.OpusPG`) | Playable. Its own online services are gone, so after Continue it loads for about three minutes while it retries them. |
| ✅ | Forza Motorsport 7 (`Microsoft.ApolloBaseGame`) | Playable. |
| ✅ | Microsoft Solitaire Collection (`Microsoft.MicrosoftSolitaireCollection`) | Playable. |
| ✅ | Microsoft Minesweeper (`Microsoft.MicrosoftMinesweeper`) | Playable. |
| ✅ | Microsoft Sudoku (`Microsoft.MicrosoftSudoku`) | Playable. |
| ✅ | Microsoft Mahjong (`Microsoft.MicrosoftMahjong`) | Playable. |
| ✅ | Microsoft Ultimate Word Games / Wordament (`Microsoft.Studios.Wordament`) | Playable. |
| ⚠️ | LEGO Ninjago: Skybound (`TheLEGOGroup.LEGONinjagoSkybound`) | .NET Native (Framework 1.2) and Unity. Goes through its title screen and save select to the map and plays the first level with the mouse; not tested further. |
| ❌ | FIFA Mobile Soccer (FIFA 17 Mobile, `ElectronicArtsMobile.FIFA17Mobile`) | 32-bit. Starts to its EA Sports screen and contacts EA's servers, which no longer accept the game (its online service has been shut down), so it stops at "Maintenance underway". Not playable: the game can't be played without its servers. |
| ⚠️ | Windows Calculator (`Microsoft.WindowsCalculator`) | Works, with Standard, Scientific, date calculation, currency converter, memory and history. Not yet stable. |
| ⚠️ | Paint 3D (`Microsoft.MSPaint`) | Draws with its brushes, places 2D and 3D shapes and stickers, lists its textures and effect filters, and opens and saves images. The text tool places its box in the wrong spot. Not yet stable. |
| ❌ | Microsoft Jigsaw (`Microsoft.MicrosoftJigsaw`) | Starts to its main page; Classic Jigsaw lists its puzzle packs, opens a pack, shows a puzzle's difficulty choice and makes custom puzzles from the camera or a photo. The game page opens to its loading screen, which doesn't finish yet. Not yet playable. |
| ⚠️ | Windows Camera (`Microsoft.WindowsCamera`) | Shows the live preview, switches between photo and video, takes photos and records video. Not yet stable. |
| ⚠️ | Media Player (`Microsoft.ZuneMusic`) | Plays a video or audio file it is opened with, with its transport controls; the seek bar and time don't follow the playback yet. Its library pages show, but aren't tested much. |
| ⚠️ | Weather (`Microsoft.BingWeather`) | Shows its navigation pane, command bar and MSN forecast page. Not yet stable. |
| ⚠️ | Microsoft News (`Microsoft.BingNews`) | Shows MSN's headlines with their pictures and sources, in Wine's WebView2 (on by default for News). msn.com's current page needs web components that Wine's HTML engine lacks, so News is given MSN's page for Internet Explorer, which has a banner suggesting Microsoft Edge at the top. A headline opens its article inside the app; articles from some sites are slow to load or don't show yet. |

### GDK games (Microsoft Game Development Kit)

| | App | Status |
|---|---|---|
| ✅ | Minecraft for Windows, GDK builds (`Microsoft.MinecraftUWP`) | Starts signed in as your offline Xbox user, creates and loads worlds, and plays with keyboard and mouse. Minecraft's own online services (Marketplace, Realms, featured servers) don't accept the offline sign-in. Add the game folder of a Windows install. Get the version you want as an `.msixvc` file with [bedrock-downloader](https://github.com/geoffwoollams/bedrock-downloader). These downloads are encrypted, so install one on Windows (in PowerShell: `Add-AppxPackage -Path <file>.msixvc`; Minecraft needs no Microsoft account for it), **disconnect the network**, and start it once: online, the Xbox app updates it to the newest version before you can copy it. Windows keeps these games encrypted on the drive and decrypts them only for the game itself, so a copy made with Explorer, from a live Linux system or with the drive opened in Linux stays encrypted and can't run (wine-pogue says so when you add one). Copy it with [`gdk-export.ps1`](https://github.com/geoffwoollams/wine-pogue/blob/main/scripts/gdk-export.ps1) instead: in PowerShell on that PC, `powershell -ExecutionPolicy Bypass -File gdk-export.ps1 -Zip` copies the game from inside its own package, where Windows decrypts it with the licence it already has (the script contacts no server), checks every program and DLL is readable, and writes `C:\GDK-Export\Microsoft.MinecraftUWP_<version>.zip` (`-List` shows the GDK games installed, `-PackageName` picks another). Only one version can be installed at a time: export it before installing the next. The folder or zip can be added to Pogue as it is, or started directly from Lutris or Heroic (`Minecraft.Windows.exe`).<br><br>✅ 1.21.124.2<br>✅ 1.26.33.1<br>✅ 1.26.70.3<br>❔ 1.21.120.4 (the first GDK build) and 1.21.132.1: not tested yet |

### Windows 8 and 8.1 apps

| | App | Status |
|---|---|---|
| ✅ | Asphalt 7: Heat (`GAMELOFTSA.Asphalt7HeatByGameloft`) | Playable. |
| ✅ | Despicable Me: Minion Rush (`GAMELOFTSA.DespicableMeMinionRush`) | Playable (32-bit). |
| ✅ | Hydro Thunder Hurricane (`Microsoft.Studios.HydroThunderHurricane`) | Playable (32-bit). |
| ✅ | Jetpack Joyride (`HalfbrickStudiosPtyLtd.JetpackJoyride`) | Playable (32-bit) |
| ⚠️ | Grand Theft Auto: San Andreas (`RockstarGames.GrandTheftAutoSanAndreas`) | 32-bit .NET app, with Microsoft's vccorlib110 from its VCLibs framework. Goes past the Social Club page (Offline) to the main menu and into the game's opening. Tested briefly, offline. The Social Club page's text overlaps. |
| ⚠️ | Sonic Dash (`SegaNetworksInc.56538047DFC80`) | 32-bit .NET app (Unity). Goes through its age question and menu into a run with the keyboard. Tested briefly; the age question came back at the next start. |
| ✅ | Project Spark (`Microsoft.Dakota`) | Playable. |
| ✅ | Toca Kitchen (`TocaBocaAB.TocaKitchen`, ARM) | A Unity game in C# with native ARM libraries: it runs as an ARM app, its C# on the ARM .NET Core runtime, all through the ARM JIT. Plays: intro video, title screen, choosing a guest and cooking in the kitchen, by mouse or touch. About one start in five fails while .NET starts; start it again. |
| ⚠️ | Fruit Ninja (`HalfbrickStudiosPtyLtd.FruitNinja`, Windows 8, ARM) | Native ARM code through the ARM JIT, with Microsoft's ARM VCLibs 110 (downloaded in the first setup) and its C++/CX runtime loaded native. Reaches its main menu signed in to Xbox LIVE, and a round plays with the mouse (slicing fruit scores). Tested briefly, offline; touch, sound and the other modes are not tested yet. |

### WinUI 3 apps (Windows App SDK)

| | App | Status |
|---|---|---|
| ⚠️ | Notepad (`Microsoft.WindowsNotepad`) | Starts, draws its window and document and takes typing; the mouse doesn't reach its menus and buttons yet. See [XAML apps](#xaml-apps). |
| ❌ | Paint (`Microsoft.Paint`) | Starts and draws its toolbar, but not its icons or canvas, and can't be clicked yet. See [XAML apps](#xaml-apps). |

### Windows Phone 8.1 and Windows 10 Mobile apps

| | App | Status |
|---|---|---|
| ⚠️ | Candy Crush Saga (`king.com.CandyCrushSaga`, Windows Phone 8.1, ARM) | Native ARM code (OpenGL ES through ANGLE) run by the ARM JIT: reaches its title screen in about 20 seconds, then the saga map and level 1 play with the mouse (about 57 frames a second on the title screen and in level 1); offline, Facebook Connect says there is no connection. |
| ⚠️ | Riptide GP2 (`VectorUnit.RiptideGP2`, Windows Phone 8.1, ARM) | Native ARM code (Direct3D 11, FMOD sound) run by the ARM JIT: the title screen, menus and a career race work with the mouse, and races run smoothly, at about 45 to 60 frames a second. Tilt steering comes from a controller's motion sensor (tested with a DualSense), else its left stick or the arrow keys. |

See [Windows 10 Mobile apps](#windows-10-mobile-apps).

### Windows Phone 7 and 8.0 apps (`.xap`)

A `.xap` (or its unpacked folder) installs like any package in Pogue, or starts from its unpacked folder with a runner: wine-pogue writes it an `AppxManifest.xml` from its `WMAppManifest.xml`. Native Windows Phone 8.0 games (written in C++, run by the ARM JIT) depend on `Microsoft.VCLibs.110.00` for Visual C++ 2012's runtime (on the phone it came with the system; a game installed by an older wine-pogue gets the dependency at its next start). Silverlight and XNA apps (C#) run on wine-pogue's own Windows Phone runtime (`share/wine/phone`, on the .NET Core runtime), whose host program is put in the app's folder at install; one with native ARM libraries (a Unity game, for example) runs as an ARM app through the ARM JIT. About one start in five of an ARM one fails while .NET starts up; start it again.

| Status | App | Notes |
|---|---|---|
| ✅ | Angry Birds (Windows Phone 8.0, native ARM) | Plays: shown in landscape the right way up, signed in to the fake Xbox Live; menus, levels and the slingshot work with the mouse (tested: the first episode's first level). |
| ⚠️ | Angry Birds Space (Windows Phone 8.0, native ARM) | Starts the right way up in landscape; menus and the level choice work with the mouse, and a level zooms out and in with the mouse wheel (pinching); shooting not tested yet. |
| ✅ | Angry Birds Seasons (Windows Phone 8.0, native ARM) | Plays: shown in landscape the right way up; menus, the seasons, episodes and levels work with the mouse (tested: the Moon Festival episode's first level, offline). |
| ⚠️ | Angry Birds Star Wars II (Windows Phone 8.0, native ARM) | Starts the right way up in landscape; menus, the episode map and the first level's comic and level work with the mouse (tested offline: it asks to go online for free characters); shooting not tested yet. Its Telepods scanner uses the computer's camera (it opens and gets the webcam's picture; not tried with a real Telepods toy). |
| ❌ | Angry Birds Go! (Windows Phone 8.0, native ARM) | Starts the right way up in landscape and signs in to Rovio's account server, then stays at "Installing Update" (offline it stops at "Download Failed"). The game's own servers, run by its developer Exient, are gone, so it may never get further. |
| ⚠️ | Halo: Spartan Strike (Windows Phone 8.0, native ARM) | Plays with a touch screen: menus, briefing and missions, signed in to the fake Xbox Live, and it keeps its save. Its on-screen sticks need two fingers, so a mouse alone can open the menus but not play (tested with simulated touches, not a real touch screen yet); its Halo Waypoint online services are not answered. |
| ⚠️ | Cut the Rope, Cut the Rope: Experiments (Windows Phone 7 Silverlight) | Reach their menus; levels not tested yet. |
| ✅ | Temple Run (Windows Phone 8.0 Silverlight, ARM) | Plays: tap Play, then swipe with the mouse to steer (tested offline: runs scoring over 1000). |
| ✅ | Subway Surfers (Windows Phone 8.0 Silverlight, Unity, ARM) | Plays: after loading it waits for a tap, then a run starts (tested offline). |
| ⚠️ | Bad Piggies, Hitman GO, Mini Motor Racing (Windows Phone 8.0 Silverlight, ARM) | Reach their menus in landscape the right way up; Mini Motor Racing's menus and Quick Race work with the mouse. Their levels and races were not tested yet. |
| ❌ | AC Pirates (Windows Phone 8.0 Silverlight, ARM) | Starts, but the screen stays black: its intro video shows empty pictures. |
| ⚠️ | Asphalt 5, Assassin's Creed, Descent, Earthworm Jim, MONOPOLY, PAC-MAN, Plants vs. Zombies (Windows Phone 7 XNA) | Reach their menus; playing them was not tested yet. |
| ❌ | Angry Birds Rio (Windows Phone 7 XNA) | Not supported: it needs old Windows CE ARM code that doesn't run here. |

### Windows 3.x and DOS games

See [Windows 3.x and DOS games](#windows-3x-and-dos-games).

Other native C++ UWP apps may work; many will need WinRT classes this project doesn't have yet. XAML apps (built with `Windows.UI.Xaml` pages and markup) have partial support: simple ones start and work, real Store apps will often still stop or look wrong; see [XAML apps](#xaml-apps). Reports and patches are welcome.

## Lutris, Heroic and other launchers

wine-pogue is also a Wine runner: add it to Lutris or Heroic like any other Wine version, and run a UWP game the way you run any Windows game. Each [release](https://github.com/geoffwoollams/wine-pogue/releases) has **`wine-pogue-runner-x86_64.tar.xz`**, the patched Wine with DXVK and vkd3d-proton built in. Nothing else needs setting up: Wine reads the app's `AppxManifest.xml` itself as it starts.

| Runner | For |
| --- | --- |
| **`wine-pogue-runner-x86_64.tar.xz`** (recommended) | 64-bit and 32-bit apps. Web views (WebView, WebView2, some games' ads) stay empty. |
| `wine-pogue-runner-gecko-x86_64.tar.xz` | The same with Wine Gecko, for apps that show web pages (about 80 MB more to download). Its folder ends in `-gecko`. |
| `wine-pogue-runner-64only-x86_64.tar.xz` | 64-bit apps only, without web views: the smallest. Its folder ends in `-64only`. |

Wine doesn't offer to download Gecko or Mono when they're missing; `WINE_UWP_ADDON_DOWNLOAD=1` brings the dialog back.

```bash
wget https://github.com/geoffwoollams/wine-pogue/releases/latest/download/wine-pogue-runner-x86_64.tar.xz
mkdir -p ~/.local/share/lutris/runners/wine
tar -xJf wine-pogue-runner-x86_64.tar.xz -C ~/.local/share/lutris/runners/wine      # Lutris
mkdir -p ~/.config/heroic/tools/wine
tar -xJf wine-pogue-runner-x86_64.tar.xz -C ~/.config/heroic/tools/wine             # Heroic
```

The archive holds one folder, `wine-<version>` (for example `wine-12.0-rc2-pogue16`), which is the name Lutris and Heroic list it under; restart the launcher so it lists the new version. Step by step:

**Lutris**

```bash
mkdir -p ~/.local/share/lutris/runners/wine
curl -L https://github.com/geoffwoollams/wine-pogue/releases/latest/download/wine-pogue-runner-x86_64.tar.xz | tar -xJ -C ~/.local/share/lutris/runners/wine
```

The Flatpak version of Lutris keeps its runners in `~/.var/app/net.lutris.Lutris/data/lutris/runners/wine` instead. Then add the game:

1. **+** → **Add locally installed game**, and pick **Wine** as the runner.
2. **Game options**: the executable is the one in the app's unpacked package folder (the folder with `AppxManifest.xml`), the file its manifest names, for example `GearGame/Binaries/UWP64/GearGame.exe` for Gears of War 4. Set a **Wine prefix** folder of the game's own (otherwise Lutris shares `~/.wine`); the game's saves go there.
3. **Runner options**: **Wine version** `wine-<version>`. Leave DXVK, VKD3D and D3D Extras as they are: for UWP apps this Wine uses its own (a launcher's DXVK can't draw into a UWP window).

**Heroic**

```bash
mkdir -p ~/.config/heroic/tools/wine
curl -L https://github.com/geoffwoollams/wine-pogue/releases/latest/download/wine-pogue-runner-x86_64.tar.xz | tar -xJ -C ~/.config/heroic/tools/wine
```

The Flatpak version of Heroic uses `~/.var/app/com.heroicgameslauncher.hgl/config/heroic/tools/wine` instead. Then **Add Game** (the **+** in the library), choose **Windows** and the executable as above, and in the game's settings pick `wine-<version>` as its **Wine version**.

**Anything else** (Bottles' custom runners, a shell):

```bash
WINEPREFIX=~/Games/prefixes/my-game ~/path/to/wine-<version>/bin/wine /path/to/Game/Game.exe
```

**Updating**: extract the new release beside the old one (each has its own version in its folder name), pick it in the game's settings, then delete the old folder.

Notes:

- Apps must be unpacked folders. A packed `.appx`/`.msix` (or bundle) is a zip file: unpack it with Pogue, or with the runner's own helper, which picks the right package out of a bundle, keeps the real file names and prints the folder to use:

  ```bash
  python3 ~/path/to/wine-<version>/share/wine/uwp/uwptool.py extract-package Game.msixbundle ~/Games/UWP
  ```

  Encrypted Store downloads (`.eappx`, `.emsix`) can't be used, and you need to own the app: it is treated as licensed because Wine has no Store client to ask.
- The [requirements](#requirements) are the same as for Pogue: Vulkan and `python3`.
- **Framework packages** an app depends on (`Microsoft.VCLibs`, .NET Native, WinUI) are not in the archive. Wine looks for them in `~/.local/share/wine-pogue/frameworks` (shared with Pogue, so frameworks imported there once are ready) and the prefix's `C:\Program Files\WindowsApps`. The first time one is missing, Wine takes it from the game's `redist` folder or downloads Microsoft's public copy into that folder (with `python3`); the launcher's log says so. `mrt100.dll`, the system part of .NET Native that Windows keeps in `System32`, is built into wine-pogue's Wine.
- The first time an app starts (and after it is updated), Wine also links any file names a plain `unzip` left percent-encoded (`edit%400.5x.png`) under their real names, and checks the app's executables and DLLs against the package's own list (`AppxBlockMap.xml`): ones changed or added after install are named in the launcher's log. The VC++ runtime always comes from the `Microsoft.VCLibs` framework, as with Pogue, so a replaced `vcruntime140_app.dll` in the game's folder isn't used.
- If the launcher points at the wrong executable (some packages carry more than one, such as Solitaire's small `Microsoft.MicrosoftSolitaireCollection.exe` beside `Solitaire.exe`), the log names the right one.
- Wine also registers the app's WinRT classes from its manifest and applies its settings from [`apps/`](apps) (the runner carries a copy); variables you set in the launcher's options win.
- **Add-ons (DLC):** `wine /path/to/Game.exe --list-dlc` (from a shell, or `--list-dlc` in the launcher's arguments, where the list goes to its log) prints the add-ons the Microsoft Store lists for the app instead of starting it: Store ID, in-app offer token, kind and price of each (`--json`, `--market GB` too). Free ones can be turned on with `WINE_APP_STORE_PACKAGES` in the launcher's environment variables.
- Versions kept side by side, menu shortcuts and the per-user `apps/<package>.env` files belong to Pogue.

## How to exit games

Many UWP games have no Exit or Quit in their menus: on Windows you close them with the window's own close button. They start full screen with no title bar, so to close one:

- **Move the mouse to the very top of the screen** (or of the window, for a game in a window), or swipe down from the top on a touch screen. A title bar slides down with the game's name and minimise, full screen/restore and close (**✕**) buttons. Click **✕** to close the game.
- In Pogue, a running game's **Play** button turns into **Stop** (also in the game's menu), which closes it too. A game that hasn't closed after 10 seconds is killed. From a terminal or a launcher, `pogue --stop <package name>` does the same.

The bar hides again once the mouse leaves it. You can also drag its name to move a windowed game, or drag a full screen game down to put it in a window.

## Requirements

x86-64 Linux with a Vulkan GPU and driver that vkd3d-proton supports (recent Mesa RADV/ANV or NVIDIA proprietary), `python3`, and Wine's usual runtime libraries on the host (Vulkan loader, FreeType, X11/Wayland, PulseAudio/ALSA, GnuTLS). Game music and video need nothing more: their decoders (FFmpeg) are part of wine-pogue. wine-pogue is built on Ubuntu 22.04, so it needs glibc 2.35 or newer: Ubuntu 22.04, Linux Mint 21, Debian 12, Fedora 36 or anything newer. With Linux 6.14 or newer and its `ntsync` module loaded (`sudo modprobe ntsync`; some distributions load it by themselves), Wine waits for threads and events with the kernel's NT synchronization, as Windows does, which is faster in many games; without it Wine uses its own, slower way.

**Framework packages.** Apps need the framework packages their `AppxManifest.xml` lists as dependencies: the VC++ runtime (`Microsoft.VCLibs.140.00`) for C++/CX apps, and for some apps .NET Native (`Microsoft.NET.Native.Framework.2.2` and `Microsoft.NET.Native.Runtime.2.2`) or WinUI 2 (`Microsoft.UI.Xaml.2.8`). They are Microsoft's, so releases don't include them. These are handled for you:

- **Downloaded automatically**, once, from Microsoft's own public copies, refusing any file whose SHA-256 doesn't match the known one:
  - the VC++ runtimes `Microsoft.VCLibs.140.00` 14.0.33519.0 and `.UWPDesktop` 14.0.33728.0 (x64 and x86), from the dependency bundle of Microsoft's winget release on GitHub;
  - `Microsoft.VCLibs.120.00` 12.0.21005.1 (Windows 8.1 and Windows Phone 8.1 apps, x64, x86 and ARM), from the [Win10_LTSC_VP9_Installer](https://github.com/M1k3G0/Win10_LTSC_VP9_Installer) repository, which keeps Microsoft's own signed packages (pinned to a commit), and for ARM from open-rt.party's copy ([ARM](https://files.open-rt.party/Software/Redistributables/VCLibs/)); Windows Phone 8.1 apps' `Microsoft.VCLibs.120.00.Phone` is the same runtime and uses it;
  - `Microsoft.VCLibs.110.00` 11.0.51106.1 (Windows 8 apps and Windows Phone 8.0 games, x64, x86 and ARM), from archive.org's copies of Microsoft's packages ([x64](https://archive.org/details/microsoft.-vclibs.-110.00-11.0.51106.1-x-64-8wekyb-3d-8bbwe_202305), [x86](https://archive.org/details/VCLibs)) and, for ARM, the Windows RT community open-rt.party's ([ARM](https://files.open-rt.party/Software/Redistributables/VCLibs/));
  - .NET Native 2.2 (Framework 2.2.29512.0, Runtime 2.2.28604.0), and the older 1.6, 1.7, 2.0 and 2.1 that Store apps and Windows 10 Mobile apps built from 2017 to 2018 name (and Framework 1.2 with Runtime 1.1 for Visual Studio 2015 apps, x64, x86 and ARM, from a copy of Microsoft's signed packages kept in an app's published sources on GitHub, pinned to a commit), the Microsoft Advertising (`Microsoft.Advertising.Xaml` 10.1811.1.0; its ad service has closed, and `WINE_UWP_BLOCK_ADS=1` keeps it from asking) and Store Engagement (`Microsoft.Services.Store.Engagement` 10.0.23012.0) packages many free apps name, WinUI 2.8 (8.2501.31001.0) and the Windows App Runtime 1.8 (8000.994.2142.0) and 2 (2.7.2.0) that WinUI 3 apps (Windows App SDK) are built on, from Microsoft's NuGet packages on nuget.org.

  Only the `.appx` or `.msix` is read out of each archive (about 180 MB in all, most of it the Windows App Runtime). The list is `FRAMEWORK_DOWNLOADS` in `scripts/uwptool.py`, and [`downloads.txt`](downloads.txt) (see [Downloads](#downloads)) can add sources or newer versions. Pogue downloads all of them on its first setup (`pogue --fetch-frameworks`; `python3 -I scripts/uwptool.py fetch-frameworks ~/.local/share/wine-pogue/frameworks` does the same without Pogue), so apps set up later need no download.
- **Or from Windows:** a Windows 10/11 install has them in `C:\Program Files\WindowsApps` (folders such as `Microsoft.VCLibs.140.00_14.0.33519.0_x64__8wekyb3d8bbwe`). Pogue imports them; use this for a framework not in the list, or for an app that needs a newer version. Many games carry their VC++ package in a `redist/` folder (Halo Wars 2, Gears of War 4, Forza Motorsport 7), and those are imported automatically.
- **.NET Native apps** need nothing more: `mrt100.dll`, the part of .NET Native that Windows keeps in `System32`, is built into wine-pogue's Wine.
- **Recording video** (H.264) uses your GPU's encoder when it has one, otherwise OpenH264: yours if installed (`libopenh264.so.8`), else Cisco's build (about 600 KB), downloaded from Cisco into `~/.local/share/wine-pogue/frameworks/codecs` by Pogue's first setup and `fetch-frameworks`, and checked against its SHA-256; see [Recording video](#recording-video).
- **.NET apps not compiled to native code** get Microsoft's .NET Core 3.1.32 runtime (x64 or x86, or ARM for an ARM app with native ARM libraries, such as a Unity game, which runs through the ARM JIT) and the Windows SDK's WinRT metadata (10.0.26100), downloaded from nuget.org into the same folder (with the frameworks on Pogue's first setup and by `fetch-frameworks`, otherwise when such an app is first set up), checked against their SHA-256, and installed into the app's prefix; see [.NET (IL) apps](#net-il-apps).
- **Where they go:** one copy of each, in `~/.local/share/wine-pogue/frameworks`. Each app gets the newest stored version of every framework it depends on; nothing is copied per app.

**Controllers:** games see a controller when it looks like an Xbox (XInput) gamepad. Wine's SDL backend presents every controller SDL recognises that way, including PlayStation and Switch pads, because wine-pogue turns off Wine's raw-HID handling for Sony (`054C`) and Nintendo (`057E`) devices in every prefix. To get a raw device back, set `Hidraw` to 1 under `HKLM\System\CurrentControlSet\Services\WineBus\Devices\<vendor id>`. Steam's controller handling also works, since it presents an Xbox pad. Controllers SDL doesn't recognise as gamepads reach games only as raw controllers, which most games ignore; an `SDL_GAMECONTROLLERCONFIG` mapping for the device fixes that.

The game window shows the app's icon in the taskbar, in Alt-Tab and in its title bar. This works under X11 and under Wayland through XWayland, which is how Wine runs on a Wayland desktop by default. With Wine's own Wayland driver it needs a compositor that supports the `xdg-toplevel-icon` protocol (KDE Plasma 6.1 or later, for example).

**Coming from wine-uwp:** wine-pogue was called wine-uwp until `11.23-uwp12`. Pogue moves its data from `~/.local/share/wine-uwp` to `~/.local/share/wine-pogue` the first time it runs, and leaves a link behind under the old name. The runner finds your frameworks in either folder.

## XAML apps

Wine has no `Windows.UI.Xaml`, the UI framework most non-game UWP apps are built on. This project adds a **partial** implementation: enough for Visual Studio-style XAML apps, Unity games hosted in XAML, and several Microsoft casual games. Larger Store apps may still stop or look wrong where they need something missing.

**App model.** `Application` (start-up, `OnLaunched`, `OnWindowCreated`, `LeavingBackground`, `Application.Current`, `Resources`, `RequestedTheme`) and `Window` (`Current`, `Content`, `Activate`, `Activated`, `VisibilityChanged`, `Bounds`, `Dispatcher`). Apps' own classes can derive from the framework's (`App`, pages, user controls, controls). `DispatcherTimer`, `CompositionTarget` and `SwapChainPanel` (how Unity draws inside a XAML page).

**Markup and resources.** Compiled XAML (`.xbf`) from the package's files or `resources.pri`, loose `.xaml` files, `XamlReader.Load` and `Application.LoadComponent`. `x:Name`, event handlers, localized `x:Uid` strings, `{StaticResource}` and `{ThemeResource}`, explicit and implicit styles with `BasedOn`, theme and merged dictionaries, and a built-in `generic.xaml` with Windows 10's theme colours, text styles and default control styles. `{Binding}` and `Binding` made in code (`SetBinding`, `BindingOperations`) (DataContext, Source, ElementName, `{RelativeSource Self}`, TwoWay, converters, `INotifyPropertyChanged`), `x:Bind` through its generated code, dependency properties and attached properties registered by apps, and app-defined properties reached through the app's XAML metadata.

**Layout.** `StackPanel`, `Grid` (Auto, pixel and star sizes, spans), `Canvas`, `Border`, `Viewbox`, `ScrollViewer` (mouse wheel, keys, scroll bars, `ChangeView`), margins, alignment, and minimum and maximum sizes.

**Controls.** `TextBlock`, `Button`, `ToggleButton`, `CheckBox`, `RadioButton`, `ToggleSwitch`, `Slider`, `ProgressBar`, `ProgressRing`, `ComboBox`, `HyperlinkButton`, `Popup`, `MenuFlyout`, `TextBox` and `PasswordBox` (selection, clipboard, multi-line), `Image` with `BitmapImage` (formats WIC reads), `ItemsControl`, `ListView` and `GridView` (selection modes, item templates, keyboard navigation), `ContentDialog`, `Flyout`, `CommandBar` with app bar buttons, `SymbolIcon` and `FontIcon`, and `Page`, `UserControl` and `Frame` (navigation with back and forward history).

**Templates and states.** `ControlTemplate`, `TemplateBinding`, `ContentPresenter`, `DataTemplate`, and `VisualStateManager` states for templates and user controls (`GoToState`), with setters and storyboards that run over time. Theme transitions: elements, panels' children, content and item containers fade and slide in with `EntranceThemeTransition` and `ContentThemeTransition` (staggered when asked); the other theme transitions are kept. State triggers pick states by themselves: `AdaptiveTrigger` by the window's size, `StateTrigger`, and an app's own triggers derived from `StateTriggerBase`.

**Drawing.** Direct2D and DirectWrite through DXVK, with GDI as a fallback: shapes, paths and geometries, solid, gradient and image brushes (`AcrylicBrush` as its fallback colour), corner radii, opacity, render transforms (`TransformGroup` and `SkewTransform` too) and clips. Fonts include the ones an app ships in its package, and icon glyphs fall back to Segoe Fluent Icons or Segoe MDL2 Assets. Light and dark themes, including changes while the app runs.

**Input.** Mouse (and touch through it), keyboard focus with Tab navigation and a focus visual, routed key and focus events (with `PreviewKeyDown`, `CharacterReceived`, keyboard accelerators, access keys on Alt, and `GettingFocus`/`LosingFocus` that can cancel or redirect), `Holding`, manipulations (`ManipulationMode`, with inertia), `ContextRequested` and context flyouts (right click, hold, Shift+F10, the menu key, the gamepad's Menu button), `BringIntoViewRequested`, drag and drop inside the app (`CanDrag`, `AllowDrop`) and of files and text from the desktop, a controller's buttons as gamepad keys with D-pad and stick focus navigation (A presses, B backs out; Xbox, DualSense, DualShock 4 and Switch Pro controllers), `FocusManager`, `VisualTreeHelper` and `AutomationProperties`. `DataPackage` holds clipboard and drag data (`Clipboard.SetContent` puts its text, HTML and files on the desktop's clipboard).

**Not yet:** most WinUI 2 controls (the `Microsoft.UI.Xaml` library Calculator uses: its theme resources and default styles load, the controls are work in progress), list virtualization, grouping, list item reordering by drag, IME input and undo in text boxes, automation peers (Narrator), SVG images, and composition brushes beyond `XamlCompositionBrushBase` as a base class (WinUI's reveal brushes draw their fallback colour).

**WinUI 3 (Windows App SDK), partially implemented.** Desktop apps built on the Windows App Runtime start: its framework packages are set up like the others, and its own compositor runs on wine-pogue's DirectComposition, Direct2D and Direct3D 11 (shader libraries linked at run time included). Windows 11's Notepad starts and draws its menus, tab, toolbar, status bar and document text, and takes typing from the keyboard; clicking its menus and buttons does nothing yet (the mouse doesn't reach WinUI 3's controls), so it is a plain text editor driven by the keyboard. Windows 11's Paint starts and draws its toolbar groups, sliders and status bar, but not its icons (SVG images are empty) or its canvas (a SwapChainPanel's contents aren't shown yet), it can't be clicked either, and about one start in four crashes. The WinUI 3 Gallery is not tested yet (it is only on the Store).

## Windows 3.x and DOS games

Old games are the project's equal priority, next to UWP apps.

- **Windows 3.x (16-bit) programs** run directly in Wine: `wine GAME.EXE`, or add them to Pogue. The runtimes many of them expect and the Windows Entertainment Packs used (`VBRUN100.DLL`, `VBRUN200.DLL`, `VBRUN300.DLL`, `WEPUTIL.DLL`, `WEP4UTIL.DLL`, `FIELD100.DLL`, `THREED.VBX`) can't be shipped with wine-pogue, so they are downloaded from pinned addresses and checked against their SHA-256 on your machine: in the background when a prefix is first made (Pogue's first setup fetches them all at once with `wine win16rt.exe --all`), and again when a program asks for one that is missing. They go into the prefix's `C:\windows\system`; a damaged Visual Basic runtime in a game's own folder is passed over for the good copy. `WINE_NO_RUNTIME_DOWNLOADS=1` keeps to what is already downloaded.
- Their windows show the program's own icon in the title bar and taskbar.
- Their fixed-size main windows, made for a 640x480 screen, have our title bar, drawn like Windows 11's as Store apps get it (the program's icon and name, minimise, full screen, close), and can go full screen: with the full screen button, a double-click on the bar, or your desktop's maximise or full screen. The window is scaled up to fill the screen, keeping its shape and centred, with bars in its own background colour at the sides, while the program still sees its window at the size it chose. Pixels stay square and sharp at any size, the mouse and touch land where you point on the larger picture, and its menus, drop-down lists, dialogs and message boxes are scaled up with it and open where they belong on it. In full screen, moving the pointer to the very top of the screen slides the title bar down, to minimise, close or leave full screen (or double-click it). `WINE_WIN16_FRAME=system` gives them your desktop's window frame instead, and then maximising or enlarging the window by its edges scales it the same way.
- Visual Basic programs' main windows have their own taskbar button, so they can be minimised and brought back from it.
- They see the 256-colour palette display they were written for: an 8-bit screen with a system palette that their palettes are realized in, so games that ask for 256 colours run, colours come out as intended and palette animation (colour cycling, fades) shows on the screen. `WINE_256COLORS=0` gives them today's true-colour display instead; `WINE_256COLORS=1` gives any program the palette display (for 256-colour Windows 95 games).
- Windows and Windows 3.x games play their MIDI music through a General MIDI synthesizer, as on Windows: MIDI output 0 is "Microsoft GS Wavetable Synth", played with the GeneralUser GS soundfont that comes with wine-pogue's DOSBox-X (so it is there once DOSBox-X has been downloaded, as Pogue's first setup does), or a soundfont installed on the system (FluidR3, TimGM6mb, ...). `WINE_MIDI_SOUNDFONT` chooses another `.sf2` file, or `none` to leave MIDI to your ALSA MIDI ports.
- A controller plays them: the D-pad and left stick are the arrow keys, the right stick moves the mouse (wine-pogue draws your desktop's cursor where it points, which also shows on Wayland and in gamescope; full screen games start with it in their middle), RT is the left mouse button and LT the right one, A Enter, B Alt, X Space, Y Ctrl, Menu Esc, View Tab, LB Shift, RB F1, and the stick clicks Y and N (for "Yes/No" prompts); a program that reads the joystick itself has the controller as its joystick instead. `WINE_WIN16_FULLSCREEN=1` starts them full screen (Pogue sets it while its own window is full screen); resizable main windows (Ski Free) then fill the screen too, laid out for the screen divided by `WINE_WIN16_ZOOM` (0.25 to 5, 1 when unset) and scaled up by it.
- **DOS programs** run in wine-pogue's own build of [DOSBox-X](https://dosbox-x.com) with your Wine drives mounted, full screen (`WINEDOSBOX_WINDOWED=1` for a window), straight into the game (no BIOS screen or banner) and closing without a "quit?" prompt. It is downloaded once (about 34 MB: DOSBox-X, its CRT shaders and the [GeneralUser GS](https://schristiancollins.com/generaluser.php) soundfont), from [wine-pogue-downloads](https://github.com/geoffwoollams/wine-pogue-downloads/releases) and checked against its SHA-256, into `~/.local/share/wine-pogue/dosbox-x`: before the first DOS game, or by Pogue's first setup (`wine win16rt.exe --all`). It is built to run on any distribution, so every player gets the same one, and it reads nothing from `~/.config/dosbox-x`. If it can't be downloaded, a DOSBox-X, DOSBox Staging or DOSBox installed on the system is used (`WINEDOSBOX=dosbox-staging` chooses one).
- DOS games play in a window with the same title bar as Windows 3.x programs (the game's name, minimise, full screen, close) and a thin frame to resize it by, with DOSBox-X drawing inside it, its picture filling the window at 4:3. Full screen (the button, a double-click on the bar, or Alt+Enter) fills the screen, and moving the pointer to the very top of the screen slides the bar down, to minimise, close or leave full screen. This needs wine-pogue's DOSBox-X build `dosbox-x-2026.12.01-pogue3` or newer (its patches are in `patches/dosbox-x/`); `WINE_WIN16_FRAME=system` or another DOSBox keeps DOSBox's own window.
- Ending a DOS game's Windows process any other way (Pogue stopping it, `wineserver -k`, a crash) also quits its DOSBox, which no longer plays on with no window.
- DOS games look and sound like a 90s PC: a 4:3 picture, as on the monitors they were drawn for, through a CRT shader on a flat screen, so nothing at the edges is lost (`crt-lottes-flat`: scanlines, shadow mask and glow; `WINEDOSBOX_SHADER=none` for sharp pixels, or the name of another of DOSBox-X's shaders, such as `crt-geom` for a curved screen), a Sound Blaster 16 with accurate OPL3 FM music, and General MIDI music played with the GeneralUser GS soundfont, on an S3 SVGA card.
- The emulated PC runs at the speed of the PC the game was made for, judged from the date of the game's program file (a 1984 game gets an 8088 PC's speed, a 1990 one a 386's); protected-mode games (DOS/4GW) get as much speed as your computer can give, up to a fast Pentium's. `WINEDOSBOX_CYCLES` sets it yourself (e.g. `fixed 8000`), and Ctrl+F11 / Ctrl+F12 slow down and speed up a game while it runs.
- A controller acts as the keyboard in DOS games, as above (D-pad and left stick the arrow keys, A Enter, B Alt, X Space, Y Ctrl, Menu Esc, View Tab, LB Shift, RB F1, LT Page Up, RT Page Down, stick clicks Y and N); a DOS game that reads the joystick itself (Tyrian) has the controller as DOSBox's emulated joystick instead, so a press isn't taken twice, as a key and as the joystick. Each game can have its own layout (`WINE_PAD_MAP`, below; Pogue's Controller settings write it), and a button can press several keys at once, such as Ctrl+Alt. IPX network games (Doom, Warcraft II, Duke Nukem 3D ...) play over the LAN or the internet through DOSBox-X's IPX tunnel: start one player's game with `WINEDOSBOX_IPX=server` and the others with `WINEDOSBOX_IPX=<that computer's address>` (UDP port 213), then pick IPX in the game's network menu.

A newer DOSBox-X build listed in [`downloads.txt`](#downloads) replaces it the next time a DOS game starts (it is checked once a day at most).

What wine-pogue changes in Wine for them:

- Fixed int 21h DOS calls from Windows 3.x DLLs: they wrote to the program's data instead of their own (Maxwell's Maniac crashed at the end of a level).
- Dialogs that tell Windows they painted themselves without doing it are painted (Maxwell's Maniac's "Well done!" box was empty).
- Windows show the program's own icon.
- Fixed-size main windows have our title bar and go full screen, shown scaled up with their menus and dialogs while the program keeps its window size, and they show their whole client area (the window is sized for the frames of Windows 3.x, which were thinner than today's).
- Controllers act as the keyboard and mouse, in Windows 3.x programs, in DOSBox-X and, with `WINE_PAD_INPUT=1`, in other Windows programs that know only the keyboard and mouse, such as Windows XP's games.
- DOS games run in wine-pogue's own DOSBox-X, downloaded and checked, with a 4:3 CRT picture, Sound Blaster 16 and General MIDI music and a speed suited to each game's age, start full screen in a window with our title bar, close without asking (and quit with their Windows process) and go straight into the game (no BIOS screen, banner or drive-mounting messages first). DOSBox Staging and DOSBox installed on the system are found too.
- Windows 3.x programs get a 256-colour palette display (system palette, realized palettes, palette animation); Wine had only a true-colour display without a palette.
- MIDI music plays through a SoundFont synthesizer, Wine's own FluidSynth, as MIDI output 0 like Windows' synthesizer: Wine had only ALSA MIDI ports, silent without a synthesizer set up.
- OLE 1 servers such as Paintbrush close: Wine's OLE server library never told them they could, so Paintbrush ignored its close button.
- The Visual Basic and Entertainment Pack runtimes are downloaded and checked.

## Recording video

Apps that record video (the Camera app, games' clip recorders, anything using `MediaCapture` or the sink writer) get an H.264 encoder (HEVC too, on a GPU that has one), the first of these that works on your machine:

1. **NVIDIA's** (NVENC), through the NVIDIA driver;
2. **VA-API** (AMD and Intel GPUs, with Mesa's or Intel's VA-API driver), trying each GPU in turn;
3. **OpenH264**, a software encoder: the system's `libopenh264.so.8` if one is installed, else Cisco's build of it, downloaded by Pogue's first setup (or `python3 -I scripts/uwptool.py fetch-frameworks ~/.local/share/wine-pogue/frameworks`) straight from Cisco, whose licence covers H.264's patents for the copy it gives you.

None of them is needed to start wine-pogue or to play video: each is loaded only when an app records. `WINE_POGUE_H264_ENCODER` picks one, and the log says which one encoded (`winedmo: encoding H.264 with ...`).

OpenH264 Video Codec provided by Cisco Systems, Inc.

## Downloads

Everything wine-pogue downloads on your machine (framework packages, the Windows 3.x runtimes, DOSBox-X, OpenH264) is checked against a known SHA-256 before it is used. Where to find each file is built into wine-pogue, and [`downloads.txt`](https://github.com/geoffwoollams/wine-pogue-downloads/blob/main/downloads.txt) on [wine-pogue-downloads](https://github.com/geoffwoollams/wine-pogue-downloads)' main branch (and its copy here, for releases before pogue17) can add other sources, replace a file that moved, or offer a newer version (DOSBox-X builds), without waiting for a new wine-pogue release. `win16rt` and `uwptool.py` fetch it at most once a day into `~/.cache/wine-pogue/downloads.txt`, try its sources first and fall back to the built-in ones; `WINE_NO_RUNTIME_DOWNLOADS=1` keeps to what is already downloaded. Files of wine-pogue's own, such as its DOSBox-X build, are published in [wine-pogue-downloads](https://github.com/geoffwoollams/wine-pogue-downloads/releases), so they never become a wine-pogue release.

Each line is `<name> <version> <sha256> <min-pogue> <source> [<source> ...]` (the file itself explains the fields); `scripts/check-downloads.sh` checks every source of every line.

## Options

| Variable | Effect |
|---|---|
| `WINE_UWP_NO_SPLASH=1` | Don't show the app's splash screen while it loads |
| `WINE_CORE_WINDOWED=1` | Run in a window (the app's launch size, else maximised) with our title bar instead of full screen; `=system` uses your desktop's window frame instead |
| `WINE_CORE_FULLSCREEN=1` | Start full screen even when the app last asked to launch in a window (Pogue sets it unless a game is set to start in a window); `WINE_CORE_WINDOWED` still wins |
| `WINE_PAD_MAP="a=space rstick=wasd lt=none"` | A DOS, Windows 3.x or `WINE_PAD_INPUT` game's own controller layout: `input=action` pairs for `a b x y start back lb rb lt rt ls rs up down left right` (PlayStation names work too: `cross circle square triangle options share l1 r1 l2 r2 l3 r3`) and `lstick`/`rstick`. A button takes a key (`a`-`z`, `0`-`9`, `f1`-`f12`, `enter esc space tab backspace alt ctrl shift up down left right pgup pgdn home end ins del`, `kp0`-`kp9` ...), `lmouse`/`rmouse`/`mmouse` (not in DOS games) or `none`, or up to four of them joined by `+`, pressed together while it is held (`a=ctrl+alt` for a DOS game's Ctrl+Alt; `a=enter+alt` for Enter in the menus and Alt in play; Ctrl, Alt and Shift go down first and up last); a stick `arrows`, `wasd`, `mouse` (not in DOS games) or `none` |
| `WINE_PAD_INPUT=1` | A controller acts as the keyboard and mouse in a 32-bit or 64-bit Windows program that knows only those (Windows XP's Solitaire, Minesweeper, 3D Pinball ...), with the same layout as in Windows 3.x programs and `WINE_PAD_MAP` for its own; input goes to the program's windows while one is in front. Leave it unset for games that read the controller themselves, or a press is taken twice |
| `WINE_CD_IMAGE=/path/game.cue` | A game's CD as an image (`.cue` with its `.bin` or `.wav` tracks, or `.iso`; several separated by `;`, one per disc): DOS games find it as drive D: (`WINEDOSBOX_CD_DRIVE` for another letter; Ctrl+F4 changes disc) with its CD music, and Windows 3.x and Windows programs play its CD music through MCI `cdaudio` |
| `WINEDOSBOX_VSYNC=0` | Show DOS games' frames as soon as DOSBox draws them instead of in step with the display (which can tear) |
| `WINE_WIN16_FULLSCREEN=1` | Start Windows 3.x programs' main windows full screen |
| `WINE_WIN16_ZOOM=2` | How much a resizable Windows 3.x main window is scaled up in full screen (0.25 to 5; 1 when unset) |
| `WINE_POINTER=idle` | Hide the mouse pointer over the program's windows until the mouse moves or clicks, and again after it rests 3 seconds (out of the way while a controller plays); `=hidden` never shows it. Unset: shown. Pogue sets `idle` unless a game's Mouse pointer option says otherwise |
| `WINE_PAD_CURSOR=0` | Don't draw the cursor the controller's right stick moves in Windows 3.x programs; `=window` draws it in a window of its own instead |
| `WINE_DDRAW_MAXGAMETICKS=60` | At most this many DirectDraw flips a second (1 to 1000), for old games that run one game tick per flip and play too fast on a high refresh rate display. Unset: flips are not held back |
| `WINE_CURSOR_SCALE=2` | Draw a program's own mouse cursors this many times bigger (0.25 to 8; `1.5` works too), for games whose cursors are tiny on a large screen. Unset: their own size |
| `WINE_WIN16_FRAME=system` | Give Windows 3.x programs your desktop's window frame instead of our title bar, and DOS games DOSBox's own window |
| `WINE_256COLORS=0` | Show Windows 3.x programs on a true-colour display instead of the 256-colour palette display they were written for; `=1` gives any program the palette display (256-colour Windows 95 games) |
| `WINE_MIDI_SOUNDFONT=/path/to/font.sf2` | The SoundFont MIDI music is played with (a Linux or Windows path); `none` turns the synthesizer off, so MIDI goes to the ALSA MIDI ports |
| `WINE_CORE_SCALE=1.5` | Report a display scale (like Windows' 150% setting); leave unset for 100% |
| `WINE_APP_STORE_ID=...` | The Store ID reported for the app (it is not in the package manifest); apps that care need it set in [`apps/<package name>.conf`](apps/README.md) |
| `WINE_APP_STORE_PACKAGES=...` | Free add-ons (DLC) reported as owned: `StoreId:InAppOfferToken:Kind` entries separated by `;`, Kind `Durable` (default) or `Consumable` (`wine Game.exe --list-dlc` lists them). Pogue sets it from its Add-ons section |
| `WINE_MESSAGEDIALOG_AUTO=Continue` | Answer an app's pop-up dialogs without showing them: the first button whose label starts with this text (or a button number). Set for Gears of War 4 and Forza Motorsport 7 and Horizon 3 in their `apps/` files, to get past their hardware warnings; `WINE_MESSAGEDIALOG_AUTO=` (empty) shows them again |
| `WINE_UWP_PICKER_AUTO=cancel` | Answer file and folder pickers without a dialog: `cancel`, or the Windows path of the file or folder to pick |
| `WINE_UWP_OFFLINE=1` | Report no internet connection to the app (`NetworkInformation`), as Windows does offline, and let its `IXMLHTTPRequest2` requests reach only this computer. Set for apps that otherwise keep retrying their online services; Xbox Live itself always looks unreachable to apps |
| `WINE_UWP_BLOCK_NET=1` | No network beyond this computer: names other than `localhost` don't resolve, and connecting or sending to anything but loopback fails as with the cable out. For apps that play better offline; only Minesweeper's `apps/` file sets it, with `WINE_UWP_OFFLINE=0` (set either empty or `0` in the game's options to switch it off) |
| `WINE_UWP_NET_FAIL_MS=2000` | With `WINE_UWP_BLOCK_NET`, how long the first lookup of each refused name takes to fail (0 for none). Microsoft Minesweeper closes its "Downloading Game Data" prompt as soon as its requests fail, and never closes it if that is before the prompt has finished opening |
| `WINE_UWP_XBL_FAKE=0` | Turn off the fake Xbox Live. Requests an app makes to `*.xboxlive.com` through `IXMLHTTPRequest2` (Xbox Live's C++ SDK) are answered in the process as for a signed-in player with an empty history: profile, "Online" presence, no stats, achievements or friends, an auth token. Nothing is sent over the network. Off by itself with `WINE_UWP_OFFLINE` or `WINE_UWP_BLOCK_NET` |
| `WINE_UWP_XBL_PRIVILEGES=...` | The offline Xbox account's privileges, space-separated numbers (default: an adult account's; empty for none). Halo Wars 2's `apps/` file leaves out multiplayer sessions (254): its online services can't be reached, and with that privilege it retries them for ever |
| `WINE_UWP_XBL_DENY=...` | Privileges taken away from the offline Xbox account, space-separated numbers, whatever its list (its own or `WINE_UWP_XBL_PRIVILEGES`): parental controls, e.g. `254` multiplayer sessions, `252` communications, `247` user-created content. Pogue's Settings set it for every game |
| `WINE_UWP_XBL_LOG=1` | List each request the fake Xbox Live answers, and with what, on stderr (and so in the run log) |
| `WINE_UWP_GAMERTAG=name` | The player name apps see for the offline Xbox user, and Minecraft's LAN name (default: the first name from your account's full name, or else your Linux user name with a capital first letter). The user ID comes from your user name (or this setting) and the computer name, so two people on the same LAN don't clash. |
| `WINE_UWP_LOCATION=lat,lon[,accuracy[,source]]` | The player's location, which apps get from `Geolocator` (Weather, maps, local news): degrees, the accuracy in meters (100 unless given) and where it came from (`wifi`, `ip`, `satellite`, `cellular` or `manual`, a place chosen). Pogue sets it from its Location setting. Unset: apps are told location is turned off, as on Windows |
| `WINE_UWP_GAMERPIC=file` | The offline Xbox player's gamer picture: a PNG or JPEG (a Linux or Windows path). Apps get it from the fake Xbox Live's gamer picture links (XAML images of them too) and from the account's `GetPictureAsync`. Default: none (a transparent picture); Pogue gives its logo, or the picture chosen in its Settings |
| `WINE_POGUE_H264_ENCODER=nvenc` | The video encoder apps record with: `nvenc` (NVIDIA), `vaapi` (AMD, Intel) or `openh264`. By default the first of these that works on your machine |
| `WINE_UWP_PHONE=1` | Run the app as on a Windows 10 Mobile phone (see [Windows 10 Mobile apps](#windows-10-mobile-apps)); `0` never. By default it is on for a package made for phones only and for Windows Phone 8.1 apps |
| `WINE_WHEEL_PINCH=0` | No pinching with the mouse wheel and a controller's triggers in phone mode (two fingers spreading or coming together where the app has no use for the wheel); `1` gives it to any app |
| `WINE_UWP_TILT=0` | No virtual tilt in phone mode (the left stick and arrow keys tilting the phone when no controller has a motion sensor); `1` gives it to any app |
| `WINE_UWP_BLOCK_ADS=1` | No ads: the names of ad servers (Microsoft Advertising, AdMob, Unity Ads and other ad networks and exchanges) don't resolve, so an app's ad SDK and the ads in its web pages get none, as when offline, and the rest of the app's network works. A list instead of `1` (`name;name`, a name matching its subdomains) blocks those names too. Pogue's "Block ads" option sets it for one game |
| `WINE_UWP_WEB_BLOCK=name;name` | More web addresses web views refuse (a name matches its subdomains), added to the built-in telemetry list; `0` refuses nothing |
| `WINE_UWP_WEB_DEBUG=1` | With `WINEDEBUG=warn+uwpweb`: web pages' script errors, unhandled promise rejections, console output and frames in the log |
| `WINE_UWP_WEB_CONVERT=0` | Don't convert web pages' scripts for current browsers into ES5, and give pages no polyfills |
| `WINE_UWP_WEB_USER_AGENT=...` | The user agent web views send and report (default: Windows' WebView's) |
| `WINE_UWP_WEBVIEW2=wine` | Give apps WebView2 (`Microsoft.Web.WebView2.Core` and WinUI 2's WebView2 control) on Wine Gecko instead of their own WebView2 library, which finds no Edge. News has it by default. Experimental: Mahjong's ad page loads and renders its ad, but banners may still show only their "Ad" label |
| `WINE_UWP_ADS=local` | Answer the Unity ad SDK of Microsoft's casual games in the process, as before: a rewarded video counts as watched at once and banners stay empty, with no ad shown |
| `WINE_UWP_NO_MICROPHONE=1` | The app sees a computer without a microphone (its audio capture fails, as on Windows without one). Set for Forza Horizon 3 in its `apps/` file: its voice chat ends the game when the sign-in to its servers fails |
| `WINE_REPORT_HOSTNAMES=1` | Report the PC's real IP addresses to the app (off by default) |
| `WINEBOOT_HIDE_DIALOG=1` | Make or update a prefix without the window Wine shows meanwhile (Pogue sets it when it makes its prefixes ahead of time) |
| `WINEDEBUG=-all` | Turn off logging (a release logs errors only; a build from source also logs fixmes and the WinRT channel; `WINEDEBUG=err+all,fixme+all,+twinapi` gives a release the full log) |
| `UWP_WRAPPER="mangohud gamemoderun"` | In Pogue, a command to start the game's Wine through, such as MangoHud or GameMode (other launchers have their own setting for this) |

Set these per game in Pogue's options for the game (they are kept in `~/.local/share/wine-pogue/apps/<package name>.env`), or as environment variables in Lutris or Heroic. They win over the defaults in the runner's copy of [`apps/<package name>.conf`](apps/README.md).

## Saves and settings

Local files and settings are written where Windows would put them, inside the prefix: `drive_c/users/<you>/AppData/Local/Packages/<package family name>/` (`LocalState` for the app's files, `Settings` for its settings store). Xbox connected storage is kept there too, under `LocalState/XboxGameSaves/<service config id>/<container>/<blob>`, because there is no Xbox Live to sync it to. They persist between runs; back that folder up if you care about it. The package family name is made the way Windows makes it (the name, then the publisher id: a base 32 hash of the manifest's publisher), so the `LocalState` of an app copied from a Windows install goes in unrenamed. In Pogue, a game's saves are in its prefix (shown in the game's sidebar), or in the version's own folder for a version kept side by side.

## Limitations

- **File pickers are Wine's file dialogs.** With a controller: d-pad or left stick moves, A is Enter, B is Escape, X is Space, Y is Backspace, LB and RB move between the dialog's controls. The game still sees the controller while the dialog is up, and there is no on-screen keyboard for typing a file name. The dialogs show your Linux files under the `Z:` drive. `KnownFolders` and the pickers don't check the capabilities an app's manifest declares.
- **No telemetry; web pages and ads work.** Apps are told diagnostics collection is off, the advertising ID is empty and nothing is opted in to Microsoft's experience programmes. Web views (XAML `WebView`) show real pages, from the web and from the app (`ms-appx-web:`, strings, local streams), drawn by Wine Gecko. Scripts written for current browsers (classes, arrow functions, template literals, optional chaining, async/await ...) are made into ES5 for Wine's script engine as they load, by Babel running in QuickJS, and every page gets polyfills (Promise, Symbol, fetch, AbortController ...); each converted script is cached in `~/.cache/wine-pogue/js`. Requests to known telemetry, crash-reporting and analytics servers fail as if offline; ad servers and everything else load (`WINE_UWP_WEB_BLOCK`), unless ads are blocked (`WINE_UWP_BLOCK_ADS`). WebView2 (`Microsoft.Web.WebView2.Core` and WinUI 2's WebView2 control) is there on the same engine with `WINE_UWP_WEBVIEW2=wine`, but not by default yet: the casual games' ad pages now load and Mahjong's renders its ad, but banners don't all draw yet. By default they see no WebView2 and show no ads. The runner without Gecko has no web views at all.
- **No real Xbox Live.** You are signed in as your Linux user name, and Xbox Live is faked inside the process: it looks online, with an empty history, but nothing reaches Microsoft's services. Multiplayer and LAN may work for some games. `Windows.Networking.Sockets` is real: `StreamSocket`, `StreamSocketListener` and `DatagramSocket` use the computer's own network (not with `WINE_UWP_BLOCK_NET`), so a game with its own LAN or direct-connect multiplayer can work. `IXMLHTTPRequest2` (the HTTP client of C++ apps and Xbox Live's SDK) is real as well, over WinHTTP, so apps reach their own servers, or a community server emulator running on this computer. `MessageWebSocket` is real too, except towards Microsoft's own services (Xbox Live, PlayFab, `live.com`, `microsoft.com`), which always look unreachable, apart from Xbox Live's real-time activity service (`rta.xboxlive.com`), answered in the process like the rest of the fake Xbox Live; with `WINE_UWP_OFFLINE` only this computer can be reached. `tests/sockets` and `tests/uwp` check them over loopback.
- **Only free add-ons.** Wine has no Store client: the app's own licence and the free add-ons listed in its `apps/` file (`WINE_APP_STORE_PACKAGES`) are reported as owned; paid add-ons and DLC are unavailable. Pogue turns on every free add-on the Store lists for a game.
- **Xbox cloud saves stay on this PC.** Nothing is synchronised with Xbox Live, so saves from Windows or Xbox do not appear, and the reverse.
- **The screen can still blank.** `DisplayRequest` asks Wine to keep the display on, but Wine 12.0 does not pass that on to the desktop, so a screensaver or display power-off may still happen.
- **Fullscreen or windowed is chosen at launch.** The window is created borderless at your screen's resolution, or, when the app last asked to launch windowed, at the size it asked for with `PreferredLaunchViewSize` (kept in the registry as Windows keeps it) or else 1280x720 (its `PreferredLaunchWindowingMode`, which casual games such as Minesweeper set; it is kept per app in `HKCU\Software\Wine\WindowsRuntime\Packages\<package name>`), or in a window with `WINE_CORE_WINDOWED=1`. A window has our title bar above the app, as Windows gives Store apps (app name, minimise, full screen, close; drag the name to move it, double-click it for full screen). An app that extends its view into the title bar (`ExtendViewIntoTitleBar`) gets the whole window, with only the caption buttons drawn over its top right corner, and the window drags by the app's own title bar (`Window.SetTitleBar`), as on Windows; an app XAML doesn't draw (a game's own swap chain) gets the sliding bar instead. The bar's size, insets and visibility are reported to the app with their events. In full screen, moving the pointer (or swiping) to the top edge slides the title bar down; it is how a game with no exit button is closed. Dragging the name of a full screen app takes it out of full screen at its windowed size and goes on moving it, as dragging a maximised window does on Windows. Leaving full screen gives back the size you last gave the window, or the one the app asked for with `TryResizeView`, never the screen's (a window your desktop maximised, dropped at the top of the screen say, doesn't count). A windowed app can be resized by its left, right and bottom edges and corners, down to 320x240 or the app's `SetPreferredMinSize`, which is how to close a game with no exit button. Its style is not changed while you play, because resizing a mapped window under its Vulkan swapchain can leave it without mouse input under XWayland. An app's own windowed-mode option may lose the mouse the same way; set `WINE_CORE_WINDOWED=1` instead, or `WINE_CORE_WINDOWED=system` for your desktop's own window frame if a borderless window loses the mouse on your desktop.
- **MediaPlayer video and composition are partial.** `Windows.UI.Composition` draws its visual trees in software into a popup over the window: visuals have position, size, scale and opacity but no rotation, effects or drawing surfaces. Key frame animations run over time with a standard ease between frames (their own easing functions are not applied yet); expression and spring animations give their property the value they end on at once. Gradient, mask and backdrop brushes, clips, shadows, lights and shapes are made but not drawn. Another playback rate keeps the pitch for float audio (16-bit audio changes pitch with speed), and reverse play isn't supported. Timed text and subtitles, timed metadata tracks, media breaks, `MediaTimelineController`, adaptive streaming, `MediaStreamSource`, audio and video effects, custom `MediaTransportControls` (the built-in bar is drawn instead) and full-window mode are not supported. Codecs are built in (FFmpeg); see [Recording video](#recording-video) for encoding.
- **D3D12 and D3D11 only.** The graphics setup covers D3D12 (vkd3d-proton) and D3D11 (DXVK, tested with Minecraft and the Unity games); other renderers on a CoreWindow are untested.

## 32-bit (x86) apps

Packages whose `ProcessorArchitecture` is `x86` (and .NET apps built for Any CPU preferring 32-bit, as Windows runs those as 32-bit too), mostly Windows 8.1 and Windows Phone-era Store apps, run in Wine's WoW64 mode, with the 32-bit DXVK, vkd3d-proton, `wintypes` and `windows.storage` DLLs the runner carries, and the x86 framework packages they need (for Windows 8.1 apps, `Microsoft.VCLibs.120.00`) downloaded like the others. The `64only` runner can't run them. Their compiled XAML (XBF 1.0) is read too.

Apps from that era often ship **managed WinRT components** (NotificationsExtensions for live tiles, Facebook helpers, analytics), which Windows hosts with a `CLRHost.dll` that isn't in the package. The first time the app starts, the runner's helper (`uwptool.py`) reads the package's `.winmd` files and writes a description (`C:\uwp-<package>.components` in the prefix); Wine's `wpnapps.dll` builds those components from it, with the exact interfaces and method order of the version the app ships. They keep what the app sets on them and do nothing else (the tiles NotificationsExtensions builds reach wine-pogue's live tiles through the app's own calls), and the Facebook and MSN components behave as logged out and offline.

**Saves and downloaded game data** go where Windows keeps them (see [Saves and settings](#saves-and-settings)): copy a folder such as `GAMELOFTSA.DespicableMeMinionRush_0pp20fcewvvtj` (the one in `AppData\Local\Packages` on Windows) into `drive_c/users/<you>/AppData/Local/Packages/` of the game's prefix before its first start. The folder name is the package family name, which Wine makes as Windows does, so nothing needs renaming. Some Gameloft titles do not start without that data ("stuck on the loading screen").

## Windows 10 Mobile apps

Packages whose only device family is `Windows.Mobile` install and run when they carry x86, x64 or neutral (.NET IL) code; the framework packages they name for phones (`Microsoft.VCLibs.140.00.Phone` ...) are matched with the desktop ones. An ARM-only package or bundle runs when its code is all .NET IL, as most Windows Phone 8.1 apps written in C# or VB are: its assemblies, marked for ARM, are made x86 ones as it is unpacked (32-bit, as on the phone; the files changed are listed in `.wine-pogue-converted`, which `uwptool.py verify` skips) and it runs on CoreCLR like the others. ARM packages with native code (C++ apps, .NET Native ones, and C# apps carrying a native ARM library such as SQLite) run their 32-bit ARM (Thumb-2) code through `wowarmhw.dll`, which compiles it to x86-64 with the ARM JIT [dynarmic](https://github.com/azahar-emu/dynarmic) (0BSD; its source, with xbyak, mcl, fmt, robin-map and the Boost headers it uses, is in `third_party/`, our changes in `patches/dynarmic/`, their licences in `licences/` and in every archive's and runner's `licenses/`), with Wine's own DLLs built for ARM and Wine's Direct3D 11 (there is no ARM DXVK): games built for a phone's CPU can run at full speed (Candy Crush Saga plays at 57 frames a second). The ARM test bench in `tests/armcpu` (`run.sh`: random Thumb-2, VFP and NEON programs against a reference emulator) runs on the same JIT. The 64-bit-only runner leaves the ARM DLLs out. These apps, and Windows Phone 8.1 apps, run in **phone mode** (Pogue's "Phone window" option, or `WINE_UWP_PHONE=1` for any app):

- a window filling your screen, as every app that asks for no size opens; an app that asks for portrait or landscape only (`DisplayInformation.AutoRotationPreferences`) has it turned into a phone held that way round, 9:16 or 16:9; the window remembers where you leave it. Full screen instead (`WINE_CORE_FULLSCREEN=1`, as Pogue starts phone apps unless one is set to start in a window), the phone's screen is as big as fits in the middle of your monitor with black around it (clicks there are ignored), whatever draws it (DXVK, Wine's Direct3D, XAML); the window's button switches back to the phone window;
- the title bar is the phone's status bar: signal, battery (your computer's), the clock, and what the app shows there (`StatusBar` colours, opacity, text and progress indicator); it stays above the app, since a phone has no title bar to extend into. The window's minimise, full screen and close buttons stay at its right;
- `AnalyticsInfo` (and, for native code, `RtlGetDeviceFamilyInfoEnum`) reports the `Windows.Mobile` device family, and `ApiInformation` finds the `Windows.Phone` types and the phone contracts, so apps take their phone paths; on a desktop they find neither, as on Windows;
- the hardware buttons: back is Esc, Backspace or the controller's B (`BackRequested` and `HardwareButtons.BackPressed`); the camera button is F9, or the controller's right trigger, half pulled to focus and fully to take the picture;
- tilting: a phone always has motion sensors, and phone games steer by tilting it. Without a controller that has one (DualSense, DualShock 4, Switch), the phone is tilted with any controller's left stick or the arrow keys, up to 40 degrees from lying face up (`WINE_UWP_TILT=0` turns it off; `=1` turns it on for other apps too);
- pinching: phone apps zoom with two fingers, so a turn of the mouse wheel that the app has no use for (nothing in it scrolls or reads the wheel) puts two fingers on the screen around the pointer, spreading them as it turns up (zoom in) and bringing them together as it turns down (zoom out); a controller's right trigger spreads them and its left trigger brings them together, around the middle of the window (the right trigger stays the camera button for an app using it). They are real touch input, which every kind of app sees (`WINE_WHEEL_PINCH=0` turns it off; `=1` turns it on for other apps too);
- the phone's package details (`IPackageWithMetadata`: install date, product id, author) and toasts for secondary tiles.

Windows Phone 7 and 8.0 apps (`.xap`, native, Silverlight and XNA) install too, see [Windows Phone 7 and 8.0 apps](#windows-phone-7-and-80-apps-xap). Not supported: touch gestures beyond what your touchscreen, mouse (its wheel pinches) or controller sends. No Windows 10 Mobile app from the Store has been tested yet: `tests/clr` has a Windows 10 Mobile test package (`packagemobile`) that checks these APIs, and Calculator runs in phone mode with `WINE_UWP_PHONE=1`.

## Example: Halo Wars 2

Package `Microsoft.HoganThreshold` 1.11.2931.2, x64, DirectX 12, a native C++/CX game. The game files are used exactly as shipped; Wine checks its executables against `AppxBlockMap.xml` on the first start. Install its folder in Pogue, or point Lutris or Heroic at `HaloWars2_WinAppDX12Final.exe` in it.

Things specific to this game:

- Its Store ID is set in [`apps/Microsoft.HoganThreshold.conf`](apps/Microsoft.HoganThreshold.conf).
- In-game, keep **Resolution Scale at 100%**. Higher values render above your screen resolution and scale down, which costs a lot of performance.
- The game renders at 1280x720 for the first moments of startup, stretched to the screen, until it switches to your full resolution. A few seconds of black screen while it starts and compiles shaders is normal; the first launch takes longest.
- **Crash on quit.** The game's network code faults during shutdown because its network subsystem never came up. It happens after you choose to quit, so nothing is lost; the backtrace lands in the log folder.
- It keeps a "Progression" container in Xbox connected storage (blobs such as `data`, `LeaderboardEntries` and `keyremaps`); see [Saves and settings](#saves-and-settings).

## Example: Gears of War 4

Package `Microsoft.SpartaUWP`, x64, DirectX 12, an Unreal Engine 4 game of over 60 GB. Its executable is in a subfolder (`GearGame\Binaries\UWP64\GearGame.exe`), which Pogue finds from the manifest; in Lutris or Heroic, point the game at that file. The game finds its content from the package root.

Things specific to this game:

- **Run it fullscreen** (the default, without `WINE_CORE_WINDOWED=1`): in a window the mouse may not reach the game; see [Limitations](#limitations).
- At start it warns, in a **"Thank you for installing Gears of War 4"** dialog, that the graphics driver has known compatibility problems. It reads the driver version the way Windows reports it, which Wine doesn't match. [`apps/Microsoft.SpartaUWP.conf`](apps/Microsoft.SpartaUWP.conf) answers it with Continue, so you won't see it.
- It then says the **Xbox user and the Store user don't match**, because both are offline stand-ins here. It carries on.
- The campaign and the benchmark work. Everything online (multiplayer, Horde, co-op, cards, profile stats) fails as offline. The game keeps retrying Xbox Live in the background, which shows in the log but does no harm.
- The first launch compiles a lot of shaders, so expect long loads and some stutter the first time through a level.

## Troubleshooting

In Pogue, a game's sidebar has **Last log**, **Crash backtrace** (after a crash) and **Copy problem report** (the versions, the end of the log and the backtrace, ready to paste into a bug report). The logs are kept in `~/.local/share/wine-pogue/logs/`, and the last line says how the game exited. In Lutris or Heroic, use the launcher's own log for the game.

## Build from source

For developers. Needs Docker (the build runs in an Ubuntu 22.04 container, so you don't need Wine's build dependencies), about 10 GB of disk, and **GE-Proton 11-17** (for vkd3d-proton and two WinRT DLLs) installed where Steam or Lutris keeps compatibility tools, for example with ProtonUp-Qt, or anywhere if you set `GE_PROTON=/path/to/GE-Proton11-17`. It also needs the .NET SDK (`dotnet`, any recent version), whose C# compiler builds the Windows Phone runtime for Silverlight and XNA apps (`scripts/build-phone.sh`, run by `build-wine.sh`).

```bash
git clone https://github.com/geoffwoollams/wine-pogue.git
cd wine-pogue
scripts/build-dxvk.sh      # a few minutes
scripts/build-wine.sh      # 20 to 60 minutes depending on your CPU
```

Both put their output in `build/`. Later builds are quick: `build-wine.sh` applies the patches to a copy of the Wine source (`build/src/wine-patched`) and copies over only the files that changed, so only what a new patch touches is rebuilt. Changes made directly in `build/src/wine` are built as they are and never overwritten.

To play on your build, choose the checkout's folder in Pogue's Settings (wine-pogue section): Pogue makes a runner from the build and makes it again whenever you rebuild. `scripts/make-runner.sh OUTPUT_DIR` makes a runner folder for another launcher. The XAML test clients run in a throwaway prefix with `tests/xaml/build.sh` and `tests/xaml/run.sh` (each opens a window for a few seconds and checks what was drawn).

## .NET (IL) apps

Store apps written in C# or VB are usually compiled to native code: by .NET Native for UWP apps from the Store, which wine-pogue runs like any other. Windows 8.x and Windows Phone 8.1 apps, and UWP packages built without .NET Native (taken from outside the Store, or by developers), are .NET IL instead, which Windows starts on the .NET runtime it carries for them. wine-pogue starts them on Microsoft's .NET Core 3.1 (CoreCLR), the last .NET with WinRT interop built in:

- an executable is one of these when it is IL only and its assembly's target framework is `.NETCore` (Windows 8.x and UWP) or `WindowsPhoneApp` (Windows Phone 8.1). Windows Phone 7 and 8.0 Silverlight and XNA apps (`WindowsPhone`) run on wine-pogue's own phone runtime instead (see [Windows Phone 7 and 8.0 apps](#windows-phone-7-and-80-apps-xap));
- when such an app is set up (or first started by a launcher, or again when its prefix lacks them), `uwptool.py install-clr` installs the runtime into the prefix's `C:\Program Files\dotnet` (`Program Files (x86)` for a 32-bit app) and the WinRT metadata into `C:\windows\system32\WinMetaData`, as Windows has it. The packages are downloaded once into `~/.local/share/wine-pogue/frameworks/clr`, from nuget.org (`CLR_DOWNLOADS` in `scripts/uwptool.py`, and `clr/` lines in [`downloads.txt`](downloads.txt));
- Wine's `mscoree.dll` starts CoreCLR for the app and stays on for it, while it is turned off for other apps (so Wine never offers to install Wine Mono);
- an app built for Any CPU preferring 32-bit (Visual Studio's default for Windows 8.x apps) runs as 32-bit, as on Windows, so the `64only` runner can't run it.
- Windows Phone 8.1 apps find the `Windows.Phone.*` APIs (the hardware back key, as Esc, Backspace or the controller's B, which closes the app on its first page; the status bar, vibration as controller rumble, battery, memory limits, contacts, speech, tiles ...), which Windows 10 and 11 desktops lack, made from the Windows Phone 8.0 and 8.1 metadata.

`WINE_POGUE_CLR=mono` sends such an app to Wine Mono instead, and `WINE_POGUE_CORECLR_DIR` names another CoreCLR folder. `tests/clr` holds test apps (WinRT collections, events, async, XAML with bindings, events and the back key, the Windows Phone APIs, in 64 and 32 bits, and a Windows 8.1 and a Windows Phone 8.1 package): `tests/clr/build.sh` builds them (with the .NET SDK) and `tests/clr/run.sh` runs them in a throwaway prefix. These apps are new in wine-pogue: Grand Theft Auto: San Andreas is the first real game of this kind tested (see the table above).

## Thanks

Where the major parts of wine-pogue that aren't our own come from:

- **Wine** ([winehq.org](https://www.winehq.org)): everything here is built on it.
- **[GE-Proton](https://github.com/GloriousEggroll/proton-ge-custom)**: the FFmpeg media backend (ported from its video rework) and its later media fixes, controller and keyboard fixes, game fixes (Max Payne, Return to Krondor, Assetto Corsa, Star Citizen, MapleStory, and the `WINE_DDRAW_MAXGAMETICKS` and `WINE_CURSOR_SCALE` options), vkd3d-proton's D3D12 DLLs and the `wintypes.dll` and `windows.storage.dll` the runners ship.
- **[xodus-gaming/wine](https://github.com/xodus-gaming/wine)**: the layout of the Microsoft Game Development Kit's runtime interfaces, which our GDK game support (`xgameruntime.dll`, for GDK builds of Minecraft) is written against.
- **[DXVK](https://github.com/doitsujin/dxvk)** and **[vkd3d-proton](https://github.com/HansKristian-Work/vkd3d-proton)**: Direct3D 10 and 11, and Direct3D 12, on Vulkan.
- **[dynarmic](https://github.com/azahar-emu/dynarmic)**, with xbyak, mcl, fmt, robin-map and Boost: the ARM JIT that runs phone apps' 32-bit ARM code.
- **[DOSBox-X](https://dosbox-x.com)**: DOS games, in our own build; the `crt-lottes-flat` shader gives them their CRT picture.
- **[FFmpeg](https://ffmpeg.org)** and **[dav1d](https://code.videolan.org/videolan/dav1d)**: audio and video decoding.
- **[Wine Gecko](https://gitlab.winehq.org/wine/wine/-/wikis/Gecko)**, **[QuickJS](https://bellard.org/quickjs/)**, Babel and core-js: web views and the conversion of modern scripts for them.
- **[FluidSynth](https://www.fluidsynth.org)** (in Wine) and the **GeneralUser GS** SoundFont: MIDI music.
- **[OpenH264](https://www.openh264.org)** (Cisco): software video recording.

Their licences are listed below and their notices are in [`licences/`](licences/).

## Licences

Everything in a release is free software, and a release contains no Microsoft software and no app files. Framework packages (the VC++ runtime, .NET Native, WinUI) and the .NET Core runtime come from your own copies or Microsoft's public downloads at setup time and are never redistributed here.

This repository's own work is licensed under the **GNU LGPL 3 or later** (the Wine patches) and the **GNU GPL 3 or later** (everything else of ours), with one additional term under section 7(b) of the GPL 3: the attribution **"Based on wine-pogue by Geoff Woollams, https://github.com/geoffwoollams/wine-pogue"** must be kept in every copy, modified version and work based on it, in its source (the [NOTICE](NOTICE) file), in the documentation or licence files of its binaries, and among the legal notices of any user interface that shows them. See [NOTICE](NOTICE), [LICENCE](LICENCE) (LGPL 3) and [COPYING](COPYING) (GPL 3). Wine, DXVK and the other parts keep their own licences.

| Part | Licence |
|---|---|
| Wine itself | LGPL 2.1 or later |
| The patches in `patches/wine/` | LGPL 3 or later, plus the attribution term in [NOTICE](NOTICE) |
| The scripts, tests, docker files and app settings in this repository | GPL 3 or later, plus the attribution term in [NOTICE](NOTICE) |
| DXVK `dxgi.dll`, `d3d11.dll`, `d3d10core.dll` and the patches in `patches/dxvk/` | zlib |
| vkd3d-proton `d3d12.dll`, `d3d12core.dll` and Wine's `wintypes.dll`, `windows.storage.dll` (from GE-Proton) | LGPL 2.1 or later |
| FFmpeg (linked into `winedmo.so`, built without its GPL parts) | LGPL 2.1 or later |
| dav1d (AV1 decoding, linked into `winedmo.so`) | BSD 2-clause |

A patched Wine build combines Wine (LGPL 2.1 or later) with the patches (LGPL 3 or later), so the build as a whole is under the LGPL 3 or later, which Wine's "or later" allows.

This is not legal advice. The LGPL and GPL require that anyone who gets the binaries can get the matching source; the release's `SOURCE.txt` and bundled `source/` folder do that.
