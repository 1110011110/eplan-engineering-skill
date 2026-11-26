"""Inventory a local EPLAN installation, parts database, and optional bridge without opening them."""

from __future__ import annotations

import argparse
import importlib.metadata
import json
import os
from pathlib import Path
import sys


VERSIONS = ("2027", "2026", "2025")
PLATFORM_FILES = (
    "Eplan.exe",
    "Eplan.EplApi.Baseu.dll",
    "Eplan.EplApi.Systemu.dll",
    "Eplan.EplApi.DataModelu.dll",
    "Eplan.EplApi.MasterDatau.dll",
)


def read_object(path: Path) -> dict:
    data = json.loads(path.read_text(encoding="utf-8-sig"))
    if not isinstance(data, dict):
        raise ValueError(f"Expected a JSON object in {path}")
    return data


def file_present(path: Path) -> bool:
    return path.is_file() and path.stat().st_size > 0


def package_version(name: str) -> str | None:
    try:
        return importlib.metadata.version(name)
    except importlib.metadata.PackageNotFoundError:
        return None


def resolve_setting(value: object, base: Path, key: str) -> Path | None:
    if value is None:
        return None
    if not isinstance(value, str) or not value.strip():
        raise ValueError(f"{key} must be a path string or null")
    return (base / Path(value).expanduser()).resolve()


def find_platforms(requested: str) -> list[tuple[str, Path]]:
    roots = {
        (Path(os.environ[key]) / "EPLAN" / "Platform").resolve()
        for key in ("ProgramW6432", "ProgramFiles")
        if os.environ.get(key)
    }
    if os.name == "nt" and not roots:
        roots.add(Path(os.environ.get("SystemDrive", "C:") + "/Program Files/EPLAN/Platform"))
    found = []
    for root in sorted(roots):
        if not root.is_dir():
            continue
        for version_dir in root.iterdir():
            components = version_dir.name.split(".")
            if not all(part.isdecimal() for part in components):
                continue
            year = components[0]
            bin_dir = version_dir / "Bin"
            if year in VERSIONS and requested in (year, "auto") and bin_dir.is_dir():
                found.append((version_dir.name, bin_dir))
    return sorted(found, key=lambda item: tuple(map(int, item[0].split("."))), reverse=True)


def inspect_managed(managed: Path, database: Path | None, blockers: list[str]) -> dict:
    state_file = managed / "state.json"
    result = {
        "path": str(managed),
        "exists": managed.is_dir(),
        "statePresent": state_file.is_file(),
        "pendingPresent": (managed / "pending.json").exists(),
        "mergeLockPresent": (managed / "merge.lock").exists(),
        "lockOwnershipChecked": False,
    }
    if not result["exists"]:
        blockers.append("Managed state directory is missing")
        return result
    if result["pendingPresent"]:
        blockers.append("Resolve the pending transaction before any merge")
    if result["mergeLockPresent"]:
        blockers.append("Verify ownership of the existing merge lock before any merge")
    if not result["statePresent"]:
        blockers.append("Managed state.json is missing")
        return result

    try:
        state = read_object(state_file)
        if type(state.get("schemaVersion")) is not int or state["schemaVersion"] != 1:
            raise ValueError("Unsupported managed state schemaVersion")
        state_database = resolve_setting(state.get("database"), managed, "state.database")
        entities = state.get("entities")
        if state_database is None or not isinstance(entities, dict):
            raise ValueError("Managed state requires a database and an entities object")
        if database is not None and state_database != database:
            blockers.append("Managed state belongs to a different database")
        resources = []
        for entity in entities.values():
            if not isinstance(entity, dict) or not isinstance(entity.get("resources", []), list):
                raise ValueError("Invalid entity or resource list in managed state")
            for resource in entity.get("resources", []):
                path_value = resource.get("path") if isinstance(resource, dict) else None
                path = resolve_setting(path_value, managed, "resource.path")
                if path is None:
                    raise ValueError("Managed resource is missing its file path")
                resources.append(path)
        missing = sorted({str(path) for path in resources if not path.is_file()})
        result.update(schemaVersion=state["schemaVersion"], database=str(state_database),
                      entityCount=len(entities), resourceReferences=len(resources),
                      missingReferencedFiles=missing)
        if missing:
            blockers.append("Managed resource files are missing")
    except (OSError, ValueError, RuntimeError) as error:
        blockers.append(f"Managed state could not be validated: {error}")
    return result


def inspect_bridge(root: Path, blockers: list[str]) -> dict:
    sources: list[str] = []
    deployed: list[str] = []
    if not root.is_dir():
        blockers.append("Bridge root is missing")
        return {"path": str(root), "exists": False, "sources": sources, "deploymentCandidates": deployed}
    for current, subdirs, files in os.walk(root):
        subdirs[:] = [name for name in subdirs if name not in {".git", "obj", "__pycache__"}]
        for name in files:
            path = Path(current) / name
            relative = path.relative_to(root)
            suffix = path.suffix.lower()
            if suffix in {".cs", ".csproj", ".py", ".ps1"} and file_present(path):
                sources.append(relative.as_posix())
            if suffix in {".dll", ".exe"} and not name.lower().startswith("eplan.") and file_present(path):
                deployed.append(relative.as_posix())
    if not sources:
        blockers.append("No nonempty bridge source or launch scripts were found")
    if not deployed:
        blockers.append("No local bridge deployment candidates were found")
    return {"path": str(root), "exists": True, "sources": sorted(sources),
            "deploymentCandidates": sorted(deployed)}


