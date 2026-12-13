"""Run ENet trading scenarios in separate processes with isolated Godot data."""
import argparse
from datetime import datetime
import json
import os
from pathlib import Path
import shutil
import socket
import subprocess
import tempfile
import time


def main(crafting=False):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--no-build", action="store_true")
    parser.add_argument("--timeout", type=int, default=240)
    parser.add_argument("--keep-staging", action="store_true")
    parser.add_argument("--scenario", choices=("crafting",) if crafting else ("journey", "closure", "upgrading"),
                        default="crafting" if crafting else "journey")
    args = parser.parse_args()
    root = Path(__file__).resolve().parents[1]
    game = root / "sMPGWM.Game"
    godot = Path(os.environ.get("GODOT_BIN", str(Path.home() / "godot_engine/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe")))
    if not godot.is_file():
        parser.error(f"Godot not found: {godot}")
    if not args.no_build:
        result = subprocess.run(["dotnet", "build", str(root / "sMPGWM.Tests/sMPGWM.Tests.csproj"), "--verbosity", "minimal"], cwd=root)
        if result.returncode:
            return result.returncode
    suite = args.scenario if crafting or args.scenario == "upgrading" else "trading"
    output = root / f"sMPGWM.Tests/TestResults/{suite}-transport" / datetime.now().strftime("%Y%m%d-%H%M%S-%f")
    output.mkdir(parents=True)
    staging_parent = (root / f"artifacts/{suite}-transport").resolve()
    staging_parent.mkdir(parents=True, exist_ok=True)
    staging = Path(tempfile.mkdtemp(prefix="run-", dir=staging_parent)).resolve()
    processes = []
    logs = []
    failures = []
    modes = ("server", "client", "observer") if crafting else (
        ("server", "closer", "trader", "observer") if args.scenario == "closure" else ("server", "client"))
    try:
        for relative in ("Scripts", "scenes", "assets", "config", "addons/godot_advanced_logger",
                         ".godot/imported", ".godot/mono/temp/bin/Debug"):
            shutil.copytree(game / relative, staging / relative)
        shutil.copy2(game / ".godot/uid_cache.bin", staging / ".godot/uid_cache.bin")
        project = (game / "project.godot").read_text(encoding="utf-8-sig")
        lines = []
        for line in project.splitlines():
            if line.startswith(("GameFlowManager=", "SteamworksHelper=", "enabled=PackedStringArray")):
                continue
            if line.startswith("run/main_scene="):
                line = 'run/main_scene="res://trading_test.tscn"'
            lines.append(line)
        (staging / "project.godot").write_text("\n".join(lines) + "\n", encoding="utf-8")
        host_class = "CraftingTransportTestHost" if crafting else "TradingTransportTestHost"
        (staging / "trading_test.tscn").write_text(f'''[gd_scene load_steps=2 format=3]
[ext_resource type="Script" path="res://Scripts/UtilitySystem/Mocks/{host_class}.cs" id="1"]
[node name="TradingTransport" type="Node"]
script = ExtResource("1")
''', encoding="utf-8")
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as reservation:
            reservation.bind(("127.0.0.1", 0))
            port = reservation.getsockname()[1]
        test_bin = staging / "test-bin"
        shutil.copytree(root / "sMPGWM.Tests/bin/Debug/net8.0", test_bin)
        assembly = test_bin / "sMPGWM.Tests.dll"
        deadline = time.monotonic() + args.timeout
        for mode in modes:
            environment = os.environ.copy()
            environment["SMPGWM_TRADING_SCENARIO"] = args.scenario
            environment["APPDATA"] = str(staging / (mode + "-userdata"))
            environment["XDG_DATA_HOME"] = environment["APPDATA"]
            stdout = (output / (mode + "-stdout.log")).open("w", encoding="utf-8")
            stderr = (output / (mode + "-stderr.log")).open("w", encoding="utf-8")
            logs.extend((stdout, stderr))
            process = subprocess.Popen([str(godot), "--headless", "--path", str(staging), "--", str(assembly), str(output), mode, str(port)],
                cwd=staging, env=environment, stdout=stdout, stderr=stderr,
                creationflags=subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0)
            processes.append(process)
            if mode == "server":
                while not (output / "server.ready").exists():
                    if process.poll() is not None:
                        raise RuntimeError(f"Host exited during startup: {process.returncode}")
                    if time.monotonic() > deadline:
                        raise TimeoutError("Host startup timeout")
                    time.sleep(.1)
        for mode, process in zip(modes, processes):
            code = process.wait(timeout=max(1, deadline - time.monotonic()))
            if code:
                failures.append(f"{mode} exit {code}")
    except (TimeoutError, RuntimeError, subprocess.TimeoutExpired) as error:
        failures.append(str(error))
    finally:
        for process in processes:
            if process.poll() is None:
                process.kill()
                process.wait()
        for log in logs:
            log.close()
        for mode in modes:
            report = output / (mode + ".json")
            if not report.exists() or not json.loads(report.read_text()).get("passed"):
                failures.append(f"{mode} acceptance report missing or failed")
        limitations = ["Steam transport not exercised", "Docking positions arranged by host fixture",
            "Headless key labels emit existing unsupported DisplayServer messages"]
        if crafting:
            limitations.append("Three headless ENet participants; graphical gestures and Steam are not exercised")
        elif args.scenario == "closure":
            limitations.append("Test gates deliberately hold execution and serialized replies to enforce close/trade ordering")
            limitations.append("Headless UI close-button signals are exercised; physical mouse input and frame-time performance are not measured")
        elif args.scenario == "journey":
            limitations.extend(["Replenishment simulation deadline advanced explicitly", "Competing requests may reach different quote revisions"])
        (output / "summary.json").write_text(json.dumps({"transport": "ENet", "scenario": args.scenario,
            "participants": len(modes), "failures": failures, "limitations": limitations}, indent=2))
        print(f"Results: {output}", flush=True)
        if not args.keep_staging:
            resolved = staging.resolve()
            if resolved.parent != staging_parent or not resolved.name.startswith("run-"):
                raise RuntimeError(f"Refusing cleanup outside own staging directory: {resolved}")
            shutil.rmtree("\\\\?\\" + str(resolved) if os.name == "nt" else resolved)
    return 1 if failures else 0


if __name__ == "__main__":
    raise SystemExit(main())
