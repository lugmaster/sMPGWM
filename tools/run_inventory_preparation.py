"""Measure the rendered inventory presentation in isolated fresh Godot processes.

The default matrix covers real LAN host, joining client and restored-session
startup. Direct presentation modes provide focused diagnostics and cold baselines.
"""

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


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--trials", type=int, default=5)
    parser.add_argument("--mode", choices=("all", "presentation", "restored-presentation", "host", "restored-session", "client-session"), default="all")
    parser.add_argument("--cold", action="store_true", help="Capture unprepared cold-opening baseline.")
    parser.add_argument("--no-build", action="store_true")
    parser.add_argument("--timeout", type=int, default=180)
    parser.add_argument("--keep-staging", action="store_true")
    args = parser.parse_args(argv)
    if args.mode == "all":
        if args.cold:
            args.mode = "presentation"
        else:
            failed = False
            for index, mode in enumerate(("host", "client-session", "restored-session")):
                arguments = ["--mode", mode, "--trials", str(args.trials), "--timeout", str(args.timeout)]
                if args.no_build or index > 0: arguments.append("--no-build")
                if args.keep_staging: arguments.append("--keep-staging")
                failed = main(arguments) != 0 or failed
            return 1 if failed else 0
    if args.cold and args.mode in ("host", "restored-session", "client-session"):
        parser.error("--cold is only supported for direct presentation modes")
    if args.trials < 1 or args.timeout < 1:
        parser.error("trials and timeout must be positive")
    root = Path(__file__).resolve().parents[1]
    game = root / "sMPGWM.Game"
    godot = Path(os.environ.get("GODOT_BIN", str(Path.home() / "godot_engine/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe")))
    if not godot.is_file():
        parser.error(f"Godot not found: {godot}. Set GODOT_BIN.")
    if not args.no_build:
        result = subprocess.run(["dotnet", "build", str(root / "sMPGWM.Tests/sMPGWM.Tests.csproj"), "-c", "Release", "--verbosity", "minimal"], cwd=root)
        if result.returncode:
            return result.returncode
    label = datetime.now().strftime("%Y%m%d-%H%M%S-%f")
    output = root / "sMPGWM.Tests/TestResults/inventory-preparation" / label
    output.mkdir(parents=True)
    staging_parent = (root / "artifacts/inventory-preparation").resolve()
    staging_parent.mkdir(parents=True, exist_ok=True)
    staging = Path(tempfile.mkdtemp(prefix="run-", dir=staging_parent)).resolve()
    failures = []
    try:
        for relative in ("Scripts", "scenes", "assets", "config", ".godot/imported"):
            shutil.copytree(game / relative, staging / relative)
        shutil.copy2(game / ".godot/uid_cache.bin", staging / ".godot/uid_cache.bin")
        # The editor/runtime loads Debug's directory; its contents are the Release build.
        shutil.copytree(game / ".godot/mono/temp/bin/Release", staging / ".godot/mono/temp/bin/Debug")
        project = (game / "project.godot").read_text(encoding="utf-8-sig")
        lines = []
        for line in project.splitlines():
            if line.startswith(("GameFlowManager=", "SteamworksHelper=", "enabled=PackedStringArray")):
                continue
            if line.startswith("run/main_scene="):
                line = 'run/main_scene="res://inventory_benchmark.tscn"'
            lines.append(line)
        (staging / "project.godot").write_text("\n".join(lines) + "\n", encoding="utf-8")
        (staging / "inventory_benchmark.tscn").write_text('''[gd_scene load_steps=2 format=3]
[ext_resource type="Script" path="res://Scripts/UtilitySystem/Mocks/InventoryPreparationBenchmarkHost.cs" id="1"]
[node name="InventoryBenchmark" type="Node"]
script = ExtResource("1")
''', encoding="utf-8")
        assembly = root / "sMPGWM.Tests/bin/Release/net8.0/sMPGWM.Tests.dll"
        for trial in range(1, args.trials + 1):
            trial_dir = output / f"trial-{trial:02}"
            trial_dir.mkdir()
            environment = os.environ.copy()
            environment["APPDATA"] = str(staging / "userdata" / str(trial))
            environment["XDG_DATA_HOME"] = environment["APPDATA"]
            server = None
            server_stdout = None
            server_stderr = None
            if args.mode == "client-session":
                with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as reservation:
                    reservation.bind(("127.0.0.1", 0))
                    port = reservation.getsockname()[1]
                environment["SMPGWM_BENCHMARK_PORT"] = str(port)
                environment["SMPGWM_BENCHMARK_READY_FILE"] = str(trial_dir / "server.ready")
                environment["SMPGWM_BENCHMARK_STOP_FILE"] = str(trial_dir / "server.stop")
                environment["SMPGWM_BENCHMARK_CHANGE_FILE"] = str(trial_dir / "server.change")
            command = [str(godot), "--path", str(staging), "--position", "0,0", "--", str(assembly),
                       str(trial_dir / "measurements.json"), args.mode, "cold" if args.cold else "prepared"]
            print(f"Rendered inventory trial {trial}/{args.trials}: {trial_dir}", flush=True)
            try:
                if args.mode == "client-session":
                    server_stdout = (trial_dir / "server-stdout.log").open("w", encoding="utf-8")
                    server_stderr = (trial_dir / "server-stderr.log").open("w", encoding="utf-8")
                    server_environment = environment.copy()
                    server_environment["APPDATA"] = str(staging / "server-userdata" / str(trial))
                    server_environment["XDG_DATA_HOME"] = server_environment["APPDATA"]
                    server = subprocess.Popen([str(godot), "--headless", "--path", str(staging), "--", str(assembly),
                        str(trial_dir / "server.json"), "server", "prepared"], cwd=staging, env=server_environment,
                        stdout=server_stdout, stderr=server_stderr)
                    deadline = time.monotonic() + args.timeout
                    while not (trial_dir / "server.ready").exists():
                        if server.poll() is not None:
                            raise RuntimeError(f"Authority exited before ready: {server.returncode}")
                        if time.monotonic() > deadline:
                            raise TimeoutError("Authority startup timed out")
                        time.sleep(0.1)
                with (trial_dir / "stdout.log").open("w", encoding="utf-8") as stdout, (trial_dir / "stderr.log").open("w", encoding="utf-8") as stderr:
                    result = subprocess.run(command, cwd=staging, env=environment, stdout=stdout, stderr=stderr, timeout=args.timeout)
                    if result.returncode:
                        failures.append({"trial": trial, "exit_code": result.returncode})
            except (subprocess.TimeoutExpired, TimeoutError, RuntimeError) as error:
                failures.append({"trial": trial, "error": str(error)})
            finally:
                if server is not None:
                    (trial_dir / "server.stop").write_text("stop", encoding="utf-8")
                    try:
                        server.wait(timeout=15)
                    except subprocess.TimeoutExpired:
                        server.kill()
                        server.wait()
                        failures.append({"trial": trial, "error": "Authority shutdown timed out"})
                    if server.returncode:
                        failures.append({"trial": trial, "server_exit_code": server.returncode})
                if server_stdout: server_stdout.close()
                if server_stderr: server_stderr.close()
            if not (trial_dir / "stderr.log").exists():
                (trial_dir / "stderr.log").write_text("Client was not started", encoding="utf-8")
            errors = (trial_dir / "stderr.log").read_text(encoding="utf-8", errors="replace")
            if any(line.startswith(("ERROR:", "SCRIPT ERROR:")) for line in errors.splitlines()):
                failures.append({"trial": trial, "error": "Godot lifecycle/runtime errors; see stderr.log"})
            if (trial_dir / "server-stderr.log").exists():
                server_errors = (trial_dir / "server-stderr.log").read_text(encoding="utf-8", errors="replace")
                if any(line.startswith(("ERROR:", "SCRIPT ERROR:")) for line in server_errors.splitlines()):
                    failures.append({"trial": trial, "error": "Authority runtime errors; see server-stderr.log"})
            if not (trial_dir / "measurements.json").is_file():
                failures.append({"trial": trial, "error": "No measurements produced"})
        (output / "summary.json").write_text(json.dumps({"mode": args.mode, "cold": args.cold, "trials": args.trials,
            "build": "Release", "full_plan_acceptance": False,
            "limitations": ["LAN transport; Steam transport not exercised"] if args.mode in ("host", "restored-session", "client-session") else ["No real session startup", "UI-only world load"],
            "failures": failures}, indent=2), encoding="utf-8")
        print(f"Results: {output}", flush=True)
        return 1 if failures else 0
    finally:
        if not args.keep_staging:
            resolved = staging.resolve()
            if resolved.parent != staging_parent or not resolved.name.startswith("run-"):
                raise RuntimeError(f"Refusing cleanup outside own staging directory: {resolved}")
            for attempt in range(10):
                try:
                    cleanup_path = "\\\\?\\" + str(resolved) if os.name == "nt" else str(resolved)
                    shutil.rmtree(cleanup_path)
                    break
                except OSError:
                    if attempt == 9:
                        raise
                    time.sleep(0.25)


if __name__ == "__main__":
    raise SystemExit(main())
