"""Inventory local EPLAN installations, master data and bridge prerequisites without starting EPLAN."""

from __future__ import annotations

import argparse
from dataclasses import dataclass, field
import importlib.metadata
import json
import os
from pathlib import Path, PureWindowsPath
import re
import shutil

if __package__:
    from ._common import configure_stdio, load_config, resolve_setting
else:
    from _common import configure_stdio, load_config, resolve_setting


TESTED_VERSIONS = ("2025", "2026", "2027")
VERSION_PATTERN = re.compile(r"[0-9]{4}(?:\.[0-9]+)*")
PLATFORM_FILES = (
    "Eplan.exe",
    "Eplan.EplApi.Baseu.dll",
    "Eplan.EplApi.Systemu.dll",
    "Eplan.EplApi.DataModelu.dll",
    "Eplan.EplApi.MasterDatau.dll",
    "Eplan.EplApi.HEServicesu.dll",
    "Eplan.EplApi.AFu.dll",
    "Eplan.EplApi.Starteru.dll",
)
VARIANT_PRODUCTS = ("Electric P8", "CPM")
MASTER_DATA_NAMES = {
    "parts": ("部件", "Parts", "Artikel", "零件", "部品", "Articles"),
    "macros": ("宏", "Macros", "Makros", "巨集", "マクロ"),
    "forms": ("表格", "Forms", "Formulare", "表單", "フォーム", "Formulaires"),
    "frames": ("图框", "PlotFrames", "Plot frames", "Normblätter", "圖框", "図枠", "Cartouches"),
    "projects": ("项目", "Projects", "Projekte", "專案", "プロジェクト", "Projets"),
    "symbols": ("符号", "Symbols", "Symbole", "符號", "シンボル", "Symboles"),
    "templates": ("模板", "Templates", "Vorlagen", "範本", "テンプレート", "Modèles"),
    "images": ("图片", "图像", "Images", "Bilder", "圖片", "画像"),
}
SYMBOL_LIBRARIES = ("IEC_symbol", "SPECIAL")
_EXCLUDED_AUTO_DIR = re.compile(r"backup|demo|sample|备份|示例|演示", re.IGNORECASE)
_SKIP_WALK_SUFFIXES = {".adb", ".edb", ".sdb"}


@dataclass
class RegistryPaths:
    platforms: list[tuple[str, Path]] = field(default_factory=list)
    variants: list[tuple[str, str, Path]] = field(default_factory=list)
    data_roots: list[tuple[str, Path]] = field(default_factory=list)
    install_roots: list[Path] = field(default_factory=list)


def read_object(path: Path) -> dict:
    data = json.loads(path.read_text(encoding="utf-8-sig"))
    if not isinstance(data, dict):
        raise ValueError(f"Expected a JSON object in {path}")
    return data


def file_present(path: Path) -> bool:
    return path.is_file() and path.stat().st_size > 0


def children(path: Path) -> list[Path]:
    try:
        return sorted(path.iterdir())
    except OSError:
        return []


def package_version(name: str) -> str | None:
    try:
        return importlib.metadata.version(name)
    except importlib.metadata.PackageNotFoundError:
        return None


def version_order(version: str) -> tuple[int, ...]:
    return tuple(int(component) for component in version.split("."))


def selected_version(value: object) -> str:
    if isinstance(value, str) and (value == "auto" or VERSION_PATTERN.fullmatch(value)):
        return value
    raise ValueError("eplanVersion must be auto, a four-digit year, or a version prefix such as 2027.0.3")


def version_matches(version: str, requested: str) -> bool:
    return bool(VERSION_PATTERN.fullmatch(version)) and (
        requested == "auto" or version == requested or version.startswith(requested + ".")
    )


def fixed_drive_roots() -> list[Path]:
    if os.name != "nt":
        return []
    import ctypes

    kernel = ctypes.windll.kernel32
    flags = kernel.GetLogicalDrives()
    roots = []
    for index, letter in enumerate("ABCDEFGHIJKLMNOPQRSTUVWXYZ"):
        name = f"{letter}:/"
        if flags & (1 << index) and kernel.GetDriveTypeW(ctypes.c_wchar_p(name)) == 3:
            roots.append(Path(name))
    return roots


