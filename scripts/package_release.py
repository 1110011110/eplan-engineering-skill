"""Build and verify a deterministic EPLAN project deliverable ZIP."""

from __future__ import annotations

import argparse
from datetime import datetime, timezone
import json
import os
from pathlib import Path, PurePosixPath
import re
import shutil
import stat
import tempfile
import zipfile

if __package__:
    from ._common import configure_stdio
    from .inspect_release import file_digest, inspect, safe_name
else:
    from _common import configure_stdio
    from inspect_release import file_digest, inspect, safe_name


LOCK_SUFFIXES = (".lck",)
ZIP_TIME = (1980, 1, 1, 0, 0, 0)
RESERVED_NAME = re.compile(r"(?i)^(?:con|prn|aux|nul|(?:com|lpt)[1-9¹²³])(?:\.|$)")


def portable_name(value: str) -> str:
    if "\\" in value:
        raise ValueError(f"Nonportable path separator in artifact name: {value!r}")
    name = safe_name(value)
    if any(RESERVED_NAME.match(part) or any(char in '<>"|?*' for char in part)
           for part in name.split("/")):
        raise ValueError(f"Nonportable artifact path: {value!r}")
    return name


def checked_entry(path: Path) -> os.stat_result:
    observed = path.lstat()
    if stat.S_ISLNK(observed.st_mode) or getattr(observed, "st_file_attributes", 0) & 0x400:
        raise ValueError(f"Symbolic link or reparse point in release path: {path.name}")
    if not (stat.S_ISDIR(observed.st_mode) or stat.S_ISREG(observed.st_mode)):
        raise ValueError(f"Release path must be a regular file or directory: {path.name}")
    return observed


def project_files(root: Path, manifest: Path, archive: Path, staged_archive: Path | None = None) -> tuple[list[tuple[str, Path]], list[str]]:
    result = []
    locks = []
    seen = set()

    def visit(folder: Path) -> None:
        for path in sorted(folder.iterdir(), key=lambda entry: entry.name):
            name = portable_name(path.relative_to(root).as_posix())
            observed = checked_entry(path)
            if name.casefold() in seen:
                raise ValueError(f"Duplicate case-insensitive artifact path: {name}")
            seen.add(name.casefold())
            if path in (manifest, archive, staged_archive):
                if not stat.S_ISREG(observed.st_mode):
                    raise ValueError(f"Expected a regular output file: {name}")
                continue
            if stat.S_ISDIR(observed.st_mode):
                visit(path)
                continue
            leaf = path.name.casefold()
            if (leaf.endswith(".pdb") or
                    (leaf.endswith(".dll") and (leaf.startswith("eplan.") or leaf.startswith("newtonsoft")))):
                raise ValueError(f"Blocked release artifact: {name}")
            if leaf.endswith(LOCK_SUFFIXES):
                locks.append(name)
            else:
                result.append((name, path))

    visit(root)
    if not result and not locks:
        raise ValueError("No deliverable files found in the release directory")
    if any(PurePosixPath(name).name.casefold() == manifest.name.casefold() for name, _ in result):
        raise ValueError(f"Another artifact has the reserved manifest name: {manifest.name}")
    return sorted(result), sorted(locks)


def release_date(previous_manifest: Path, release_name: str) -> str:
    epoch = os.environ.get("SOURCE_DATE_EPOCH")
    if epoch is not None:
        return datetime.fromtimestamp(int(epoch), timezone.utc).date().isoformat()
    if previous_manifest.is_file():
        try:
            document = json.loads(previous_manifest.read_text(encoding="utf-8-sig"))
            if isinstance(document, dict) and document.get("release") == release_name:
                return datetime.strptime(document["date"], "%Y-%m-%d").date().isoformat()
        except (KeyError, TypeError, ValueError):
            pass
    return datetime.now(timezone.utc).date().isoformat()


def write_archive(path: Path, staged: Path, members: list[str]) -> None:
    with zipfile.ZipFile(path, "w", compression=zipfile.ZIP_STORED) as archive:
        for name in sorted(members):
            info = zipfile.ZipInfo(name, ZIP_TIME)
            info.create_system = 3
            info.external_attr = (stat.S_IFREG | 0o644) << 16
            source = staged / name
            info.file_size = source.stat().st_size
            with source.open("rb") as payload, archive.open(info, "w") as entry:
                shutil.copyfileobj(payload, entry, 1024 * 1024)


def check_source(path: Path, name: str, snapshot: dict) -> None:
    if not stat.S_ISREG(checked_entry(path).st_mode) or path.resolve() != path:
        raise ValueError(f"Release input is no longer a regular local file: {name}")
    if path.stat().st_size != snapshot["bytes"] or file_digest(path) != snapshot["sha256"]:
        raise ValueError(f"Release input changed while it was being packaged: {name}")


