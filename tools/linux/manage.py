"""Build and run the native Linux game with Podman on Windows/WSL2."""
import argparse
from datetime import datetime
import os
from pathlib import Path
import re
import shutil
import stat
import subprocess
import sys
import tarfile
import tempfile
import zipfile


HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
OUTPUT = ROOT / "artifacts/linux"
STEAM = "smpgwm-steam"
STEAM_IMAGE = "localhost/smpgwm-steam:local"
BUILD_IMAGE = "localhost/smpgwm-build:local"
SDK = "mcr.microsoft.com/dotnet/sdk:8.0-bookworm-slim"
EXE = "sMPGWM.x86_64"
DISPLAY = [
    "--device", "/dev/dxg", "--device", "/dev/dri/renderD128",
    "-v", "/usr/lib/wsl/lib:/usr/lib/wsl/lib:ro",
    "-v", "/usr/lib/wsl/drivers:/usr/lib/wsl/drivers:ro",
    "-v", "/mnt/wslg/.X11-unix:/tmp/.X11-unix:ro",
    "-v", "/mnt/wslg/PulseServer:/mnt/wslg/PulseServer:ro",
]


def podman(*args):
    subprocess.run(["podman", *args], check=True)


def steam_container():
    result = subprocess.run(
        ["podman", "ps", "--filter", f"name=^{STEAM}$", "--no-trunc", "--format", "{{.ID}}"],
        capture_output=True, text=True, check=True)
    container = result.stdout.strip()
    if not container:
        return None
    if not re.fullmatch(r"[a-f0-9]{64}", container):
        raise ValueError("Cannot identify a unique Linux Steam container.")
    return container


def stop_steam(container):
    if not container:
        return
    # Steam may acknowledge shutdown while a desktop dialog keeps the container alive.
    try:
        subprocess.run(["podman", "exec", container, "smpgwm", "stop"],
                       stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=10)
        wait = subprocess.run(["podman", "wait", container],
                              stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=10)
        if wait.returncode == 0:
            return
    except subprocess.TimeoutExpired:
        pass
    subprocess.run(["podman", "stop", "--ignore", "--time", "15", container], check=True, timeout=40)


# Disabled by default. Only enable one test per explicit request. Pause for Steam
# login and Steam Guard if needed. Log the run and close its container on exit.
def logged_test(name, *args):
    directory = OUTPUT / "logs"
    directory.mkdir(parents=True, exist_ok=True)
    path = directory / f"{name}-{datetime.now():%Y%m%d-%H%M%S-%f}.log"
    with path.open("x+", encoding="utf-8", buffering=1) as log:
        print(f"Test log: {path}", flush=True)
        print(f"{name} started {datetime.now().astimezone().isoformat()}", file=log)
        try:
            with subprocess.Popen(["podman", *args], stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                                  encoding="utf-8", errors="replace") as process:
                try:
                    for line in process.stdout:
                        log.write(re.sub(r"\x1b\[[0-9;]*m", "", line))
                        if name != "test-startup":
                            sys.stdout.write(line)
                except (KeyboardInterrupt, OSError, UnicodeError):
                    process.kill()
                    raise
                status = process.wait()
        except KeyboardInterrupt:
            print("Interrupted", file=log)
            raise
        except OSError as error:
            print(error, file=log)
            raise
        print(f"\nProcess exit code {status} at {datetime.now().astimezone().isoformat()}", file=log)
        if name == "test-startup":
            log.seek(0)
            check_startup(status, log.read())
            print("Offline startup check passed. Steam was unavailable as expected.", file=log)
        elif status:
            raise subprocess.CalledProcessError(status, process.args)


def verify(folder, configuration):
    subprocess.run([sys.executable, HERE / "verify_export.py", folder / EXE,
                    "--configuration", configuration], check=True)


def latest(configuration):
    marker = OUTPUT / f"{configuration}.txt"
    if not marker.exists():
        raise ValueError(f"Run build -c {configuration} first.")
    folder = (OUTPUT / marker.read_text().strip()).resolve()
    if folder.parent != OUTPUT or not (folder / EXE).is_file():
        raise ValueError(f"Missing export in {marker}. Rebuild {configuration}.")
    return folder


def build(configuration):
    podman("build", "--quiet", "--layers", "-t", BUILD_IMAGE, HERE / "build")
    OUTPUT.mkdir(parents=True, exist_ok=True)
    prefix = datetime.now().strftime(f"sMPGWM-{configuration}-%Y%m%d-%H%M%S-")
    folder = Path(tempfile.mkdtemp(prefix=prefix, dir=OUTPUT))
    mounts = ["-v", f"{ROOT / 'sMPGWM.Game'}:/src:ro", "-v", f"{folder}:/out",
              "-v", "smpgwm-nuget:/nuget"]
    if "APPDATA" in os.environ:
        templates = Path(os.environ["APPDATA"]) / "Godot/export_templates/4.7.2.stable.mono"
        if all((templates / f"linux_{mode}.x86_64").is_file() for mode in ("debug", "release")):
            mounts.extend(["-v", f"{templates}:/templates:ro"])
    podman("run", "--rm", *mounts, BUILD_IMAGE, configuration)
    verify(folder, configuration)
    (OUTPUT / f"{configuration}.txt").write_text(folder.name + "\n")
    print(f"Verified Linux export in {folder}")
    return folder


