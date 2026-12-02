# Per-app settings

`apps/<package name>.defaults` (the `Identity Name` in the app's `AppxManifest.xml`) holds the environment variables an app needs, one `NAME=value` per line (`#` starts a comment). Wine reads it itself when the app starts, however it is started: by `run-app.sh`, UWP Launcher, or a launcher such as Lutris or Heroic using wine-uwp as its runner (the runner carries a copy in `share/wine/uwp/apps/`). A variable already set, by you or the launcher, wins over the file. `WINEDLLOVERRIDES=...` lines add DLL overrides for the DLLs your own `WINEDLLOVERRIDES` doesn't name.

Common ones: `WINE_APP_STORE_ID`, the app's Store ID when its manifest lacks it. `WINE_APP_STORE_PACKAGES` lists an app's free add-ons (DLC) as `StoreId:InAppOfferToken:Kind` entries separated by `;` (Kind is `Durable` or `Consumable`, default `Durable`); they are reported as owned. `WINE_UWP_OFFLINE=1` and `WINE_UWP_BLOCK_NET=1` make an app play offline (see the Microsoft casual games' files here). `WINE_MESSAGEDIALOG_AUTO=<button>` answers a start-up warning dialog (the start of a button's label, or several separated by `;`, tried in turn: `Continue;Close`).

`apps/<package name>.conf` is shell that `run-app.sh` sources before it starts the app, for what a list of variables can't do (Minecraft's player name in its `options.txt`). Nothing here is required for an app to start.
