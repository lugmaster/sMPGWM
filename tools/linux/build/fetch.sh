#!/usr/bin/env bash
set -euo pipefail

case "$1" in
    editor)
        name=Godot_v4.7.2-stable_mono_linux_x86_64.zip
        sha=1855960b27ee3ef5e66e5e228cced69d55637b24334a7411162687dcd077d8f9f645348cdb8eae984bec8135d49ed855a1e3a16476786b8bce60774fd8402d13
        ;;
    templates)
        name=Godot_v4.7.2-stable_mono_export_templates.tpz
        sha=bb5c41d72370ed743660361f6228006f808ab04ca33abdc545d740b044f3fe057f32ae8cb7873a1bc86ddcd82ae683b9f6dfdfe4179852f2c0f1acde2ff6bd5a
        ;;
    *) exit 2 ;;
esac

archive=$(mktemp)
trap 'rm -f -- "$archive"' EXIT
curl -fLSs --retry 3 -o "$archive" "https://github.com/godotengine/godot-builds/releases/download/4.7.2-stable/$name"
echo "$sha  $archive" | sha512sum -c -
if [[ $1 == editor ]]; then
    unzip -q "$archive" -d /opt
    mv "/opt/${name%.zip}" /opt/godot
    mv /opt/godot/Godot_v4.7.2-stable_mono_linux?x86_64 /opt/godot/godot
    chmod +x /opt/godot/godot
else
    unzip -qj "$archive" 'templates/linux_*.x86_64' -d "$2"
fi
