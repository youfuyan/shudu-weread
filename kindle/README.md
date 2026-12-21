# 书渡 Kindle 插件 K1

[下载完整安装包](https://github.com/youfuyan/shudu-weread/releases/download/kindle-k1/weread.koplugin-shudu-k1.zip) · [SHA-256](https://github.com/youfuyan/shudu-weread/releases/download/kindle-k1/weread.koplugin-shudu-k1.zip.sha256) · [发行记录](https://github.com/youfuyan/shudu-weread/releases) · [English](https://github.com/youfuyan/shudu-weread/blob/main/README.en.md#kindle-plugin)

适用于已经能运行 **KOReader** 的 Kindle。只用插件时，电脑只负责解压和复制文件，无需安装书渡桌面端、.NET、WSL 或 Docker。插件无法直接装到 Kindle 原生书库。

K1 基于 [WeRead v1.0.0](https://github.com/pengcw/weread2.koplugin/releases/tag/v1.0.0)。保留单本阅读与下载，加入书架多选、两本并发、全屏二维码、失效登录识别和待上传进度保护。登录修复已在 Kindle Oasis 第十代、KOReader v2026.07.1 上验证。其他设备的显示和网络行为可能不同。

## 全新安装

1. 下载 **`weread.koplugin-shudu-k1.zip`**，解压到电脑。Windows 可右键「全部解压缩」，Mac 可双击 ZIP。选择含有 `main.lua`、`_meta.lua`、`weread/` 和 `SHUDU-VERSION.txt` 的 `weread.koplugin` 文件夹。GitHub 的 **Source code** 压缩包是构建源码。
2. 完全退出 Kindle 上的 KOReader，用数据线接电脑。Windows 打开 Kindle 盘，macOS 打开 Finder 的 Kindle 卷。进入 `koreader/plugins/`。如已存在 `weread.koplugin`，请转到下方升级步骤。
3. 把解压出的 **整个 `weread.koplugin` 文件夹** 复制进去。请保留原来的 `plugins` 目录及其他插件。复制结束后检查下面的目录结构。
4. 在电脑安全弹出 Kindle，拔线后打开 KOReader，连接 Wi-Fi。点击顶部扳手图标 → **微信读书**。

```text
Kindle/
└── koreader/
    └── plugins/
        └── weread.koplugin/
            ├── main.lua
            ├── _meta.lua
            ├── SHUDU-VERSION.txt
            ├── fonts/
            └── weread/
```

最重要的检查是 `koreader/plugins/weread.koplugin/main.lua` 直接存在。不要多套一层 ZIP 文件名目录或同名插件目录。

## 从旧版升级

1. 等待下载和同步结束，记下正在读的章节和位置，完全退出 KOReader，再连接 USB。若设备上有未同步进度，先做备份。
2. 在电脑建立一个带日期的**私有备份目录**，按下表复制原文件。账号设置可能含登录凭据，请勿公开或提交到 Git。
3. 核对备份可读。将旧的 `koreader/plugins/weread.koplugin` 文件夹移出 `plugins/`，保留在电脑上。然后复制新包中的完整 `weread.koplugin`。避免直接合并目录，以免遗留旧模块。两版不要同时启用。
4. 确认 `SHUDU-VERSION.txt` 第一行是 `Shudu Kindle K1`。安全弹出，重新打开 KOReader，检查「本地书架」、单本阅读、扫码与进度。已有有效登录可继续用。旧版配置格式不同或登录过期时，使用原账号重新扫码。

| 设备上的位置 | 升级时如何处理 |
| --- | --- |
| `koreader/plugins/weread.koplugin/` | 备份后替换这一项 |
| `koreader/settings/weread.lua` 和存在的 `.old` 副本 | 备份并保留，里面有登录状态、设置及图书索引 |
| `koreader/settings/collection.lua` 和存在的 `.old` 副本 | 备份并保留，里面有 KOReader 合集 |
| `koreader/weread/` | 备份并保留，包含书架数据库、默认缓存和阅读状态 |
| 自定义下载目录及相应的 `.sdr` 阅读记录 | 如有，请按实际位置备份并保留 |

**以后升级请从[书渡 Releases](https://github.com/youfuyan/shudu-weread/releases) 选 Kindle 版本。** 插件内置的「检查更新」仍连接上游，直接安装上游版本可能覆盖书渡功能。内置版本号保留上游的 `1.0.0`，书渡版本以 `SHUDU-VERSION.txt` 为准。更新桌面端不会自动改动 Kindle。

## 登录、下载和同步

- **首次登录**　手机打开微信读书 App → 我 → 设置 → 微信读书 Skill → 获取 API Key，确认已开通。Kindle 进入「工具 → 微信读书 → 微信扫码登录」，用手机微信扫码并确认。无需在电脑或聊天中提供 Cookie、二维码或 API Key。
- **重新登录**　「微信读书 → 设置 → 账号管理 → 微信扫码登录」始终可用。登录后可在「账号状态」检查 Cookie 与官方 API Key 是否均为「已配置」。API Key 单独存在时，部分书架操作仍可用，上传进度需要有效的登录会话。无需清除账号或书库。
- **多选下载**　进入「微信读书 → 书架 → 书籍 → 多选下载」，勾选书籍，点「下载（数量）」。最多同时下载两本。已完成的整本会跳过，失败书籍可单独重试。单本下载仍可照常使用。
- **从电脑传书**　退出设备上的 KOReader 后连接 USB。在书渡桌面端选择「同步到 Kindle」，完成后安全弹出。重新进入 KOReader → 微信读书 → 本地书架。
- **核对进度**　打开一本微信读书图书，点「微信读书 → 立即同步进度」。出现冲突时先比较百分比。Kindle 位置正确就选「保留 KOReader 进度」并确认上传结果，手机位置正确就选「使用微信读书进度」。不同排版可能有位置偏差。
- **自动同步**　可在「微信读书 → 设置 → 进度管理」中按需启用「打开时拉取进度」和「关闭时上传进度」。如果登录过期，插件保留待上传位置。请重新扫码后对原书执行一次「立即同步进度」，核对结果。

## 排查和回退

| 现象 | 建议操作 |
| --- | --- |
| 工具里没有微信读书 | 检查目录层级以及 KOReader 的插件管理是否已启用。完全退出再打开 KOReader。 |
| 只显示旧账号，或二维码被遮挡 | 核对 K1 版本文件，确认只有一份插件在使用。退出旧界面，从「设置 → 账号管理」重新扫码。 |
| 手机确认成功但没有 API Key | 确认手机开通 Skill 的账号与扫码账号相同，重新生成登录二维码。 |
| Cookie 缺失，进度上传失败 | 登录状态已不完整，使用原账号重新扫码，再同步当前书。书渡无法延长服务端已失效的会话。 |

如新版无法使用，退出 KOReader，连接 USB，只将新版插件文件夹移出 `plugins/`，把电脑上保存的旧插件文件夹放回原位并恢复原名。先保留最新的设置和书籍，避免旧备份覆盖新进度。安全弹出后重新打开 KOReader。仅在确认数据文件受损时，另存当前副本后再按需恢复对应文件。

## 校验安装包（可选）

将 ZIP 和同名 `.sha256` 文件放到同一目录。Windows PowerShell 中运行以下命令，比较两行哈希值，忽略大小写。

```powershell
(Get-FileHash .\weread.koplugin-shudu-k1.zip -Algorithm SHA256).Hash
Get-Content .\weread.koplugin-shudu-k1.zip.sha256
```

在 macOS 终端运行以下命令，结果应显示 `OK`。

```bash
shasum -a 256 -c weread.koplugin-shudu-k1.zip.sha256
```

## 维护与许可

在[书渡源码仓库](https://github.com/youfuyan/shudu-weread)根目录运行 `python3 kindle/build.py`，或在 Windows 运行 `py -3 kindle/build.py`。需要 Python 3.10 或更高版本。输出位于 `dist/kindle/`。用 `--upstream 路径` 可指定已下载的上游 v1.0.0 ZIP，构建时仍会校验 SHA-256。两处 `overlay` 仅含修改后的部分模块，安装请使用生成的完整 ZIP。

在 Linux 或 WSL 解出 KOReader v2026.07.1 x86_64 AppImage 后，运行 `bash kindle/test.sh /path/to/squashfs-root/usr/lib/koreader`。测试使用隔离配置、模拟账号和本机回环请求，从生成的 ZIP 加载插件。

遵循 AGPL-3.0-only。版权和变更记录见安装包中的 `LICENSE`、`NOTICE`、`fonts/LICENSE` 及[依赖说明](https://github.com/youfuyan/shudu-weread/blob/main/THIRD_PARTY.md)。请尊重上游关于个人学习与研究用途的说明，遵守服务条款，仅使用有权访问的内容。
