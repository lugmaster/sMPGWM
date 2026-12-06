"""Isolated native benchmark of separated fields at the preset's single-layer maximum."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import zipfile


def replace_once(source, old, new, label):
    count = source.count(old)
    if count != 1:
        raise ValueError(f"Native benchmark instrumentation {label}: expected one match, found {count}.")
    return source.replace(old, new, 1)


def instrument_pool(source):
    signatures = (
        "public void EnsureCapacity(int capacity)",
        "public void Prepare(AsteroidInstanceRecord record, long generation, int slot, long lease = 0)",
        "public void Commit(long instanceId)",
        "public void PublishField(int fieldId)",
        "public void Release(long instanceId)",
    )
    prepare = signatures[1]
    source = replace_once(source,
        prepare + " => Bind(record, generation, slot, false, lease);",
        prepare + "\n    {\n        Bind(record, generation, slot, false, lease);\n    }", "prepare body")
    for phase, signature in enumerate(signatures):
        opening = signature + "\n    {\n"
        source = replace_once(source, opening, opening +
            f"        // TEST-SUPPORT: NATIVE-POOL-TIMING-{phase + 1:03d}\n" +
            "        // Tests: tools/run_asteroid_performance.py\n" +
            f"        using var nativeTiming = new sMPGWM.Scripts.Verification.AsteroidNativeTimingScope({phase});\n",
            signature)
    return source


def snapshot_source(project, output):
    entries = {}
    with zipfile.ZipFile(output / "source.zip", "w", zipfile.ZIP_DEFLATED) as archive:
        for path in sorted(project.rglob("*")):
            relative = path.relative_to(project)
            if not path.is_file() or any(part in (".godot", "bin", "obj") for part in relative.parts):
                continue
            data = path.read_bytes()
            entries[relative.as_posix()] = hashlib.sha256(data).hexdigest()
            archive.writestr(relative.as_posix(), data)
    digest = hashlib.sha256(json.dumps(entries, sort_keys=True).encode()).hexdigest()
    (output / "source-hashes.json").write_text(json.dumps({"sha256": digest, "files": entries}, indent=2))
    return digest


def main(argv=None):
    parser = argparse.ArgumentParser()
    parser.add_argument("--output", required=True)
    parser.add_argument("--players", type=int, choices=(5, 10), default=10)
    parser.add_argument("--fields-per-region", type=int, choices=(1, 3), default=1)
    parser.add_argument("--cycles", type=int, choices=range(0, 11), default=0)
    parser.add_argument("--duration-seconds", type=int, choices=range(1, 3601), default=180, metavar="1..3600")
    parser.add_argument("--warmup-seconds", type=int, choices=range(0, 301), default=10, metavar="0..300")
    parser.add_argument("--source-root", type=Path, help="Use an isolated source checkout/archive with the current benchmark fixture.")
    parser.add_argument("--source-revision", help="Revision label for an archived source root; source hashes remain authoritative.")
    parser.add_argument("--stage-only", action="store_true", help="Prepare and validate the isolated source without building or running Godot.")
    args = parser.parse_args(argv)
    root = Path(__file__).resolve().parents[1]
    source_root = args.source_root.resolve() if args.source_root else root
    output = Path(args.output).resolve()
    if any((output / name).exists() for name in ("run.json", "report.json", "source.zip", "engine.log")):
        raise FileExistsError(f"Benchmark output already contains evidence; choose a fresh directory: {output}")
    output.mkdir(parents=True, exist_ok=True)
    staging = Path(tempfile.mkdtemp(prefix="asteroid-native-"))
    project = staging / "project"
    shutil.copytree(source_root / "sMPGWM.Game", project, ignore=lambda directory, names: [name for name in names if name in ("shader_cache", "obj") or (name == "editor" and Path(directory).name == ".godot")])
    for name in ("AsteroidNativePerformance", "AsteroidNativeMetrics", "AsteroidNativeTimingScope"):
        fixture = project / f"Scripts/Verification/{name}.cs"
        fixture.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(root / f"tools/fixtures/{name}.cs.txt", fixture)
    (project / "native.tscn").write_text('[gd_scene load_steps=2 format=3]\n[ext_resource type="Script" path="res://Scripts/Verification/AsteroidNativePerformance.cs" id="1"]\n[node name="NativeBenchmark" type="Node"]\nscript = ExtResource("1")\n')
    (project / "project.godot").write_text('config_version=5\n[application]\nconfig/name="Asteroid native benchmark"\nrun/main_scene="res://native.tscn"\n[autoload]\nConfigLoader="*res://Scripts/GameConfigSystem/ConfigLoader.cs"\nIconDefinitions="*res://Scripts/UtilitySystem/UiComponents/IconDefinitions.cs"\nModalController="*res://Scripts/UtilitySystem/UiComponents/ModalController.cs"\nDefinitionStartup="*res://Scripts/GameplayDataSystem/DefinitionStartup.cs"\n[dotnet]\nproject/assembly_name="sMPGWM"\n[rendering]\nrenderer/rendering_method="gl_compatibility"\n')
    pool_file = project / "Scripts/AsteroidSystem/AsteroidPool.cs"
    pool_file.write_text(instrument_pool(pool_file.read_text()))
    source_hash = snapshot_source(project, output)
    revision = args.source_revision
    if revision is None and source_root == root:
        revision = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=root, text=True).strip()
    (output / "run.json").write_text(json.dumps({"sourceSha256": source_hash, "staging": str(staging),
        "settings": vars(args), "head": revision}, indent=2, default=str))
    print("Native benchmark staging:", staging, flush=True)
    if args.stage_only:
        return
    subprocess.run(["dotnet", "build", str(project / "sMPGWM.csproj"), "-c", "Debug"], check=True)
    engine = os.environ.get("GODOT_BIN", str(Path.home() / "godot_engine/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe"))
    environment = dict(os.environ, APPDATA=str(staging / "userdata"), XDG_DATA_HOME=str(staging / "userdata"))
    with (output / "import.log").open("w", encoding="utf-8") as log:
        imported = subprocess.run([engine, "--headless", "--editor", "--path", str(project), "--import", "--quit"],
            env=environment, stdout=log, stderr=subprocess.STDOUT, timeout=600)
    if imported.returncode:
        raise RuntimeError((output / "import.log").read_text(encoding="utf-8", errors="replace")[-16000:])
    with (output / "engine.log").open("w", encoding="utf-8") as log:
        result = subprocess.run([engine, "--headless", "--path", str(project), "--", str(output / "report.json"),
            str(args.players), str(args.fields_per_region), str(args.cycles), str(args.duration_seconds), str(args.warmup_seconds)],
            env=environment, stdout=log, stderr=subprocess.STDOUT, timeout=600 + args.duration_seconds + args.warmup_seconds)
    if result.returncode or not (output / "report.json").exists():
        raise RuntimeError((output / "engine.log").read_text(encoding="utf-8", errors="replace")[-16000:])
    print((output / "report.json").read_text())


if __name__ == "__main__":
    main()
