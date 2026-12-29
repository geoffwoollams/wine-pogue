<p align="center"><img src=".github/wine-pogue.svg" width="128" alt=""></p>

<h1 align="center">wine-pogue</h1>

<p align="center"><b>Your games, forever.</b><br>The games and apps you own run from their own files on your own PC. No Store, licence server or Microsoft account has to say yes first, so they start offline and will still start when those servers are switched off for good.</p>

<p align="center">Run Windows software from every era on Linux with a patched Wine 12: <b>DOS and Windows 3.x games</b>, Windows 95 and 98 programs, <b>Microsoft Store, UWP and Windows 8 apps</b>, <b>Windows Phone apps</b> (Silverlight and XNA included, ARM-only ones too) and <b>GDK games</b> such as Minecraft. WinUI 3 is in progress.</p>

<p align="center"><img src=".github/wine-pogue-vs-wine.svg" width="640" alt="wine-pogue vs Wine 12, feature by feature. Store licences, offline: Wine no, wine-pogue yes; Xbox Live, offline: Wine no, wine-pogue yes; Xbox achievements: Wine no, wine-pogue in progress; DOS games: Wine partly, wine-pogue yes, extended; Windows 3.x programs: Wine partly, wine-pogue yes, extended; Windows 8 apps: Wine no, wine-pogue yes; UWP apps: Wine no, wine-pogue yes; WinRT APIs: Wine partly, wine-pogue yes; Web pages in apps: Wine partly, wine-pogue yes; Live tiles: Wine no, wine-pogue yes; ARM apps on x86 PCs: Wine no, wine-pogue yes; Windows Phone 7 / 8.0: Wine no, wine-pogue yes; Phone 8.1 / 10 Mobile: Wine no, wine-pogue yes; Silverlight (phone): Wine no, wine-pogue yes; XNA (phone): Wine no, wine-pogue yes; WinUI 2: Wine no, wine-pogue yes; WinUI 3: Wine no, wine-pogue in progress; GDK games: Wine no, wine-pogue yes; Controller support: Wine yes, wine-pogue yes, extended"></p>

<p align="center">The games and apps tried so far are listed in the wiki's <a href="https://github.com/geoffwoollams/wine-pogue/wiki/Tested-apps">tested apps</a>.<br>More in the <a href="https://github.com/geoffwoollams/wine-pogue/wiki">wiki</a>: other launchers, every option, web pages in apps, playing old games together, offline machines.</p>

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

Everything here is built into wine-pogue; nothing in a game's own files is changed.

