# PluginSnatch

A Windows desktop app for searching audio plugins and software across multiple sources, resolving download links, and investigating site behavior with an embedded browser.

Built with **WPF**, **.NET 10**, and **WebView2**.

## Screenshots

### Multi-source search
Search one query across FileCR, Appstorrent.ru, 4download.net, and G-MEH — with per-source toggles and combined results.

![Multi-source plugin search](src/PluginSnatch.App/Assets/Main.png)

### Download link resolution
Expand any result to fetch direct mirrors (torrent, MediaFire, Google Drive, etc.) without opening each site manually.

![Download links for a plugin](src/PluginSnatch.App/Assets/Download.png)

### Site investigator
Debug sources with the built-in browser, network capture, and session logging.

![Investigator tab with event log](src/PluginSnatch.App/Assets/Investigator.png)

## Features

- **Multi-source search** — FileCR, Appstorrent.ru, 4download.net, G-MEH
- **Download link resolution** — fetch direct mirror links from result pages without manual clicking
- **Site investigator** — embedded browser with network capture and session logging for debugging sources
- **Modern UI** — dark glass-style interface with per-source theming

## Requirements

- Windows 10/11
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) (usually preinstalled on Windows 11)

## Build & run

```powershell
git clone https://github.com/ZynthZWorkZ/PluginSnatch.git
cd PluginSnatch
dotnet run --project src/PluginSnatch.App/PluginSnatch.App.csproj
```

## Publish (single-file)

```powershell
dotnet publish src/PluginSnatch.App/PluginSnatch.App.csproj `
  -c Release -r win-x64 --self-contained true `
  /p:PublishSingleFile=true `
  /p:IncludeNativeLibrariesForSelfExtract=true `
  /p:PublishReadyToRun=true
```

Output: `src/PluginSnatch.App/bin/Release/net10.0-windows/win-x64/publish/`

The `Assets/Extensions/` folder is copied next to the executable and is required at runtime for WebView2 extension loading.

## Project structure

```
PluginSnatch/
├── PluginSnatch.slnx
└── src/
    ├── PluginSnatch.App/       # WPF UI, WebView2, view models
    ├── PluginSnatch.Core/      # Search aggregator, shared models
    └── PluginSnatch.Sources/   # FileCR, 4download, G-MEH, Appstorrent
```

## Disclaimer

PluginSnatch is a search and link-resolution tool. It does not host or distribute software. Third-party sources may link to copyrighted material; users are responsible for complying with applicable laws and supporting software developers by purchasing legitimate licenses.

Investigation logs are saved locally under `%LOCALAPPDATA%\PluginSnatch\logs\`.

## License

No license specified yet. All rights reserved unless otherwise noted.
