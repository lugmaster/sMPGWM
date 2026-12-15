# Native Linux and Steam Deck development

Run these commands from the repository root in PowerShell. Use Python 3.10 or
newer, Git LFS assets, and a running x86_64 Podman machine with WSLg. The images
download their dependencies on first use. The project is mounted read-only.
The existing Windows preset and editor cache stay on the host.

**Linux tests and game launches are disabled by default.** Use
`--enable-test` only when explicitly asked to run that test. The flag
applies to one invocation. Building, packaging, checking dependencies
and signing in to Steam leave the game closed.

## Package Windows and Linux together

`tools/run_packaged_game.ps1` creates both Debug ZIPs from the current working
tree. It uses isolated project copies so the editor can stay open. The
Windows export uses the local Windows Desktop preset. The Linux export uses
the Podman builder and stores Unix execute permissions in the ZIP.

Both files use the first nine characters of the Git commit ID.

- `sMPGWM_<commit>.zip` contains the Windows game.
- `sMPGWM_<commit>_linux.zip` contains the native Steam Deck build.

The script saves both under `C:\Users\lober\Documents\Godot\Exports` and
copies them to `G:\Andere Computer\Mein Laptop\flatEarthUniverse\game_exports`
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
resolution and registration of Steam and the peer classes.

## Optional diagnostics and tests

Run only the specific command requested.

| Command after `python tools/linux/manage.py` | Action |
|---|---|
| `check -c Debug` or `check -c Release` | Check native dependencies without launching the game. |
| `probe` | Check X11, PulseAudio, OpenGL, Vulkan and nested user namespaces. |
| `test-data --enable-test` | Run the JSON, YAML and catalogue fixtures in an isolated Linux SDK container. |
| `test-startup --enable-test` | Run the Debug game headlessly in a disposable offline container. Verify that gameplay data loads and the game exits at the expected Steam initialization error. |

## Run Steam under WSLg

```powershell
python tools/linux/manage.py start-steam -c Debug
```

The client uses a non-root account and has access to the WSLg display, audio
and GPU devices. The game directory is read-only. Steam downloads its client
updates on first launch.

**If Steam asks you to sign in, pause here.** Enter the Linux test account
credentials and Steam Guard email code directly in Steam. Wait for the Library
to open. The game stays closed until an explicit run request.
Keep credentials and codes out of commands and chat. The private Podman volume
`smpgwm-steam-home` retains Steam session data and the game's user directory.
The game's current `reload_config_on_start` setting resets the configuration
to its bundled defaults at startup.
Use a different Steam account on Windows for simultaneous multiplayer tests.

## Launch the game on request

Only run this test on explicit request. Pause for credentials and Steam Guard
if Steam requires them. The launcher logs each run and closes the container
when the game exits, fails or is interrupted.

```powershell
python tools/linux/manage.py run-game --enable-test
```

The game runs in the foreground inside the same container and user account
as Steam. The WSLg launcher requests a 1280x800 window and accelerated OpenGL
through Mesa's D3D12 driver. These are local launch settings. The native
export keeps the project's renderer for Steam Deck.

When the game exits, fails or is interrupted with Ctrl+C, the launcher requests
Steam shutdown. If the client hangs, the launcher stops that same container
by ID. Podman removes it and keeps the home volume. Run
`python tools/linux/manage.py stop-steam` to close Steam without starting a game.
For another requested run, use `start-steam` again and check for a login prompt.

## Test logs

`run-game`, `test-startup` and `test-data` each create a separate timestamped
UTF-8 file in `artifacts/linux/logs/` on Windows. The launcher prints the
path and saves the test's standard output and error as they arrive. A completed
process records its exit code. The offline startup check expects exit code 1
and records whether it passed. Offline tests remove their own disposable
containers and leave any interactive Steam session alone.

Steam sign-in runs separately from test logging. Game output can contain
player or lobby identifiers, so review logs before sharing them.

## Test on Steam Deck

Transfer the generated `.tar.gz` to the Deck and extract it in the Linux home
directory. Keep all files together. With Steam signed in, launch
`./sMPGWM.x86_64` from the extracted `sMPGWM` directory in Desktop Mode.
Add the executable to Steam as a non-Steam game for Gaming Mode testing.
Use the native Linux launch option and leave Proton disabled.

Both builds use the game's development App ID 480. Debug also includes
`steam_appid.txt`. These packages are for local testing only.

- Check 1280x800 menu layout, inventory drag operations, text size, Steam
  Input mappings, audio, suspend and resume, and sustained frame times.
- Use identical game data and configuration on Windows and Linux. Host on
  each platform in turn, join from the other account, check player identities,
  state, control and realtime traffic on channels 0 through 2, then reconnect.
- The game configures four Steam lanes to accommodate GodotSteam 4.23.2's
  highest-lane behavior. The existing host-only smoke test covers only one
  side of a session.
