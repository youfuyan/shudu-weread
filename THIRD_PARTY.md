# Components and modifications

Shudu includes an independent desktop companion and a Kindle plugin distribution. It is unaffiliated with Tencent, WeRead, Amazon, KOReader and Project Gutenberg. Product names belong to their respective owners.

## Source in this repository

* Shudu host, local web UI, reader bridge, tests and build scripts are provided under [AGPL-3.0-only](LICENSE).
* The Lua overlay derives from [pengcw/weread2.koplugin v1.0.0](https://github.com/pengcw/weread2.koplugin/releases/tag/v1.0.0), based on [finlater/weread.koplugin](https://github.com/finlater/weread.koplugin). The upstream copyright and license notice is preserved in [overlay/NOTICE](overlay/NOTICE). Please respect the upstream project's request to use the plugin for personal study and research.
* Changes dated 2026-12-20 include the parent queue and forked workers in `lib/batch*.lua`, staged output and index handling in `lib/downloader.lua` and `lib/book_store.lua`, translations in `lib/i18n.lua` and batch selection in `ui/batch.lua`, `ui/library.lua` and `ui/library_view.lua`. These eight files are shared by the desktop and Kindle builds.
* The [Kindle overlay](kindle/NOTICE) adds four device-specific modules for login state, full-screen QR display and offline progress. [The packaging script](kindle/build.py) verifies the original v1.0.0 ZIP, applies both overlays and includes all Lua sources, notices, AGPL and font licenses in the installable ZIP. The Linux AppImage is used only by the desktop app and tests.
* [Project Gutenberg catalogue metadata](https://www.gutenberg.org/ebooks/offline_catalogs.html) is used to build a compressed title index. The repository contains no book text from that collection. To refresh the index, download the [CSV feed](https://www.gutenberg.org/cache/epub/feeds/pg_catalog.csv.gz) and run `node catalog/catalog.cjs pg_catalog.csv.gz`, then rebuild. The reader requests individual candidate editions through [mirrors](https://www.gutenberg.org/MIRRORS.ALL). Only use works you may read and transfer in your location.

## Downloaded separately at first run

| Component | Release | SHA-256 |
| --- | --- | --- |
| [KOReader Linux x86_64](https://github.com/koreader/koreader/releases/tag/v2026.07.1) | v2026.07.1 | `e60ed106cf4e824d50394a259b3aa6c46fb1daee189df73a1734e5732b5dc245` |
| [KOReader Linux aarch64](https://github.com/koreader/koreader/releases/tag/v2026.07.1) | v2026.07.1 | `fff2394e2d896f4df61501d89c1ae7f53903c34433b5e587551ed2279f90ab10` |
| [WeRead plugin](https://github.com/pengcw/weread2.koplugin/releases/tag/v1.0.0) | v1.0.0 | `3a5ca8afa86ada2932cbd597ee03921106e55bd9754ca6fa3fd963633e69a803` |

The KOReader package carries its [own licensing information](https://github.com/koreader/koreader/blob/v2026.07.1/COPYING). The upstream plugin package includes its own LICENSE, NOTICE and the SIL Open Font License for Noto Emoji. Docker builds the optional Linux environment from Ubuntu and distribution packages on your machine.
