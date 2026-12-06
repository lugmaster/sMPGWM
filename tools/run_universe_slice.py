"""Verify normal-startup universe replication, chunk traversal, late joining and the map."""
import argparse
import os
from pathlib import Path
import re
import shutil
import socket
import subprocess
import tempfile
import time


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--players", type=int, choices=range(3, 11), default=3)
    parser.add_argument("--graphics-host", action="store_true", help="Render the host offscreen with OpenGL and capture gameplay and the map.")
    parser.add_argument("--population-fixtures", action="store_true", help="Verify generated asteroid field descriptors and enable the development agent spawner at the universe spawn.")
    options = parser.parse_args()
    root = Path(__file__).resolve().parents[1]
    engine = os.environ.get("GODOT_BIN", str(Path.home() / "godot_engine/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe"))
    staging = Path(tempfile.mkdtemp(prefix="universe-network-"))
    project = staging / "project"
    print(f"Universe network evidence: {staging}", flush=True)
    shutil.copytree(root / "sMPGWM.Game", project, ignore=lambda directory, names: [name for name in names if name in ("shader_cache", "obj") or (name == "editor" and Path(directory).name == ".godot")])
    fixture = project / "Scripts/Verification/UniverseNetworkVerification.cs"
    fixture.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(root / "tools/fixtures/UniverseNetworkVerification.cs.txt", fixture)
    settings = project / "project.godot"
    settings.write_text(settings.read_text(encoding="utf-8").replace("[autoload]", '[autoload]\nUniverseNetworkVerification="*res://Scripts/Verification/UniverseNetworkVerification.cs"'), encoding="utf-8")
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as available:
        available.bind(("127.0.0.1", 0))
        port = available.getsockname()[1]
    config = project / "config/config.cfg"
    content = config.read_text(encoding="utf-8")
    fixtures = "true" if options.population_fixtures else "false"
    for key, value in (("port", str(port)), ("use_dev_spawning_fixture", fixtures)):
        content, count = re.subn(rf"(?m)^{key}\s*=.*$", f"{key}={value}", content)
        if count != 1:
            raise RuntimeError(f"Expected one configuration key: {key}")
    config.write_text(content, encoding="utf-8")
    subprocess.run(["dotnet", "build", str(project / "sMPGWM.csproj")], check=True)
    processes = []

    def wait_for(entry, pattern, timeout=90):
        name, process, stream, log = entry
        deadline = time.monotonic() + timeout
        while time.monotonic() < deadline:
            text = log.read_text(encoding="utf-8", errors="replace")
            found = re.search(pattern, text)
            if found:
                return found
            if process.poll() is not None or "UNIVERSE_CHECK FAIL" in text:
                raise RuntimeError(f"{name} failed:\n{text[-12000:]}")
            time.sleep(.1)
        raise RuntimeError(f"{name} timed out waiting for {pattern}; see {log}")

    def launch(name, host=False):
        log = staging / f"{name}.log"
        stream = log.open("w", encoding="utf-8")
        graphical = host and options.graphics_host
        rendering = ["--rendering-method", "gl_compatibility", "--position", "-32000,-32000", "--resolution", "1280x720"] if graphical else ["--headless"]
        args = [engine, *rendering, "--path", str(project), "--", f"--universe-directory={staging}", f"--universe-name={name}", f"--universe-players={options.players}"]
        if host:
            args.append("--universe-host")
        if graphical:
            args.append(f"--universe-capture={staging / 'screenshots'}")
        if options.population_fixtures:
            args.append("--universe-population")
        environment = dict(os.environ, APPDATA=str(staging / name / "userdata"), XDG_DATA_HOME=str(staging / name / "userdata"))
        startupinfo = None
        if os.name == "nt":
            startupinfo = subprocess.STARTUPINFO()
            startupinfo.dwFlags |= subprocess.STARTF_USESHOWWINDOW
            startupinfo.wShowWindow = 0
        process = subprocess.Popen(args, stdout=stream, stderr=subprocess.STDOUT, env=environment, startupinfo=startupinfo)
        entry = name, process, stream, log
        processes.append(entry)
        ready = wait_for(entry, r"UNIVERSE_CHECK READY bodies=(\d+) digest=([A-F0-9]+)")
        print(f"{name}: ready bodies={ready[1]} digest={ready[2]}", flush=True)
        if options.population_fixtures:
            wait_for(entry, r"UNIVERSE_CHECK POPULATION fields=\d+ asteroids=\d+")
        if graphical:
            wait_for(entry, r"UNIVERSE_CHECK CAPTURE gameplay.png")
        return entry, ready.groups()

    try:
        host, expected = launch("host", True)
        initial, actual = launch("initial")
        if actual != expected:
            raise RuntimeError("Initial client universe differs from host.")
        (staging / "travel").write_text("travel", encoding="utf-8")
        wait_for(host, "UNIVERSE_CHECK TRAVERSED", timeout=30)
        for i in range(options.players - 2):
            late, actual = launch("late-" + str(i + 1))
            if actual != expected:
                raise RuntimeError("Late joiner universe differs from host.")
        (staging / "verify").write_text("verify", encoding="utf-8")
        for entry in processes:
            verified = wait_for(entry, rf"UNIVERSE_CHECK VERIFIED players={options.players} digest=([A-F0-9]+)")
            if verified[1] != expected[1]:
                raise RuntimeError("Streaming changed the universe manifest.")
            print(f"{entry[0]}: replicated positions and map verified", flush=True)
        if options.population_fixtures:
            wait_for(host, r"UNIVERSE_CHECK AGENTS count=\d+")
            print("Generated asteroid field descriptors and live agent spawner verified", flush=True)
        if options.graphics_host:
            wait_for(host, r"UNIVERSE_CHECK CAPTURE map.png")
            artifacts = root / "artifacts/universe"
            artifacts.mkdir(parents=True, exist_ok=True)
            for filename in ("gameplay.png", "map.png"):
                shutil.copyfile(staging / "screenshots" / filename, artifacts / filename)
            print(f"Universe screenshots: {artifacts}", flush=True)
        for name, process, stream, log in reversed(processes):
            (staging / ("finish-" + name)).write_text("finish", encoding="utf-8")
            code = process.wait(timeout=30)
            stream.flush()
            text = log.read_text(encoding="utf-8", errors="replace")
            if code != 0 or "UNIVERSE_CHECK CLEAN" not in text or "ERROR:" in text:
                raise RuntimeError(f"{name} teardown failed ({code}):\n{text[-12000:]}")
        print(f"UNIVERSE_NETWORK passed players={options.players}: exact manifest, uninterrupted chunk crossing, late join, separated players, all-player map, teardown", flush=True)
    finally:
        for _, process, stream, _ in processes:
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
