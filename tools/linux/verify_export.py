"""Verify a Linux export against the checkout without launching Godot or Steam."""
import argparse
import hashlib
import json
from pathlib import Path
import struct
import xml.etree.ElementTree as ET


GAME = Path(__file__).resolve().parents[2] / "sMPGWM.Game"


def require(condition, message):
    if not condition:
        raise ValueError(message)


def read_pack(data):
    # Godot 4.7 writes a v4 directory after the payloads. The asteroid plugin
    # and the export filter can both contribute the same YAML entry.
    magic, version, _, _, _, flags, base, directory = struct.unpack_from("<4s5I2Q", data)
    require(magic == b"GDPC" and version == 4 and not (flags & 1), "Expected an unencrypted Godot v4 PCK")
    require(base <= directory <= len(data) - 4, "Invalid PCK directory offset")
    count, = struct.unpack_from("<I", data, directory)
    cursor = directory + 4
    files = {}
    for _ in range(count):
        length, = struct.unpack_from("<I", data, cursor)
        cursor += 4
        path = data[cursor:cursor + length].rstrip(b"\0").decode("utf-8")
        cursor += length
        offset, size, digest, _ = struct.unpack_from("<QQ16sI", data, cursor)
        cursor += 36
        start = base + offset
        require(start + size <= directory, f"Invalid PCK range for {path}")
        payload = memoryview(data)[start:start + size]
        require(hashlib.md5(payload, usedforsecurity=False).digest() == digest, f"PCK checksum failed for {path}")
        require(path not in files or files[path] == payload, f"Conflicting PCK entries for {path}")
        files[path] = payload
    return files


def verify_pack(path):
    files = read_pack(path.read_bytes())
    extension = "addons/godotsteam/godotsteam.gdextension"
    required = {"project.binary", "config/config.cfg", ".godot/extension_list.cfg", extension}
    for pattern in ("assets/game_data/**/*.yml", "assets/**/*.gdshader", "addons/godotsteam_csharpbindings/Steam*.cs"):
        required.update(p.relative_to(GAME).as_posix() for p in GAME.glob(pattern))
    for entry in sorted(required):
        require(files.get(entry), f"Missing or empty PCK entry {entry}")
    require(f"res://{extension}".encode() in bytes(files[".godot/extension_list.cfg"]).splitlines(),
            "GodotSteam missing from the exported extension list")
    atlases = list(GAME.glob("assets/world/asteroids/**/atlas.png"))
    require(atlases, "No source asteroid atlases found")
    for atlas in atlases:
        entry = atlas.relative_to(GAME).as_posix() + ".bytes"
        require(files.get(entry) == atlas.read_bytes(), f"Missing or stale asteroid export input {entry}")
    print(f"PCK verified with {len(files)} distinct entries and {len(atlases)} asteroid atlases")


def verify_elf(path):
    with path.open("rb") as stream:
        header = stream.read(64)
    require(len(header) == 64 and header[:6] == b"\x7fELF\x02\x01" and header[18:20] == b"\x3e\x00",
            f"Expected an x86_64 ELF file at {path}")


def verify_steam(folder, configuration):
    libraries = list(folder.glob("libgodotsteam.linux.template_*.x86_64.so"))
    require(len(libraries) == 1, "Expected one Linux x86_64 GodotSteam library beside the executable")
    library = libraries[0]
    if configuration:
        require(library.name == f"libgodotsteam.linux.template_{configuration.lower()}.x86_64.so",
                f"Expected {configuration} GodotSteam, found {library.name}")
    for path in (library, folder / "libsteam_api.so"):
        verify_elf(path)
        source = GAME / "addons/godotsteam/linux64" / path.name
        require(path.read_bytes() == source.read_bytes(), f"{path.name} differs from the bundled library")
    binary = library.read_bytes()
    for name in ("godotsteam_init", "SteamMultiplayerPeer", "SteamPacketPeer", "host_with_lobby",
                 "connect_to_lobby", "get_steam_id_for_peer_id", "get_peer_id_for_steam_id", "server_relay"):
        require(name.encode() + b"\0" in binary, f"Missing {name} in {library.name}")
    print(f"GodotSteam and multiplayer peer markers verified in {library.name}")


def verify_dotnet(folder):
    data = folder / "data_sMPGWM_linuxbsd_x86_64"
    manifest = json.loads((data / "sMPGWM.deps.json").read_text(encoding="utf-8-sig"))
    target = manifest["runtimeTarget"]["name"]
    require(target == ".NETCoreApp,Version=v8.0/linux-x64", f"Unexpected .NET target {target}")
    packages = manifest["targets"][target]
    project = ET.parse(GAME / "sMPGWM.csproj").getroot()
    required = {"GodotSharp/" + project.attrib["Sdk"].partition("/")[2]}
    required.update(f"{p.attrib['Include']}/{p.attrib['Version']}" for p in project.iter("PackageReference"))
    for package in packages.values():
        required.update(f"{name}/{version}" for name, version in package.get("dependencies", {}).items())
    for package in sorted(required):
        require(package in packages, f"Missing published dependency {package}")
    config = json.loads((data / "sMPGWM.runtimeconfig.json").read_text(encoding="utf-8-sig"))
    frameworks = config["runtimeOptions"].get("includedFrameworks", [])
    require(any(f["name"] == "Microsoft.NETCore.App" for f in frameworks), "Expected a self-contained .NET export")
    assets = {"sMPGWM.dll", "sMPGWM.runtimeconfig.json", "libhostfxr.so", "libhostpolicy.so", "libcoreclr.so"}
    for package in packages.values():
        for kind in ("runtime", "native"):
            assets.update(Path(key).name for key in package.get(kind, {}))
    names = {path.name for path in data.iterdir() if path.is_file() and path.stat().st_size}
    for asset in sorted(assets):
        require(asset in names, f"Missing or empty .NET asset {asset}")
        if asset.endswith(".so"):
            verify_elf(data / asset)
    print(f"Verified {len(assets)} published assets for {target}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("executable", type=Path)
    parser.add_argument("--configuration", choices=("Debug", "Release"))
    args = parser.parse_args()
    try:
        verify_elf(args.executable)
        verify_pack(args.executable.with_suffix(".pck"))
        verify_steam(args.executable.parent, args.configuration)
        verify_dotnet(args.executable.parent)
    except (OSError, ValueError, struct.error, KeyError, ET.ParseError) as error:
        parser.exit(1, f"Linux export verification failed: {error}\n")


if __name__ == "__main__":
    main()
