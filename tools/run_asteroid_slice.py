"""Verify per-field ENet admission, regeneration and re-entry for separated players."""
import argparse
import json
import platform
from datetime import datetime, timezone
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
    parser.add_argument("--players", type=int, choices=(3, 5, 10), default=5)
    parser.add_argument("--trace-recovery", action="store_true", help="Trace movement recovery in the isolated test project.")
    parser.add_argument("--origin-exits", action="store_true", help="Diagnostic long-distance exits near the universe origin.")
    parser.add_argument("--hold-on-failure", action="store_true", help="Keep the failed test host available for debugger inspection for 120 seconds.")
    parser.add_argument("--attach-before-clients", action="store_true", help="Wait for continue-clients in the log directory after host readiness.")
    parser.add_argument("--disable-celestial-areas", action="store_true", help="Diagnostic control: suppress native celestial area activation in the copied project.")
    parser.add_argument("--stack-tool", type=Path, help="Run an isolated dotnet-stack executable automatically on the first watchdog stall.")
    parser.add_argument("--report", type=Path, help="Write the successful transport evidence as JSON.")
    options = parser.parse_args()
    if options.stack_tool and not options.stack_tool.is_file():
        parser.error("--stack-tool must name an existing dotnet-stack executable")
    root = Path(__file__).resolve().parents[1]
    engine = os.environ.get("GODOT_BIN", str(Path.home() / "godot_engine/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe"))
    staging = Path(tempfile.mkdtemp(prefix="asteroid-network-"))
    project = staging / "project"
    print(f"Asteroid network evidence: {staging}", flush=True)
    shutil.copytree(root / "sMPGWM.Game", project, ignore=lambda directory, names: [name for name in names if name in ("shader_cache", "obj") or (name == "editor" and Path(directory).name == ".godot")])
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
                       ("regeneration_delay_seconds", "3"), ("size", '"small"')):
        content, count = re.subn(rf"(?m)^{key}\s*=.*$", f"{key}={value}", content)
        if count != 1:
            raise RuntimeError(f"Expected one configuration key: {key}")
    if options.trace_recovery:
        content, count = re.subn(r"(?m)^log_level_value\s*=.*$", 'log_level_value = "Trace"', content)
        if count != 1:
            raise RuntimeError("Expected one configuration key: log_level_value")
    config.write_text(content, encoding="utf-8")
    if options.disable_celestial_areas:
        areas = project / "Scripts/AbilitySystem/NativeCircularArea.cs"
        source = areas.read_text(encoding="utf-8").replace("_collision.Disabled = false;", "").replace("Monitoring = true;", "")
        areas.write_text(source, encoding="utf-8")
    if options.trace_recovery:
        network = project / "Scripts/NetworkSystem/NetworkManager.cs"
        source = network.read_text(encoding="utf-8")
        source = source.replace('private void RequestBaseline(string session, long request)\n    {',
            'private void RequestBaseline(string session, long request)\n    {\n        if (Log.IsEnabled(LogLevel.Trace)) Log.Trace($"RECOVERY HOST request={request} peer={Multiplayer.GetRemoteSenderId()} ready={_joins.Is(Multiplayer.GetRemoteSenderId(), PeerJoinPhase.Ready)} session={session == SynchronizationCoordinator!.SessionWireIdentity}");')
        source = source.replace('SynchronizationCoordinator?.Receive(payload, true, request);',
            '{ var accepted = SynchronizationCoordinator?.Receive(payload, true, request); if (Log.IsEnabled(LogLevel.Trace)) Log.Trace($"RECOVERY CLIENT request={request} accepted={accepted} bytes={payload.Length}"); }')
        source = source.replace('RpcId(peer, nameof(ReceiveBaseline), request, SynchronizationCoordinator.Baseline());',
            'var response = RpcId(peer, nameof(ReceiveBaseline), request, SynchronizationCoordinator.Baseline()); if (Log.IsEnabled(LogLevel.Trace)) Log.Trace($"RECOVERY HOST response={request} peer={peer} tick={SynchronizationCoordinator.CompletedTick} result={response}");')
        network.write_text(source, encoding="utf-8")
        synchronization = project / "Scripts/NetworkSystem/SynchronizationCoordinator.cs"
        source = synchronization.read_text(encoding="utf-8")
        source = source.replace('if (!MovementWire.ReadSnapshot(bytes, _resolveEntity ??= NetworkManager.ResolveNetworkEntity, samples, out var session, out var tick)) return false;',
            'if (!MovementWire.ReadSnapshot(bytes, _resolveEntity ??= NetworkManager.ResolveNetworkEntity, samples, out var session, out var tick)) { if (baseline) if (Log.IsEnabled(LogLevel.Trace)) Log.Trace($"RECOVERY REJECT decode bytes={bytes.Length}"); return false; }')
        source = source.replace('if (!_client.AcceptsBaseline(session, request)) return false;',
            'if (!_client.AcceptsBaseline(session, request)) { if (Log.IsEnabled(LogLevel.Trace)) Log.Trace($"RECOVERY REJECT identity session={session == Session} request={request}/{_client.Request}"); return false; }')
        source = source.replace('if (samples.Count != expected) return false;',
            'if (samples.Count != expected) { if (Log.IsEnabled(LogLevel.Trace)) Log.Trace($"RECOVERY REJECT topology count={samples.Count}/{expected}"); return false; }')
        source = source.replace('                return false;\n        if (baseline)',
            '                { if (baseline) if (Log.IsEnabled(LogLevel.Trace)) Log.Trace($"RECOVERY REJECT configuration entity={sample.Entity} revision={sample.ConfigurationRevision}/{ship.MovementConfigurationRevision} enabled={sample.MovementEnabled}/{ship.MovementEnabled}"); return false; }\n        if (baseline)')
        source = source.replace('owner.ControlGeneration != sample.Generation) return false;',
            'owner.ControlGeneration != sample.Generation) { if (Log.IsEnabled(LogLevel.Trace)) Log.Trace($"RECOVERY REJECT binding peer={sample.Peer} entity={sample.Entity} generation={sample.Generation}"); return false; }')
        mark = "sMPGWM.Scripts.Verification.AsteroidNetworkVerification.Mark"
        for statement, stage in (("NetworkManager.PublishWorldTopology();", "topology"),
                                 ("NetworkManager.PublishGameplay(tick);", "gameplay publication"),
                                 ("NetworkManager.PublishMovement(Baseline());", "movement publication")):
            source = source.replace(statement, f'{mark}("{stage}"); {statement} {mark}("{stage} done");')
        synchronization.write_text(source, encoding="utf-8")
        source = fixture.read_text(encoding="utf-8")
        source = source.replace("    private bool _host,", '''    private static string _traceStage = "starting";
    private static long _traceStamp;
    private static System.Threading.Timer? _watchdog;
    internal static void Mark(string stage)
    {
        System.Threading.Volatile.Write(ref _traceStage, stage);
        System.Threading.Interlocked.Exchange(ref _traceStamp, System.Environment.TickCount64);
    }
    private bool _host,''')
        source = source.replace('_stage = 3; _phaseStarted = Time.GetTicksMsec();', '''_stage = 3; _phaseStarted = Time.GetTicksMsec();
            _watchdog = new System.Threading.Timer(_ =>
            {
                var elapsed = System.Environment.TickCount64 - System.Threading.Interlocked.Read(ref _traceStamp);
                if (elapsed > 1500) LogManager.Warning($"RECOVERY STALL stage={System.Threading.Volatile.Read(ref _traceStage)} elapsed_ms={elapsed}", channel: "AsteroidNetworkVerification");
            }, null, 1000, 1000);''')
        fixture.write_text(source, encoding="utf-8")
        gameplay = project / "Scripts/GamePlaySystem/GameplaySimulation.cs"
        source = gameplay.read_text(encoding="utf-8")
        for statement, stage in (("_world.StepAgentSpawners(step.DeltaSeconds);", "spawners"),
                                 ("_world.ShipNeighbours.Rebuild(_world);", "ship neighbours"),
                                 ("_world.StepCelestialAreas(_abilities, step);", "celestial areas"),
                                 ("_world.StepSpaceStations(step);", "stations"),
                                 ("WeaponSimulation.Step(tick, ready);", "weapons"),
                                 ("ToolSimulation.Step(tick, ready);", "tools"),
                                 ("_world.StepAsteroids(tick);", "asteroid step"),
                                 ("_world.StepLoot(step.DeltaSeconds, ready);", "loot")):
            source = source.replace(statement, f'{mark}("{stage}"); {statement} {mark}("{stage} done");')
        source = source.replace("            foreach (var player in _world.Participants)",
                                f'            {mark}("ship movement");\n            foreach (var player in _world.Participants)')
        gameplay.write_text(source, encoding="utf-8")
        idle = project / "Scripts/WorldSystem/GameWorld.Loot.cs"
        source = idle.read_text(encoding="utf-8")
        source = source.replace("if (_asteroidReconcileQueued) ReconcileAsteroids();",
                                f'{mark}("idle reconcile"); if (_asteroidReconcileQueued) ReconcileAsteroids();')
        source = source.replace("ContinueAsteroidPreparation();",
                                f'{mark}("idle prepare"); ContinueAsteroidPreparation(); {mark}("idle done");')
        idle.write_text(source, encoding="utf-8")
        stations = project / "Scripts/WorldSystem/GameWorld.SpaceStations.cs"
        source = stations.read_text(encoding="utf-8")
        source = source.replace("    private void ReconcileSpaceStations()\n    {",
                                f'    private void ReconcileSpaceStations()\n    {{\n        {mark}("station reconcile entry");')
        source = source.replace("if (StationAssets == null || _spaceStations.Count == 0) return;",
                                f'if (StationAssets == null || _spaceStations.Count == 0) {{ {mark}("station reconcile empty"); return; }}')
        for statement, stage in (("_stationPool.Release(station.Id);", "station release"),
                                 ("_stationPool.Activate(station);", "station activate")):
            source = source.replace(statement, f'{mark}("{stage}"); {statement} {mark}("{stage} done");')
        source = source.replace("        }\n    }\n\n    internal void ClearSpaceStations()",
                                f'        }}\n        {mark}("station reconcile exit");\n    }}\n\n    internal void ClearSpaceStations()')
        stations.write_text(source, encoding="utf-8")
        areas = project / "Scripts/AbilitySystem/NativeCircularArea.cs"
        source = areas.read_text(encoding="utf-8")
        for statement, stage in (("_collision.Disabled = false;", "area shape enable"),
                                 ("Monitoring = true;", "area monitoring enable")):
            source = source.replace(statement, f'{mark}("{stage}"); {statement} {mark}("{stage} done");')
        areas.write_text(source, encoding="utf-8")
        discovery = project / "Scripts/GamePlaySystem/CelestialDiscoveryUpdater.cs"
        source = discovery.read_text(encoding="utf-8")
        for statement in ("world.UpdateCelestialDiscovery();", "world.UpdateAsteroidDiscovery();"):
            source = source.replace(statement, f'{mark}("{statement}"); {statement} {mark}("discovery done");')
        discovery.write_text(source, encoding="utf-8")
        player = project / "Scripts/PlayerControllerSystem/PlayerController.cs"
        source = player.read_text(encoding="utf-8").replace("ShipSensorController?.Refresh();",
            f'{{ {mark}("sensor refresh"); ShipSensorController?.Refresh(); {mark}("sensor refresh done"); }}')
        player.write_text(source, encoding="utf-8")
        for relative, statements in (
                ("Scripts/ParallaxSystem/ParallaxMotion.cs", ("UpdateCoverage();", "CompleteBakes();", "PresentCoverage();", "StartBakes();")),
                ("Scripts/UniverseSystem/CelestialPresenter.cs", ("CompleteBakes();", "PrepareMapBatch();", "UpdateCoverage(delta);"))):
            target = project / relative
            source = target.read_text(encoding="utf-8")
            for statement in statements:
                label = target.stem + "." + statement
                source = source.replace(statement, f'{mark}("{label}"); {statement} {mark}("{label} done");')
            target.write_text(source, encoding="utf-8")
    subprocess.run(["dotnet", "build", str(project / "sMPGWM.csproj")], check=True)
    processes = []
    stack_capture = None

    def launch(name, host=False):
        log = staging / f"{name}.log"
        stream = log.open("w", encoding="utf-8")
        args = [engine, "--headless", "--path", str(project), "--",
                f"--asteroid-stop={staging / ('finish-' + name)}", f"--asteroid-players={options.players}"]
        if host:
            args.append("--asteroid-host")
        if options.origin_exits:
            args.append("--asteroid-origin-exits")
        environment = dict(os.environ, APPDATA=str(staging / name / "userdata"), XDG_DATA_HOME=str(staging / name / "userdata"))
        process = subprocess.Popen(args, stdout=stream, stderr=subprocess.STDOUT, env=environment)
        processes.append((name, process, stream, log))
        deadline = time.monotonic() + 600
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
        if options.attach_before_clients:
            gate = staging / "continue-clients"
            print(f"ASTEROID_DEBUG attach_host_pid={processes[0][1].pid} continue_file={gate}", flush=True)
            deadline = time.monotonic() + 300
            while not gate.exists():
                if time.monotonic() > deadline or processes[0][1].poll() is not None:
                    raise RuntimeError("Debugger attach gate expired or host exited")
                time.sleep(.2)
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
        deadline = time.monotonic() + 180
        while time.monotonic() < deadline:
            host_text = processes[0][3].read_text(encoding="utf-8", errors="replace")
            if options.stack_tool and stack_capture is None and "RECOVERY STALL" in host_text:
                host_pid = processes[0][1].pid
                if os.name == "nt":
                    lookup = subprocess.run(["powershell", "-NoProfile", "-Command",
                        f"Get-CimInstance Win32_Process -Filter 'ParentProcessId={host_pid}' | "
                        "Where-Object { $_.Name -like 'Godot*' } | Select-Object -ExpandProperty ProcessId"],
                        check=True, capture_output=True, text=True)
                    children = lookup.stdout.split()
                    if len(children) != 1:
                        raise RuntimeError(f"Expected one native Godot host child, found {children}")
                    host_pid = int(children[0])
                stack_path = staging / "host-managed-stack.txt"
                stream = stack_path.open("w", encoding="utf-8")
                capture = subprocess.Popen([str(options.stack_tool), "report", "--process-id", str(host_pid)],
                                           stdout=stream, stderr=subprocess.STDOUT)
                stack_capture = (capture, stream)
                print(f"ASTEROID_DEBUG stack_capture_pid={host_pid} output={stack_path}", flush=True)
            if "ASTEROID_CHECK STREAMED" in host_text and all(
                    "ASTEROID_CHECK REENTERED" in entry[3].read_text(encoding="utf-8", errors="replace")
                    for entry in processes[1:]):
                break
            for name, process, _, log in processes:
                text = log.read_text(encoding="utf-8", errors="replace")
                if process.poll() is not None or "ASTEROID_CHECK FAIL" in text:
                    raise RuntimeError(f"{name} scenario failed: {text[-12000:]}")
            time.sleep(.2)
        else:
            raise RuntimeError("Regeneration/re-entry did not finish within 180 seconds")
        host_fields = {(a,b):c for a,b,c in re.findall(r"ASTEROID_CHECK FIELD id=(\d+) generation=(\d+) digest=([A-F0-9]+)", host_text)}
        for name, _, _, log in processes[1:]:
            fields = re.findall(r"ASTEROID_CHECK FIELD id=(\d+) generation=(\d+) digest=([A-F0-9]+)", log.read_text(encoding="utf-8", errors="replace"))
            if not any(generation == "2" for _, generation, _ in fields):
                raise RuntimeError(f"{name} never installed the regenerated field")
            for field, generation, digest in fields:
                if (field,generation) in host_fields and host_fields[(field,generation)] != digest:
                    raise RuntimeError(f"{name} diverged from host field {field} generation {generation}")
        remaining = options.players
        for entry in reversed(processes[1:]):
            stop(entry)
            remaining -= 1
            wait_for_host_count(remaining)
        stop(processes[0])
        world = re.search(r"ASTEROID_CHECK WORLD seed=(-?\d+) size=(\w+) assets=(\S+)", host_text)
        report = {"transport": "ENet", "players": options.players, "passed": True,
                  "utc": datetime.now(timezone.utc).isoformat(), "machine": platform.platform(),
                  "processor": platform.processor(), "logs": str(staging), "descriptor_count": int(expected[0]),
                  "descriptor_digest": expected[1], "seed": int(world[1]) if world else None,
                  "universe_size": world[2] if world else None, "asteroid_content": world[3] if world else None,
                  "regeneration_delay_seconds": 3, "layout_variant_count": 4, "regenerated_fields": sum(g == "2" for _,g in host_fields),
                  "exit_mode": "origin" if options.origin_exits else "clear_chunks",
                  "celestial_areas_enabled": not options.disable_celestial_areas,
                  "checks": ["initial join", "late join", "separated field admissions", "matching arrangements",
                             "native colliders", "whole-field regeneration", "leave/re-entry", "teardown"]}
        if options.report:
            options.report.parent.mkdir(parents=True, exist_ok=True)
            options.report.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
        print(f"ASTEROID_NETWORK passed players={options.players}: initial/late join, per-field records, active colliders, regeneration, re-entry, teardown", flush=True)
    except Exception:
        if options.hold_on_failure and processes:
            print(f"ASTEROID_DEBUG host_pid={processes[0][1].pid} logs={staging} holding_for_debugger_seconds=120", flush=True)
            for _ in range(24):
                time.sleep(5)
        raise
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
        if stack_capture:
            capture, stream = stack_capture
            try:
                capture.wait(timeout=15)
            except subprocess.TimeoutExpired:
                capture.terminate()
                capture.wait()
            stream.close()


if __name__ == "__main__":
    main()