def _registry_children(winreg, key):
    index = 0
    while True:
        try:
            yield winreg.EnumKey(key, index)
        except OSError:
            return
        index += 1


def _registry_value(winreg, key, name: str) -> str | None:
    try:
        value, _ = winreg.QueryValueEx(key, name)
    except OSError:
        return None
    return value if isinstance(value, str) and value.strip() else None


def _registry_path(raw: str | None) -> Path | None:
    if raw is None:
        return None
    # EPLAN Directories values have forms like BIN=<path>\?-r.
    text = re.sub(r"^[A-Z][A-Z0-9_]*=", "", raw.strip(), flags=re.I).removesuffix("?-r")
    return resolve_setting(text.strip().strip('"'), Path.cwd(), "EPLAN registry directory") if text.strip() else None


def add_uninstall_location(found: RegistryPaths, display: str, location: Path) -> None:
    found.install_roots.append(location)
    if re.search(r"\bData\b", display, re.I):
        return
    binary = location if location.name.casefold() == "bin" else location / "Bin"
    if not binary.is_dir():
        return
    version = binary.parent.name
    if not VERSION_PATTERN.fullmatch(version):
        match = VERSION_PATTERN.search(display)
        if not match:
            return
        version = match.group(0)
    if re.search(r"\bPlatform\b", display, re.I) and file_present(binary / "Eplan.exe"):
        found.platforms.append((version, binary))
    for product in VARIANT_PRODUCTS:
        if product.casefold() in display.casefold() and file_present(binary / "W3u.exe"):
            found.variants.append((version, product, binary))


def registry_paths() -> RegistryPaths:
    found = RegistryPaths()
    if os.name != "nt":
        return found
    import winreg

    products = (*VARIANT_PRODUCTS, "Platform", "Electric P8 Data", "Platform Data", "CPM Data")
    for view in (winreg.KEY_WOW64_64KEY, winreg.KEY_WOW64_32KEY):
        access = winreg.KEY_READ | view
        for product in products:
            base = rf"SOFTWARE\EPLAN\EPLAN W3\{product}"
            try:
                with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE, base, 0, access) as product_key:
                    for version in _registry_children(winreg, product_key):
                        if not VERSION_PATTERN.fullmatch(version):
                            continue
                        for leaf in (r"InstallInfo\Directories", "Directories"):
                            try:
                                with winreg.OpenKey(product_key, rf"{version}\{leaf}", 0, access) as key:
                                    binary = _registry_path(_registry_value(winreg, key, "Binaries"))
                                    data = _registry_path(_registry_value(winreg, key, "DataRootWork"))
                            except OSError:
                                continue
                            if binary is not None and product == "Platform":
                                found.platforms.append((version, binary))
                            elif binary is not None and product in VARIANT_PRODUCTS:
                                found.variants.append((version, product, binary))
                            if data is not None:
                                found.data_roots.append((version, data))
                            break
            except OSError:
                continue

        try:
            base = r"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"
            with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE, base, 0, access) as uninstall:
                for name in _registry_children(winreg, uninstall):
                    try:
                        with winreg.OpenKey(uninstall, name, 0, access) as key:
                            display = _registry_value(winreg, key, "DisplayName")
                            if not display or not re.search(r"\bEPLAN\b", display, re.I):
                                continue
                            location = _registry_path(_registry_value(winreg, key, "InstallLocation"))
                    except OSError:
                        continue
                    if location is not None:
                        add_uninstall_location(found, display, location)
        except OSError:
            pass
    return found


def installation_roots(hints: RegistryPaths) -> list[Path]:
    roots = []
    for key in ("ProgramW6432", "ProgramFiles"):
        if path := os.environ.get(key):
            roots.append(Path(path) / "EPLAN")
    for drive in fixed_drive_roots():
        roots.extend((drive / "Program Files" / "EPLAN", drive / "EPLAN"))
    for path in hints.install_roots:
        if VERSION_PATTERN.fullmatch(path.name):
            path = path.parent
        if path.name.casefold() in {"platform", "electric p8", "cpm"}:
            path = path.parent
        roots.extend((path, path / "EPLAN"))
    return list(dict.fromkeys(roots))


def filesystem_bins(roots: list[Path], product: str, requested: str):
    for root in roots:
        for version_dir in children(root / product):
            if version_matches(version_dir.name, requested) and (version_dir / "Bin").is_dir():
                yield version_dir.name, version_dir / "Bin"


