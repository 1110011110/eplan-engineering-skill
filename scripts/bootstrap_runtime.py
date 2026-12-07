"""Prepare the local EPLAN runtime or print a read-only installation plan."""

from __future__ import annotations

import argparse
import importlib.util
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory

if __package__:
    from . import preflight_env
    from ._common import SKILL_ROOT, configure_stdio
    from .privacy_audit import PREBUILT, verified_prebuilt
else:
    import preflight_env
    from _common import SKILL_ROOT, configure_stdio
    from privacy_audit import PREBUILT, verified_prebuilt


STARTER = "Eplan.EplApi.Starteru.dll"
BRIDGE = "EplanEngineering.DataPortalBridge.dll"
LOCAL_PATHS = "eplan-runtime.paths"
NATIVE = frozenset({
    "NativeLauncher.exe", "NativeLauncher.exe.config", "ProductionMergeWorker.dll",
    "MergeOperations.dll", "BackupActionOperations.dll",
})
API = PREBUILT["eplan2027"] - (NATIVE | {BRIDGE})
PACKAGES = {"openpyxl": ("openpyxl",), "PyMuPDF": ("pymupdf", "fitz")}
IS_WINDOWS = os.name == "nt"


def has_python_package(modules: str | tuple[str, ...]) -> bool:
    names = (modules,) if isinstance(modules, str) else modules
    return any(importlib.util.find_spec(module) is not None for module in names)


