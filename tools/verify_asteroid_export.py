"""Build an isolated Windows export and verify asteroid inputs without editor source files."""
import os
from pathlib import Path
import shutil
import subprocess
import tempfile


def main():
    root = Path(__file__).resolve().parents[1]
    game = root / "sMPGWM.Game"
    engine = os.environ.get("GODOT_BIN", str(Path.home() / "godot_engine/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe"))
    staging = Path(tempfile.mkdtemp(prefix="asteroid-export-"))
    project = staging / "project"
    output = staging / "export"
    project.mkdir()
    output.mkdir()
    print(f"Asteroid export evidence: {staging}", flush=True)
    for directory in ("Scripts", "addons", "assets/game_data/entities/worlds/asteroids",
                      "assets/game_data/schemas/worlds/asteroids", "assets/world/asteroids"):
        shutil.copytree(game / directory, project / directory)
    shutil.copyfile(game / "sMPGWM.csproj", project / "sMPGWM.csproj")
    shutil.copyfile(game / "sMPGWM.sln", project / "sMPGWM.sln")
    fixture = project / "Scripts/Verification/AsteroidExportVerification.cs"
    fixture.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(root / "tools/fixtures/AsteroidExportVerification.cs.txt", fixture)
    (project / "project.godot").write_text('''config_version=5
[application]
config/name="Asteroid Export Verification"
run/main_scene="res://verification.tscn"
config/features=PackedStringArray("4.7", "C#", "GL Compatibility")
[dotnet]
project/assembly_name="sMPGWM"
[editor_plugins]
enabled=PackedStringArray("res://addons/asteroid_export/plugin.cfg")
[rendering]
renderer/rendering_method="gl_compatibility"
''', encoding="utf-8")
    (project / "verification.tscn").write_text('''[gd_scene load_steps=2 format=3]
[ext_resource type="Script" path="res://Scripts/Verification/AsteroidExportVerification.cs" id="1"]
[node name="Verification" type="Node"]
script = ExtResource("1")
''', encoding="utf-8")
    (project / "export_presets.cfg").write_text('''[preset.0]
name="Windows Verification"
platform="Windows Desktop"
runnable=true
export_filter="all_resources"
include_filter=""
exclude_filter=""
export_path=""
script_export_mode=2
[preset.0.options]
binary_format/embed_pck=true
binary_format/architecture="x86_64"
texture_format/s3tc_bptc=true
application/modify_resources=false
codesign/enable=false
dotnet/include_scripts_content=false
dotnet/include_debug_symbols=false
dotnet/embed_build_outputs=false
''', encoding="utf-8")

    def run(name, args, cwd=project, env=None):
        log = staging / f"{name}.log"
        with log.open("w", encoding="utf-8") as stream:
            result = subprocess.run(args, cwd=cwd, env=env, stdout=stream, stderr=subprocess.STDOUT, timeout=240)
        text = log.read_text(encoding="utf-8", errors="replace")
        if result.returncode or "ERROR:" in text:
            errors = "\n".join(line for line in text.splitlines() if "ERROR:" in line)
            raise RuntimeError(f"{name} failed ({result.returncode}), see {log}:\n{errors[:4000]}\n{text[-4000:]}")
        print(f"{name}: passed; log={log}", flush=True)
        return text

    run("build", ["dotnet", "build", str(project / "sMPGWM.csproj")])
    run("import", [engine, "--headless", "--editor", "--path", str(project), "--import"])
    executable = output / "asteroid_verification.exe"
    run("export", [engine, "--headless", "--editor", "--path", str(project), "--export-debug", "Windows Verification", str(executable)])
    project.rename(staging / "source-hidden-after-export")
    environment = dict(os.environ, APPDATA=str(staging / "runtime-userdata"), XDG_DATA_HOME=str(staging / "runtime-userdata"))
    overlays = staging / "asteroid-collider-overlays.svg"
    text = run("runtime", [str(executable), "--headless", "--", f"--asteroid-overlays={overlays}"], cwd=output, env=environment)
    if "ASTEROID_EXPORT PASS" not in text:
        raise RuntimeError(f"Exported runtime did not verify its asteroid inputs:\n{text[-16000:]}")
    for line in text.splitlines():
        if "ASTEROID_EXPORT PASS" in line:
            print(line, flush=True)
    if not overlays.is_file():
        raise RuntimeError("Exported runtime did not generate collider overlay evidence.")
    print(f"Collider contact sheet: {overlays}", flush=True)


if __name__ == "__main__":
    main()
