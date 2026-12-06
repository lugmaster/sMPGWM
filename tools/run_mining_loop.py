"""Exercise mining, loot, late joining, pickup and whole-field regeneration over real ENet."""
import argparse
import os
from pathlib import Path
import re
import shutil
import socket
import subprocess
import tempfile
import time


def verify_rendered_image(path):
    from PIL import Image
    with Image.open(path).convert("RGB") as image:
        pixels = image.load()
        blue_run = green_run = longest_blue = longest_green = 0
        for y in range(image.height):
            blue_run = green_run = 0
            for x in range(image.width):
                red, green, blue = pixels[x, y]
                blue_run = blue_run + 1 if blue > 130 and blue > green + 25 and green > red + 10 else 0
                green_run = green_run + 1 if green > 100 and green > red + 30 and green > blue + 25 else 0
                longest_blue = max(longest_blue, blue_run)
                longest_green = max(longest_green, green_run)
        if longest_blue < 100 or longest_green < 100:
            raise RuntimeError(f"Missing rendered beams: blue={longest_blue}, green={longest_green}; see {path}")
        red, green, blue = pixels[image.width // 2, image.height // 2]
        if min(red, green, blue) < 220:
            raise RuntimeError(f"Missing bright white orb at the camera center; see {path}")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--rendered", action="store_true")
    options = parser.parse_args()
    root = Path(__file__).resolve().parents[1]
    engine = os.environ.get("GODOT_BIN", str(Path.home() / "godot_engine/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe"))
    staging = Path(tempfile.mkdtemp(prefix="mining-loop-"))
    project = staging / "project"
    print(f"Mining evidence: {staging}", flush=True)
    shutil.copytree(root / "sMPGWM.Game", project, ignore=lambda directory, names: [name for name in names if name in ("shader_cache", "obj") or (name == "editor" and Path(directory).name == ".godot")])
    fixture = project / "Scripts/Verification/MiningLoopVerification.cs"
    fixture.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(root / "tools/fixtures/MiningLoopVerification.cs.txt", fixture)
    settings = project / "project.godot"
    settings.write_text(settings.read_text(encoding="utf-8").replace("[autoload]", '[autoload]\nMiningLoopVerification="*res://Scripts/Verification/MiningLoopVerification.cs"'), encoding="utf-8")
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as available:
        available.bind(("127.0.0.1", 0))
        port = available.getsockname()[1]
    config = project / "config/config.cfg"
    content = config.read_text(encoding="utf-8")
    for key, value in (("port", str(port)), ("use_dev_spawning_fixture", "false"),
                       ("use_dev_loadout", "true"), ("regeneration_delay_seconds", "3"), ("size", '"small"')):
        content, count = re.subn(rf"(?m)^{key}\s*=.*$", f"{key}={value}", content)
        if count != 1:
            raise RuntimeError(f"Expected one configuration key: {key}")
    config.write_text(content, encoding="utf-8")
    subprocess.run(["dotnet", "build", str(project / "sMPGWM.csproj")], check=True)
    processes = []

    def wait_for(entry, marker):
        process, _, log = entry
        deadline = time.monotonic() + 600
        while time.monotonic() < deadline:
            text = log.read_text(encoding="utf-8", errors="replace")
            if marker in text:
                return
            if process.poll() is not None or "MINING_LOOP FAIL" in text:
                raise RuntimeError(f"Process failed:\n{text[-15000:]}")
            time.sleep(.1)
        raise RuntimeError(f"Missing {marker}; see {log}")

    def launch(name, host=False):
        log = staging / f"{name}.log"
        stream = log.open("w", encoding="utf-8")
        args = [engine, "--path", str(project)]
        if host and options.rendered:
            args += ["--rendering-method", "gl_compatibility", "--resolution", "1280x720"]
        else:
            args.append("--headless")
        args += ["--", f"--mining-control={staging / 'collect'}"]
        if host:
            args.append("--mining-host")
            if options.rendered:
                args.append(f"--mining-image={staging / 'beams-and-ore.png'}")
        env = dict(os.environ, APPDATA=str(staging / name / "userdata"), XDG_DATA_HOME=str(staging / name / "userdata"))
        process = subprocess.Popen(args, stdout=stream, stderr=subprocess.STDOUT, env=env)
        entry = (process, stream, log)
        processes.append(entry)
        wait_for(entry, "MINING_LOOP READY")
        return entry

    try:
        host = launch("host", True)
        client = launch("client")
        for entry in (host, client):
            wait_for(entry, "MINING_LOOP DEPLETED total=65")
        late = launch("late")
        wait_for(late, "MINING_LOOP DEPLETED total=65")
        for entry in (client, late):
            wait_for(entry, "MINING_LOOP BEAM Mining")
            wait_for(entry, "MINING_LOOP BEAM Repairing")
        if options.rendered:
            wait_for(host, "MINING_LOOP IMAGE")
            verify_rendered_image(staging / "beams-and-ore.png")
        (staging / "collect").write_text("collect", encoding="utf-8")
        wait_for(host, "MINING_LOOP COLLECTED inventoryDelta=65")
        wait_for(client, "MINING_LOOP COLLECTED inventoryDelta=65")
        for entry in (host, client, late):
            wait_for(entry, "MINING_LOOP REGENERATED")
            text = entry[2].read_text(encoding="utf-8", errors="replace")
            if "ERROR:" in text or "MINING_LOOP FAIL" in text:
                raise RuntimeError(f"Engine errors; see {entry[2]}")
        print("MINING_LOOP PASS: 65 ore, both beam colors, initial/late replication, automatic pickup, ownership, whole-field regeneration and stale-generation rejection", flush=True)
    finally:
        for process, stream, _ in processes:
            if process.poll() is None:
                process.terminate()
                try:
                    process.wait(timeout=10)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait()
            stream.close()


if __name__ == "__main__":
    main()
