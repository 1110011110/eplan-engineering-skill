"""Verify EPLAN release artifacts, manifest hashes, archive contents, and recorded QA offline."""

from __future__ import annotations

import argparse
from collections import Counter
import hashlib
import json
import lzma
import os
from pathlib import Path, PurePosixPath
import re
import stat
import xml.etree.ElementTree as ET
import zipfile
import zlib

if __package__:
    from ._common import configure_stdio
else:
    from _common import configure_stdio


def digest(stream) -> str:
    sha256 = hashlib.sha256()
    for chunk in iter(lambda: stream.read(1024 * 1024), b""):
        sha256.update(chunk)
    return sha256.hexdigest()


def file_digest(path: Path) -> str:
    with path.open("rb") as stream:
        return digest(stream)


def safe_name(value: object) -> str:
    if not isinstance(value, str):
        raise ValueError("Artifact name must be a path string")
    name = value.replace("\\", "/")
    if not name or any(ord(char) < 32 for char in name):
        raise ValueError("Empty artifact path or control character")
    parts = name.split("/")
    if any(part in {"", ".", ".."} or ":" in part or part.endswith((".", " ")) for part in parts):
        raise ValueError(f"Unsafe relative artifact path: {value!r}")
    return name


def within(root: Path, name: str) -> Path:
    path = (root / safe_name(name)).resolve()
    if not path.is_relative_to(root):
        raise ValueError(f"Path escapes the release directory: {name}")
    return path


def read_manifest(data: bytes) -> tuple[dict, list[dict]]:
    document = json.loads(data.decode("utf-8-sig"))
    if not isinstance(document, dict) or not isinstance(document.get("files"), list) or not document["files"]:
        raise ValueError("Manifest requires a nonempty files array")
    records: list[dict] = []
    seen: set[str] = set()
    for item in document["files"]:
        if not isinstance(item, dict):
            raise ValueError("Manifest file records must be JSON objects")
        name = safe_name(item.get("path"))
        if name.casefold() in seen:
            raise ValueError(f"Duplicate manifest path: {name}")
        if type(item.get("bytes")) is not int or item["bytes"] < 0:
            raise ValueError(f"Invalid byte count for {name}")
        expected_hash = item.get("sha256")
        if not isinstance(expected_hash, str) or not re.fullmatch(r"[0-9a-fA-F]{64}", expected_hash):
            raise ValueError(f"Invalid SHA256 for {name}")
        records.append({"path": name, "bytes": item["bytes"], "sha256": expected_hash.lower()})
        seen.add(name.casefold())
    return document, records


def check_disk(root: Path, records: list[dict], errors: list[str]) -> list[dict]:
    files = []
    for record in records:
        name = record["path"]
        result = {**record, "exists": False, "matches": False}
        try:
            path = within(root, name)
            result["exists"] = path.is_file()
            if result["exists"]:
                observed_bytes = path.stat().st_size
                observed_hash = file_digest(path)
                result.update(currentBytes=observed_bytes, currentSha256=observed_hash,
                              matches=observed_bytes == record["bytes"] and observed_hash == record["sha256"])
        except (OSError, ValueError, RuntimeError) as error:
            errors.append(str(error))
        if not result["matches"]:
            errors.append(f"Missing or mismatched release artifact: {name}")
        files.append(result)
    return files


def temporary_file(name: str) -> bool:
    leaf = PurePosixPath(name).name.casefold()
    return leaf.startswith("~$") or leaf.endswith((".tmp", ".temp"))


def check_release_tree(root: Path, errors: list[str]) -> dict:
    locks: list[str] = []
    temporary: list[str] = []

    def scan_error(error: OSError) -> None:
        errors.append(f"Could not inspect release directory: {error}")

    for current, directories, files in os.walk(root, onerror=scan_error):
        folder = Path(current)
        for name in directories[:]:
            candidate = folder / name
            try:
                # Keep directory aliases and junctions out of the traversal.
                if candidate.is_symlink() or candidate.resolve(strict=True) != candidate:
                    directories.remove(name)
            except (OSError, RuntimeError) as error:
                directories.remove(name)
                errors.append(f"Could not inspect release directory: {error}")
        for name in files:
            relative = (folder / name).relative_to(root).as_posix()
            if name.casefold().endswith(".lck"):
                locks.append(relative)
            if temporary_file(name):
                temporary.append(relative)
    if locks:
        errors.append("Release directory contains EPLAN activity locks (*.lck)")
    return {"activityLocks": sorted(locks), "temporaryFiles": sorted(temporary)}


