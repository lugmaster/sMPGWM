"""Build and package the native Linux game with Podman on Windows/WSL2."""
import argparse
from datetime import datetime
import os
from pathlib import Path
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
BUILD_IMAGE = "localhost/smpgwm-build:local"
EXE = "sMPGWM.x86_64"


def podman(*args):
    subprocess.run(["podman", *args], check=True)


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


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    for action in ("build", "package"):
        command = commands.add_parser(action)
        command.add_argument("-c", "--configuration", choices=["Debug", "Release"], default="Debug")
        if action == "build":
            command.add_argument("--zip", type=Path, help="Also write this export to a new Linux ZIP file.")
    args = parser.parse_args()
    try:
        if args.command == "build":
            folder = build(args.configuration)
            if args.zip:
                write_linux_zip(folder, args.zip)
        else:
            package(args.configuration)
    except KeyboardInterrupt:
        parser.exit(130, f"{args.command} interrupted.\n")
    except (OSError, ValueError, subprocess.SubprocessError) as error:
        parser.exit(1, f"{args.command} failed. {error}\n")


if __name__ == "__main__":
    main()
