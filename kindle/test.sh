#!/usr/bin/env bash
# Run against the actual published layout, never against an installed profile.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
version="$(cat "$here/VERSION")"
package="$here/../dist/kindle/weread.koplugin-shudu-$version.zip"
runtime="$(realpath "${1:?Pass the extracted KOReader Linux x64 usr/lib/koreader directory}")"
test -x "$runtime/luajit"
test -f "$package"
root="$(mktemp -d)"
trap 'rm -rf -- "$root"' EXIT
export MULTI_ROOT="$root" MULTI_TREE=release FIX_ROOT="$root/release" KO_MULTIUSER=1
mkdir "$FIX_ROOT"
unzip -q "$package" -d "$FIX_ROOT"
test -s "$FIX_ROOT/weread.koplugin/main.lua"
cp -R "$here/tests" "$root/tests"
export SDL_VIDEO_DRIVER=dummy SDL_VIDEODRIVER=dummy SDL_RENDER_DRIVER=software
export SDL_AUDIODRIVER=dummy SDL_AUDIO_DRIVER=dummy LC_ALL=C.UTF-8
unset DISPLAY WAYLAND_DISPLAY
cd "$runtime"
run_case() {
    local folder="$1" test="$2"
    export EMULATE_READER_W="$3" EMULATE_READER_H="$4"
    export KO_HOME="$(mktemp -d "$folder/test-XXXXXXXX")"
    export HOME="$KO_HOME" XDG_CONFIG_HOME="$KO_HOME" XDG_CACHE_HOME="$KO_HOME"
    export XDG_DATA_HOME="$KO_HOME" XDG_STATE_HOME="$KO_HOME"
    ./luajit "$root/tests/$test.lua" zh_CN
}
run_case "$FIX_ROOT" login 1264 1680
run_case "$FIX_ROOT" login 1680 1264
run_case "$root" test 620 740