def check_archive(path: Path, manifest_path: Path, document: dict, records: list[dict], errors: list[str]) -> dict:
    result = {"path": str(path), "bytes": path.stat().st_size, "sha256": file_digest(path)}
    with zipfile.ZipFile(path) as archive:
        members: dict[str, zipfile.ZipInfo] = {}
        seen: set[str] = set()
        unsafe_count = 0
        official = []
        locks: set[str] = set()
        temporary: set[str] = set()
        for entry in archive.infolist():
            name = entry.filename.rstrip("/") if entry.is_dir() else entry.filename
            try:
                name = safe_name(name)
                folded = name.casefold()
                if not entry.is_dir():
                    if folded.endswith(".lck"):
                        locks.add(name)
                    if temporary_file(name):
                        temporary.add(name)
                if folded in seen or stat.S_ISLNK(entry.external_attr >> 16):
                    raise ValueError(f"Duplicate or symbolic-link ZIP entry: {name}")
                seen.add(folded)
                if not entry.is_dir():
                    members[name] = entry
                    if re.fullmatch(r"eplan\..+\.dll", PurePosixPath(name).name, re.IGNORECASE):
                        official.append(name)
            except ValueError as error:
                errors.append(str(error))
                unsafe_count += 1

        result.update(
            members=len(archive.infolist()), unsafeMembers=unsafe_count, officialDlls=sorted(official),
            activityLocks=sorted(locks), temporaryFiles=sorted(temporary),
        )
        if locks:
            errors.append("Archive contains EPLAN activity locks (*.lck)")
        if official:
            errors.append("Archive contains EPLAN official DLLs")
        if unsafe_count:
            return result
        bad_crc = archive.testzip()
        result["crcError"] = bad_crc
        if bad_crc:
            errors.append(f"ZIP CRC failed for {bad_crc}")
        embedded = [name for name in members if PurePosixPath(name).name == manifest_path.name]
        if len(embedded) != 1:
            errors.append(f"Expected one embedded {manifest_path.name}; found {len(embedded)}")
            result["embeddedManifestMatchesDisk"] = False
            return result

        embedded_document, _ = read_manifest(archive.read(members[embedded[0]]))
        result["embeddedManifestMatchesDisk"] = embedded_document == document
        if not result["embeddedManifestMatchesDisk"]:
            errors.append("Embedded manifest does not match the release manifest")
        parent = PurePosixPath(embedded[0]).parent
        expected = {(parent / record["path"]).as_posix() for record in records}
        unexpected = sorted(set(members) - expected - {embedded[0]})
        result["unmanifestedFiles"] = unexpected
        if unexpected:
            errors.append("Archive contains files absent from the embedded manifest")
        files = []
        for record in records:
            name = (parent / record["path"]).as_posix()
            entry = members.get(name)
            actual_hash = None
            if entry is not None and entry.file_size == record["bytes"]:
                with archive.open(entry) as stream:
                    actual_hash = digest(stream)
            matches = actual_hash == record["sha256"]
            files.append({"path": name, "matches": matches})
            if not matches:
                errors.append(f"Missing or mismatched ZIP artifact: {name}")
        result["manifestFiles"] = files
    return result


def summarize_snapshot(path: Path) -> dict:
    root = ET.parse(path).getroot()
    pages = [item for item in root.iter() if item.tag.rsplit("}", 1)[-1].casefold() == "page"]
    reports: Counter[str] = Counter()
    frames: Counter[str] = Counter()
    for page in pages:
        attributes = {key.casefold(): value for key, value in page.attrib.items()}
        report_type = attributes.get("reporttype")
        report_flag = attributes.get("report", "").lower()
        if report_flag in {"true", "1"} or (not report_flag and report_type and report_type.lower() != "none"):
            reports[report_type or "unspecified"] += 1
        if attributes.get("frame"):
            frames[attributes["frame"]] += 1
    return {"pages": len(pages), "reports": dict(reports), "frames": dict(frames)}


