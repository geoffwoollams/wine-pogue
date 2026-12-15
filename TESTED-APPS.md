# Tested apps

The apps and games tested with wine-pogue, by package type. Back to the [README](README.md).

✅ Playable · ⚠️ Partly works · ❌ Not yet

<!-- Each tested app goes in the section for its package type (from its manifest): UWP for Windows 10 and 11 (TargetDeviceFamily Windows.Universal or Windows.Desktop), GDK games (a MicrosoftGame.config), Windows 8 and 8.1 (OSMinVersion 6.2 or 6.3), WinUI 3 (Windows App SDK), Windows Phone 8.1 and Windows 10 Mobile (Windows.Mobile), Windows Phone 7 and 8.0 (.xap), Windows 3.x and DOS. Keep each status short: "Playable", or a few words on what works so far. -->

## UWP apps (Windows 10 and 11)

| | App | Status |
|---|---|---|
| ✅ | Minecraft for Windows (`Microsoft.MinecraftUWP`) | Playable, LAN games too. Tested: 1.21.114, 1.19.83, 1.16.221.1, 1.14.60.5, 1.0.0.16, 0.14.0.1 |
| ✅ | Halo Wars 2 (`Microsoft.HoganThreshold`) | Playable |
| ✅ | Gears of War 4 (`Microsoft.SpartaUWP`) | Playable |
| ✅ | Crackdown 3 (`Microsoft.48248D2C77101`) | Playable |
| ✅ | Forza Horizon 3 (`Microsoft.OpusPG`) | Playable. Loads for about three minutes after Continue, as its online services are gone |
| ✅ | Forza Motorsport 7 (`Microsoft.ApolloBaseGame`) | Playable |
| ✅ | Microsoft Solitaire Collection (`Microsoft.MicrosoftSolitaireCollection`) | Playable |
| ✅ | Microsoft Minesweeper (`Microsoft.MicrosoftMinesweeper`) | Playable |
| ✅ | Microsoft Sudoku (`Microsoft.MicrosoftSudoku`) | Playable |
| ✅ | Microsoft Mahjong (`Microsoft.MicrosoftMahjong`) | Playable |
| ✅ | Microsoft Ultimate Word Games / Wordament (`Microsoft.Studios.Wordament`) | Playable |
| ⚠️ | LEGO Ninjago: Skybound (`TheLEGOGroup.LEGONinjagoSkybound`) | The first level plays; starts every time (it crashed in about one start in four); not tested further |
| ⚠️ | Windows Calculator (`Microsoft.WindowsCalculator`) | Works; not yet stable |
| ⚠️ | Paint 3D (`Microsoft.MSPaint`) | Works; the text tool places its box in the wrong spot |
| ⚠️ | Windows Camera (`Microsoft.WindowsCamera`) | Takes photos and records video; not yet stable |
| ⚠️ | Media Player (`Microsoft.ZuneMusic`) | Plays files; the seek bar doesn't follow yet |
| ⚠️ | Weather (`Microsoft.BingWeather`) | Shows the forecast; not yet stable |
| ⚠️ | Microsoft News (`Microsoft.BingNews`) | Shows headlines and articles; some sites are slow |
| ❌ | Microsoft Jigsaw (`Microsoft.MicrosoftJigsaw`) | Menus work; puzzles don't finish loading yet |
| ❌ | FIFA Mobile Soccer (`ElectronicArtsMobile.FIFA17Mobile`) | Needs EA's servers, which are shut down |

## GDK games (Microsoft Game Development Kit)

