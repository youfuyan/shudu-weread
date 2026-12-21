"""Build a reproducible, installable KOReader plugin from a pinned upstream ZIP."""
import argparse
import hashlib
import io
from pathlib import Path, PurePosixPath
import re
from urllib.request import urlopen
from zipfile import ZipFile, ZipInfo

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
VERSION = (HERE / "VERSION").read_text(encoding="ascii").strip()
UPSTREAM = ("https://github.com/pengcw/weread2.koplugin/releases/download/"
            "v1.0.0/weread.koplugin-v1.0.0.zip")
DIGEST = "3a5ca8afa86ada2932cbd597ee03921106e55bd9754ca6fa3fd963633e69a803"
PREFIX = "weread.koplugin/"
SHARED = (
    "lib/batch", "lib/batch_worker", "lib/book_store", "lib/downloader",
    "lib/i18n", "ui/batch", "ui/library", "ui/library_view",
)
KINDLE = ("lib/qr_login", "lib/progress_sync", "ui/common", "ui/menu")


def load_upstream(archive):
    if archive:
        raw = archive.read_bytes()
    else:
        with urlopen(UPSTREAM, timeout=60) as response:
            raw = response.read(4_000_000)
    if hashlib.sha256(raw).hexdigest() != DIGEST:
        raise ValueError("Unexpected upstream archive. Check the v1.0.0 SHA-256.")
    files = {}
    with ZipFile(io.BytesIO(raw)) as source:
        for entry in source.infolist():
            if entry.is_dir():
                continue
            name = entry.filename
            if (not name.startswith(PREFIX) or ".." in PurePosixPath(name).parts
                    or "\\" in name or name in files):
                raise ValueError("Invalid upstream entry")
            files[name] = source.read(entry)
    return files


def text_bytes(path):
    return path.read_text(encoding="utf-8").encode("utf-8")


def build(archive, output):
    if not re.fullmatch("k[1-9][0-9]*", VERSION):
        raise ValueError("Invalid release number")
    files = load_upstream(archive)
    # Fixed list only. Never walk an installed plugin, profile or workspace.
    for source, modules in [(ROOT, SHARED), (HERE, KINDLE)]:
        for module in modules:
            name = "weread/" + module + ".lua"
            files[PREFIX + name] = text_bytes(source / "overlay" / name)
    files[PREFIX + "README.md"] = text_bytes(HERE / "README.md")
    files[PREFIX + "SHUDU-VERSION.txt"] = (
        f"Shudu Kindle {VERSION.upper()}\nBase: pengcw/weread2.koplugin v1.0.0\n"
        f"https://github.com/youfuyan/shudu-weread/releases/tag/kindle-{VERSION}\n"
    ).encode()
    files[PREFIX + "NOTICE"] += b"\n" + text_bytes(HERE / "NOTICE")
    for name in ("main.lua", "_meta.lua", "LICENSE", "NOTICE", "fonts/LICENSE",
                 "fonts/NotoEmoji-Regular.ttf", "weread/lib/read_report.lua"):
        if not files.get(PREFIX + name):
            raise ValueError("Missing " + name)
    output.mkdir(parents=True, exist_ok=True)
    package = output / f"weread.koplugin-shudu-{VERSION}.zip"
    # Fixed order, timestamps and modes. Stored entries avoid platform-specific
    # differences in zlib versions and keep the payload under 2 MB.
    with ZipFile(package, "w") as target:
        for name, data in sorted(files.items()):
            info = ZipInfo(name, (2026, 12, 20, 0, 0, 0))
            info.create_system = 3
            info.external_attr = 0o100644 << 16
            target.writestr(info, data)
    with ZipFile(package) as target:
        if target.testzip() is not None or len(target.namelist()) != len(files):
            raise ValueError("Package verification failed")
    digest = hashlib.sha256(package.read_bytes()).hexdigest()
    checksum = f"{digest}  {package.name}\n"
    package.with_suffix(".zip.sha256").write_bytes(checksum.encode("ascii"))
    print(f"{len(files)} files verified. {checksum}", end="")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--upstream", type=Path, help="Use a local copy of the pinned ZIP")
    parser.add_argument("--out", type=Path, default=ROOT / "dist" / "kindle")
    args = parser.parse_args()
    build(args.upstream, args.out)
