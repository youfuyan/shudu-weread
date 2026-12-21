# Shudu · WeRead to Kindle

[中文说明](README.md) · [Kindle plugin K1](https://github.com/youfuyan/shudu-weread/releases/download/kindle-k1/weread.koplugin-shudu-k1.zip) · [Desktop source ZIP](https://github.com/youfuyan/shudu-weread/archive/refs/heads/main.zip) · [Test runs](https://github.com/youfuyan/shudu-weread/actions)

Shudu runs a Chinese-language web interface on your computer. Sign in by QR code, select books from your WeRead shelf, track up to two simultaneous downloads and copy verified EPUBs to the WeRead local shelf in KOReader. The reader runs in the background.

## Kindle plugin

K1 runs independently on a Kindle with KOReader already installed. You only need a computer to extract and copy the plugin. It supports individual books, multi-selection and two concurrent downloads. It also restores the QR sign-in option when a session expires, repaints the entire QR screen and keeps a pending reading position if an upload requires a new login.

### Install

1. Download [weread.koplugin-shudu-k1.zip](https://github.com/youfuyan/shudu-weread/releases/download/kindle-k1/weread.koplugin-shudu-k1.zip) and extract it on your computer. GitHub's automatic source archives contain the build inputs. The [SHA-256 file](https://github.com/youfuyan/shudu-weread/releases/download/kindle-k1/weread.koplugin-shudu-k1.zip.sha256) is available for verification.
2. Exit KOReader completely and connect the Kindle by USB. Copy the extracted **weread.koplugin** folder into `koreader/plugins/`. Check that `koreader/plugins/weread.koplugin/main.lua` exists without an extra folder level. If you already have the plugin, follow the upgrade steps below first.
3. Eject the device safely, start KOReader and connect to Wi-Fi. Enable WeRead Skill in the phone app under **Me → Settings → WeRead Skill → Get API Key**. On the Kindle choose **Tools → WeRead → QR code login** and scan with WeChat.
4. Try **Bookshelf → Books → Multi-select**. Open a book and select **Sync progress now**. Check both percentages before resolving conflicts. Choose **Keep KOReader progress** to upload your Kindle position or **Use WeRead progress** to apply the cloud position.

### Upgrade or roll back

1. Let downloads and sync finish. Exit KOReader, connect USB and make a private backup of the old plugin folder, `koreader/settings/weread.lua`, `koreader/settings/collection.lua`, any corresponding `.old` files, `koreader/weread/`, custom cache directories and reading sidecars. Settings may contain credentials.
2. Move the old plugin outside the plugins directory. Copy the complete new folder into its place. Keep settings, databases, books and reading state intact. Verify that `SHUDU-VERSION.txt` reads `Shudu Kindle K1`. The built-in version still identifies upstream v1.0.0.
3. Eject the Kindle, reopen KOReader and check **Local bookshelf**. If the cookie is missing, sign in again through **Settings → Account management → QR code login**, using the same account. Retry sync on the original book.
4. To roll back, exit KOReader and swap the plugin folder for your backup. Keep the latest personal data. Get future builds from [Shudu Releases](https://github.com/youfuyan/shudu-weread/releases). The built-in updater follows upstream and can replace Shudu modifications. Desktop upgrades leave the Kindle installation alone.

## Desktop companion

![Shudu with fictional sample books and a mock USB volume](docs/preview.png)

## Run from source

Download and extract the [desktop source ZIP](https://github.com/youfuyan/shudu-weread/archive/refs/heads/main.zip) or run `git clone https://github.com/youfuyan/shudu-weread.git`. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) for your CPU. Use a terminal in the folder containing `Shudu.csproj`. First launch downloads version-pinned, SHA-256 verified [dependencies](THIRD_PARTY.md). Keep the launcher running while using the browser.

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

The host in `src/` controls a single worker through inherited pipes. `web/` contains static HTML, inline CSS and JavaScript. The code in `worker/` translates commands and progress reports. `overlay/` contains the shared batch changes. The catalogue build script is optional and requires Node.js. The CI workflow checks the host on Windows and macOS, and exercises the Linux Docker worker on amd64 and arm64. No real account or Kindle is required for tests.

Use Python 3.10+ to run `python3 kindle/build.py` from the repository root. It verifies the pinned upstream archive and applies the shared modules and `kindle/overlay/` to produce a complete ZIP and checksum in `dist/kindle/`. For offline builds pass `--upstream path/to/weread.koplugin-v1.0.0.zip`. On Linux or WSL, run `bash kindle/test.sh /path/to/squashfs-root/usr/lib/koreader` with the extracted KOReader v2026.07.1 Linux x64 AppImage. The [Kindle workflow](.github/workflows/kindle.yml) tests the resulting ZIP before publishing tagged releases.

Licensed under [AGPL-3.0-only](LICENSE). See [component credits and checksums](THIRD_PARTY.md).