def package(release_dir: Path, output_zip: Path, manifest_name: str = "manifest.json",
            release_name: str | None = None) -> dict:
    root = Path(os.path.abspath(release_dir))
    if not stat.S_ISDIR(checked_entry(root).st_mode) or root.resolve() != root:
        raise ValueError("Supply a regular release directory without symbolic links")
    manifest_name = portable_name(manifest_name)
    if "/" in manifest_name or not manifest_name.lower().endswith(".json"):
        raise ValueError("Manifest name must be a single JSON filename")
    if release_name is None:
        release_name = root.name
    if not release_name.strip():
        raise ValueError("Release name cannot be empty")
    manifest_path = root / manifest_name
    output = Path(os.path.abspath(output_zip))
    if output.suffix.lower() != ".zip":
        raise ValueError("Archive output must have a .zip extension")
    output.parent.mkdir(parents=True, exist_ok=True)
    if output.parent.resolve() != output.parent:
        raise ValueError("Archive output directory must have no symbolic links")
    if output.exists() or output.is_symlink():
        if not stat.S_ISREG(checked_entry(output).st_mode):
            raise ValueError("Archive output must be a regular file")
    files, locks = project_files(root, manifest_path, output)
    if locks:
        raise ValueError("Close the EPLAN project before packaging. Activity locks: " + ", ".join(locks))
    date = release_date(manifest_path, release_name)

    with tempfile.TemporaryDirectory(prefix="eplan-package-") as stage_dir:
        staged = Path(stage_dir)
        records = []
        for name, source in files:
            if not stat.S_ISREG(checked_entry(source).st_mode) or source.resolve() != source:
                raise ValueError(f"Invalid release input: {name}")
            target = staged / name
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(source, target)
            records.append({"path": name, "bytes": target.stat().st_size, "sha256": file_digest(target)})

        contents = json.dumps({"release": release_name, "date": date, "files": records},
                              ensure_ascii=False, indent=2) + "\n"
        (staged / manifest_name).write_bytes(contents.encode("utf-8"))

        # Verify the exact shipped snapshot and ensure it was not changed while building.
        with tempfile.TemporaryDirectory(prefix=".eplan-archive-", dir=output.parent) as zip_dir:
            candidate = Path(zip_dir) / "candidate.zip"
            write_archive(candidate, staged, [manifest_name, *(record["path"] for record in records)])
            verified = inspect(argparse.Namespace(release_dir=staged, manifest=staged / manifest_name,
                                                archive=candidate, eplan_bin=None))
            if not verified["staticReleasePassed"]:
                raise ValueError("Package self-check failed: " + "; ".join(verified["errors"]))
            for (name, source), record in zip(files, records):
                check_source(source, name, record)
            current, locks = project_files(root, manifest_path, output, candidate)
            if locks or current != files:
                raise ValueError("Release inputs changed during packaging: " + (", ".join(locks) or "file inventory"))

            with tempfile.TemporaryDirectory(prefix=".eplan-manifest-", dir=root) as manifest_dir:
                adjacent = Path(manifest_dir) / manifest_name
                previous = Path(manifest_dir) / "previous"
                had_manifest = manifest_path.is_file()
                if had_manifest:
                    checked_entry(manifest_path)
                    shutil.copyfile(manifest_path, previous)
                adjacent.write_bytes(contents.encode("utf-8"))
                os.replace(adjacent, manifest_path)
                try:
                    os.replace(candidate, output)
                except OSError:
                    if had_manifest:
                        os.replace(previous, manifest_path)
                    else:
                        manifest_path.unlink()
                    raise

    return {"passed": True, "staticReleasePassed": True, "release": release_name, "date": date,
            "manifest": str(manifest_path), "archive": str(output), "sha256": verified["archive"]["sha256"],
            "fileCount": len(records), "excludedLocks": locks}


def main(argv=None) -> int:
    configure_stdio()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--release-dir", required=True, type=Path)
    parser.add_argument("--output-zip", required=True, type=Path)
    parser.add_argument("--manifest-name", default="manifest.json")
    parser.add_argument("--release-name", help="Release identifier, defaults to the deliverable directory name")
    args = parser.parse_args(argv)
    try:
        result = package(args.release_dir, args.output_zip, args.manifest_name, args.release_name)
    except (OSError, ValueError, RuntimeError, OverflowError, zipfile.BadZipFile) as error:
        result = {"passed": False, "staticReleasePassed": False, "errors": [str(error)]}
    print(json.dumps(result, ensure_ascii=False, indent=2))
    return 0 if result["passed"] else 2


if __name__ == "__main__":
    raise SystemExit(main())
