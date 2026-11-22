"""Verify initial/late ENet joins install identical asteroid bodies before gameplay."""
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
    parser.add_argument("--empty", action="store_true", help="Verify the explicit empty-baseline join barrier.")
    parser.add_argument("--players", type=int, choices=(3, 5, 10), default=3)
    options = parser.parse_args()
    root = Path(__file__).resolve().parents[1]
    engine = os.environ.get("GODOT_BIN", str(Path.home() / "godot_engine/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe"))
    staging = Path(tempfile.mkdtemp(prefix="asteroid-network-"))
    project = staging / "project"
    print(f"Asteroid network evidence: {staging}", flush=True)
    shutil.copytree(root / "sMPGWM.Game", project, ignore=shutil.ignore_patterns("shader_cache", "editor", "obj"))
    fixture = project / "Scripts/Verification/AsteroidNetworkVerification.cs"
    fixture.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(root / "tools/fixtures/AsteroidNetworkVerification.cs.txt", fixture)
    settings = project / "project.godot"
    settings.write_text(settings.read_text(encoding="utf-8").replace("[autoload]", '[autoload]\nAsteroidNetworkVerification="*res://Scripts/Verification/AsteroidNetworkVerification.cs"'), encoding="utf-8")
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as available:
        available.bind(("127.0.0.1", 0))
        port = available.getsockname()[1]
    config = project / "config/config.cfg"
    content = config.read_text(encoding="utf-8")
    for key, value in (("port", str(port)), ("use_dev_spawning_fixture", "false"),
                       ("use_dev_resource_fixture", "false" if options.empty else "true"),
                       ("dev_resource_fixture_seed", '"1042"')):
        content, count = re.subn(rf"(?m)^{key}\s*=.*$", f"{key}={value}", content)
        if count != 1:
            raise RuntimeError(f"Expected one configuration key: {key}")
    config.write_text(content, encoding="utf-8")
    subprocess.run(["dotnet", "build", str(project / "sMPGWM.csproj")], check=True)
    processes = []

    def launch(name, host=False):
        log = staging / f"{name}.log"
        stream = log.open("w", encoding="utf-8")
        args = [engine, "--headless", "--path", str(project), "--",
                f"--asteroid-stop={staging / ('finish-' + name)}", f"--asteroid-players={options.players}"]
        if host:
            args.append("--asteroid-host")
        if options.empty:
            args.append("--asteroid-empty")
        environment = dict(os.environ, APPDATA=str(staging / name / "userdata"), XDG_DATA_HOME=str(staging / name / "userdata"))
        process = subprocess.Popen(args, stdout=stream, stderr=subprocess.STDOUT, env=environment)
        processes.append((name, process, stream, log))
        deadline = time.monotonic() + 120
        while time.monotonic() < deadline:
            text = log.read_text(encoding="utf-8", errors="replace")
            ready = re.search(r"ASTEROID_CHECK READY count=(\d+) digest=([A-F0-9]+)", text)
            if ready:
                print(f"{name}: ready count={ready[1]} digest={ready[2]}", flush=True)
                return ready.groups()
            if process.poll() is not None or "ASTEROID_CHECK FAIL" in text:
                raise RuntimeError(f"{name} failed before readiness:\n{text[-12000:]}")
            time.sleep(0.2)
        raise RuntimeError(f"{name} never became ready; see {log}")

    try:
        expected = launch("host", True)
        for i in range(options.players - 1):
            actual = launch("late" if i == options.players - 2 else f"initial-{i + 1}")
            if expected != actual:
                raise RuntimeError("Host, initial client and late joiner disagree on asteroid records.")

        def wait_for_host_count(expected_count):
            deadline = time.monotonic() + 30
            while time.monotonic() < deadline:
                text = processes[0][3].read_text(encoding="utf-8", errors="replace")
                counts = re.findall(r"ASTEROID_CHECK PEERS count=(\d+)", text)
                if counts and int(counts[-1]) == expected_count:
                    return
                if processes[0][1].poll() is not None:
                    raise RuntimeError(f"Host exited before participant count {expected_count}")
                time.sleep(0.1)
            raise RuntimeError(f"Host never observed participant count {expected_count}")

        def stop(entry):
            name, process, stream, log = entry
            (staging / ("finish-" + name)).write_text("finish", encoding="utf-8")
            code = process.wait(timeout=30)
            stream.flush()
            text = log.read_text(encoding="utf-8", errors="replace")
            if code != 0 or "ASTEROID_CHECK CLEAN" not in text or "ERROR:" in text:
                raise RuntimeError(f"{name} teardown failed ({code}):\n{text[-12000:]}")

        wait_for_host_count(options.players)
        remaining = options.players
        for entry in reversed(processes[1:]):
            stop(entry)
            remaining -= 1
            wait_for_host_count(remaining)
        stop(processes[0])
        print(f"ASTEROID_NETWORK passed players={options.players} empty={options.empty}: initial join, late join, exact records, active colliders, teardown", flush=True)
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