- **Store licences, offline.** The app's own licence and its free add-ons are answered on your PC (`StoreContext`, `CurrentApp`), so Store games start with no Store, account or network. Encrypted Store downloads (`.eappx`, `.emsix`) can't be used, and you need to own the app.
- **Xbox Live, offline.** You're signed in at once as your own Xbox player, with the gamertag and gamer picture you choose in Pogue. Games get profiles, presence, friends, achievements, leaderboards and multiplayer sessions answered on your PC, as for a signed-in, online player, and nothing reaches Microsoft. Xbox saves are kept on disk, and LAN and direct-connect play use real network sockets.
- **Minecraft LAN.** Minecraft (Bedrock, GDK and UWP) signs in to a fake Microsoft account on your PC, so Multiplayer and "Visible to LAN Players" work, and wine-pogue players on your network can join each other's worlds. Other players with Minecraft open show as online friends (UWP versions; the newer GDK game's Social button still reads 0). Phones and consoles signed in to real accounts should be able to join a world you host, if their Minecraft version matches; you can't join theirs. Your own skin is put in the game, for LAN players to see. The UWP game's Servers tab joins servers that don't check sign-ins (`online-mode=false`); the GDK game joins only those that run Mojang's own server software on your network, from its Worlds tab (not Geyser). Public servers that check for a real Microsoft account refuse the fake one. Marketplace, Realms and friends over the internet are not available.
- **DOS games.** wine-pogue's own DOSBox-X, downloaded and checked for you, goes straight into the game, full screen with our title bar: a 4:3 CRT picture, Sound Blaster 16 and General MIDI music, a speed suited to the game's year, and IPX network games over the LAN or the internet.
- **Windows 3.x programs.** Full screen and scaled up sharp, menus and dialogs too, on the 256-colour palette display they were written for, with MIDI music through a built-in synthesizer. The Visual Basic and Entertainment Pack runtimes they expect are downloaded, and bugs in Wine's 16-bit support that broke games are fixed.
- **Whole old Windows.** Windows 1.0 to ME and Windows NT 3.1 to 4.0 boot in wine-pogue's DOSBox-X (`winevdm --boot`), in the same window with our title bar and in-game menu, whose Quit shuts Windows down properly; [Pogue](https://github.com/geoffwoollams/pogue) installs them from floppies or CDs (Windows NT from CDs). A click in the window gives Windows the mouse and keyboard (its Windows key opens its own Start menu), and Ctrl+F10 lets them go.
- **Steam games, offline.** A game that calls Valve's Steamworks API (`steam_api.dll`, 32-bit or 64-bit) starts without Steam and without the internet: wine-pogue answers it itself as a signed-in, online Steam user with your offline gamertag, who owns the game and all its DLC. It never contacts a Steam client or Valve's servers, so it can't put an account at risk. Cloud saves, stats, achievements and leaderboards are kept on your PC (`~/.local/share/wine-pogue/steam/<appid>/`: `cloud/` and `stats.txt`); nothing is shown or sent, and a game's achievements are whatever names it unlocks (there is no list from the Store page). Other wine-pogue players on your network show up as online Steam friends (with their rich presence), and the game's lobbies, invitations, peer-to-peer packets and the older sockets (`ISteamNetworking`), messages and sockets (`ISteamNetworkingSockets`) work between them over the local network, with no Steam servers: a game that hosts or joins through Steam finds the other players' games on the LAN. There is no Steam overlay, so an invitation arrives as a question window (Join?). Players on other networks need a VPN or a tunnel that passes broadcasts. It doesn't remove or bypass any copy protection: a game whose exe is wrapped with SteamStub, or another protection that checks with Steam itself, still won't start.
- **GOG games, offline.** A game that uses GOG Galaxy's SDK (`Galaxy.dll` / `Galaxy64.dll`, also through Unity's `GalaxyCSharp`) starts without the Galaxy client and without the internet: wine-pogue loads its own `galaxy.dll` / `galaxy64.dll` instead of the game's copy and answers the SDK itself, with you signed in and online under your offline gamertag. Stats and achievements are kept on your PC (`~/.local/share/wine-pogue/gog/<client id>/stats.txt`, as for Steam games), cloud saves do nothing, and DLC counts as installed only when its `goggame-<id>.info` file is in the game's folder (nothing is unlocked for you). Other wine-pogue players on your network can join a game's lobbies and exchange peer-to-peer packets with it over the local network (nothing goes to GOG). No overlay, no friends list, no leaderboards. A game that runs its own copy protection or checks the Galaxy DLL's signature still won't start.
- **Games for Windows Live, offline.** PC games that use `xlive.dll` sign in to a local profile under your offline gamertag, keep their profile settings, achievements and protected saves on your PC, and find sessions other wine-pogue players host on your network.
- **GameSpy and DirectPlay.** Old games' server browsers list what other wine-pogue players host on your network, in GameSpy's place, and DirectPlay games (the first DirectPlay to DirectPlay 8, DirectPlay Voice included) can be hosted, found and joined. See [Playing old games together](https://github.com/geoffwoollams/wine-pogue/wiki/Playing-old-games-together).
- **What older games ask to have installed.** Microsoft's Visual C++ and Visual Basic runtimes, PhysX, Wine Mono and parts of DirectX are fetched from their publishers and checked when a game needs them, and OpenAL Soft is in the runner for games that expect Creative's OpenAL.
- **Discord, offline.** A game that expects Discord to be running (Discord Game SDK `discord_game_sdk.dll`, or `discord-rpc`) finds one that answers: the game's presence updates and other calls succeed and do nothing, so nothing hangs or retries. Nothing is sent to Discord.
- **Windows 8 apps.** Windows 8 and 8.1 Store apps and games, 32-bit ones included, with the Xbox LIVE SDK older games carry answered like Xbox Live.
- **UWP apps.** The app host Windows 10 and 11 apps expect: full screen or windowed with the app's icon and splash screen, keyboard, mouse, touch and pen input, saves and settings, file pickers, toasts as desktop notifications, the camera, location, web views, and sound and video built in (FFmpeg), with Direct3D 11 and 12 through DXVK and vkd3d-proton.
- **Web pages in apps.** WebView, WebView2 (in Windows programs too) and Windows Phone's WebBrowser show today's web, H.264 video included, with the Chromium in Electron, which runs unseen beside the app; no Edge is needed. Internet Explorer's control, in older programs, help files and installers, is drawn by it too, with Internet Explorer's own scripting, as in Windows. More in [Web pages in apps](https://github.com/geoffwoollams/wine-pogue/wiki/Web-pages-in-apps).
- **WinRT APIs.** Thousands of Windows Runtime classes Wine lacks, from storage, networking and media to sensors, composition and XAML.
- **Live tiles.** What apps send their Start tiles and badges is kept, read back when they start, and shown on the game's card in Pogue.
- **ARM apps on x86 PCs.** Apps and games made only for ARM (Windows RT, phones) run through an ARM JIT, and their .NET code on the ARM .NET runtime.
- **Windows Phone 7 / 8.0.** Phone games (`.xap`) install like any package, including native ones whose engine is a Windows CE ARM library (such as Angry Birds Rio), and run full screen, the right way up, with the phone's screen in the middle; the mouse, touch, the mouse wheel and a controller's triggers pinch and tap as fingers would.
- **Phone 8.1 / 10 Mobile.** A phone mode: a phone-sized window whose title bar is the phone's status bar, and the phone's back and camera buttons on keys and controllers.
- **Silverlight (phone).** wine-pogue's own Windows Phone runtime runs Silverlight apps and games, their pages, navigation and touch, Unity games included.
- **XNA (phone).** XNA 4.0 games' graphics, sound, touch and content on the same runtime.
- **WinUI 2.** The `Microsoft.UI.Xaml` library's styles and controls on wine-pogue's XAML, for the Store apps built on it.
- **WinUI 3.** Windows App SDK apps start on the Windows App Runtime and draw; in progress.
- **GDK games.** The game runtime GDK games reach everything through (`xgameruntime.dll`: the signed-in Xbox user, licence, saves, networking) and GameInput for keyboard, mouse and controllers. Minecraft for Windows' GDK builds play; see the [tested apps](https://github.com/geoffwoollams/wine-pogue/wiki/Tested-apps#gdk-games-microsoft-game-development-kit) for adding one.
- **Controller support.** Xbox, PlayStation and Switch controllers work in every kind of game: Store and phone games, DOS and Windows 3.x games, file dialogs, and old games that only know the keyboard and mouse (`WINE_PAD_INPUT=1`), with layouts per game in Pogue. With several games open, a controller plays the one used last, or the one it was given to in Pogue, so two people can play two games side by side. A controller's gyro (DualSense, DualShock 4, Switch Pro and Joy-Con) becomes the motion sensors of games that steer by tilting.

### Speed

Much of this is about doing nothing when there is nothing to do:

- A minimised Store app is told it can't be seen, so it can stop drawing, and apps that wait for their next event really wait.
- The in-game menu, title bar, controller, network and XAML code redraw and look around much less while nothing changes.
- HEVC, VP9 and AV1 video is decoded on several processor threads, as H.264 is.
- Web pages in apps are drawn on the other graphics card of a laptop with an NVIDIA one, so it isn't woken for them.

### Safety

- Store apps' and programs' web pages run in a process of their own, in Chromium's sandbox where the system allows it, and pages from the internet don't get at your files or the app's data.
- What the stand-ins for Steam, GOG Galaxy, GameSpy, Games for Windows Live and DirectPlay receive from the network is checked and limited.
- Damaged or hostile game files (packages, pictures, video, subtitles, resource and compiled files) are refused instead of read past their end.
- Saves and settings are written beside the old file and then take its place, so that a crash or power cut leaves the old one.
- Telemetry servers that games are known to report to are blocked.

## Game overlay

<p align="center"><img src=".github/in-game-menu.png" width="720" alt="wine-pogue's in-game menu over Minecraft, paused by the sea in a snowy world with ice spikes: the time, battery and gamertag, the game's picture and name, and Resume, Keyboard, Volume, Screenshot, Achievements and Quit Game, on a shaded, angled panel down the left of the screen"></p>

Press **View** and **B** together on a controller or Steam Deck (Create and ○ on PlayStation, − and A on Switch), or **Shift+Esc** on the keyboard, or give the Xbox or PS button a short press while Steam isn't running, and a menu opens (the same keys close it again) over the game, which waits behind it (Minecraft keeps going, so LAN and online worlds don't stop). It works in every game wine-pogue runs, from DOS to the Store, from Pogue, Lutris, Heroic or Steam's game mode:

- **Resume** and **Quit Game**, for games with no way out of their own.
- **Save State** and **Load State** in DOS games: four slots per game.
- **Volume**, the game's own, kept for its next start, and **Screenshot**, saved to your Pictures folder.
- **Keyboard**: an on-screen keyboard for typing into the game with a controller.
- **Achievements**: Xbox Live achievements pop up as a game unlocks them and are listed here in games that have them, with your offline gamertag.

Programs also get wine-pogue's **title bar**, with a button that opens the menu:

- **Full screen**: rest the pointer at the very top of the screen and a small tab shows in the middle; move the pointer onto it and the bar slides down, to open the menu, minimise or close the game. Clicks on the tab still go to the game, so scrolling a strategy game's map at the top edge doesn't get in the way. It stays away while a game hides or holds the pointer, as when you look around with the mouse.
- **In a window**: a program's main window has the bar in place of your desktop's window frame. Games drawn by the graphics card (Direct3D, OpenGL, Vulkan) keep your desktop's frame, for speed, and programs that draw a title bar of their own keep theirs; the keys above open the menu there.

`WINE_OVERLAY_BAR` in [Options](#options) turns either off.

More in [How to exit games](#how-to-exit-games); launchers can give it their own logo and colour (`WINE_OVERLAY_*` in [Options](#options)).

## Our approach

- **Offline first.** Everything a game needs lives on your PC. Its licence is answered locally, Xbox Live is a stand-in that signs you in at once and looks online, and the frameworks and runtimes games need are downloaded once, at Pogue's first setup, and checked against their SHA-256. No Store, no Microsoft account and no licence server is asked, so games start with the network unplugged. LAN and direct-connect multiplayer use real network sockets.
- **Made for the couch.** Games start full screen, and every kind of game plays with a controller: Xbox, PlayStation and Switch pads, in Store games, phone games, Windows 3.x and DOS games, and in file dialogs. A controller's gyro becomes the motion sensors of games that steer by tilting; touch screens, touchpad pinch and the mouse wheel work in phone games.
- **One title bar for everything.** Store apps, phone apps, Windows 3.x programs and DOS games share the same title bar, drawn like Windows 11's. In full screen it slides down from a small tab at the top of the screen (or with a swipe down from the top) to minimise, close or leave full screen, so even games with no Quit can be closed. GDK games get it in full screen too (windowed, they keep the desktop's frame).
- **Old games done properly.** Plain Wine runs Windows 3.x programs in tiny 640x480 windows, without the runtimes they expect, without MIDI music unless you set up a synthesizer, and hands DOS games to a DOSBox you install yourself. wine-pogue instead:
  - shows Windows 3.x programs full screen, scaled up sharp with their menus and dialogs, on the 256-colour palette display they were written for, with their MIDI music through a built-in synthesizer, and downloads the Visual Basic and Entertainment Pack runtimes they need;
  - runs DOS games in its own DOSBox-X, straight into the game: a 4:3 CRT picture, Sound Blaster 16 and General MIDI music, a speed suited to the game's year, and IPX network games over the LAN or the internet;
  - fixes bugs in Wine's 16-bit support that broke games (DOS calls from Windows 3.x DLLs, dialogs left unpainted, OLE servers that couldn't close).
- **Phones on a PC.** Windows Phone games run in a phone-shaped window or full screen, the right way up, ARM-only ones through an ARM JIT, with the phone's back and camera buttons on keys and controllers.
- **Apps stay as they are.** Nothing in a game's files is changed; what a game needs is in Wine itself, and the odd per-game setting is a small file in [`apps/`](apps).
- **No telemetry.** Apps are told diagnostics collection is off and the advertising ID is empty, and the Block ads option keeps ad networks away.

## Lutris, Heroic and other launchers

wine-pogue is also a Wine runner: add it to Lutris or Heroic like any other Wine version, and run a UWP game the way you run any Windows game. Each [release](https://github.com/geoffwoollams/wine-pogue/releases) has **`wine-pogue-x86_64.tar.xz`**, the patched Wine with DXVK and vkd3d-proton built in. Nothing else needs setting up: Wine reads the app's `AppxManifest.xml` itself as it starts.

It is for 64-bit Linux on x86-64, and runs 64-bit, 32-bit and ARM apps.

Everything is in the runner, Electron for web pages included; no Wine Gecko is needed. Wine doesn't offer to download Mono when it's missing; `WINE_UWP_ADDON_DOWNLOAD=1` brings the dialog back.

```bash
wget https://github.com/geoffwoollams/wine-pogue/releases/latest/download/wine-pogue-x86_64.tar.xz
mkdir -p ~/.local/share/lutris/runners/wine
tar -xJf wine-pogue-x86_64.tar.xz -C ~/.local/share/lutris/runners/wine      # Lutris
mkdir -p ~/.config/heroic/tools/wine
tar -xJf wine-pogue-x86_64.tar.xz -C ~/.config/heroic/tools/wine             # Heroic
```

The archive holds one folder, `wine-<version>` (for example `wine-12.0-rc3-pogue20`), which is the name Lutris and Heroic list it under; restart the launcher so it lists the new version. Step by step:

**Lutris**

```bash
mkdir -p ~/.local/share/lutris/runners/wine
curl -L https://github.com/geoffwoollams/wine-pogue/releases/latest/download/wine-pogue-x86_64.tar.xz | tar -xJ -C ~/.local/share/lutris/runners/wine
```

The Flatpak version of Lutris keeps its runners in `~/.var/app/net.lutris.Lutris/data/lutris/runners/wine` instead. Then add the game:

1. **+** → **Add locally installed game**, and pick **Wine** as the runner.
2. **Game options**: the executable is the one in the app's unpacked package folder (the folder with `AppxManifest.xml`), the file its manifest names, for example `GearGame/Binaries/UWP64/GearGame.exe` for Gears of War 4. Set a **Wine prefix** folder of the game's own (otherwise Lutris shares `~/.wine`); the game's saves go there.
3. **Runner options**: **Wine version** `wine-<version>`. Leave DXVK, VKD3D and D3D Extras as they are: for UWP apps this Wine uses its own (a launcher's DXVK can't draw into a UWP window).

**Heroic**

```bash
mkdir -p ~/.config/heroic/tools/wine
curl -L https://github.com/geoffwoollams/wine-pogue/releases/latest/download/wine-pogue-x86_64.tar.xz | tar -xJ -C ~/.config/heroic/tools/wine
```

The Flatpak version of Heroic uses `~/.var/app/com.heroicgameslauncher.hgl/config/heroic/tools/wine` instead. Then **Add Game** (the **+** in the library), choose **Windows** and the executable as above, and in the game's settings pick `wine-<version>` as its **Wine version**.

**Anything else** (Bottles' custom runners, a shell):

```bash
WINEPREFIX=~/Games/prefixes/my-game ~/path/to/wine-<version>/bin/wine /path/to/Game/Game.exe
```

**Updating**: `~/path/to/wine-<version>/bin/wine-pogue update`, with no game running, gets the newest release and puts it in place of the old one; games, prefixes and settings stay as they are. The folder keeps its name, so the games that use it go on doing so, and `bin/wine-pogue version` says which release is in it. Or extract the new release beside the old one (each has its own version in its folder name), pick it in the game's settings, then delete the old folder. Pogue updates the copy it has by itself.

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

More in the wiki: [Other launchers](https://github.com/geoffwoollams/wine-pogue/wiki/Other-launchers) (Bottles and Steam too) and [Store apps without Pogue](https://github.com/geoffwoollams/wine-pogue/wiki/Store-apps-without-Pogue).

## How to exit games

Many UWP games have no Exit or Quit in their menus: on Windows you close them with the window's own close button. They start full screen with no title bar, so to close one:

<p align="center"><img src=".github/exit-games.svg" width="720" alt="Three ways to exit a game: with the mouse or touch, rest at the very top of the screen, move onto the small tab that shows and click the close button on the title bar that slides down; on a controller or a Steam Deck, press View and B together for the in-game menu and choose Quit Game"></p>

- **Rest the mouse at the very top of the screen** (or of the window, for a game in a window) and move it onto the small tab that shows there, or swipe down from the top on a touch screen. A title bar slides down with the game's name and minimise, full screen/restore and close (**✕**) buttons. Click **✕** to close the game.
- **The in-game menu**: press **View** (⧉) and **B** together on a controller or Steam Deck (Create and ○ on PlayStation, − and A on Switch), or **Shift+Esc** on the keyboard, or give the Xbox or PS button a short press while Steam isn't running. A menu opens over the game, which waits behind it (DOS games pause in DOSBox-X; Store and phone apps are suspended as Windows does, so they save first; the others are frozen), with the time and, on a laptop or Steam Deck, the battery, and:
  - **Resume**; **Keyboard**, an on-screen keyboard (D-pad or stick, A a key, X delete, Y space, Start done) whose text is typed into the game when the menu closes, or key by key as you type in a game the menu leaves running (Minecraft), so a chat line appears in the game as it is written; **Pause Game**, On or Off, pauses the game behind the menu or leaves it running, at once, and is kept for the game's next start; **Save State** and **Load State**, four slots, in DOS games; **Volume**, the game's own (left and right on it, 10% at a time, or Louder, Quieter and Mute; kept for its next start); **Screenshot**, a PNG of the game without the menu in `~/Pictures/Screenshots` (your desktop's pictures folder); **Achievements**, in games signed in to Xbox Live, with the player's gamertag and picture at the top; **Quit Game**, which asks first.
  - An achievement a game unlocks shows at the top of the screen for a few seconds, without pausing it (only its number for now: the names and pictures are on Xbox Live's servers). Everything a game says of its achievements is kept (its title ID and service config, each unlock and each step of progress, in the prefix's `AppData\Local\wine-pogue\Achievements`), so names and pictures can be added to them later. Store (UWP) and GDK games both count: wine-pogue answers their Xbox Live requests itself, whether they send them through Windows' web APIs or WinHTTP.
  - A controller that disconnects opens the menu, the game paused. The title bar that slides down over DOS games and Store apps, and the one over Windows 3.x programs, has a menu button (three lines) for the mouse and touch, and tapping the game beside the menu goes back.

  While the menu is open nothing reaches the game: no mouse, keyboard, touch or controller input, whether the game is paused or left running; the pointer always shows, and the game's own pointer clip is lifted and put back as the menu closes.

  The game never gets that B. Esc, B or Start goes back to the game. The menu works in every game wine-pogue runs, from any launcher; in Steam's game mode on a Steam Deck it opens over the game as Steam's own does. A game started by Pogue shows Pogue's logo and its own name and icon; Pogue, with an older wine-pogue runner, quits the game when View and B are held for 2 seconds instead.
- In Pogue, a running game's **Play** button turns into **Stop** (also in the game's menu), which closes it too. A game that hasn't closed after 10 seconds is killed. From a terminal or a launcher, `pogue --stop <package name>` does the same.

The bar hides again once the mouse leaves it. You can also drag its name to move a windowed game, or drag a full screen game down to put it in a window.

## Controllers in DOS and Windows 3.x games

Games from before controllers were common know only the keyboard (and in Windows 3.x the mouse), so a controller types their keys:

<p align="center"><img src=".github/old-games-controls.svg" width="720" alt="A controller in DOS and Windows 3.x games, by default: the D-pad and left stick are the arrows; A Enter, B Alt, X Space, Y Ctrl; Start Esc; View Tab; LB Shift, RB F1; the left stick's click Y and the right stick's N; LT Page Up and RT Page Down (in Windows 3.x programs right and left click, and the right stick moves the mouse). View and B open the in-game menu; View and the D-pad's up, right, down and left type 1, 2, 3 and 4."></p>

- **Questions at the start.** Many games open on a question: "1 for VGA, 2 for EGA", the sound card, Y or N. Hold **View** and press the D-pad's up, right, down or left for **1**, **2**, **3** or **4**; the stick clicks are **Y** (left) and **N** (right). View's own key (Tab) comes when View is let go by itself, so View can be held for these and for the in-game menu (View and B). Pogue's known games skip such questions where the game has a switch for it (Lemmings starts with `-v -o`).
- **Joystick games.** A DOS game that reads a joystick gets the controller as its joystick, and the buttons it uses stop typing their keys, so a press isn't taken twice.
- **Each game its own.** In Pogue, a game's controller settings change any of these, or `WINE_PAD_MAP` for other launchers (see [Options](#options)).

## Requirements

- 64-bit Linux on x86-64, with glibc 2.35 or newer (Ubuntu 22.04, Linux Mint 21, Debian 12, Fedora 36 or anything newer)
- A Vulkan graphics card and driver: recent Mesa (RADV, ANV) or NVIDIA's proprietary driver
- Python 3
- Wine's usual libraries: Vulkan loader, FreeType, X11 or Wayland, PulseAudio or ALSA, GnuTLS
- Optional: Linux 6.14 or newer with the `ntsync` module loaded (`sudo modprobe ntsync`), which is faster in many games

Microsoft's framework packages (VC++ runtimes, .NET Native, WinUI, the Windows App Runtime) and the other runtimes games need are downloaded by Pogue's first setup, which also makes sure of Electron, for web pages in apps; see [Downloads](#downloads).

## Downloads

Everything wine-pogue downloads on your machine (framework packages, the Windows 3.x runtimes, S3's display driver and Creative's Sound Blaster 16 driver for Pogue's whole Windows 3.1, DOSBox-X, Microsoft's Visual C++ 2005 to 2022 runtimes for games that use MFC, the Visual Basic 5/6 runtime and controls, NVIDIA's PhysX legacy software, Wine Mono, the DirectX June 2010 redistributable, OpenH264, and a newer Electron than the runner's when there is one) is checked against a known SHA-256 before it is used. Where to find each file is built into wine-pogue, and [`downloads.txt`](https://github.com/geoffwoollams/pogue-data/blob/main/downloads.txt) on [pogue-data](https://github.com/geoffwoollams/pogue-data)' main branch (and its copy here, for releases before pogue17) can add other sources, replace a file that moved, or offer a newer version (DOSBox-X builds, Electron), without waiting for a new wine-pogue release. `win16rt` and `uwptool.py` fetch it at most once a day into `~/.cache/wine-pogue/downloads.txt`, try its sources first and fall back to the built-in ones; `WINE_NO_RUNTIME_DOWNLOADS=1` keeps to what is already downloaded. DOSBox-X's builds are published in [dosbox-x-pogue](https://github.com/geoffwoollams/dosbox-x-pogue/releases).

Fetching everything ahead of time for a computer without the internet, and mirrors: [Offline machines](https://github.com/geoffwoollams/wine-pogue/wiki/Offline-machines) in the wiki.

## Options

| Variable | Effect |
|---|---|
| `WINE_UWP_NO_SPLASH=1` | Don't show the app's splash screen while it loads |
| `WINE_CORE_WINDOWED=1` | Run in a window (the app's launch size, else maximised) with our title bar instead of full screen; `=system` uses your desktop's window frame instead |
| `WINE_CORE_FULLSCREEN=0` | Start the way the app last asked (in a window, if it asked for one) and phone apps in their phone-sized window. Unset (or `1`): full screen, also from Lutris, Heroic or the command line; `WINE_CORE_WINDOWED` still wins |
| `WINE_PAD_MAP="a=space rstick=wasd lt=none"` | A DOS, Windows 3.x or `WINE_PAD_INPUT` game's own controller layout: `input=action` pairs for `a b x y start back lb rb lt rt ls rs up down left right` (PlayStation names work too: `cross circle square triangle options share l1 r1 l2 r2 l3 r3`) and `lstick`/`rstick`. A button takes a key (`a`-`z`, `0`-`9`, `f1`-`f12`, `enter esc space tab backspace alt ctrl shift up down left right pgup pgdn home end ins del`, a side of its own with `lshift rshift lctrl rctrl lalt ralt` (`alt ctrl shift` are the left ones), `kp0`-`kp9`, `kpplus kpminus kpstar kpslash kpperiod numlock scrolllock` ...), `lmouse`/`rmouse`/`mmouse` (not in DOS games) or `none`, or up to four of them joined by `+`, pressed together while it is held (`a=ctrl+alt` for a DOS game's Ctrl+Alt; `a=enter+alt` for Enter in the menus and Alt in play; Ctrl, Alt and Shift go down first and up last); a stick `arrows`, `wasd`, `mouse` (not in DOS games) or `none` |
| `WINE_OVERLAY=0` | No in-game menu (View and B, Shift+Esc) for this game |
| `POGUE_OVERLAY_HOME_WITH_STEAM=1` | The Xbox or PS button opens the in-game menu while Steam runs, too |
| `WINE_OVERLAY_BAR=0` | No title bar of ours on regular Windows programs; `=window` keeps it only on windows, `=fullscreen` only the one that slides down over full screen games |
| `WINE_OVERLAY_PAUSE=0` | The in-game menu leaves the game running behind it instead of freezing it, and the game isn't told it lost the focus, so it doesn't pause itself either (Minecraft's default, for LAN and online worlds); the menu's **Pause Game** changes it for the game |
| `WINE_OVERLAY_SUSPEND=0` | Store and phone apps are frozen at once by the in-game menu, without being suspended first |
| `WINE_OVERLAY_DISCONNECT=0` | A controller that disconnects doesn't open the in-game menu |
| `WINE_OVERLAY_ACHIEVEMENTS=0` | No popup when the game unlocks an Xbox Live achievement |
| `WINE_OVERLAY_LOGO=/path/logo.png` | A launcher's own logo above the in-game menu instead of wine-pogue's name (PNG, JPEG, BMP ...; scaled to fit) |
| `WINE_OVERLAY_TITLE="Game"` | The game's name in the in-game menu (default: its window's title) |
| `WINE_OVERLAY_ICON=/path/icon.png` | The game's icon beside its name in the in-game menu |
| `WINE_OVERLAY_COLOR=#4aa3ff` | The in-game menu's colour (its diagonal lines, highlighted item and tagline; default this blue), for a launcher's own look |
| `WINE_VIEW_KEYS=0` | View and the D-pad don't type 1 to 4 in Windows 3.x programs, and View's key comes as it is pressed (`POGUE_VIEW_KEYS=0` in DOS games) |
| `WINE_QUIT_HOLD=0` | A controller's B pressed while View is held reaches the game too (it is kept for the in-game menu) |
| `WINE_PAD_INPUT=1` | A controller acts as the keyboard and mouse in a 32-bit or 64-bit Windows program that knows only those (Windows XP's Solitaire, Minesweeper, 3D Pinball ...), with the same layout as in Windows 3.x programs and `WINE_PAD_MAP` for its own; input goes to the program's windows while one is in front. Leave it unset for games that read the controller themselves, or a press is taken twice |
| `WINE_CD_IMAGE=/path/game.cue` | A game's CD as an image (`.cue` with its `.bin` or `.wav` tracks, or `.iso`; several separated by `;`, one per disc): DOS games find it as drive D: (`WINEDOSBOX_CD_DRIVE` for another letter; Ctrl+F4 changes disc) with its CD music, and Windows 3.x and Windows programs play its CD music through MCI `cdaudio` |
| `WINEDOSBOX=dosbox-staging` | Run DOS games in a DOSBox installed on the system (`dosbox-x`, `dosbox-staging` or `dosbox`) instead of wine-pogue's own DOSBox-X build. |
| `WINEDOSBOX_WINDOWED=1` | Start DOS games in a window instead of full screen. |
| `WINEDOSBOX_SHADER=name` | The DOS picture's shader: `none` for sharp pixels, or another of DOSBox-X's shaders, such as `crt-geom` for a curved screen (default `crt-lottes-flat`). |
| `WINEDOSBOX_CYCLES=...` | The emulated PC's speed in DOS games (e.g. `fixed 8000`); by default it suits the game's year. Ctrl+F11 / Ctrl+F12 slow down and speed up a game while it runs. |
| `WINEDOSBOX_CONF=dos.ems=false;cpu.core=normal` | Extra DOSBox-X settings for one game, each `<section>.<setting>=<value>`, separated by `;`; they come after wine-pogue's own. The known games list uses it for games with a quirk (Ultima VII wants no EMS). |
| `WINEDOSBOX_PRE=mount d .. -t cdrom\|c:` | DOS commands (separated by `\|`) run in the game's folder just before it starts: a CD folder to mount, a drive to switch to. |
| `WINEDOSBOX_IPX=server` | IPX network play in DOS games through DOSBox-X's IPX tunnel: one player's game uses `server`, the others that computer's address (UDP port 213). |
| `WINE_NO_RUNTIME_DOWNLOADS=1` | Don't download the Windows 3.x runtimes (Visual Basic, Entertainment Packs), S3's and Creative's Windows 3.1 drivers, DOSBox-X or a newer Electron; use only what is already downloaded. |
| `WINEDOSBOX_VSYNC=0` | Show DOS games' frames as soon as DOSBox draws them instead of in step with the display (which can tear) |
| `WINE_WIN16_FULLSCREEN=1` | Start Windows 3.x programs' main windows full screen |
| `WINE_WIN16_ZOOM=2` | How much a resizable Windows 3.x main window is scaled up in full screen (0.25 to 5; 1 when unset) |
| `WINE_POINTER=shown` | Always show the mouse pointer over the program's windows; `=hidden` never shows it. Unset (or `idle`): hidden until the mouse moves or clicks, and again after it rests 3 seconds (out of the way while a controller plays), also from Lutris, Heroic or the command line. Pogue sets it from each game's Mouse pointer option |
| `WINE_PAD_CURSOR=0` | Don't draw the cursor the controller's right stick moves in Windows 3.x programs; `=window` draws it in a window of its own instead |
| `WINE_DDRAW_MAXGAMETICKS=60` | At most this many DirectDraw flips a second (1 to 1000), for old games that run one game tick per flip and play too fast on a high refresh rate display. Unset: flips are not held back |
| `WINE_CURSOR_SCALE=2` | Draw a program's own mouse cursors this many times bigger (0.25 to 8; `1.5` works too), for games whose cursors are tiny on a large screen. Unset: their own size |
| `WINE_WIN16_FRAME=system` | Give Windows 3.x programs your desktop's window frame instead of our title bar, and DOS games DOSBox's own window |
| `WINE_256COLORS=0` | Show Windows 3.x programs on a true-colour display instead of the 256-colour palette display they were written for; `=1` gives any program the palette display (256-colour Windows 95 games) |
| `WINE_WINVER=win95` | The Windows version the programs of this start are told they run on (`win95`, `win98`, `winme`, `nt40`, `win2k`, `winxp`, `win7`, `win10`, ...), for games that refuse another (Myst wants Windows 95); Windows' own programs keep the prefix's. Unset: the prefix's version |
| `WINE_EMULATE_MODESET=1` | Give the program the screen modes it asks for (640x480 in 256 colours) and scale its picture to the screen instead of changing the screen's mode; `=2` accepts the mode without changing anything and tells the program the screen is that size (for `WINE_SCALE_GAME`); `=0` changes the real mode. Unset: the prefix's setting |
| `WINE_SCALE_GAME=1` | Show a 32-bit game's main window full screen and scaled up as a whole, in proportion, as Windows 3.x games are, with our title bar (for 640x480 games of the Windows 95 era, with `WINE_EMULATE_MODESET=2` and `WINE_256COLORS=1`) |
| `WINE_MIDI_SOUNDFONT=/path/to/font.sf2` | The SoundFont MIDI music is played with (a Linux or Windows path); `none` turns the synthesizer off, so MIDI goes to the ALSA MIDI ports |
| `WINE_CORE_SCALE=1.5` | Report a display scale (like Windows' 150% setting); leave unset for 100% |
| `WINE_APP_STORE_ID=...` | The Store ID reported for the app (it is not in the package manifest); apps that care need it set in [`apps/<package name>.conf`](apps) |
| `WINE_APP_STORE_PACKAGES=...` | Free add-ons (DLC) reported as owned: `StoreId:InAppOfferToken:Kind` entries separated by `;`, Kind `Durable` (default) or `Consumable` (`wine Game.exe --list-dlc` lists them). Pogue sets it from its Add-ons section |
| `WINE_MESSAGEDIALOG_AUTO=Continue` | Answer an app's pop-up dialogs without showing them: the first button whose label starts with this text (or a button number). Set for Gears of War 4 and Forza Motorsport 7 and Horizon 3 in their `apps/` files, to get past their hardware warnings; `WINE_MESSAGEDIALOG_AUTO=` (empty) shows them again |
| `WINE_UWP_PICKER_AUTO=cancel` | Answer file and folder pickers without a dialog: `cancel`, or the Windows path of the file or folder to pick |
| `WINE_UWP_OFFLINE=1` | Report no internet connection to the app (`NetworkInformation`), as Windows does offline, and let its `IXMLHTTPRequest2` requests reach only this computer. Set for apps that otherwise keep retrying their online services; Xbox Live itself always looks unreachable to apps. `0` reports a connection even when this computer has none; empty reports the computer's own |
| `WINE_UWP_BLOCK_NET=1` | No network beyond this computer: names other than `localhost` don't resolve, and connecting, sending or pinging to anything but loopback fails as with the cable out, video and web pages included. For apps that play better offline; only Minesweeper's `apps/` file sets it, with `WINE_UWP_OFFLINE=0` (set it empty or `0` in the game's options to switch it off) |
| `WINE_UWP_NET=lan` | The app reaches this computer, your own networks and VPNs, but not the internet: any other address is refused at once. LAN games go on working, and so do the offline Xbox Live, Microsoft account and Store. `WINE_UWP_BLOCK_NET=1` wins if both are set. Pogue sets it for "Local network only" |
| `WINE_UWP_NET=remote` | The app reaches the internet, but nothing else on this computer, in your network or in a VPN that links computers: those are refused at once, and connections from them are closed. A VPN that is only a way to the internet changes nothing. Name lookups, what the app itself listens on, and the offline Xbox Live, Microsoft account and Store go on working. LAN games and broadcasts don't. `WINE_UWP_BLOCK_NET=1` wins if both are set. Pogue sets it for "Internet only, no local" |
| `WINE_UWP_NET_FAIL_MS=2000` | With `WINE_UWP_BLOCK_NET`, the least time the first lookup of each refused name takes to fail (0 for none). It fails once the app has also stopped loading (20 s at most): Microsoft Minesweeper closes its "Downloading Game Data" prompt as soon as its requests fail, and never closes it if that is before the prompt has finished opening |
| `WINE_UWP_XBL_FAKE=0` | Turn off the fake Xbox Live. Requests an app makes to `*.xboxlive.com` through `IXMLHTTPRequest2` (Xbox Live's C++ SDK) are answered in the process as for a signed-in player with an empty history: profile, "Online" presence, no stats, achievements or friends, an auth token. Nothing is sent to Microsoft. The same goes for Minecraft's own sign-in services (`*.minecraft-services.net` except its `cdn.` hosts, and its PlayFab hosts); their Marketplace answers "not available". Off by itself with `WINE_UWP_OFFLINE` or `WINE_UWP_BLOCK_NET` |
| `WINE_UWP_LAN_FRIENDS=0` | Don't announce yourself to, or list, the other wine-pogue players on your network. While Minecraft is open, your gamertag and offline user ID are otherwise broadcast on the local network (UDP 47584) |
| `WINE_UWP_GAMESPY_FAKE=0` | Turn off the fake GameSpy. Names under `gamespy.com` and `gamespy.net` (and Epic's `*master*.epicgames.com` for the Unreal games, which only reach your computer: the Unreal master protocol is not answered yet) (the master servers, availability checks and logins of old games, which GameSpy took offline in 2014) resolve to your computer's own address instead, where one wine-pogue process answers its games (and nobody else's): games hosted by other wine-pogue players on your network (announced by a UDP broadcast on port 47592) appear in a game's server browser, and joining works. NAT negotiation (UDP 27901) is answered with the other player's address on the network. Lists come plain or, for the games that ask for it (enctype 2), encrypted with the game's own key, found among 2,278 known ones; the binary list on port 28910 is not covered, and CD keys are never faked. Nothing leaves your network |
| `WINE_UWP_XBL_PRIVILEGES=...` | The offline Xbox account's privileges, space-separated numbers (default: an adult account's; empty for none). Halo Wars 2's `apps/` file leaves out multiplayer sessions (254): its online services can't be reached, and with that privilege it retries them for ever |
| `WINE_UWP_XBL_DENY=...` | Privileges taken away from the offline Xbox account, space-separated numbers, whatever its list (its own or `WINE_UWP_XBL_PRIVILEGES`): parental controls, e.g. `254` multiplayer sessions, `252` communications, `247` user-created content. Pogue's Settings set it for every game |
| `WINE_UWP_XBL_LOG=1` | List each request the fake Xbox Live answers, and with what, on stderr (and so in the run log) |
| `WINE_UWP_LANGUAGE=code` | The language of the in-game menu and of wine-pogue's own messages: `en`, `mi`, `zh-CN`, `zh-TW`, `fr`, `ru`, `es`, `pt-BR`, `de`, `ja`, `ko`, `it`, `pl`, `uk`, `tr`, `hi`, `id`, `vi`, `th`, `ar` or `en-x-pirate` (default: your system's language) |
| `WINE_UWP_STEAM_FAKE=0` | Turn off the offline Steam client (Pogue's **Use the real Steam** tickbox): games that call the Steamworks API then find no Steam of ours, as in plain Wine, for a game run through a real Steam client. Otherwise `steamclient.dll` answers them (the app is taken from `steam_appid.txt`, `SteamAppId` or `SteamGameId`). |
| `WINE_UWP_GFWL_FAKE=0` | Turn off the offline Games for Windows Live: a game whose `xlive.dll` is overridden to ours (`WINEDLLOVERRIDES=xlive=b`) then finds no signed-in player. Otherwise `xlive.dll` signs you in under your Xbox name, keeps profile settings and achievements in `~/.local/share/wine-pogue/gfwl` (`WINE_UWP_GFWL_DIR=folder` changes it) and finds sessions other wine-pogue players host on the network (UDP port 47640, `WINE_UWP_GFWL_PORT`). |
| `WINE_UWP_STEAM_LAN=0` | Don't look for other wine-pogue players on the network for Steam games (no friends, lobbies or multiplayer). Otherwise a game's friends list, lobbies, peer-to-peer and sockets work between players on the same network (UDP port 47624 and a TCP port of the game's choosing). |
| `WINE_UWP_STEAM_INVITES=1` | Accept Steam game invitations without asking. |
| `WINE_UWP_STEAM_LANGUAGE=name` | The language Steam games see (e.g. `german`, `schinese`; default: your system's language). |
| `WINE_UWP_GOG_FAKE=0` | Turn off the offline GOG Galaxy: games then load their own `Galaxy.dll` / `Galaxy64.dll`, which need a real Galaxy client. Otherwise wine-pogue's `galaxy.dll` / `galaxy64.dll` replace them (also in `WINEDLLOVERRIDES`: set `galaxy64=n` to use a game's own copy). |
| `WINE_UWP_GOG_LAN=0` | Don't look for other wine-pogue players on the network for GOG games (no shared lobbies or peer-to-peer packets). |
| `WINE_UWP_GOG_DIR=folder` | Where the offline GOG Galaxy keeps a game's stats, achievements and files (default `~/.local/share/wine-pogue/gog`). |
| `WINE_UWP_DISCORD_FAKE=0` | Turn off the offline Discord: games that look for Discord's local pipe find none, as in plain Wine. Otherwise it answers them (as the player named by `WINE_UWP_GAMERTAG`). |
| `WINE_UWP_GAMERTAG=name` | The player name apps see for the offline Xbox user, and Minecraft's LAN name (default: the first name from your account's full name, or else your Linux user name with a capital first letter). The user ID comes from your user name (or this setting) and the computer name, so two people on the same LAN don't clash. |
| `WINE_UWP_MC_SKIN=file.png`, `WINE_UWP_MC_SKIN_MODEL=classic\|slim` | The player's own Minecraft skin (a 64x64, 64x32 or 128x128 PNG; Pogue sets them from the profile). Minecraft (UWP and GDK builds) wears it and other LAN players see it with the gamertag. It is chosen again only when the PNG or the model changes, so a skin picked by hand in the Dressing Room stays. Phones and consoles show it only with Settings > Profile > "Only show trusted skins" switched off, otherwise they show default skins |
| `WINE_UWP_LOCATION=lat,lon[,accuracy[,source]]` | The player's location, which apps get from `Geolocator` (Weather, maps, local news): degrees, the accuracy in meters (100 unless given) and where it came from (`wifi`, `ip`, `satellite`, `cellular` or `manual`, a place chosen). Pogue sets it from its Location setting. Unset: apps are told location is turned off, as on Windows |
| `WINE_UWP_GAMERPIC=file` | The offline Xbox player's gamer picture: a PNG or JPEG (a Linux or Windows path). Apps get it from the fake Xbox Live's gamer picture links (XAML images of them too) and from the account's `GetPictureAsync`. Default: none (a transparent picture); Pogue gives its logo, or the picture chosen in its Settings |
| `WINE_POGUE_H264_ENCODER=nvenc` | The video encoder apps record with: `nvenc` (NVIDIA), `vaapi` (AMD, Intel) or `openh264`. By default the first of these that works on your machine |
| `WINE_UWP_PHONE=1` | Run the app as on a Windows 10 Mobile phone; `0` never. By default it is on for a package made for phones only and for Windows Phone 8.1 apps |
| `WINE_WHEEL_PINCH=0` | No pinching with the mouse wheel and a controller's triggers in phone mode (two fingers spreading or coming together where the app has no use for the wheel); `1` gives it to any app |
| `WINE_UWP_TILT=0` | No virtual tilt in phone mode (the left stick and arrow keys tilting the phone when no controller has a motion sensor); `1` gives it to any app |
| `WINE_UWP_IMU_AXES="x,y,z"` | Which of a controller's motion axes is which of the game's (`"-y,x,z"`: a minus flips one), for games that steer by tilting. |
| `WINE_UWP_IMU_FAKE=1` | A synthetic motion sensor, for testing tilt games without a controller that has one. |
| `WINE_UWP_BLOCK_ADS=1` | No ads: the names of ad servers (Microsoft Advertising, AdMob, Unity Ads and other ad networks and exchanges) don't resolve, so an app's ad SDK and the ads in its web pages get none, as when offline, and the rest of the app's network works. A list instead of `1` (`name;name`, a name matching its subdomains) blocks those names too. Pogue's "Block ads" option sets it for one game |
| `WINE_UWP_BLOCK_TELEMETRY=0` | Let apps reach `signals.minecraft.net` and `self.events.data.microsoft.com`, the telemetry servers Minecraft reports to. By default these names don't resolve in any app |
| `WINE_UWP_WEB_BLOCK=name;name` | More web addresses web views refuse (a name matches its subdomains), added to the built-in telemetry list; `0` refuses nothing |
| `WINE_UWP_WEB_USER_AGENT=...` | The user agent web views send and report (default: Windows' WebView's) |
| `WINE_UWP_WEBVIEW2=package` | Leave WebView2 to the app's own library instead of wine-pogue's |
| `WINE_UWP_ELECTRON=/path/folder` | Use another Electron: an unpacked official Linux build. Nothing is downloaded then |
| `WINE_UWP_ADS=local` | Answer the Unity ad SDK of Microsoft's casual games in the process, as before: a rewarded video counts as watched at once and banners stay empty, with no ad shown |
| `WINE_UWP_NO_MICROPHONE=1` | The app sees a computer without a microphone (its audio capture fails, as on Windows without one). Set for Forza Horizon 3 in its `apps/` file: its voice chat ends the game when the sign-in to its servers fails |
| `WINE_REPORT_HOSTNAMES=1` | Report the PC's real IP addresses to the app (off by default) |
| `WINEBOOT_HIDE_DIALOG=1` | Make or update a prefix without the window Wine shows meanwhile (Pogue sets it when it makes its prefixes ahead of time) |
| `WINEDEBUG=-all` | Turn off logging (a release logs errors only; a build from source also logs fixmes and the WinRT channel; `WINEDEBUG=err+all,fixme+all,+twinapi` gives a release the full log) |
| `UWP_WRAPPER="mangohud gamemoderun"` | In Pogue, a command to start the game's Wine through, such as MangoHud or GameMode (other launchers have their own setting for this) |

Set these per game in Pogue's options for the game (they are kept in `~/.local/share/wine-pogue/apps/<package name>.env`), or as environment variables in Lutris or Heroic. They win over the defaults in the runner's copy of [`apps/<package name>.conf`](apps). The wiki's [Options](https://github.com/geoffwoollams/wine-pogue/wiki/Options) page groups them by what they do, with examples.

## Saves and settings

Local files and settings are written where Windows would put them, inside the prefix: `drive_c/users/<you>/AppData/Local/Packages/<package family name>/` (`LocalState` for the app's files, `Settings` for its settings store). Xbox connected storage is kept there too, under `LocalState/XboxGameSaves/<service config id>/<container>/<blob>`, because there is no Xbox Live to sync it to. They persist between runs; back that folder up if you care about it. The package family name is made the way Windows makes it (the name, then the publisher id: a base 32 hash of the manifest's publisher), so the `LocalState` of an app copied from a Windows install goes in unrenamed. In Pogue, a game's saves are in its prefix (shown in the game's sidebar), or in the version's own folder for a version kept side by side.

## Troubleshooting

In Pogue, a game's sidebar has **Last log**, **Crash backtrace** (after a crash) and **Copy problem report** (the versions, the end of the log and the backtrace, ready to paste into a bug report). The logs are kept in `~/.local/share/wine-pogue/logs/`, and the last line says how the game exited. In Lutris or Heroic, use the launcher's own log for the game. More in the wiki: [Reporting problems](https://github.com/geoffwoollams/wine-pogue/wiki/Reporting-problems) (full logs, debug channels and what to put in an issue).

## Thanks

Thank you first to the developers of **[Wine](https://www.winehq.org)**: everything here is built on their decades of work.

And to the people behind the other major parts that aren't our own:

- **[GE-Proton](https://github.com/GloriousEggroll/proton-ge-custom)**: the FFmpeg media backend (ported from its video rework) and its later media fixes, controller and keyboard fixes, game fixes (Max Payne, Return to Krondor, Assetto Corsa, Star Citizen, MapleStory, and the `WINE_DDRAW_MAXGAMETICKS` and `WINE_CURSOR_SCALE` options), vkd3d-proton's D3D12 DLLs and the `wintypes.dll` and `windows.storage.dll` the runners ship.
- **[xodus-gaming/wine](https://github.com/xodus-gaming/wine)**: the layout of the Microsoft Game Development Kit's runtime interfaces, which our GDK game support (`xgameruntime.dll`, for GDK builds of Minecraft) is written against.
- **[DXVK](https://github.com/doitsujin/dxvk)** and **[vkd3d-proton](https://github.com/HansKristian-Work/vkd3d-proton)**: Direct3D 10 and 11, and Direct3D 12, on Vulkan.
- **[dynarmic](https://github.com/azahar-emu/dynarmic)**, with xbyak, oaknut, mcl, fmt, robin-map and Boost: the ARM JIT that runs phone apps' 32-bit ARM code (oaknut is its ARM64 code generator, for ARM64 hosts).
- **[FEX](https://github.com/FEX-Emu/FEX)**, as built in GE-Proton's ARM64 release: runs 32-bit and 64-bit x86 Windows programs on ARM64 Linux hosts.
- **[LLVM](https://llvm.org)** and **[llvm-mingw](https://github.com/mstorsjo/llvm-mingw)**: the ARM64 build's Windows-side compiler, and the libc++, libunwind and compiler-rt libraries built into its ARM JIT.
- **[DOSBox-X](https://dosbox-x.com)**: DOS games, in [our own build](https://github.com/geoffwoollams/dosbox-x-pogue); the `crt-lottes-flat` shader gives them their CRT picture.
- **[FFmpeg](https://ffmpeg.org)** and **[dav1d](https://code.videolan.org/videolan/dav1d)**: audio and video decoding.
- **[Electron](https://www.electronjs.org)**: web pages in apps (WebView, WebView2, WebBrowser, Internet Explorer's control).
- **[OpenAL Soft](https://openal-soft.org)**: 3D sound for games that expect OpenAL.
- **[FluidSynth](https://www.fluidsynth.org)** (in Wine) and the **GeneralUser GS** SoundFont: MIDI music.
- **[OpenH264](https://www.openh264.org)** (Cisco): software video recording.
- **[SteamGridDB](https://www.steamgriddb.com)** and its contributors: the icons, covers and banners of Pogue's list of known games.
- **[Luigi Auriemma](https://aluigi.altervista.org)**: the GameSpy game key list (from his `gslist`) that our offline GameSpy server lists use.

Their licences are listed below and their notices are in [`licences/`](licences/).

## Licences

Everything in a release is free software, and a release contains no Microsoft software and no app files. Framework packages (the VC++ runtime, .NET Native, WinUI) and the .NET Core runtime come from your own copies or Microsoft's public downloads at setup time and are never redistributed here.

This repository's own work is licensed under the **GNU LGPL 3 or later** (the patches to Wine, OpenAL Soft and dynarmic, the Windows Phone runtime and the web engine's scripts) and the **GNU GPL 3 or later** (everything else of ours), with one additional term under section 7(b) of the GPL 3: the attribution **"Based on wine-pogue by Geoff Woollams, https://github.com/geoffwoollams/wine-pogue"** must be kept in every copy, modified version and work based on it, in its source (the [NOTICE](NOTICE) file), in the documentation or licence files of its binaries, and among the legal notices of any user interface that shows them. See [NOTICE](NOTICE), [LICENCE](LICENCE) (LGPL 3) and [COPYING](COPYING) (GPL 3). Wine, DXVK and the other parts keep their own licences.

| Part | Licence |
|---|---|
| Wine itself | LGPL 2.1 or later |
| The patches in `patches/wine/`, `patches/openal/` and `patches/dynarmic/`, the Windows Phone runtime (`phone/`) and the web engine's scripts (`webengine/`) | LGPL 3 or later, plus the attribution term in [NOTICE](NOTICE) |
| The scripts, tests, docker files, lists and app settings in this repository | GPL 3 or later, plus the attribution term in [NOTICE](NOTICE) |
| DXVK `dxgi.dll`, `d3d11.dll`, `d3d10core.dll` and the patches in `patches/dxvk/` | zlib |
| vkd3d-proton `d3d12.dll`, `d3d12core.dll` and Wine's `wintypes.dll`, `windows.storage.dll` (from GE-Proton) | LGPL 2.1 or later |
| FFmpeg (linked into `winedmo.so`, built without its GPL parts) | LGPL 2.1 or later |
| dav1d (AV1 decoding, linked into `winedmo.so`) | BSD 2-clause |
| OpenAL Soft `openal32.dll`, `soft_oal.dll` | LGPL 2 or later |
| dynarmic and its parts (xbyak, oaknut, mcl, fmt, robin-map), in `wowarmhw.dll` | 0BSD, BSD 3-clause, MIT and Boost |
| Electron, with Chromium (`share/wine/electron`) | MIT, BSD and others |
| ARM64 runner only: FEX `libarm64ecfex.dll` and `libwow64fex.dll` (from GE-Proton) | MIT |
| ARM64 runner only: LLVM's libc++, libc++abi, libunwind and compiler-rt in `wowarmhw.dll` | Apache 2.0 with LLVM Exceptions |

A patched Wine build combines Wine (LGPL 2.1 or later) with the patches (LGPL 3 or later), so the build as a whole is under the LGPL 3 or later, which Wine's "or later" allows.

This is not legal advice. The LGPL and GPL require that anyone who gets the binaries can get the matching source; the release's `SOURCE.txt` and bundled `source/` folder do that.