def summarize_qa(path: Path) -> dict:
    data = json.loads(path.read_text(encoding="utf-8-sig"))
    if not isinstance(data, dict):
        return {"records": len(data)} if isinstance(data, list) else {}
    summary = {}
    for key in ("status", "passed", "pages", "nativeLinks", "invalidLinks", "outsideText", "nonA4", "bookmarks"):
        value = data.get(key)
        if isinstance(value, (str, int, float, bool)):
            summary[key] = value
    for key in ("checks", "results", "details"):
        if isinstance(data.get(key), (list, dict)):
            summary["checkCount"] = len(data[key])
            break
    return summary


def collect_evidence(root: Path, errors: list[str]) -> dict:
    result: dict = {"qa": {}, "snapshots": {}}
    try:
        logs = within(root, "logs")
    except (OSError, ValueError, RuntimeError) as error:
        errors.append(f"Could not verify QA directory: {error}")
        return result
    if not logs.is_dir():
        return result
    for candidate in sorted(logs.iterdir()):
        kind = candidate.suffix.lower()
        if kind not in {".json", ".xml"} or not candidate.is_file():
            continue
        try:
            path = within(root, candidate.relative_to(root).as_posix())
            summary = summarize_qa(path) if kind == ".json" else summarize_snapshot(path)
            section = "qa" if kind == ".json" else "snapshots"
            result[section][path.name] = {"sha256": file_digest(path), **summary}
        except (ET.ParseError, OSError, ValueError, RuntimeError) as error:
            errors.append(f"Unreadable release evidence {candidate.name}: {error}")
    return result


def inspect(args: argparse.Namespace) -> dict:
    root = args.release_dir.resolve(strict=True)
    if not root.is_dir():
        raise ValueError("The release directory must be a directory")
    manifest_path = args.manifest
    if manifest_path is None:
        found = [name for name in ("manifest.json", "交付验证.json") if (root / name).is_file()]
        if len(found) != 1:
            raise ValueError("Specify --manifest or provide one manifest.json or 交付验证.json in the release directory")
        manifest_path = within(root, found[0])
    document, records = read_manifest(manifest_path.read_bytes())
    errors: list[str] = []
    files = check_disk(root, records, errors)
    result = {"inspection": "static_release_only", "releaseDir": str(root), "manifest": str(manifest_path),
              "files": files, "fileCount": len(files), "matchingFiles": sum(item["matches"] for item in files),
              "runtimeVerified": False, "errors": errors}
    result.update(check_release_tree(root, errors))
    if args.archive:
        try:
            result["archive"] = check_archive(args.archive, manifest_path, document, records, errors)
        except (OSError, ValueError, RuntimeError, EOFError, zipfile.BadZipFile,
                zlib.error, lzma.LZMAError) as error:
            errors.append(f"Archive could not be verified: {error}")
    result.update(collect_evidence(root, errors))
    if args.eplan_bin:
        result["eplanBin"] = {"path": str(args.eplan_bin), "directoryExists": args.eplan_bin.is_dir(),
                              "programExists": (args.eplan_bin / "Eplan.exe").is_file()}
        if not result["eplanBin"]["programExists"]:
            errors.append("Eplan.exe was not found in the supplied Bin directory")
    result["staticReleasePassed"] = not errors
    return result


def main() -> int:
    configure_stdio()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--release-dir", required=True, type=Path, help="Directory containing the files named by the manifest")
    parser.add_argument("--manifest", type=Path, help="Release manifest JSON with files/path/bytes/sha256")
    parser.add_argument("--archive", type=Path, help="Optional ZIP with an embedded manifest of the same name")
    parser.add_argument("--eplan-bin", type=Path, help="Optional EPLAN installation Bin directory for static evidence")
    try:
        result = inspect(parser.parse_args())
    except (OSError, ValueError, RuntimeError) as error:
        result = {"inspection": "static_release_only", "runtimeVerified": False,
                  "staticReleasePassed": False, "errors": [str(error)]}
    print(json.dumps(result, ensure_ascii=False, indent=2))
    return 0 if result["staticReleasePassed"] else 2


if __name__ == "__main__":
    raise SystemExit(main())