def write_linux_zip(folder, archive):
    # ZIP consumers on Linux need Unix metadata even when the archive is made on Windows.
    with zipfile.ZipFile(archive, "x") as output:
        for path in sorted(folder.rglob("*")):
            if not path.is_file():
                continue
            relative = path.relative_to(folder).as_posix()
            entry = zipfile.ZipInfo.from_file(path, relative)
            entry.create_system = 3
            entry.external_attr = (stat.S_IFREG | (0o755 if relative == EXE else 0o644)) << 16
            entry.compress_type = zipfile.ZIP_DEFLATED
            with path.open("rb") as source, output.open(entry, "w") as target:
                shutil.copyfileobj(source, target)


def test_data():
    logged_test("test-data", "run", "--rm", "-e", "DOTNET_CLI_TELEMETRY_OPTOUT=1",
                "-e", "DOTNET_PROCESSOR_COUNT=2", "-e", "NUGET_PACKAGES=/nuget", "-v", "smpgwm-nuget:/nuget",
                "-v", f"{ROOT / 'sMPGWM.Game'}:/src/sMPGWM.Game:ro",
                "-v", f"{ROOT / 'sMPGWM.Tests'}:/src/sMPGWM.Tests:ro",
                "-v", f"{HERE / 'test-data.sh'}:/test-data.sh:ro", SDK, "sh", "/test-data.sh")


def package(configuration):
    folder = latest(configuration)
    verify(folder, configuration)
    archive = folder.with_suffix(".tar.gz")
    with tarfile.open(archive, "w:gz") as tar:
        for path in sorted(folder.rglob("*")):
            if path.is_file():
                info = tar.gettarinfo(str(path), "sMPGWM/" + path.relative_to(folder).as_posix())
                info.mode = 0o755 if path.name == EXE else 0o644
                with path.open("rb") as stream:
                    tar.addfile(info, stream)
    print(f"Development package for Steam Deck in {archive}")


def check_startup(status, log):
    # A clean container has no Steam client running. The game must exit at Steam initialization.
    expected = "Failed to initialize Steam"
    errors = [line for line in log.splitlines() if "ERROR:" in line and expected not in line]
    if (status != 1 or expected not in log or errors or
            "Steam initialized successfully" in log or "Gameplay definitions and presentation assets are ready." not in log):
        sys.stderr.write(log)
        raise ValueError("Unexpected offline startup result. Check the game data, Debug logging and Steam initialization.")
    print("Gameplay data loaded. The game correctly exited when Steam was unavailable.")


def steam(command, configuration):
    if command == "run-game":
        container = steam_container()
        if not container:
            raise ValueError("Use start-steam and finish signing in before requesting a game run.")
        try:
            logged_test(command, "exec", "-e", "GALLIUM_DRIVER=d3d12", container, "smpgwm", "game",
                        "--resolution", "1280x800", "--windowed", "--rendering-method", "gl_compatibility")
        finally:
            stop_steam(container)
        return
    if command == "stop-steam":
        stop_steam(steam_container())
        return

    podman("build", "--quiet", "--layers", "-t", STEAM_IMAGE, HERE / "steam")
    if command == "probe":
        podman("run", "--rm", "-e", "GALLIUM_DRIVER=d3d12", *DISPLAY, STEAM_IMAGE, "probe")
        return
    if command == "test-startup":
        logged_test(command, "run", "--rm", "--network", "none", "-v", f"{latest('Debug')}:/game:ro",
                    "-w", "/game", "--entrypoint", "timeout", STEAM_IMAGE, "60", f"./{EXE}",
                    "--headless", "--quit-after", "3")
        return
    folder = latest(configuration)
    mount = f"{folder}:/game:ro"
    podman("run", "--rm", "--network", "none", "-v", mount, STEAM_IMAGE, "check")
    if command == "start-steam":
        podman("run", "--rm", "--detach", "--name", STEAM, "--log-driver", "none",
               "--shm-size=512m", *DISPLAY, "-v", "smpgwm-steam-home:/home/steam",
               "-v", mount, STEAM_IMAGE, "steam")
        print(f"Mounted {folder.name}. Sign in and enter your Steam Guard code in Steam.")
        print("The game stays closed until you use the run-game command.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    for action in ("build", "check", "package", "start-steam"):
        command = commands.add_parser(action)
        command.add_argument("-c", "--configuration", choices=["Debug", "Release"], default="Debug")
        if action == "build":
            command.add_argument("--zip", type=Path, help="Also write this export to a new Linux ZIP file.")
    for action in ("test-data", "test-startup", "run-game"):
        command = commands.add_parser(action, allow_abbrev=False)
        command.add_argument("--enable-test", action="store_true", required=True,
                             help="Enable only this explicitly requested test run.")
    for action in ("probe", "stop-steam"):
        commands.add_parser(action)
    args = parser.parse_args()
    try:
        if args.command == "test-data":
            test_data()
        elif args.command == "build":
            folder = build(args.configuration)
            if args.zip:
                write_linux_zip(folder, args.zip)
        elif args.command == "package":
            package(args.configuration)
        else:
            steam(args.command, getattr(args, "configuration", None))
    except KeyboardInterrupt:
        parser.exit(130, f"{args.command} interrupted.\n")
    except (OSError, ValueError, subprocess.SubprocessError) as error:
        parser.exit(1, f"{args.command} failed. {error}\n")


if __name__ == "__main__":
    main()