def options(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--eplan-version")
    parser.add_argument("--platform-bin", type=Path)
    parser.add_argument("--variant-bin", type=Path)
    parser.add_argument("--config", type=Path, help="Existing settings used for discovery")
    parser.add_argument("--rebuild", action="store_true")
    parser.add_argument("--install-python-deps", action="store_true")
    parser.add_argument("--write-config", action="store_true", help="Write or update local settings in the working directory")
    parser.add_argument("--dry-run", action="store_true")
    return parser.parse_args(argv)


def plan_install(args, root: Path = SKILL_ROOT) -> dict:
    preflight_args = preflight_env.parse_args([])
    for setting in ("eplan_version", "platform_bin", "variant_bin", "config"):
        setattr(preflight_args, setting, getattr(args, setting))
    inventory = preflight_env.inspect(preflight_args)
    version = inventory["detectedVersionDirectory"] or ""
    year = version.split(".")[0]
    platform, variant = inventory["platformBin"], inventory["variantBin"]
    blockers = []
    if not IS_WINDOWS:
        blockers.append("EPLAN runtime installation requires Windows.")
    if year not in preflight_env.TESTED_VERSIONS:
        blockers.append("Select an installed EPLAN 2025, 2026, or 2027 version.")
    if not platform or not all(inventory["platformFiles"].values()):
        blockers.append("A complete EPLAN Platform Bin directory is required.")
    if not variant or not any(inventory["variantLauncherFiles"].values()):
        blockers.append("An Electric P8 or CPM product Bin directory is required.")
    if args.platform_bin or args.variant_bin or args.eplan_version:
        for message in inventory["blockers"]:
            if "differs" in message:
                blockers.append(message)
    missing = [name for name, modules in PACKAGES.items() if not has_python_package(modules)]
    if missing and not args.install_python_deps:
        blockers.append("Install " + ", ".join(missing) + " or pass --install-python-deps.")

    assets = API | (NATIVE | {BRIDGE} if year == "2027" else set())
    source = root / "runtime" / "prebuilt" / "eplan2027"
    method = "build"
    if year == "2027" and not args.rebuild:
        try:
            verified_prebuilt(source, require_complete=True)
            method = "prebuilt"
        except (OSError, ValueError) as error:
            blockers.append(f"Bundled runtime verification failed: {error}. Use --rebuild to build from source.")

    compiler = Path(os.environ.get("SystemRoot", "Windows")) / "Microsoft.NET" / "Framework64" / "v4.0.30319" / "csc.exe"
    powershell = shutil.which("powershell") or shutil.which("pwsh")
    dotnet = shutil.which("dotnet")
    roslyn = None
    if year in preflight_env.TESTED_VERSIONS and method == "build" and dotnet:
        sdk_root = Path(dotnet).resolve().parent / "sdk"
        candidates = list(sdk_root.glob("*/Roslyn/bincore/csc.dll"))
        if candidates:
            roslyn = max(candidates, key=lambda p: preflight_env.version_order(p.parents[2].name.split("-")[0]))
    if method == "build":
        if not powershell or (not compiler.is_file() and not roslyn):
            blockers.append("Windows PowerShell and a Framework x64 C# compiler are required for a source build.")
        if year == "2027" and not dotnet:
            blockers.append("A .NET SDK that can target .NET 8 is required to rebuild the 2027 add-in.")

    destination = root / "runtime" / "local-bin"
    return {
        "ready": not blockers, "version": version or None, "platformBin": platform, "variantBin": variant,
        "method": method, "prebuiltDir": str(source), "destination": str(destination), "assets": sorted(assets),
        "missingPythonPackages": missing, "installPythonDeps": args.install_python_deps,
        "compiler": str(roslyn or compiler), "powershell": powershell, "dotnet": dotnet,
        "configOutput": str(Path.cwd() / ".eplan-skill.local.json") if args.write_config else None,
        "registerScript": str(destination / "RegisterDataPortalBridge.cs") if year == "2027" else None,
        "smokeCommand": [str(destination / "EplanApiLauncher.exe"), "--help"],
        "projectCommands": ["create-seed", "generate-pages", "verify-all", "verify-panel-form",
                            "build-reports", "render-dxf", "create-2d-macro", "run-builder",
                            "build-project-dsl"],
        "warnings": [],
        "blockers": blockers,
    }


def run(command, *, env=None):
    result = subprocess.run([str(arg) for arg in command], env=env, stdout=sys.stderr, stderr=sys.stderr)
    if result.returncode:
        raise RuntimeError(f"{Path(command[0]).name} exited with code {result.returncode}")


def build(plan: dict, stage: Path, scratch: Path, root: Path):
    platform = plan["platformBin"]
    compiler = plan["compiler"]
    run([plan["powershell"], "-NoProfile", "-ExecutionPolicy", "Bypass", "-File",
         root / "runtime/eplan-api-kit/build.ps1", "-PlatformBin", platform,
         "-CompilerPath", compiler, "-OutputDir", stage])
    if BRIDGE not in plan["assets"]:
        return
    bridge = root / "runtime/dataportal-bridge"
    run([sys.executable, "-B", bridge / "native/build.py", "--platform-bin", platform,
         "--output", stage, "--csc", compiler])
    output = scratch / "bridge"
    # Keep package metadata and other compiler output outside the source tree.
    env = {**os.environ, "DOTNET_NOLOGO": "1", "DOTNET_CLI_TELEMETRY_OPTOUT": "1"}
    run([plan["dotnet"], "build", bridge / "download/EplanEngineering.DataPortalBridge.csproj",
         "-c", "Release", f"-p:EplanBin={platform}", f"-p:BaseIntermediateOutputPath={scratch / 'obj'}/",
         "--output", output], env=env)
    shutil.copyfile(output / BRIDGE, stage / BRIDGE)


def write_config(plan: dict):
    path = Path(plan["configOutput"])
    values = preflight_env.read_object(path) if path.exists() else {}
    values.update({
        "eplanVersion": plan["version"], "eplanPlatformBin": plan["platformBin"],
        "eplanVariantBin": plan["variantBin"], "bridgeRoot": plan["destination"],
    })
    temporary = path.with_name(path.name + ".tmp")
    temporary.write_text(json.dumps(values, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    temporary.replace(path)


def install(plan: dict, root: Path = SKILL_ROOT):
    if plan["missingPythonPackages"]:
        try:
            run([sys.executable, "-m", "pip", "install", *plan["missingPythonPackages"]])
        except (OSError, RuntimeError) as error:
            message = (
                f"Optional Python dependency install failed ({error}); "
                "continuing native EplanApiLauncher.exe deployment. "
                f"Install {', '.join(plan['missingPythonPackages'])} manually before running Excel or PDF QA scripts."
            )
            plan.setdefault("warnings", []).append(message)
            plan["pythonDepsInstalled"] = False
            print(f"WARNING: {message}", file=sys.stderr)
        else:
            plan["pythonDepsInstalled"] = True
    else:
        plan["pythonDepsInstalled"] = True
    destination = Path(plan["destination"])
    if destination.is_symlink() or not destination.resolve().is_relative_to(root):
        raise ValueError("The runtime destination must stay inside the repository.")
    with TemporaryDirectory(prefix="eplan-runtime-") as temporary:
        scratch = Path(temporary)
        stage = scratch / "deployment"
        stage.mkdir()
        if plan["method"] == "prebuilt":
            assets = verified_prebuilt(Path(plan["prebuiltDir"]), require_complete=True)
            for name, path in assets.items():
                shutil.copyfile(path, stage / name)
        else:
            build(plan, stage, scratch, root)
        for name in plan["assets"]:
            if not (stage / name).is_file():
                raise ValueError(f"Build did not produce {name}")
        shutil.copyfile(Path(plan["platformBin"]) / STARTER, stage / STARTER)
        (stage / LOCAL_PATHS).write_text(
            "\n".join((plan["version"], plan["platformBin"], plan["variantBin"])) + "\n", encoding="utf-8")
        if plan["registerScript"]:
            registration = (root / "runtime/dataportal-bridge/download/RegisterDataPortalBridge.cs").read_text(
                encoding="utf-8-sig")
            locator = 'Environment.GetEnvironmentVariable("EPLAN_ENGINEERING_RUNTIME_BIN")'
            if locator not in registration:
                raise ValueError("Cannot bind the registration script to the local runtime directory.")
            local_path = '@"' + str(destination).replace('"', '""') + '"'
            (stage / "RegisterDataPortalBridge.cs").write_text(
                registration.replace(locator, local_path, 1), encoding="utf-8-sig")
        destination.mkdir(parents=True, exist_ok=True)
        manifest = destination / "runtime.local.json"
        old = preflight_env.read_object(manifest) if manifest.exists() else {}
        managed = API | NATIVE | {BRIDGE, STARTER, LOCAL_PATHS, "RegisterDataPortalBridge.cs"}
        present = {path.name for path in stage.iterdir()}
        obsolete = (set(old.get("files", [])) & managed) - present
        files = present | obsolete | {manifest.name}
        save = scratch / "previous"
        save.mkdir()
        for name in sorted(files):
            existing = destination / name
            if existing.is_symlink():
                raise ValueError(f"Unexpected local runtime link: {name}")
            if existing.is_file():
                shutil.copyfile(existing, save / name)
        touched = []
        (stage / manifest.name).write_text(
            json.dumps({"version": plan["version"], "files": sorted(present)}, indent=2) + "\n", encoding="utf-8")
        try:
            for name in [*sorted(present | obsolete), manifest.name]:
                target = destination / name
                if name in obsolete:
                    target.unlink(missing_ok=True)
                else:
                    replace_file(stage / name, target)
                touched.append(name)
        except OSError:
            for name in reversed(touched):
                target = destination / name
                if (save / name).exists():
                    replace_file(save / name, target)
                else:
                    target.unlink(missing_ok=True)
            raise
    if plan["configOutput"]:
        write_config(plan)


def replace_file(source: Path, destination: Path):
    with TemporaryDirectory(prefix=".runtime-update-", dir=destination.parent) as folder:
        pending = Path(folder) / destination.name
        shutil.copyfile(source, pending)
        pending.replace(destination)


def main(argv=None) -> int:
    configure_stdio()
    if sys.version_info < (3, 10):
        print("Python 3.10 or newer is required.", file=sys.stderr)
        return 2
    args = options(argv)
    try:
        plan = plan_install(args)
        if plan["ready"] and not args.dry_run:
            install(plan)
            plan["installed"] = True
    except (OSError, RuntimeError, ValueError) as error:
        plan = {"ready": False, "blockers": [str(error)]}
    print(json.dumps(plan, ensure_ascii=False, indent=2))
    return 0 if plan["ready"] else 2


if __name__ == "__main__":
    raise SystemExit(main())
