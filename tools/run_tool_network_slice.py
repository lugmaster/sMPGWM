"""Verify unreliable tool pulse delivery, reordering, deduplication and repair health replication over real ENet."""
import os
from pathlib import Path
import re
import shutil
import socket
import subprocess
import tempfile
import time


def main():
    root = Path(__file__).resolve().parents[1]
    engine = os.environ.get("GODOT_BIN", str(Path.home() / "godot_engine/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe"))
    staging = Path(tempfile.mkdtemp(prefix="tool-network-"))
    project = staging / "project"
    print(f"Tool network evidence: {staging}", flush=True)
    shutil.copytree(root / "sMPGWM.Game", project, ignore=lambda directory, names: [name for name in names if name in ("shader_cache", "obj") or (name == "editor" and Path(directory).name == ".godot")])
    fixture = project / "Scripts/Verification/ToolNetworkVerification.cs"
    fixture.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(root / "tools/fixtures/ToolNetworkVerification.cs.txt", fixture)
    settings = project / "project.godot"
    settings.write_text(settings.read_text(encoding="utf-8").replace("[autoload]", '[autoload]\nToolNetworkVerification="*res://Scripts/Verification/ToolNetworkVerification.cs"'), encoding="utf-8")
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as available:
        available.bind(("127.0.0.1", 0))
        port = available.getsockname()[1]
    config = project / "config/config.cfg"
    content = config.read_text(encoding="utf-8")
    for key, value in (("port", str(port)), ("use_dev_spawning_fixture", "false"),
                       ("use_dev_loadout", "true"), ("size", '"small"'), ("log_level_value", '"Trace"')):
        content, count = re.subn(rf"(?m)^{key}\s*=.*$", f"{key}={value}", content)
        if count != 1:
            raise RuntimeError(f"Expected one configuration key: {key}")
    config.write_text(content, encoding="utf-8")
    subprocess.run(["dotnet", "build", str(project / "sMPGWM.csproj")], check=True)
    processes = []

    def launch(name, host=False):
        log = staging / f"{name}.log"
        stream = log.open("w", encoding="utf-8")
        args = [engine, "--headless", "--path", str(project), "--"]
        if host:
            args.append("--tool-host")
        env = dict(os.environ, APPDATA=str(staging / name / "userdata"), XDG_DATA_HOME=str(staging / name / "userdata"))
        process = subprocess.Popen(args, stdout=stream, stderr=subprocess.STDOUT, env=env)
        processes.append((process, stream, log))
        wait_for(log, "TOOL_NETWORK READY", process)
        return process, log

    def wait_for(log, marker, process):
        deadline = time.monotonic() + 90
        while time.monotonic() < deadline:
            text = log.read_text(encoding="utf-8", errors="replace")
            if marker in text:
                return
            if process.poll() is not None or "TOOL_NETWORK FAIL" in text:
                raise RuntimeError(f"Process failed:\n{text[-12000:]}")
            time.sleep(0.1)
        raise RuntimeError(f"Missing {marker}; see {log}")

    try:
        host, host_log = launch("host", True)
        client, client_log = launch("client")
        wait_for(host_log, "TOOL_NETWORK SENT_AND_REPAIRED", host)
        wait_for(client_log, "TOOL_NETWORK REPAIR_REPLICATED", client)
        wait_for(client_log, "TOOL_NETWORK PULSE 5", client)
        wait_for(host_log, "TOOL_NETWORK TOGGLE_PULSE 1", host)
        wait_for(client_log, "TOOL_NETWORK TOGGLE_REPLICATED", client)
        wait_for(host_log, "Heartbeat response accepted:", host)
        for log in (host_log, client_log):
            text = log.read_text(encoding="utf-8", errors="replace")
            pulses = sorted(int(value) for value in re.findall(r"TOOL_NETWORK PULSE (\d+)", text))
            expected = [5] if log == host_log else [1, 2, 5]
            if pulses != expected:
                raise RuntimeError(f"Expected pulses {expected}, got {pulses}; see {log}")
            if "ERROR:" in text or "TOOL_NETWORK FAIL" in text:
                raise RuntimeError(f"Unexpected engine errors; see {log}")
        print("TOOL_NETWORK passed: unreliable tool pulses, reorder admission, duplicate/stale/wrong-session rejection, repair health replication, remote cloak, mining decloak, cooldown and shortcut removal, control-channel heartbeat", flush=True)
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
