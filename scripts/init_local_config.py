"""Create a private, machine-specific EPLAN skill configuration without starting EPLAN."""

from __future__ import annotations

import argparse
import json
from pathlib import Path

if __package__:
    from . import preflight_env as preflight
    from ._common import SKILL_ROOT, configure_stdio, resolve_setting
else:
    import preflight_env as preflight
    from _common import SKILL_ROOT, configure_stdio, resolve_setting


DEFAULT_OUTPUT = SKILL_ROOT / "config" / "eplan-skill.config.json"
SUPPORTED = ", ".join(preflight.TESTED_VERSIONS)


def detect_installation(requested: str) -> dict:
    """Use the preflight inventory without importing settings from another machine."""
    hints = preflight.registry_paths()
    roots = preflight.installation_roots(hints)
    selected = None
    for version, platform in preflight.find_platforms(requested, hints, roots):
        if version.split(".")[0] not in preflight.TESTED_VERSIONS:
            continue
        if not all(preflight.file_present(platform / name) for name in preflight.PLATFORM_FILES):
            continue
        variants = preflight.find_variants(version, hints, roots)
        variant = next(
            (binary for _, _, binary in variants
             if any(preflight.file_present(binary / name) for name in ("W3u.exe", "Eplan.exe"))),
            None,
        )
        if selected is None or variant is not None:
            selected = version, platform, variant
        if variant:
            break
    if selected is None:
        return {"eplanVersion": requested, "eplanPlatformBin": None,
                "eplanVariantBin": None, "eplanDataRoot": None}

    version, platform, variant = selected
    matching_data = preflight.RegistryPaths(
        data_roots=[(label, path) for label, path in hints.data_roots if label == version],
    )
    data = next((path for path in preflight.data_root_candidates(version, matching_data, roots)
                 if path.is_dir()), None)
    return {
        "eplanVersion": version,
        "eplanPlatformBin": str(platform.resolve()),
        "eplanVariantBin": str(variant.resolve()) if variant else None,
        "eplanDataRoot": str(data.resolve()) if data else None,
    }


def asset_path(explicit, directory, suffixes, option, advisories):
    if explicit is not None:
        path = resolve_setting(explicit, Path.cwd(), option)
        if path.suffix.lower() not in suffixes or not path.is_file():
            raise ValueError(f"{option} requires an existing {' or '.join(suffixes)} file")
        return str(path)
    if directory is None:
        return None
    candidates = sorted(
        path for path in directory.iterdir() if path.suffix.lower() in suffixes and path.is_file()
    )
    if len(candidates) == 1:
        return str(candidates[0].resolve())
    if candidates:
        advisories.append(f"Multiple {', '.join(suffixes)} files in --template-dir. Select one with {option}.")
    return None


def inventory_parts_databases(data_root: str | Path | None) -> list[dict]:
    """List .alk databases under the detected EPLAN master data root."""
    if not data_root:
        return []
    root = Path(data_root)
    if not root.is_dir():
        return []
    master = preflight.inspect_master_data(root, {}, None, Path.cwd())
    return master.get("partsDatabases", [])


def plan_config(args) -> tuple[dict, list[str]]:
    requested = preflight.selected_version(args.eplan_version or "auto")
    if requested != "auto" and requested.split(".")[0] not in preflight.TESTED_VERSIONS:
        raise ValueError(f"--eplan-version must be auto or a version in {SUPPORTED}")
    directory = resolve_setting(args.template_dir, Path.cwd(), "--template-dir")
    if directory is not None and not directory.is_dir():
        raise ValueError("--template-dir must be an existing directory")
    advisories = []
    config = preflight.read_object(SKILL_ROOT / "config" / "eplan-skill.config.example.json")
    config.update(detect_installation(requested))
    if config["eplanPlatformBin"] is None:
        advisories.append(f"No complete matching EPLAN Platform installation was found ({requested}).")
    elif config["eplanVariantBin"] is None:
        advisories.append("No matching Electric P8 or CPM launcher was found.")
    database = asset_path(args.parts_database, None, (".alk",), "--parts-database", advisories)
    if database is not None and not Path(database).with_suffix(".adb").is_dir():
        raise ValueError("--parts-database requires the companion .adb directory")
    discovered_dbs = inventory_parts_databases(config.get("eplanDataRoot"))
    if database is None and discovered_dbs:
        complete_dbs = [entry for entry in discovered_dbs if entry["filePresent"] and entry["companionPresent"]]
        if len(discovered_dbs) > 1:
            advisories.append(
                f"Multiple .alk parts databases were discovered ({len(discovered_dbs)}); "
                "select one explicitly with --parts-database."
            )
        elif len(complete_dbs) == 1:
            database = complete_dbs[0]["path"]
        elif len(discovered_dbs) == 1:
            advisories.append(
                "One .alk parts database was discovered without a complete .adb companion; "
                "verify it or pass --parts-database explicitly."
            )
    config.update({
        "drawingRules": "rules/default-drawing-rules.json",
        "templateDir": str(directory) if directory is not None else None,
        "projectTemplate": asset_path(args.template, directory, (".zw1", ".zw9"), "--template", advisories),
        "frame": asset_path(args.frame, directory, (".fn1",), "--frame", advisories),
        "partsDatabase": database,
    })
    return config, advisories


def main(argv=None) -> int:
    configure_stdio()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--auto", action="store_true", help="Probe local EPLAN installations (the default)")
    parser.add_argument("--dry-run", action="store_true", help="Print the plan without creating files")
    parser.add_argument("--output", default=str(DEFAULT_OUTPUT), help="New local JSON file to create")
    parser.add_argument("--eplan-version", help=f"Auto, a year ({SUPPORTED}), or a matching version prefix")
    parser.add_argument("--template-dir", help="Directory with an optional .zw1 or .zw9 master and .fn1 frame")
    parser.add_argument("--template", help="Explicit .zw1 or .zw9 project master")
    parser.add_argument("--frame", help="Explicit .fn1 plot frame")
    parser.add_argument("--parts-database", "--parts-db", help="Local .alk database with its .adb companion")
    args = parser.parse_args(argv)
    try:
        # A more specific version always narrows the automatic probe.
        if args.auto and args.eplan_version is None:
            args.eplan_version = "auto"
        output = resolve_setting(args.output, Path.cwd(), "--output")
        config, advisories = plan_config(args)
        if not args.dry_run:
            output.parent.mkdir(parents=True, exist_ok=True)
            with output.open("x", encoding="utf-8", newline="\n") as stream:
                json.dump(config, stream, ensure_ascii=False, indent=2)
                stream.write("\n")
    except FileExistsError:
        parser.error(f"Configuration already exists: {output}. Choose a new --output or edit the local file.")
    except (OSError, ValueError, RuntimeError) as error:
        parser.error(str(error))
    discovered_dbs = inventory_parts_databases(config.get("eplanDataRoot"))
    print(json.dumps({"output": str(output), "dryRun": args.dry_run, "written": not args.dry_run,
                      "config": config, "discoveredPartsDatabases": discovered_dbs,
                      "advisories": advisories}, ensure_ascii=False, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