def find_platforms(requested: str, hints: RegistryPaths, roots: list[Path]) -> list[tuple[str, Path]]:
    candidates = [
        (version, binary) for version, binary in hints.platforms
        if version_matches(version, requested) and binary.is_dir()
    ]
    candidates.extend(filesystem_bins(roots, "Platform", requested))
    return sorted(dict.fromkeys(candidates), key=lambda item: version_order(item[0]), reverse=True)


def find_variants(detected: str, hints: RegistryPaths, roots: list[Path]) -> list[tuple[str, str, Path]]:
    found = []
    for product in VARIANT_PRODUCTS:
        found.extend(
            (version, product, binary) for version, label, binary in hints.variants
            if product == label and version == detected and binary.is_dir()
        )
        found.extend(
            (version, product, binary) for version, binary in filesystem_bins(roots, product, detected)
            if version == detected
        )
    return list(dict.fromkeys(found))


def score_data_root(path: Path) -> tuple[int, int, int]:
    """Score a candidate EPLAN data root by existence and populated master-data subdirectories."""
    if not path.is_dir():
        return (0, 0, 0)
    contents = {entry.name.casefold(): entry for entry in children(path) if entry.is_dir()}
    present = 0
    populated = 0
    for aliases in MASTER_DATA_NAMES.values():
        match = next((contents[name.casefold()] for name in aliases if name.casefold() in contents), None)
        if match is not None:
            present += 1
            if any(children(match)):
                populated += 1
    return (1, populated, present)


def data_root_candidates(detected: str | None, hints: RegistryPaths, roots: list[Path]) -> list[Path]:
    candidates = [path for version, path in hints.data_roots if version == detected]
    other_registered = sorted(
        ((version, path) for version, path in hints.data_roots if version != detected),
        key=lambda item: version_order(item[0]),
        reverse=True,
    )
    candidates.extend(path for _, path in other_registered)
    for name in ("PUBLIC", "ProgramData"):
        if root := os.environ.get(name):
            candidates.append(Path(root) / "EPLAN" / "Data")
    candidates.extend(drive / "Users" / "Public" / "EPLAN" / "Data" for drive in fixed_drive_roots())
    candidates.extend(root / "Data" for root in roots)
    unique = list(dict.fromkeys(candidates))
    return sorted(unique, key=score_data_root, reverse=True)


def _walk_master_subdirs(root: Path, *, max_depth: int = 2, exclude_auto: bool = True) -> list[Path]:
    """Return root plus subdirectories up to max_depth, allowing dotted company names."""
    if not root.is_dir():
        return []
    found = [root]
    frontier = [root]
    for _ in range(max_depth):
        next_frontier = []
        for current in frontier:
            for entry in children(current):
                if not entry.is_dir():
                    continue
                if entry.name in {".git", "__pycache__"} or entry.suffix.casefold() in _SKIP_WALK_SUFFIXES:
                    continue
                if exclude_auto and _EXCLUDED_AUTO_DIR.search(entry.name):
                    continue
                found.append(entry)
                next_frontier.append(entry)
        frontier = next_frontier
        if not frontier:
            break
    return found


def discover_parts_databases(parts_root: Path | None, company: Path | None = None, *, max_depth: int = 2) -> list[dict]:
    """Inventory .alk parts databases under a localized Parts directory."""
    if parts_root is None or not parts_root.is_dir():
        return []
    if company is not None:
        locations = _walk_master_subdirs(parts_root / company, max_depth=max(0, max_depth - 1), exclude_auto=True)
    else:
        locations = _walk_master_subdirs(parts_root, max_depth=max_depth, exclude_auto=True)
    found: dict[Path, dict] = {}
    for folder in locations:
        for entry in children(folder):
            if entry.is_file() and entry.suffix.casefold() == ".alk":
                resolved = entry.resolve()
                if resolved in found:
                    continue
                companion = resolved.with_suffix(".adb")
                found[resolved] = {
                    "path": str(resolved),
                    "filePresent": file_present(resolved),
                    "companionPath": str(companion),
                    "companionPresent": companion.is_dir(),
                }
    return [found[key] for key in sorted(found, key=lambda item: str(item).casefold())]


