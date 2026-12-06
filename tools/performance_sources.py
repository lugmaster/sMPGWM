"""Source selection and staging for the isolated performance matrix."""

from pathlib import Path
import shutil
import subprocess

FIXTURES = ("PerformanceVerification", "PerformanceRecorder", "AllocationRecorder", "AsteroidPerformanceWorkload")


def select_source_root(harness_root, requested=None):
    root = Path(requested).resolve() if requested else Path(harness_root).resolve()
    if not (root / "sMPGWM.Game/sMPGWM.csproj").is_file():
        raise ValueError(f"Performance source root has no sMPGWM.Game/sMPGWM.csproj: {root}")
    return root


def stage_project(source_root, harness_root, project):
    shutil.copytree(source_root / "sMPGWM.Game", project,
                    ignore=lambda directory, names: [name for name in names if name in ("shader_cache", "obj") or (name == "editor" and Path(directory).name == ".godot")])
    verification = project / "Scripts/Verification"
    verification.mkdir(parents=True, exist_ok=True)
    for name in FIXTURES:
        shutil.copyfile(harness_root / "tools/fixtures" / (name + ".cs.txt"), verification / (name + ".cs"))
    return verification


def source_identity(root, revision_label=None):
    root = root.resolve()
    result = subprocess.run(["git", "rev-parse", "--show-toplevel"], cwd=root,
                            capture_output=True, text=True, check=False)
    repository = result.returncode == 0 and Path(result.stdout.strip()).resolve() == root
    identity = {"root": str(root), "revision": revision_label, "gitRevision": None, "gitStatus": None}
    patch = b""
    if repository:
        identity["gitRevision"] = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=root, text=True).strip()
        identity["gitStatus"] = subprocess.check_output(["git", "status", "--short"], cwd=root, text=True)
        identity["revision"] = revision_label or identity["gitRevision"]
        patch = subprocess.check_output(["git", "diff", "--binary"], cwd=root)
    return identity, patch


def import_project_if_needed(project, engine, log_path, environment):
    if (project / ".godot/imported").is_dir():
        return False
    with log_path.open("w", encoding="utf-8") as log:
        result = subprocess.run([engine, "--headless", "--editor", "--path", str(project), "--import", "--quit"],
                                env=environment, stdout=log, stderr=subprocess.STDOUT, timeout=600, check=False)
    if result.returncode:
        raise RuntimeError(f"Performance project import failed ({result.returncode}); see {log_path}")
    return True
