#!/bin/bash
set -euo pipefail

check_game() {
    cd /game
    [[ -x ./sMPGWM.x86_64 ]] || { echo 'Missing executable /game/sMPGWM.x86_64' >&2; return 1; }
    local file result
    local files=(./sMPGWM.x86_64)
    for file in 'libgodotsteam.linux.template_*.x86_64.so' libsteam_api.so libhostfxr.so libcoreclr.so; do
        local path
        path=$(find . -type f -name "$file" -print -quit)
        [[ -n "$path" ]] || { echo "Missing $file in /game" >&2; return 1; }
        files+=("$path")
    done
    for file in "${files[@]}"; do
        result=$(ldd -r "$file" 2>&1) || { echo "$file $result" >&2; return 1; }
        if [[ "$result" == *'not found'* || "$result" == *'undefined symbol'* ]]; then
            echo "$file $result" >&2
            return 1
        fi
        echo "Resolved native dependencies for $file"
    done
}

case "${1:-}" in
    probe)
        test -w "$HOME"
        timeout 10 xdpyinfo | grep 'dimensions:'
        timeout 10 pactl info | grep 'Server Name:'
        timeout 20 glxinfo -B
        timeout 30 vulkaninfo --summary
        if ! unshare --user --map-root-user --mount true; then
            echo 'Nested user namespaces unavailable. Steam Runtime may not start.' >&2
        fi
        ;;
    check)
        check_game
        ;;
    steam)
        test -w "$HOME"
        timeout 10 xdpyinfo >/dev/null
        exec dbus-run-session -- steam
        ;;
    game)
        shift
        check_game
        pgrep -u "$UID" -x steam >/dev/null || { echo 'Start Steam and sign in first.' >&2; exit 1; }
        exec ./sMPGWM.x86_64 "$@"
        ;;
    stop)
        if pgrep -u "$UID" -x steam >/dev/null; then
            exec steam -shutdown
        fi
        ;;
    *)
        echo 'Usage: smpgwm {probe|check|steam|game [arguments]|stop}' >&2
        exit 2
        ;;
esac
