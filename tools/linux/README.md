# Native Linux and Steam Deck development

Run these commands from the repository root in PowerShell. Use Python 3.10 or
newer, Git LFS assets, and a running x86_64 Podman machine. The images
download their dependencies on first use. The project is mounted read-only.
The existing Windows preset and editor cache stay on the host.

## Package Windows and Linux together

`tools/run_packaged_game.ps1` creates both Debug ZIPs from the current working
tree. It uses isolated project copies so the editor can stay open. The
Windows export uses the local Windows Desktop preset. The Linux export uses
the Podman builder and stores Unix execute permissions in the ZIP.

Both builds resolve the main scene and audio bus layout UIDs to `res://` paths
in the temporary project before import. This keeps both resources configured
while Godot builds its UID cache and leaves the original `project.godot` unchanged.

Both files use the first nine characters of the Git commit ID.

- `sMPGWM_<commit>.zip` contains the Windows game.
- `sMPGWM_<commit>_linux.zip` contains the native Steam Deck build.

The script saves both under `C:\Users\lober\Documents\Godot\Exports` and
copies them to `G:\Meine Ablage\sMPGWM\game_exports`
after both archives are complete. Extract the entire Linux ZIP into its own
directory on the Deck. The executable is `sMPGWM.x86_64` at the archive root.

## Export

```powershell
python tools/linux/manage.py build -c Debug
python tools/linux/manage.py build -c Release
python tools/linux/manage.py package -c Release
```

The builder runs Godot 4.7.2 .NET and the .NET 8 SDK in Valve's Steam Runtime 4
SDK. It uses the installed Linux export templates under
`%APPDATA%\Godot\export_templates\4.7.2.stable.mono` when available. Otherwise
it downloads the matching templates. The editor and template downloads are
checked against the Godot release checksums. The Podman volume `smpgwm-nuget`
caches NuGet packages.

Each export goes into its own folder under `artifacts/linux`. The Debug.txt and
Release.txt files identify the latest verified exports. Verification checks the
exported PCK, game data, original asteroid images, .NET runtime, native library
resolution and the packaged GodotSteam extension.