def inspect_master_data(root: Path | None, overrides: dict, company: Path | None, project: Path) -> dict:
    contents = {entry.name.casefold(): entry for entry in children(root) if entry.is_dir()} if root else {}
    directories = {}
    paths = {}
    for key, aliases in MASTER_DATA_NAMES.items():
        explicit = resolve_setting(overrides.get(key), root or project, f"masterDataDirs.{key}")
        path = explicit or next(
            (contents[name.casefold()] for name in aliases if name.casefold() in contents), None
        )
        paths[key] = path
        selected_company = path / company if path is not None and company is not None else None
        directories[key] = {
            "path": str(path) if path else None,
            "present": path is not None and path.is_dir(),
            "source": "override" if explicit else "localized-directory" if path else None,
            "companyPath": str(selected_company) if selected_company else None,
            "companyPresent": selected_company is not None and selected_company.is_dir(),
        }

    symbol_root = paths["symbols"]
    symbol_dirs = []
    if symbol_root is not None:
        if company is not None:
            symbol_dirs.append(symbol_root / company)
        symbol_dirs.append(symbol_root)
        symbol_dirs.extend(entry for entry in children(symbol_root) if entry.is_dir() and entry.suffix.casefold() != ".sdb")
    libraries = {}
    for name in SYMBOL_LIBRARIES:
        candidates = {
            path for folder in symbol_dirs for path in children(folder)
            if path.name.casefold() == (name + ".sdb").casefold() and (path.is_file() or path.is_dir())
        }
        libraries[name] = [str(path) for path in sorted(candidates)]
    parts_databases = discover_parts_databases(paths["parts"], company)
    return {
        "root": str(root) if root else None,
        "rootPresent": root is not None and root.is_dir(),
        "companySubdir": str(company) if company else None,
        "directories": directories,
        "symbolLibraries": libraries,
        "partsDatabases": parts_databases,
    }


def inspect_compiler(explicit: Path | None) -> dict:
    if explicit is not None:
        candidates = [explicit]
    else:
        candidates = [Path(path) for name in ("dotnet", "csc") if (path := shutil.which(name))]
        for name in ("ProgramW6432", "ProgramFiles"):
            if root := os.environ.get(name):
                candidates.append(Path(root) / "dotnet" / "dotnet.exe")
        if root := os.environ.get("SystemRoot") or os.environ.get("WINDIR"):
            framework = Path(root) / "Microsoft.NET" / "Framework64"
            versions = sorted(
                (entry for entry in children(framework) if re.fullmatch(r"v[0-9]+(?:\.[0-9]+)*", entry.name, re.I)),
                key=lambda entry: version_order(entry.name[1:]),
                reverse=True,
            )
            candidates.extend(entry / "csc.exe" for entry in versions)
    found = [path for path in dict.fromkeys(candidates) if path.stem.lower() in {"csc", "dotnet"} and file_present(path)]
    return {
        "path": str(found[0]) if found else None,
        "candidates": [str(path) for path in found],
        "dotnetSdkDirectories": [
            str(entry) for path in found if path.stem.lower() == "dotnet"
            for entry in children(path.parent / "sdk") if entry.is_dir()
        ],
        "runtimeVerified": False,
    }


def state_path(value: object, managed: Path, key: str) -> tuple[Path | None, PureWindowsPath | Path]:
    resolved = resolve_setting(value, managed, key)
    if resolved is None:
        raise ValueError(f"Managed state requires a path for {key}")
    windows = PureWindowsPath(str(value))
    if windows.is_absolute():
        # Preserve foreign Windows paths when examining state on a non-Windows audit host.
        return (resolved if os.name == "nt" else None), windows
    return resolved, Path(str(value)) if Path(str(value)).is_absolute() else resolved


def relocation_candidates(recorded, previous_database, managed: Path, database: Path | None) -> list[Path]:
    try:
        below_previous = recorded.relative_to(previous_database.parent)
    except (TypeError, ValueError):
        below_previous = None
    roots = [managed, managed.parent]
    if database:
        roots.extend((database.parent, database.with_suffix(".adb")))
    candidates = {root / recorded.name for root in roots}
    if database and below_previous is not None:
        candidates.add(database.parent.joinpath(*below_previous.parts))
    return sorted(path for path in candidates if path.is_file())