| | App | Status |
|---|---|---|
| ✅ | Minecraft for Windows, GDK builds (`Microsoft.MinecraftUWP`) | Playable, signed in as your offline Xbox user (Marketplace and Realms don't work). Tested: 1.21.120.4 (the first GDK build), 1.21.124.2, 1.21.132.1, 1.26.33.1, 1.26.70.3 |

**Adding a GDK game.** Add the game folder (or zip) of a copy installed on Windows; the store's `.msixvc` downloads are encrypted. Get the version you want with [bedrock-downloader](https://github.com/geoffwoollams/bedrock-downloader), install it on Windows (`Add-AppxPackage -Path <file>.msixvc` in PowerShell; Minecraft needs no Microsoft account), disconnect the network and start it once, so it isn't updated. Windows keeps the files encrypted on the drive, so copy them out with Bedrock Downloader's [`gdk-export.ps1`](https://github.com/geoffwoollams/bedrock-downloader/blob/main/scripts/gdk-export.ps1) in PowerShell on that PC: `powershell -ExecutionPolicy Bypass -File gdk-export.ps1 -Zip` writes `C:\GDK-Export\Microsoft.MinecraftUWP_<version>.zip` (`-List` shows the GDK games installed, `-PackageName` picks another). Only one version can be installed at a time: export it before installing the next.

## Windows 8 and 8.1 apps

| | App | Status |
|---|---|---|
| ✅ | Asphalt 7: Heat (`GAMELOFTSA.Asphalt7HeatByGameloft`) | Playable |
| ✅ | Despicable Me: Minion Rush (`GAMELOFTSA.DespicableMeMinionRush`) | Playable |
| ✅ | Hydro Thunder Hurricane (`Microsoft.Studios.HydroThunderHurricane`) | Playable |
| ✅ | Jetpack Joyride (`HalfbrickStudiosPtyLtd.JetpackJoyride`) | Playable |
| ✅ | Project Spark (`Microsoft.Dakota`) | Playable |
| ✅ | Toca Kitchen (`TocaBocaAB.TocaKitchen`, ARM) | Playable. About one start in five fails; start it again |
| ✅ | Machinarium (`AmanitaDesign.Machinarium`, ARM) | The first scene plays; tested briefly |
| ⚠️ | Grand Theft Auto: San Andreas (`RockstarGames.GrandTheftAutoSanAndreas`) | Reaches the game's opening; tested briefly |
| ⚠️ | Sonic Dash (`SegaNetworksInc.56538047DFC80`) | A run plays; tested briefly |
| ⚠️ | Fruit Ninja (`HalfbrickStudiosPtyLtd.FruitNinja`, ARM) | A round plays; tested briefly |

## WinUI 3 apps (Windows App SDK)

| | App | Status |
|---|---|---|
| ⚠️ | Notepad (`Microsoft.WindowsNotepad`) | Typing works; the mouse doesn't reach its menus yet |
| ❌ | Paint (`Microsoft.Paint`) | Draws its toolbar only |

## Windows Phone 8.1 and Windows 10 Mobile apps

| | App | Status |
|---|---|---|
| ⚠️ | Candy Crush Saga (`king.com.CandyCrushSaga`, ARM) | The saga map and level 1 play |
| ⚠️ | Riptide GP2 (`VectorUnit.RiptideGP2`, ARM) | Races play; tilt steering with a controller's gyro, left stick or the arrow keys |

## Windows Phone 7 and 8.0 apps (`.xap`)

ARM games fail about one start in five; start them again.

| | App | Status |
|---|---|---|
| ✅ | Angry Birds | Playable |
| ✅ | Angry Birds Seasons | Playable |
| ✅ | Angry Birds Rio | Playable (tested: the menus and the first level, slinging birds with the mouse); its engine is Windows CE ARM code |
| ✅ | Cut the Rope | Playable |
| ✅ | Temple Run | Playable |
| ✅ | Subway Surfers | Playable |
| ✅ | PAC-MAN | Playable |
| ✅ | Plants vs. Zombies | Playable |
| ✅ | Angry Birds Space, Angry Birds Star Wars II | Playable: levels load and birds fly from the slingshot |
| ⚠️ | Halo: Spartan Strike | Plays with a touch screen, or a controller or the keyboard as its two thumbs (moving tested, firing not yet); the mouse only reaches the menus |
| ✅ | Cut the Rope: Experiments | Playable: cutting ropes finishes levels |
| ✅ | Mini Motor Racing | Races play, steered with the mouse or touch (its Wheel, Slider, Tank and Toggle controls; it has no tilt steering, so keys and controllers don't steer) |
| ✅ | Hitman GO | Playable (tested: the first level); drag Agent 47 along the lines with the mouse |
| ⚠️ | Bad Piggies | Menus and the first level's building screen (contraptions breaking apart no longer crash it); about one start in five draws parts of its picture black |
| ✅ | Asphalt 5 | Playable: races steer by tilting (the arrow keys or a controller's left stick) |
| ⚠️ | Assassin's Creed, Descent, Earthworm Jim | The first level plays; not tested further |
| ⚠️ | MONOPOLY | A game starts; not played through yet |
| ❌ | Angry Birds Go! | Needs its developer's servers, which are gone |
| ✅ | AC Pirates | Playable: the first mission sails |

## Windows 3.x and DOS games

| | App | Status |
|---|---|---|
| ✅ | Tyrian (DOS) | Playable |
| ✅ | Commander Keen 4 (DOS) | Playable |
| ✅ | SkiFree (Windows 3.x) | Playable |
| ✅ | Maxwell's Maniac (Windows 3.x) | Playable |
