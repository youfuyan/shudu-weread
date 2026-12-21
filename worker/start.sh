#!/bin/bash
set -eu
cd "$(dirname "$0")"
export KO_HOME="$PWD/profile"
export EMULATE_READER_W=620 EMULATE_READER_H=740
unset DISPLAY WAYLAND_DISPLAY
export SDL_VIDEO_DRIVER=dummy SDL_VIDEODRIVER=dummy SDL_RENDER_DRIVER=software
export SDL_AUDIO_DRIVER=dummy SDL_AUDIODRIVER=dummy LEAF_DESK_WEB=2
export LC_ALL=C.UTF-8 APPIMAGE_EXTRACT_AND_RUN=1
umask 077
exec 9>"$KO_HOME/.leaf-web.lock"
flock -n 9 || exit 43
# Mounted files may lack execute bits. Keep the temporary copy inside Linux.
tmp="$(mktemp -d)"
trap 'rm -f -- "$tmp/reader.AppImage"; rmdir -- "$tmp"' EXIT
install -m 700 ./reader.AppImage "$tmp/reader.AppImage"
"$tmp/reader.AppImage" --appimage-extract-and-run "$KO_HOME/weread/cache"
