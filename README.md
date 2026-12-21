# 书渡 Shudu

[![Windows · macOS · Docker](https://github.com/youfuyan/shudu-weread/actions/workflows/test.yml/badge.svg)](https://github.com/youfuyan/shudu-weread/actions/workflows/test.yml)
[English](README.en.md) · [下载源码 ZIP](https://github.com/youfuyan/shudu-weread/archive/refs/heads/main.zip) · [依赖与许可](THIRD_PARTY.md)

在电脑浏览器里扫码登录微信读书，勾选书籍、查看下载进度，再用 USB 把书送到 Kindle 的 **KOReader → 微信读书 → 本地书架**。KOReader 在电脑后台运行，所有日常操作都在同一个本机网页里完成。

![书渡 3.0 示例，展示整本匹配、逐章回退和模拟设备同步](docs/preview.png)

*图中是自动化测试用的 12 本虚构书籍和模拟设备。界面语言为中文。*

## 开始前

- 下载并解压上方 ZIP，进入包含 `Shudu.csproj` 的文件夹。也可以运行 `git clone https://github.com/youfuyan/shudu-weread.git`。
- 两个平台都需要 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。请选择 SDK，运行时包单独安装无法编译源码。支持 x64 和 ARM64，架构应与系统一致。
- 只在电脑选书、下载时可以不接 Kindle。USB 同步需要已经安装 **KOReader 和兼容的微信读书插件** 的 Kindle，电脑能看到盘符或 Finder 卷。仅通过 MTP 连接的设备暂不支持。书渡不安装或替换设备端插件。
- 首次登录需要账号可使用微信读书 Skill。请只处理自己获准阅读、下载和传输的内容。书渡是非官方项目，服务可用性取决于账号、网络和上游接口。

## Windows

1. 安装上述 SDK 和 [WSL 2](https://learn.microsoft.com/windows/wsl/install)。已有 `Ubuntu-22.04` 的用户可以直接使用。在管理员 PowerShell 中可用下列命令安装发行版。

   ```powershell
   wsl --install -d Ubuntu-22.04
   ```

2. 按系统提示完成重启和 Ubuntu 的首次用户设置。在 **Ubuntu 终端**安装运行库。

   ```bash
   sudo apt update
   sudo apt install -y ca-certificates libcurl4 libmd0 libstdc++6 util-linux
   ```

3. 双击 **`Start.cmd`**。日后仍用这个文件启动。若发行版名称不同，先运行 `wsl -l -v` 确认，再在项目目录的 PowerShell 中运行以下命令，按需改名。

   ```powershell
   $env:SHUDU_WSL_DISTRO = "Ubuntu"
   .\Start.cmd
   ```

## macOS

1. 安装上述 SDK 和 [Docker Desktop](https://docs.docker.com/desktop/setup/install/mac-install/)，打开 Docker Desktop，等引擎启动。在 Apple 芯片 Mac 上请选择 ARM64 版，在 Intel Mac 上请选择 x64 版。
2. 在项目目录打开终端，运行下面的命令。也可以双击有执行权限的 **`Start.command`**。

   ```bash
   bash Start.command
   ```

3. Docker 只承载后台阅读器，USB 由 macOS 端程序访问。首次运行会在本机构建 Linux 镜像。请允许 Docker 访问用户目录中的书渡数据文件夹，USB 设备需要出现在 `/Volumes` 下。

首次启动会从 GitHub 下载并核对 [KOReader 和插件发布包的 SHA-256](THIRD_PARTY.md)。请等浏览器自动打开。启动脚本的终端可最小化，运行期间请保持打开。网页地址只在当前电脑有效，勿分享。

## 从扫码到打开第一本书

1. 手机打开 **微信读书 → 我 → 设置 → 微信读书 Skill → 获取 API Key**，完成开通。网页点「登录微信读书」，用手机微信扫码并确认。若手机提示验证码，在本机网页输入。无需向他人发送密钥。
2. 在「我的书架」搜索书名或作者，勾选一本或多本，点「下载所选」。最多同时处理两本。进度区显示每本书的来源、进度和失败原因。停止一批会保留已完成文件。
3. 完全退出 Kindle 上的 KOReader，使用数据线连接一台设备。在「可同步」里勾选书籍，确认「我的设备」显示正确的卷，点「同步到 Kindle」。等同步结束后安全弹出。
4. 在 Kindle 打开 **KOReader → 工具 → 微信读书 → 本地书架**（WeRead → Local bookshelf）。如以前传过文件但书架缺记录，可以在电脑点「补登记到本地书架」。仅当两端书籍哈希一致时才会补登记。

关闭网页标签后本批下载继续。再次启动脚本可以返回。后台空闲且约 8 分钟没有网页请求会退出，也可以在网页点「退出」。USB 同步时请保持网页打开。

## 整本 EPUB 优先

| 选项 | 处理方式 |
| --- | --- |
| 默认开启 | 先查「添加 EPUB」保存的个人书源，再查随附的 [Project Gutenberg 书目](https://www.gutenberg.org/ebooks/offline_catalogs.html)。候选不合适时回到微信读书逐章流程。 |
| 包含划线和想法 | 使用微信读书插件获取正文和批注，避免外部版本的位置偏差。 |
| 关闭整本优先 | 直接使用插件原有下载和网络流程。 |

个人来源支持有使用权的无加密 EPUB，单个文件最多 400 MB。自动匹配会核对书名、作者、已知 ISBN、出版社、译者、章节顺序和资源完整性。公开目录含 78,441 条文本书目，其中 435 条标为中文。只向镜像请求候选书目的数字编号，中文商业版本命中率有限。整本匹配无法保证逐字一致，进度位置也可能不同。逐章下载速度仍取决于章节数和服务响应。

## 数据与恢复

| 系统 | 独立数据目录 |
| --- | --- |
| Windows | `%LOCALAPPDATA%\ShuduWeRead` |
| macOS | `~/Library/Application Support/ShuduWeRead` |

- 书渡仅监听 `127.0.0.1`。桌面端的插件配置、登录状态、缓存、手动配对文件和个人书源保存在该目录。请保护整个目录，尤其是 `profile/`、`index.key` 和 `desk.url.txt`。公开版使用全新配置，不导入旧版本的账号或下载。
- 同步时校验 EPUB 的 SHA-256，保留冲突版本。书渡会写入书籍缓存、`metadata.json`、`koreader/settings/weread.lua` 的书籍索引以及 `collection.lua` 的微信读书合集。不会覆盖 `reading_state.json`。索引格式异常时暂停写入。
- 修改已有索引和元数据前，原文件会加密备份到 `index-backups/`。密钥 `index.key` 保存在同一电脑的数据目录。请一起妥善保管。恢复时先退出书渡，在项目目录运行以下命令，将示例路径替换为相对于 `index-backups` 的真实路径。

  ```bash
  dotnet run -c Release -- --recover "时间戳/koreader/settings/weread.lua.backup"
  ```

  命令只在备份旁生成 `.recovered` 明文文件。它可能包含登录信息。先核对日期与内容，保留设备当前副本，再按需手动恢复。更新程序时只需替换源码目录。

## 常见问题

| 现象 | 检查方法 |
| --- | --- |
| 手机扫码成功，网页仍提示 Skill | 确认扫码账号已经在微信读书 App 开通 Skill，再刷新二维码。 |
| 后台未就绪 | Windows 检查 `wsl -l -v`。Mac 检查 `docker info`。如果首次下载中断，重新启动脚本即可重试。 |
| 看不到设备 | 退出设备端 KOReader，确认数据线和挂载状态。根目录需同时有 `documents/`、`koreader/koreader.sh` 和 `koreader/plugins/weread.koplugin/main.lua`。多台匹配时只保留一台。 |
| 文件已传但书架不显示 | 安全弹出并重新打开 KOReader。确认为旧版传输时尝试「补登记」。遇到冲突或异常索引时请先保留原文件。 |

## 开发与验证

```bash
dotnet build -c Release
dotnet run -c Release -- --test
dotnet run -c Release -- --smoke
```

`--test` 离线检查本地网页、EPUB 版次、路径保护、模拟设备和备份恢复。`--smoke` 首次需联网下载运行环境，会启动真实的后台和本机服务，在隔离目录中用虚构书架测试并发、部分失败、整本匹配和模拟 USB 传输。两种测试都不读取个人书架或访问真实 Kindle。

`src/` 是 .NET 主程序，`web/` 是本机网页，`worker/` 是后台启动与通信代码，`overlay/` 包含电脑端插件改动。详见 [English technical notes](README.en.md) 和 [GitHub Actions](https://github.com/youfuyan/shudu-weread/actions)。

按 [AGPL-3.0-only](LICENSE) 发布。第三方来源、修改记录和依赖校验值见 [THIRD_PARTY.md](THIRD_PARTY.md)。