def inspect_managed(managed: Path, database: Path | None, blockers: list[str]) -> dict:
    state_file = managed / "state.json"
    result = {
        "path": str(managed),
        "exists": managed.is_dir(),
        "statePresent": state_file.is_file(),
        "pendingPresent": (managed / "pending.json").exists(),
        "mergeLockPresent": (managed / "merge.lock").exists(),
        "lockOwnershipChecked": False,
        "staleMachinePathSuspected": False,
        "relocationCandidates": [],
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
        state_database, recorded_database = state_path(state.get("database"), managed, "state.database")
        entities = state.get("entities")
        if not isinstance(entities, dict):
            raise ValueError("Managed state requires an entities object")
        if database is not None and state_database != database:
            if recorded_database.name.casefold() == database.name.casefold() and database.is_file() and (
                state_database is None or not state_database.is_file()
            ):
                result["relocationCandidates"].append({
                    "field": "database", "recordedPath": str(recorded_database), "candidates": [str(database)]
                })
            else:
                blockers.append("Managed state belongs to a different database")
        elif database is None and (state_database is None or not state_database.is_file()):
            candidates = relocation_candidates(recorded_database, recorded_database, managed, None)
            if candidates:
                result["relocationCandidates"].append({
                    "field": "database", "recordedPath": str(recorded_database),
                    "candidates": [str(item) for item in candidates],
                })
            else:
                blockers.append("The database path recorded in managed state does not exist")

        missing = set()
        unresolved = set()
        count = 0
        checked = set()
        for entity in entities.values():
            if not isinstance(entity, dict) or not isinstance(entity.get("resources", []), list):
                raise ValueError("Invalid entity or resource list in managed state")
            for resource in entity.get("resources", []):
                value = resource.get("path") if isinstance(resource, dict) else None
                resolved, recorded = state_path(value, managed, "resource.path")
                count += 1
                name = str(recorded)
                if name in checked:
                    continue
                checked.add(name)
                if resolved is not None and resolved.is_file():
                    continue
                missing.add(name)
                absolute = Path(str(value)).is_absolute() or PureWindowsPath(str(value)).is_absolute()
                candidates = relocation_candidates(recorded, recorded_database, managed, database) if absolute else []
                if candidates:
                    result["relocationCandidates"].append({
                        "field": "resource", "recordedPath": name, "candidates": [str(item) for item in candidates]
                    })
                else:
                    unresolved.add(name)
        result.update(schemaVersion=state["schemaVersion"], database=str(state_database or recorded_database),
                      entityCount=len(entities), resourceReferences=count, missingReferencedFiles=sorted(missing),
                      staleMachinePathSuspected=bool(result["relocationCandidates"]))
        if unresolved:
            blockers.append("Managed resource files are missing")
        if result["staleMachinePathSuspected"]:
            recommendation = (
                "Verify the actual database and resource hashes on an isolated copy before rebasing managed state. "
                "Filename matches are relocation candidates only. No paths or records were changed."
            )
            result["migrationAdvice"] = recommendation
            blockers.append("Managed state contains possible previous-machine paths that require migration review")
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
    config = load_config(args.config)
    project = config.project_root
    version = selected_version(args.eplan_version or os.environ.get("EPLAN_VERSION")
                               or config.values.get("eplanVersion", "auto"))
    explicit_platform = config.path_for("eplanPlatformBin", args.platform_bin, "EPLAN_PLATFORM_BIN")
    hints = registry_paths()
    roots = installation_roots(hints)
    candidates = find_platforms(version, hints, roots) if explicit_platform is None else []
    installation_rows = []
    for label, path in candidates:
        complete = all(file_present(path / name) for name in PLATFORM_FILES)
        installation_rows.append({"version": label, "bin": str(path), "requiredFilesPresent": complete})
    selected = next((row for row in installation_rows if row["requiredFilesPresent"]),
                    installation_rows[0] if installation_rows else None)
    platform = explicit_platform or (Path(selected["bin"]) if selected else None)
    blockers: list[str] = []
    advisories: list[str] = []
    checks = {name: file_present(platform / name) for name in PLATFORM_FILES} if platform else {}
    if platform is None:
        blockers.append(f"No matching EPLAN Platform installation found ({version})")
    elif not all(checks.values()):
        missing = ", ".join(name for name, present in checks.items() if not present)
        blockers.append("Missing or empty EPLAN Platform files: " + missing)
    detected = selected["version"] if selected else None
    if detected is None and platform is not None and platform.name.lower() == "bin":
        detected = platform.parent.name
    if detected and VERSION_PATTERN.fullmatch(detected) and not version_matches(detected, version):
        blockers.append("Requested EPLAN version differs from the selected version directory")
    version_family = detected.split(".")[0] if detected and VERSION_PATTERN.fullmatch(detected) else None
    support = "verified" if version_family in TESTED_VERSIONS else "untested_advisory"
    if support == "untested_advisory":
        advisories.append("The identified version family is outside the reference baseline or was not identifiable. "
                          "Validate the actual EPLAN build in an authorized native host.")

    explicit_variant = config.path_for("eplanVariantBin", args.variant_bin, "EPLAN_VARIANT_BIN")
    if platform and platform.parent.parent.name.casefold() == "platform":
        roots = list(dict.fromkeys([platform.parent.parent.parent, *roots]))
    variants = find_variants(detected, hints, roots) if detected and not explicit_variant else []
    variant = explicit_variant or next(
        (path for _, _, path in variants if any(file_present(path / exe) for exe in ("W3u.exe", "Eplan.exe"))),
        variants[0][2] if variants else None,
    )
    variant_files = {name: file_present(variant / name) for name in ("W3u.exe", "Eplan.exe")} if variant else {}
    if not any(variant_files.values()):
        message = "No product variant launcher file found; specify the Electric P8 or CPM Bin if needed."
        (blockers if explicit_variant else advisories).append(message)
    if explicit_variant and explicit_variant.name.casefold() == "bin":
        variant_version = explicit_variant.parent.name
        if detected and VERSION_PATTERN.fullmatch(detected) and VERSION_PATTERN.fullmatch(variant_version):
            if detected != variant_version:
                blockers.append("Product variant version differs from the selected EPLAN Platform version")

    explicit_data = config.path_for("eplanDataRoot", args.data_root, "EPLAN_DATA_ROOT")
    data_candidates = data_root_candidates(detected, hints, roots)
    data_root = explicit_data or next((path for path in data_candidates if path.is_dir()), None)
    overrides = config.values.get("masterDataDirs")
    if overrides is None:
        overrides = {}
    if not isinstance(overrides, dict):
        raise ValueError("masterDataDirs must be an object or null")
    company = args.company_subdir or config.values.get("companySubdir")
    if company is not None:
        if not isinstance(company, str) or not company.strip():
            raise ValueError("companySubdir must be a relative directory name or null")
        local_name = PureWindowsPath(company)
        if local_name.anchor or ".." in local_name.parts or not local_name.parts:
            raise ValueError("companySubdir must stay within the relevant master data directory")
        company = Path(*local_name.parts)
    data = inspect_master_data(data_root, overrides, company, project)
    if not data["rootPresent"]:
        (blockers if explicit_data else advisories).append(
            "EPLAN working master data root not found; set eplanDataRoot if the project needs it."
        )
    for name, info in data["directories"].items():
        if not info["present"]:
            (blockers if info["source"] == "override" else advisories).append(
                f"Master data directory not found: {name}"
            )
        elif company is not None and not info["companyPresent"]:
            advisories.append(f"Configured company subdirectory not found under {name}")
    for name, paths in data["symbolLibraries"].items():
        if not paths:
            advisories.append(f"Master data symbol library not found: {name}")

    compiler_setting = args.dotnet_compiler or os.environ.get("EPLAN_DOTNET_COMPILER") or config.values.get("dotnetCompiler")
    explicit_compiler = (
        config.path_for("dotnetCompiler", args.dotnet_compiler, "EPLAN_DOTNET_COMPILER")
        if compiler_setting not in (None, "auto") else None
    )
    compiler = inspect_compiler(explicit_compiler)
    if compiler["path"] is None:
        (blockers if explicit_compiler else advisories).append("No local compiler file found; needed only for building a native host.")
    elif all(Path(path).stem.lower() == "dotnet" for path in compiler["candidates"]) and not compiler["dotnetSdkDirectories"]:
        advisories.append("dotnet was found, but no SDK directory was found beside it.")

    result = {
        "inspection": "static_read_only_preflight",
        "requestedVersion": version,
        "detectedVersionDirectory": detected,
        "platformBin": str(platform) if platform else None,
        "detectedInstallations": installation_rows,
        "platformFiles": checks,
        "optionalPythonPackages": {name: package_version(name) for name in ("openpyxl", "PyMuPDF")},
        "runtimeVerified": False,
        "blockers": blockers,
        "advisories": advisories,
        "versionSupportLevel": support,
        "versionSupportBasis": "reference_version_family_only",
        "configSource": str(config.path) if config.path else None,
        "configSourceKind": config.source,
        "variantBin": str(variant) if variant else None,
        "detectedVariants": [{"version": label, "product": product, "bin": str(path)}
                             for label, product, path in variants],
        "variantLauncherFiles": variant_files,
        "optionalPlatformFiles": {
            name: file_present(platform / name) if platform else False
            for name in ("Eplan.EplApi.DataModelu.xml", "Eplan.EplApi.HEServicesu.xml")
        },
        "masterData": data,
        "compiler": compiler,
    }
    database = config.path_for("partsDatabase", args.database, "EPLAN_PARTS_DB")
    discovered_dbs = data.get("partsDatabases", [])
    if len(discovered_dbs) > 1:
        if database is None:
            advisories.append(
                f"Multiple .alk parts databases were discovered ({len(discovered_dbs)}); "
                "set partsDatabase or --database explicitly to select the authoritative library."
            )
        else:
            advisories.append(
                f"Multiple .alk parts databases exist under master data ({len(discovered_dbs)}); "
                "the explicitly configured partsDatabase takes precedence."
            )
    if database:
        companion = database.with_suffix(".adb")
        present = file_present(database)
        result["partsDatabase"] = {"path": str(database), "filePresent": present,
                                   "companionPath": str(companion), "companionPresent": companion.is_dir()}
        if database.suffix.lower() != ".alk" or not present:
            blockers.append("The parts database must be a nonempty .alk file")
        if not companion.is_dir():
            blockers.append("The parts database is missing its .adb companion directory")

    managed = config.path_for("managedDir", args.managed_dir)
    if managed is None and database:
        if any((database.parent / name).exists() for name in ("state.json", "pending.json", "merge.lock")):
            managed = database.parent
    if managed:
        result["managedState"] = inspect_managed(managed, database, blockers)
    elif database:
        result["managedState"] = {"checked": False, "reason": "Set managedDir or --managed-dir for a managed library."}

    bridge = config.path_for("bridgeRoot", args.bridge_root)
    if bridge:
        result["bridge"] = inspect_bridge(bridge, blockers)
    result["staticPrerequisitesPassed"] = not blockers
    return result


def parse_args(argv=None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--config", type=Path, help="Local JSON settings file")
    parser.add_argument("--eplan-version", help="Auto, four-digit year or version prefix (default: auto)")
    parser.add_argument("--platform-bin", type=Path, help="Explicit EPLAN Platform version's Bin directory")
    parser.add_argument("--variant-bin", type=Path, help="Explicit Electric P8 or CPM Bin directory")
    parser.add_argument("--data-root", "--eplan-data-root", type=Path, help="EPLAN working master data directory")
    parser.add_argument("--company-subdir", help="Optional company directory under each master data category")
    parser.add_argument("--dotnet-compiler", help="Path to csc or dotnet, or auto")
    parser.add_argument("--database", type=Path, help="Parts database .alk file")
    parser.add_argument("--bridge-root", type=Path, help="Local add-in or native host directory to inspect")
    parser.add_argument("--managed-dir", type=Path, help="Managed state and transaction directory")
    return parser.parse_args(argv)


def main(argv=None) -> int:
    configure_stdio()
    try:
        result = inspect(parse_args(argv))
    except (OSError, ValueError, RuntimeError) as error:
        result = {"inspection": "static_read_only_preflight", "blockers": [str(error)],
                  "runtimeVerified": False, "staticPrerequisitesPassed": False}
    print(json.dumps(result, ensure_ascii=False, indent=2))
    return 0 if result["staticPrerequisitesPassed"] else 2


if __name__ == "__main__":
    raise SystemExit(main())