def inspect(args: argparse.Namespace) -> dict:
    config = read_object(args.config) if args.config else {}
    config_dir = args.config.resolve().parent if args.config else Path.cwd()
    project = resolve_setting(config.get("projectRoot"), config_dir, "projectRoot") or config_dir
    version = args.eplan_version or config.get("eplanVersion", "auto")
    if version not in (*VERSIONS, "auto"):
        raise ValueError("eplanVersion must be 2025, 2026, 2027, or auto")
    explicit_bin = args.platform_bin or resolve_setting(config.get("eplanPlatformBin"), project, "eplanPlatformBin")
    candidates = find_platforms(version) if explicit_bin is None else []
    installation_rows = []
    for label, path in candidates:
        complete = all(file_present(path / name) for name in PLATFORM_FILES)
        installation_rows.append({"version": label, "bin": str(path), "requiredFilesPresent": complete})
    selected = next((row for row in installation_rows if row["requiredFilesPresent"]),
                    installation_rows[0] if installation_rows else None)
    platform = explicit_bin.resolve() if explicit_bin else (Path(selected["bin"]) if selected else None)
    blockers: list[str] = []
    checks = {name: file_present(platform / name) for name in PLATFORM_FILES} if platform else {}
    if platform is None:
        blockers.append(f"No matching EPLAN Platform installation found ({version})")
    elif not all(checks.values()):
        blockers.append("Missing or empty EPLAN Platform files: " + ", ".join(k for k, ok in checks.items() if not ok))
    detected_version = platform.parent.name if platform and platform.name.lower() == "bin" else None
    if detected_version and detected_version.split(".")[0] in VERSIONS and version not in ("auto", detected_version.split(".")[0]):
        blockers.append("Requested EPLAN version differs from the selected version directory")

    result = {
        "inspection": "static_read_only_preflight",
        "requestedVersion": version,
        "detectedVersionDirectory": detected_version,
        "platformBin": str(platform) if platform else None,
        "detectedInstallations": installation_rows,
        "platformFiles": checks,
        "optionalPythonPackages": {name: package_version(name) for name in ("openpyxl", "PyMuPDF")},
        "runtimeVerified": False,
        "blockers": blockers,
    }
    database = args.database or resolve_setting(config.get("partsDatabase"), project, "partsDatabase")
    if database:
        database = database.resolve()
        companion = database.with_suffix(".adb")
        result["partsDatabase"] = {"path": str(database), "filePresent": file_present(database),
                                   "companionPath": str(companion), "companionPresent": companion.is_dir()}
        if database.suffix.lower() != ".alk" or not file_present(database):
            blockers.append("The parts database must be a nonempty .alk file")
        if not companion.is_dir():
            blockers.append("The parts database is missing its .adb companion directory")

    managed = args.managed_dir or resolve_setting(config.get("managedDir"), project, "managedDir")
    if managed is None and database:
        if any((database.parent / name).exists() for name in ("state.json", "pending.json", "merge.lock")):
            managed = database.parent
    if managed:
        result["managedState"] = inspect_managed(managed.resolve(), database, blockers)
    elif database:
        result["managedState"] = {"checked": False, "reason": "Set managedDir or --managed-dir for a managed library."}

    bridge = args.bridge_root or resolve_setting(config.get("bridgeRoot"), project, "bridgeRoot")
    if bridge:
        result["bridge"] = inspect_bridge(bridge.resolve(), blockers)
    result["staticPrerequisitesPassed"] = not blockers
    return result


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--config", type=Path, help="Local JSON settings file")
    parser.add_argument("--eplan-version", choices=(*VERSIONS, "auto"), help="Filter installations (default: auto)")
    parser.add_argument("--platform-bin", type=Path, help="Explicit EPLAN Platform version's Bin directory")
    parser.add_argument("--database", type=Path, help="Parts database .alk file")
    parser.add_argument("--bridge-root", type=Path, help="Local add-in or native host directory to inspect")
    parser.add_argument("--managed-dir", type=Path, help="Managed state and transaction directory")
    try:
        result = inspect(parser.parse_args())
    except (OSError, ValueError, RuntimeError) as error:
        result = {"inspection": "static_read_only_preflight", "blockers": [str(error)],
                  "runtimeVerified": False, "staticPrerequisitesPassed": False}
    print(json.dumps(result, ensure_ascii=False, indent=2))
    return 0 if result["staticPrerequisitesPassed"] else 2


if __name__ == "__main__":
    raise SystemExit(main())
