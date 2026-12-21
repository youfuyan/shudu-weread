# Shudu · WeRead to Kindle

[中文说明](README.md) · [Download ZIP](https://github.com/youfuyan/shudu-weread/archive/refs/heads/main.zip) · [Test runs](https://github.com/youfuyan/shudu-weread/actions)

Shudu runs a Chinese-language web interface on your computer. Sign in by QR code, select books from your WeRead shelf, track up to two simultaneous downloads and copy verified EPUBs to the WeRead local shelf in KOReader. The reader runs in the background.

![Shudu with fictional sample books and a mock USB volume](docs/preview.png)

## Run from source

Download and extract the ZIP or run `git clone https://github.com/youfuyan/shudu-weread.git`. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) for your CPU. Use a terminal in the folder containing `Shudu.csproj`. First launch downloads version-pinned, SHA-256 verified [dependencies](THIRD_PARTY.md). Keep the launcher running while using the browser.

### Windows

1. Install [WSL 2](https://learn.microsoft.com/windows/wsl/install) with `wsl --install -d Ubuntu-22.04` in an elevated PowerShell if needed. Finish the Ubuntu first-run setup and restart if prompted.
2. Inside Ubuntu run `sudo apt update && sudo apt install -y ca-certificates libcurl4 libmd0 libstdc++6 util-linux`.
3. Double-click **Start.cmd**. To select a different installed Ubuntu distribution, set `$env:SHUDU_WSL_DISTRO = "Ubuntu"` in PowerShell and run `.\Start.cmd` in the same shell.

### macOS

1. Install and start [Docker Desktop](https://docs.docker.com/desktop/setup/install/mac-install/). Select ARM64 on Apple silicon or x64 on Intel.
2. Run `bash Start.command` in Terminal. The first launch builds an Ubuntu worker image locally. Docker needs access to the Shudu profile in your home directory. The host handles USB and the browser.

## First transfer

1. On the phone, enable **WeRead → Me → Settings → WeRead Skill → Get API Key**. Click **登录微信读书**. Use WeChat to scan the QR code and confirm. Enter any requested one-time code on the local page. No API key needs to be pasted into the browser.
2. Select titles and click **下载所选**. With **整本 EPUB 优先** enabled, Shudu searches personal DRM-free EPUBs added using **添加 EPUB**, then its offline Project Gutenberg catalogue. Individual files may be up to 400 MB. A candidate must match the author, title, known edition data and ordered headings, and pass structural validation. If uncertain, the worker falls back to WeRead. Choosing **包含划线和想法** uses the plugin's original source for annotations.
3. Exit KOReader on your Kindle. Connect one USB mass-storage device with KOReader and the compatible WeRead plugin already installed. The host checks for `documents/`, `koreader/koreader.sh` and `koreader/plugins/weread.koplugin/main.lua`. MTP-only devices are unsupported.
4. Under **可同步**, choose the finished books and click **同步到 Kindle**. Keep the browser open until copying finishes. Safely eject the device, start KOReader and select **Tools → WeRead → Local bookshelf**. **补登记到本地书架** can register an older transfer with an identical SHA-256 digest on both sides.

Closing the browser leaves active downloads running. Relaunch the script to reopen the page. Use **退出** to close an idle session. Idle sessions expire after about eight minutes without web requests.

## Privacy and recovery

The HTTP service binds to loopback with a per-session secret. The WeRead plugin stores login state and books on your computer. Keep the local link and data directory private. Windows uses `%LOCALAPPDATA%\ShuduWeRead`. macOS uses `~/Library/Application Support/ShuduWeRead`. Older desktop installations remain separate. Service access depends on your account and upstream availability. Only transfer material you have the right to use.

USB sync validates the copy and updates book metadata, the WeRead book table and the KOReader collection. It preserves conflicting versions and reading progress. Before editing existing index files the app saves encrypted copies under `index-backups/`. Keep `index.key` with your private data. To export a backup after shutting down the app, use `dotnet run -c Release -- --recover "timestamp/koreader/settings/weread.lua.backup"` with the actual relative path. The adjacent `.recovered` file can contain credentials. Review and protect it. Recovery never writes directly to a device.

## Development

| Command | Purpose |
| --- | --- |
| `dotnet build -c Release` | Build the host and embed the UI, reader bridge and catalogue |
| `dotnet run -c Release -- --test` | Offline package, matching, index, HTTP, backup and simulated volume tests |
| `dotnet run -c Release -- --smoke` | Real headless KOReader with synthetic service responses, parallel jobs, a controlled failure and mock USB registration |
| `dotnet run -c Release -- --prepare` | Fetch and verify worker assets in the normal profile without launching the UI |

The host in `src/` controls a single worker through inherited pipes. `web/` contains static HTML, inline CSS and JavaScript. The code in `worker/` translates commands and progress reports. `overlay/` contains the desktop plugin changes. The catalogue build script is optional and requires Node.js. The CI workflow checks the host on Windows and macOS, and exercises the Linux Docker worker on amd64 and arm64. No real account or Kindle is required for tests.

Licensed under [AGPL-3.0-only](LICENSE). See [component credits and checksums](THIRD_PARTY.md).
