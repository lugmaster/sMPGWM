#!/usr/bin/env bash
set -euo pipefail

fail() { echo "$*" >&2; exit 1; }
case "${1:-}" in
    Debug) mode=debug ;;
    Release) mode=release ;;
    *) fail "Expected Debug or Release." ;;
esac
[[ -f /src/sMPGWM.csproj ]] || fail "Mount sMPGWM.Game read-only at /src."
[[ -d /out && -z $(ls -A /out) ]] || fail "Mount an empty output directory at /out."

tools=/opt/smpgwm
work=$(mktemp -d /var/tmp/smpgwm.XXXXXXXX)
project=$work/project
dist=$work/dist
check=$work/check
export XDG_DATA_HOME=$work/data
templates=$XDG_DATA_HOME/godot/export_templates/4.7.2.stable.mono
mkdir -p "$templates" "$project" "$dist" "$check"
if [[ -d /templates ]]; then
    for template in linux_{debug,release}.x86_64; do
        install -m 755 "/templates/$template" "$templates/$template"
    done
else
    bash "$tools/fetch.sh" templates "$templates"
fi

# Exclude host editor state, .NET build products and the local Windows preset.
tar -C /src --exclude=.godot --exclude=bin --exclude=obj --exclude=export_presets.cfg -cf - . |
    tar -C "$project" -xf -
cd "$project"
cp "$tools/linux.cfg" export_presets.cfg
if grep -rlFx 'version https://git-lfs.github.com/spec/v1' assets addons; then
    fail "Unresolved Git LFS content in the game sources."
fi

# The asteroid export plug-in runs in the editor's Debug assembly for either preset.
dotnet nuget add source /opt/godot/GodotSharp/Tools/nupkgs --name GodotLocal
dotnet build sMPGWM.csproj -c Debug -m:1 --disable-build-servers
run_godot() {
    /opt/godot/godot --headless "$@" 2>&1 | tee "$work/godot.log"
    if grep -Eq '(^|[[:space:]])(SCRIPT )?ERROR:' "$work/godot.log"; then
        fail "Godot reported errors."
    fi
}
# Keep the resolved startup paths even if the import rewrites project.godot.
python3 "$tools/prepare_project.py" "$project"
cp project.godot "$work/project.godot"
run_godot --import
cp "$work/project.godot" project.godot
run_godot "--export-$mode" Linux "$dist/sMPGWM.x86_64"
[[ $mode != debug ]] || cp steam_appid.txt "$dist/"

managed=$dist/data_sMPGWM_linuxbsd_x86_64
extension=libgodotsteam.linux.template_${mode}.x86_64.so
for file in "$dist"/{sMPGWM.x86_64,sMPGWM.pck,libsteam_api.so,"$extension"} \
            "$managed"/{sMPGWM,GodotSharp,Newtonsoft.Json,Newtonsoft.Json.Schema,YamlDotNet}.dll \
            "$managed"/{libhostfxr,libcoreclr}.so; do
    [[ -s $file ]] || fail "Missing export file $file"
done
chmod +x "$dist/sMPGWM.x86_64"
ldd -r "$dist/$extension" "$dist/sMPGWM.x86_64" 2>&1 | tee "$work/ldd.log"
if grep -Eq 'not found|undefined symbol' "$work/ldd.log"; then
    fail "Native library resolution failed."
fi

# Verify the actual PCK in an empty project so missing data cannot resolve from source.
printf 'config_version=5\n' > "$check/project.godot"
cp "$tools/verify.gd" "$check/"
find assets/game_data -type f -name '*.yml' > "$check/files.txt"
echo config/config.cfg >> "$check/files.txt"
find assets/world/asteroids -type f -name 'atlas.png' >> "$check/files.txt"
cd "$check"
run_godot --script verify.gd -- "$dist" "$project"
grep -q '^SMPGWM_EXPORT_OK' "$work/godot.log" || fail "Export verification did not finish."
cp -R "$dist/." /out/
